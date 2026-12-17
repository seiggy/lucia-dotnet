using System.Text.Json;
using lucia.Agents.Family;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

namespace lucia.Agents.Harness;

/// <summary>
/// Runs the assistant for a request, picking a hibernated run back up. A rebuilt run first waits for
/// the call it hibernated on; that call then gets its real result in place of the placeholder it was
/// given, and any later call in the same reply that never ran is told so, because a model's tool calls
/// each need a result before it can continue. A run that hibernates keeps its messages for next time.
/// </summary>
public static class HarnessContinuation
{
    public const string NotRun = "Not run: the run paused before this call. Call it again if you still need it.";

    public static async Task<AgentResponse> RunAsync(AIAgent agent, ChatMessage request, CancellationToken cancellationToken)
    {
        var run = DeviceRunScope.Current;
        IReadOnlyList<ChatMessage> messages;
        if (run is { Resuming: { } call, SavedMessages: { } saved })
        {
            var result = await run.WaitAsync(call, cancellationToken).ConfigureAwait(false);
            if (result.Status == DeviceToolResult.HibernatedStatus)
            {
                return new AgentResponse();
            }
            var scope = MemberActionScope.Current!;
            var record = call.RecordId is { } recordId ? await scope.Broker.FindAsync(recordId, cancellationToken).ConfigureAwait(false) : null;
            var url = call.Arguments.ValueKind == JsonValueKind.Object && call.Arguments.TryGetProperty("url", out var address) ? address.ToString() : null;
            var answer = await DeviceToolFunction.FinishAsync(run, scope, call.Name, record, url, result).ConfigureAwait(false);
            messages = Resume(saved, call.ModelCallId ?? call.CallId, answer);
        }
        else
        {
            messages = [request];
        }

        var response = await agent.RunAsync(messages, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (run?.Hibernated is not null)
        {
            run.SavedMessages = [.. messages, .. response.Messages];
        }
        return response;
    }
    private static IReadOnlyList<ChatMessage> Resume(IReadOnlyList<ChatMessage> saved, string callId, string result)
    {
        var messages = saved.Select(m => new ChatMessage(m.Role, [.. m.Contents])
        {
            AuthorName = m.AuthorName,
            MessageId = m.MessageId,
            CreatedAt = m.CreatedAt,
            AdditionalProperties = m.AdditionalProperties,
        }).ToList();
        var answered = false;
        foreach (var message in messages)
        {
            for (var i = 0; i < message.Contents.Count; i++)
            {
                if (message.Contents[i] is FunctionResultContent { CallId: var id } && id == callId)
                {
                    message.Contents[i] = new FunctionResultContent(callId, result);
                    answered = true;
                }
            }
        }
        var results = messages.SelectMany(m => m.Contents).OfType<FunctionResultContent>().Select(r => r.CallId).ToHashSet(StringComparer.Ordinal);
        var missing = messages.SelectMany(m => m.Contents).OfType<FunctionCallContent>()
            .Where(c => !results.Contains(c.CallId))
            .Select(c => (AIContent)new FunctionResultContent(c.CallId, !answered && c.CallId == callId ? result : NotRun))
            .ToList();
        if (missing.Count > 0)
        {
            messages.Add(new ChatMessage(ChatRole.Tool, missing));
        }
        return messages;
    }
}
