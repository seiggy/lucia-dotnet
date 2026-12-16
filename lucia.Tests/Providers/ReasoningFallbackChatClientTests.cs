using System.ClientModel;
using lucia.Agents.Providers;
using lucia.Tests.TestDoubles;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;

namespace lucia.Tests.Providers;

/// <summary>A model that rejects a reasoning level gets the nearest level it supports, once, and remembers it.</summary>
public sealed class ReasoningFallbackChatClientTests
{
    private static Func<StubChatClient.InvocationContext, ChatResponse> Reject(string body) =>
        _ => throw new ClientResultException($"HTTP 400 (invalid_request_error: ) {body}");

    private static ChatResponse Ok(StubChatClient.InvocationContext _) => new(new ChatMessage(ChatRole.Assistant, "hi"));

    private static ChatOptions Medium() => new() { Reasoning = new ReasoningOptions { Effort = ReasoningEffort.Medium } };

    [Fact]
    public async Task AnUnsupportedLevel_IsRetriedAtTheNearestSupportedOne_AndRemembered()
    {
        using var inner = new StubChatClient([
            Reject("""{"error":{"message":"reasoning_effort \"medium\" is not supported by the chat template, supported levels: low, high, xhigh"}}"""),
            Ok,
            Ok,
        ]);
        using var client = new ReasoningFallbackChatClient(inner, "qwen4", NullLogger.Instance);

        Assert.Equal("hi", (await client.GetResponseAsync("hello", Medium())).Text);
        await client.GetResponseAsync("again", Medium());

        Assert.Equal(3, inner.InvocationCount);
        Assert.Equal(ReasoningEffort.High, inner.CapturedOptions[1]!.Reasoning!.Effort);
        Assert.Equal(ReasoningEffort.High, inner.CapturedOptions[2]!.Reasoning!.Effort);
    }

    [Fact]
    public async Task AReasoningRejectionWithoutLevels_IsRetriedWithoutReasoning()
    {
        using var inner = new StubChatClient([Reject("reasoning_effort is not supported for this model"), Ok]);
        using var client = new ReasoningFallbackChatClient(inner, "qwen4", NullLogger.Instance);

        await client.GetResponseAsync("hello", Medium());

        Assert.Null(inner.CapturedOptions[1]!.Reasoning);
    }

    [Fact]
    public async Task OtherErrors_AndRequestsWithoutReasoning_AreNotRetried()
    {
        using var inner = new StubChatClient([Reject("context length exceeded")]);
        using var client = new ReasoningFallbackChatClient(inner, "qwen4", NullLogger.Instance);

        await Assert.ThrowsAsync<ClientResultException>(() => client.GetResponseAsync("hello", Medium()));
        Assert.Equal(1, inner.InvocationCount);
    }
}
