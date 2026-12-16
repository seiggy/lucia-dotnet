using Microsoft.Extensions.AI;

namespace lucia.Agents.Harness;

/// <summary>
/// Keeps one assistant run inside its model's context window. Before each model call, when the
/// messages near the input budget (window minus room for the answer), it frees space in order:
/// older tool outputs are replaced by a note (the tool can be called again), then the remaining
/// outputs are shortened, then the oldest exchanges are dropped. System instructions and the
/// user's request are always kept. Tokens are estimated at four characters each.
/// </summary>
public sealed class ContextBudgetReducer(int contextWindowTokens, int maxOutputTokens) : IChatReducer
{
    private const int CharsPerToken = 4;
    private const int KeptToolResults = 2;
    private const int ShortenedResultChars = 2_000;

    public int InputBudgetTokens { get; } = Math.Max(1_024, contextWindowTokens - maxOutputTokens);

    public static int EstimateTokens(IEnumerable<ChatMessage> messages) =>
        messages.Sum(m => m.Contents.Sum(Length)) / CharsPerToken;

    public Task<IEnumerable<ChatMessage>> ReduceAsync(IEnumerable<ChatMessage> messages, CancellationToken cancellationToken)
    {
        var list = messages.ToList();
        var target = InputBudgetTokens * 4 / 5;
        if (EstimateTokens(list) <= target)
        {
            return Task.FromResult<IEnumerable<ChatMessage>>(list);
        }

        var results = list.SelectMany(m => m.Contents.OfType<FunctionResultContent>()).ToList();
        foreach (var result in results.Take(Math.Max(0, results.Count - KeptToolResults)))
        {
            Replace(list, result, $"[Earlier output from this tool was removed to save context ({Length(result)} characters). Call the tool again if you still need it.]");
        }

        foreach (var result in list.SelectMany(m => m.Contents.OfType<FunctionResultContent>()).ToList())
        {
            if (EstimateTokens(list) <= target)
            {
                break;
            }
            if (result.Result?.ToString() is { Length: > ShortenedResultChars } text)
            {
                Replace(list, result, $"{text[..ShortenedResultChars]}\n[Shortened to save context: {text.Length - ShortenedResultChars} more characters.]");
            }
        }

        // Last resort: drop the oldest messages after the request, keeping each call with its result.
        var request = list.FindIndex(m => m.Role == ChatRole.User);
        while (EstimateTokens(list) > target && request >= 0 && request + 2 < list.Count)
        {
            var dropped = list[request + 1];
            list.RemoveAt(request + 1);
            var callIds = dropped.Contents.OfType<FunctionCallContent>().Select(c => c.CallId).ToHashSet();
            list.RemoveAll(m => m.Contents.OfType<FunctionResultContent>().Any(r => callIds.Contains(r.CallId)));
        }
        return Task.FromResult<IEnumerable<ChatMessage>>(list);
    }

    private static void Replace(List<ChatMessage> list, FunctionResultContent result, string replacement)
    {
        var index = list.FindIndex(m => m.Contents.Contains(result));
        var message = list[index];
        list[index] = new ChatMessage(message.Role, [.. message.Contents.Select(c => c == result ? new FunctionResultContent(result.CallId, replacement) : c)])
        {
            AuthorName = message.AuthorName,
            MessageId = message.MessageId,
        };
    }

    private static int Length(AIContent content) => content switch
    {
        TextContent text => text.Text.Length,
        FunctionResultContent result => result.Result?.ToString()?.Length ?? 0,
        FunctionCallContent call => call.Name.Length + (call.Arguments?.Sum(a => (a.Value?.ToString()?.Length ?? 0) + a.Key.Length) ?? 0),
        _ => 0,
    };
}
