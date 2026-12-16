using System.Runtime.InteropServices;
using System.Text;
using HyperlightSandbox.Api;
using HyperlightSandbox.Guest.Python;

namespace LuciaMemberApp.Services.Sandbox;

/// <summary>
/// Hyperlight inside this app (option A): no Docker needed, only the hypervisor. Windows x64
/// needs Windows Hypervisor Platform; Linux x64 needs KVM; Apple silicon Macs use HVF.
/// </summary>
public sealed class InProcessHyperlightSandbox : ICodeSandbox
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);
    private readonly SemaphoreSlim _gate = new(1, 1);

    public string Id => "hyperlight";

    public string Name => "Hyperlight in this app";

    public string Capabilities =>
        "Python 3 (WASI) with the standard library only. Each run starts fresh. Use http_get(url) for web requests to allowed domains.";

    public static bool IsSupported =>
        (OperatingSystem.IsWindows() && RuntimeInformation.ProcessArchitecture == Architecture.X64
            && File.Exists(Path.Combine(Environment.SystemDirectory, "WinHvPlatform.dll")))
        || (OperatingSystem.IsLinux() && RuntimeInformation.ProcessArchitecture == Architecture.X64 && File.Exists("/dev/kvm"))
        || (OperatingSystem.IsMacOS() && RuntimeInformation.ProcessArchitecture == Architecture.Arm64);

    public async Task<string> RunPythonAsync(string code, IReadOnlyList<string> allowedDomains, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(Timeout);
            var result = await Task.Run(() =>
            {
                using var sandbox = new SandboxBuilder().WithPythonModule().WithTempOutput().Build();
                foreach (var domain in allowedDomains)
                {
                    sandbox.AllowDomain(domain);
                }
                return sandbox.Run(code, limit.Token);
            }, limit.Token);
            return SandboxOutput.Format(result.ExitCode, result.Stdout, result.Stderr);
        }
        finally
        {
            _gate.Release();
        }
    }
}
