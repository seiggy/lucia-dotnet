using System.ClientModel;
using System.Text.RegularExpressions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace lucia.Agents.Providers;

/// <summary>
/// Retries once when a model rejects the requested reasoning level, which some chat templates do
/// for levels they don't define ("supported levels: low, high, xhigh"). The retry uses the nearest
/// level the model names, or no reasoning setting when it names none, and the provider remembers
/// the levels so later calls go straight to a supported one. Nothing ran on the rejected call, so
/// the retry can't repeat an action.
/// </summary>
public sealed partial class ReasoningFallbackChatClient(IChatClient innerClient, string providerId, ILogger logger) : DelegatingChatClient(innerClient)
{
    private static readonly ReasoningEffort[] Order =
        [ReasoningEffort.None, ReasoningEffort.Low, ReasoningEffort.Medium, ReasoningEffort.High, ReasoningEffort.ExtraHigh];

    private IReadOnlyList<ReasoningEffort>? _supported;

    public override async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        options = Supported(options);
        try
        {
            return await base.GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false);
        }
        catch (ClientResultException ex) when (Fallback(ex, options) is { } retry)
        {
            return await base.GetResponseAsync(messages, retry, cancellationToken).ConfigureAwait(false);
        }
    }

    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        options = Supported(options);
        // A rejected request fails before its first update, so only the start needs the fallback.
        var updates = base.GetStreamingResponseAsync(messages, options, cancellationToken).GetAsyncEnumerator(cancellationToken);
        bool hasFirst;
        try
        {
            hasFirst = await updates.MoveNextAsync().ConfigureAwait(false);
        }
        catch (ClientResultException ex) when (Fallback(ex, options) is { } retry)
        {
            await updates.DisposeAsync().ConfigureAwait(false);
            updates = base.GetStreamingResponseAsync(messages, retry, cancellationToken).GetAsyncEnumerator(cancellationToken);
            hasFirst = await updates.MoveNextAsync().ConfigureAwait(false);
        }
        await using (updates.ConfigureAwait(false))
        {
            if (!hasFirst)
            {
                yield break;
            }
            yield return updates.Current;
            while (await updates.MoveNextAsync().ConfigureAwait(false))
            {
                yield return updates.Current;
            }
        }
    }

    private ChatOptions? Supported(ChatOptions? options) =>
        options?.Reasoning?.Effort is { } effort && _supported is { } supported && !supported.Contains(effort)
            ? WithEffort(options, Nearest(effort, supported))
            : options;

    // The options to retry with, or null when the error isn't about the reasoning level.
    private ChatOptions? Fallback(ClientResultException ex, ChatOptions? options)
    {
        if (options?.Reasoning?.Effort is not { } effort)
        {
            return null;
        }
        var detail = ex.Message + " " + ex.GetRawResponse()?.Content?.ToString();
        if (!detail.Contains("reasoning", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }
        var levels = SupportedLevels().Match(detail) is { Success: true } match
            ? match.Groups[1].Value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(Parse).OfType<ReasoningEffort>().ToArray()
            : [];
        _supported = levels.Length > 0 ? levels : null;
        var chosen = levels.Length > 0 ? Nearest(effort, levels) : (ReasoningEffort?)null;
        LogFallback(logger, providerId, effort.ToString(), chosen?.ToString() ?? "none");
        return WithEffort(options, chosen);
    }

    // Ties go to the higher level: the member asked for that much thinking.
    private static ReasoningEffort Nearest(ReasoningEffort wanted, IReadOnlyList<ReasoningEffort> supported)
    {
        var index = Array.IndexOf(Order, wanted);
        return supported.OrderBy(s => Math.Abs(Array.IndexOf(Order, s) - index)).ThenByDescending(s => Array.IndexOf(Order, s)).First();
    }

    private static ChatOptions WithEffort(ChatOptions options, ReasoningEffort? effort)
    {
        var copy = options.Clone();
        copy.Reasoning = effort is { } e ? new ReasoningOptions { Effort = e } : null;
        return copy;
    }

    private static ReasoningEffort? Parse(string level) => level.Trim('"', '\'', '.', ' ').ToLowerInvariant() switch
    {
        "none" or "minimal" => ReasoningEffort.None,
        "low" => ReasoningEffort.Low,
        "medium" => ReasoningEffort.Medium,
        "high" => ReasoningEffort.High,
        "xhigh" or "extra-high" or "extra_high" or "extrahigh" => ReasoningEffort.ExtraHigh,
        _ => null,
    };

    [GeneratedRegex(@"supported (?:levels|values)\s*(?:are|:)?\s*\[?([a-z_,\s""'-]+)", RegexOptions.IgnoreCase)]
    private static partial Regex SupportedLevels();

    [LoggerMessage(Level = LogLevel.Warning, Message = "Model provider {ProviderId} rejected reasoning {Requested}; retrying with {Used}")]
    private static partial void LogFallback(ILogger logger, string providerId, string requested, string used);
}
