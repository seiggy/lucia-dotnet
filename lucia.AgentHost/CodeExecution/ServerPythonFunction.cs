using System.Text.Json;
using lucia.Agents.Family;
using Microsoft.Extensions.AI;

namespace lucia.AgentHost.CodeExecution;

/// <summary>
/// RunPython on the Lucia server's sandbox, for members whose device doesn't offer its own.
/// The broker decides under agent ID <see cref="AgentId"/> before anything runs, and every run
/// is recorded. Network reach is the member's allowed domains, set by an administrator.
/// </summary>
public sealed class ServerPythonFunction(ServerCodeSandbox sandbox) : AIFunction
{
    public const string AgentId = "sandbox";
    public const string ToolName = "RunPython";

    private static readonly JsonElement Schema = JsonDocument.Parse("""
        {"type":"object","properties":{"code":{"type":"string","description":"A complete Python 3 program. Print what you want to see."}},"required":["code"]}
        """).RootElement.Clone();

    private readonly IReadOnlyDictionary<string, object?> _properties = new Dictionary<string, object?>
    {
        [ActionBrokerAgentBuilderExtensions.DelegatedAgentProperty] = AgentId,
    };

    public override string Name => ToolName;

    public override string Description =>
        "Runs Python 3 in an isolated sandbox (a Hyperlight micro-VM) and returns the exit code and output. " +
        "The sandbox has the standard library only, no files from the user's devices, and no network except the domains an administrator allowed, " +
        "reached with http_get(url). Use it for calculations, data processing, and checking an answer.";

    public override JsonElement JsonSchema => Schema;

    public override IReadOnlyDictionary<string, object?> AdditionalProperties => _properties;

    protected override async ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments, CancellationToken cancellationToken)
    {
        if (MemberActionScope.Current is not { } scope)
        {
            return "The code sandbox is only available to family members.";
        }
        if (arguments.TryGetValue("code", out var value) is false || value?.ToString() is not { Length: > 0 } code)
        {
            return "Send the Python program as \"code\".";
        }

        var outcome = await scope.Broker.AuthorizeToolAsync(scope.Member, AgentId, Name, arguments, cancellationToken).ConfigureAwait(false);
        if (outcome.Kind != BrokerOutcomeKind.Proceed)
        {
            return outcome.Message;
        }

        var record = outcome.Record
            ?? await scope.Broker.BeginAuditedActionAsync(scope.Member, AgentId, Name, arguments, cancellationToken).ConfigureAwait(false);
        try
        {
            var output = await sandbox.RunPythonAsync(code, scope.Member.SandboxAllowedDomains, cancellationToken).ConfigureAwait(false);
            if (record is not null)
            {
                await scope.Broker.CompleteAsync(record, true, output, CancellationToken.None).ConfigureAwait(false);
            }
            return output;
        }
        catch (Exception ex) when (ex is InvalidOperationException or OperationCanceledException)
        {
            var message = ex is OperationCanceledException ? $"The program ran longer than {ServerCodeSandbox.Timeout.TotalSeconds:0} seconds and was stopped." : ex.Message;
            if (record is not null)
            {
                await scope.Broker.CompleteAsync(record, false, message, CancellationToken.None).ConfigureAwait(false);
            }
            return message;
        }
    }
}
