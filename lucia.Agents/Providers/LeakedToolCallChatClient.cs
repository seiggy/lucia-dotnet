using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.AI;

namespace lucia.Agents.Providers;

/// <summary>
/// Turns a tool call a model wrote as text back into a real call. Qwen-style models sometimes emit
/// <c>&lt;tool_call&gt;&lt;function=Name&gt;&lt;parameter=x&gt;…</c> (or a JSON body) as plain content when
/// the server's parser misses it, which would otherwise reach the chat as a reply. Only calls to
/// tools offered on the request are converted, so they still go through the broker; anything else
/// is left as text.
/// </summary>
public sealed partial class LeakedToolCallChatClient(IChatClient innerClient) : DelegatingChatClient(innerClient)
{
    public override async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        var response = await base.GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false);
        var offered = options?.Tools?.OfType<AIFunctionDeclaration>().ToDictionary(t => t.Name, StringComparer.Ordinal);
        if (offered is not { Count: > 0 })
        {
            return response;
        }
        // A model can make real calls and write another as text in the same reply; the text one still counts.
        var made = response.Messages.SelectMany(m => m.Contents).OfType<FunctionCallContent>().Select(Signature).ToHashSet(StringComparer.Ordinal);

        var converted = false;
        foreach (var message in response.Messages.Where(m => m.Role == ChatRole.Assistant))
        {
            for (var i = 0; i < message.Contents.Count; i++)
            {
                if (message.Contents[i] is not TextContent { Text: { } text } || !text.Contains("<tool_call>", StringComparison.Ordinal))
                {
                    continue;
                }
                var parsed = ParseCalls(text, offered);
                if (parsed.Count == 0)
                {
                    continue;
                }
                var calls = parsed.Where(call => made.Add(Signature(call))).ToList();
                var before = text[..text.IndexOf("<tool_call>", StringComparison.Ordinal)].Trim();
                message.Contents.RemoveAt(i);
                var at = i;
                if (before.Length > 0)
                {
                    message.Contents.Insert(at++, new TextContent(before));
                }
                foreach (var call in calls)
                {
                    message.Contents.Insert(at++, call);
                }
                i = at - 1;
                converted = true;
            }
        }
        if (converted)
        {
            response.FinishReason = ChatFinishReason.ToolCalls;
        }
        return response;
    }

    // The tool and its arguments, so a written call that repeats a real one isn't made twice.
    private static string Signature(FunctionCallContent call) =>
        call.Name + "|" + string.Join("|", (call.Arguments ?? new Dictionary<string, object?>()).OrderBy(a => a.Key, StringComparer.Ordinal).Select(a => $"{a.Key}={a.Value}"));

    private static List<FunctionCallContent> ParseCalls(string text, IReadOnlyDictionary<string, AIFunctionDeclaration> offered)
    {
        var calls = new List<FunctionCallContent>();
        foreach (Match block in ToolCallBlock().Matches(text))
        {
            var body = block.Groups[1].Value;
            if (XmlFunction().Match(body) is { Success: true } xml)
            {
                if (offered.TryGetValue(xml.Groups[1].Value, out var tool))
                {
                    var arguments = new Dictionary<string, object?>(StringComparer.Ordinal);
                    foreach (Match parameter in XmlParameter().Matches(xml.Groups[2].Value))
                    {
                        arguments[parameter.Groups[1].Value] = Value(tool, parameter.Groups[1].Value, TrimLine(parameter.Groups[2].Value));
                    }
                    calls.Add(new FunctionCallContent(NewCallId(), tool.Name, arguments));
                }
            }
            else if (TryParseJsonCall(body.Trim(), offered) is { } json)
            {
                calls.Add(json);
            }
        }
        return calls;
    }

    private static FunctionCallContent? TryParseJsonCall(string body, IReadOnlyDictionary<string, AIFunctionDeclaration> offered)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            if (root.TryGetProperty("name", out var name) && name.GetString() is { } toolName && offered.ContainsKey(toolName))
            {
                var arguments = new Dictionary<string, object?>(StringComparer.Ordinal);
                if (root.TryGetProperty("arguments", out var args) && args.ValueKind == JsonValueKind.Object)
                {
                    foreach (var property in args.EnumerateObject())
                    {
                        arguments[property.Name] = property.Value.Clone();
                    }
                }
                return new FunctionCallContent(NewCallId(), toolName, arguments);
            }
        }
        catch (JsonException)
        {
            // Not a JSON call; leave the text alone.
        }
        return null;
    }

    // A string parameter stays text; anything else is read as JSON when it parses (numbers, booleans, objects).
    private static object? Value(AIFunctionDeclaration tool, string name, string raw)
    {
        var isString = tool.JsonSchema.TryGetProperty("properties", out var properties)
            && properties.TryGetProperty(name, out var schema)
            && schema.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String && type.GetString() == "string";
        if (isString)
        {
            return raw;
        }
        try
        {
            using var document = JsonDocument.Parse(raw);
            return document.RootElement.Clone();
        }
        catch (JsonException)
        {
            return raw;
        }
    }

    // The model puts each value on its own lines; drop just that one leading and trailing newline.
    private static string TrimLine(string value)
    {
        if (value.StartsWith("\r\n", StringComparison.Ordinal)) value = value[2..];
        else if (value.StartsWith('\n')) value = value[1..];
        if (value.EndsWith("\r\n", StringComparison.Ordinal)) value = value[..^2];
        else if (value.EndsWith('\n')) value = value[..^1];
        return value;
    }

    private static string NewCallId() => "call_text_" + Guid.NewGuid().ToString("N")[..16];

    [GeneratedRegex(@"<tool_call>(.*?)(?:</tool_call>|$)", RegexOptions.Singleline)]
    private static partial Regex ToolCallBlock();

    [GeneratedRegex(@"<function=([\w.\-]+)>(.*?)(?:</function>|$)", RegexOptions.Singleline)]
    private static partial Regex XmlFunction();

    [GeneratedRegex(@"<parameter=([\w.\-]+)>(.*?)</parameter>", RegexOptions.Singleline)]
    private static partial Regex XmlParameter();
}
