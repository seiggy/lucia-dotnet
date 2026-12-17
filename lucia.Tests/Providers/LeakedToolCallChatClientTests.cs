using System.Text.Json;
using lucia.Agents.Providers;
using lucia.Tests.TestDoubles;
using Microsoft.Extensions.AI;

namespace lucia.Tests.Providers;

/// <summary>
/// Some local models write a tool call as text when the server's parser misses it. Calls to an
/// offered tool become real calls, so they run through the normal broker path instead of reaching the chat.
/// </summary>
public sealed class LeakedToolCallChatClientTests
{
    private static readonly AIFunction Shell = AIFunctionFactory.Create((string command, int timeoutSeconds) => "", "RunShellCommand");

    private static ChatOptions Tools() => new() { Tools = [Shell] };

    private static async Task<ChatResponse> ReplyAsync(string text, ChatOptions? options)
    {
        using var inner = new StubChatClient([_ => new ChatResponse(new ChatMessage(ChatRole.Assistant, text))]);
        using var client = new LeakedToolCallChatClient(inner);
        return await client.GetResponseAsync("go", options);
    }

    [Fact]
    public async Task AQwenStyleCallToAnOfferedTool_BecomesARealCall()
    {
        var response = await ReplyAsync("""
            I'll check that now.
            <tool_call>
            <function=RunShellCommand>
            <parameter=command>
            $r = Invoke-WebRequest "https://example.com?q=a&b=2"
            </parameter>
            <parameter=timeoutSeconds>
            60
            </parameter>
            </function>
            </tool_call>
            """, Tools());

        var call = Assert.Single(response.Messages.SelectMany(m => m.Contents).OfType<FunctionCallContent>());
        Assert.Equal("RunShellCommand", call.Name);
        Assert.Equal("$r = Invoke-WebRequest \"https://example.com?q=a&b=2\"", call.Arguments!["command"]?.ToString());
        Assert.Equal(60, ((JsonElement)call.Arguments["timeoutSeconds"]!).GetInt32());
        Assert.Equal("I'll check that now.", response.Text.Trim());
        Assert.DoesNotContain("<tool_call>", response.Text);
        Assert.Equal(ChatFinishReason.ToolCalls, response.FinishReason);
    }

    [Fact]
    public async Task AJsonStyleCall_BecomesARealCall()
    {
        var response = await ReplyAsync("""<tool_call>{"name":"RunShellCommand","arguments":{"command":"Get-Date","timeoutSeconds":5}}</tool_call>""", Tools());

        var call = Assert.Single(response.Messages.SelectMany(m => m.Contents).OfType<FunctionCallContent>());
        Assert.Equal("Get-Date", call.Arguments!["command"]?.ToString());
    }

    [Fact]
    public async Task ALeakedCallBesideARealOne_BecomesARealCallToo_WithoutDuplicates()
    {
        var real = new FunctionCallContent("call_1", "RunShellCommand", new Dictionary<string, object?> { ["command"] = "Get-Date", ["timeoutSeconds"] = 5 });
        using var inner = new StubChatClient([_ => new ChatResponse(new ChatMessage(ChatRole.Assistant, [
            new TextContent("Checking two things.<tool_call>\n<function=RunShellCommand>\n<parameter=command>\nGet-Location\n</parameter>\n</function>\n</tool_call><tool_call>\n<function=RunShellCommand>\n<parameter=command>\nGet-Date\n</parameter>\n<parameter=timeoutSeconds>\n5\n</parameter>\n</function>\n</tool_call>"),
            real,
        ]))]);
        using var client = new LeakedToolCallChatClient(inner);

        var response = await client.GetResponseAsync("go", Tools());

        var calls = response.Messages.SelectMany(m => m.Contents).OfType<FunctionCallContent>().ToList();
        Assert.Equal(["Get-Date", "Get-Location"], calls.Select(c => c.Arguments!["command"]?.ToString()).Order());
        Assert.Equal("Checking two things.", response.Text.Trim());
    }

    [Fact]
    public async Task ACallToAToolNotOffered_BecomesACall_SoTheModelHearsItWasNotFound()
    {
        var response = await ReplyAsync("<tool_call>\n<function=SearchMcpTools>\n</function>\n</tool_call>", Tools());

        Assert.Equal("SearchMcpTools", Assert.Single(response.Messages.SelectMany(m => m.Contents).OfType<FunctionCallContent>()).Name);
        Assert.DoesNotContain("<tool_call>", response.Text);
    }

    [Fact]
    public async Task WhenNoToolsAreOffered_TheMarkupIsDropped_AndTheProseStays()
    {
        var response = await ReplyAsync("Google Flights is rendering.<tool_call>\n<function=RunShellCommand>\n<parameter=command>\nGet-Date\n</parameter>\n</function>\n</tool_call>", null);

        Assert.Empty(response.Messages.SelectMany(m => m.Contents).OfType<FunctionCallContent>());
        Assert.Equal("Google Flights is rendering.", response.Text);
    }
}
