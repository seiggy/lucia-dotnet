using System.Runtime.InteropServices;
using System.Text;
using HyperlightSandbox.Api;
using HyperlightSandbox.Guest.Python;

namespace lucia.AgentHost.CodeExecution;

/// <summary>
/// Runs Python in a Hyperlight micro-VM on this server: no access to the server's files, and
/// network only to the member's allowed domains. Hyperlight ships for x64 Linux (KVM or MSHV)
/// and x64 Windows (Windows Hypervisor Platform); elsewhere, such as an arm64 Jetson, it's
/// unavailable and the assistant doesn't get the tool.
/// </summary>
public sealed partial class ServerCodeSandbox(ILogger<ServerCodeSandbox> logger)
{
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);
    private const int MaxOutputChars = 16000;

    private readonly SemaphoreSlim _slots = new(2, 2);
    private readonly Lazy<bool> _available = new(() => Probe(logger));

    public bool IsAvailable => _available.Value;

    public async Task<string> RunPythonAsync(string code, IReadOnlyList<string> allowedDomains, CancellationToken cancellationToken)
    {
        if (!IsAvailable)
        {
            throw new InvalidOperationException("The code sandbox isn't available on this server.");
        }

        await _slots.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(Timeout);
            var result = await Task.Run(() =>
            {
                // A fresh sandbox per run, so nothing carries over between members or calls.
                using var sandbox = new SandboxBuilder().WithPythonModule().WithTempOutput().Build();
                foreach (var domain in allowedDomains)
                {
                    sandbox.AllowDomain(domain);
                }
                return sandbox.Run(code, limit.Token);
            }, limit.Token).ConfigureAwait(false);
            return Format(result.ExitCode, result.Stdout, result.Stderr);
        }
        finally
        {
            _slots.Release();
        }
    }

    public static string Format(int exitCode, string stdout, string stderr)
    {
        var text = new StringBuilder().Append("exit code ").Append(exitCode).AppendLine().AppendLine(stdout);
        if (!string.IsNullOrWhiteSpace(stderr))
        {
            text.AppendLine("stderr:").AppendLine(stderr);
        }
        var output = text.ToString().Trim();
        return output.Length <= MaxOutputChars ? output : output[..MaxOutputChars] + "\n[truncated]";
    }

    private static bool Probe(ILogger logger)
    {
        var supported = RuntimeInformation.ProcessArchitecture == Architecture.X64
            && (OperatingSystem.IsLinux() ? File.Exists("/dev/kvm") || File.Exists("/dev/mshv")
                : OperatingSystem.IsWindows() && File.Exists(Path.Combine(Environment.SystemDirectory, "WinHvPlatform.dll")));
        if (!supported)
        {
            LogUnavailable(logger, RuntimeInformation.OSDescription, RuntimeInformation.ProcessArchitecture.ToString());
            return false;
        }

        try
        {
            using var sandbox = new SandboxBuilder().WithPythonModule().WithTempOutput().Build();
            return sandbox.Run("print(1)").ExitCode == 0;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            LogProbeFailed(logger, ex);
            return false;
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Code sandbox unavailable: Hyperlight doesn't run on {Os} {Architecture}")]
    private static partial void LogUnavailable(ILogger logger, string os, string architecture);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Code sandbox unavailable: Hyperlight failed to start")]
    private static partial void LogProbeFailed(ILogger logger, Exception exception);
}
