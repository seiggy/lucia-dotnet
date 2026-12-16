using System.Diagnostics;
using System.Text.Json;
using LuciaMemberApp.Services.Shells;

namespace LuciaMemberApp.Services.Sandbox;

/// <summary>
/// Hyperlight inside a container (option C), for Docker or Podman hosts that pass /dev/kvm
/// through: Docker Desktop and Podman machines on Windows, and Linux x64. The image is built
/// from the Sandbox folder the first time it's needed. Each run is a fresh container with no
/// network unless domains are allowed, capped memory, CPU, and processes.
/// </summary>
public sealed class ContainerHyperlightSandbox(string runtime) : ICodeSandbox
{
    public const string Image = "lucia-hyperlight-sandbox:0.10.0";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(90);
    private readonly SemaphoreSlim _build = new(1, 1);
    private bool _built;

    public string Id => "container";

    public string Name => $"Hyperlight in a container ({Path.GetFileNameWithoutExtension(runtime)})";

    public string Capabilities =>
        "Python 3 (WASI) with the standard library only. Each run starts fresh. Use http_get(url) for web requests to allowed domains. The first run builds the image and takes a minute or two.";

    /// <summary>The docker or podman CLI whose engine is running, or null.</summary>
    public static async Task<string?> DetectRuntimeAsync()
    {
        foreach (var cli in new[] { "docker", "podman" })
        {
            try
            {
                var start = new ProcessStartInfo(cli, "info --format {{.OSType}}") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
                using var process = Process.Start(start);
                if (process is null)
                {
                    continue;
                }
                using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                await process.WaitForExitAsync(limit.Token);
                if (process.ExitCode == 0 && (await process.StandardOutput.ReadToEndAsync()).Trim() == "linux")
                {
                    return cli;
                }
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or OperationCanceledException or InvalidOperationException)
            {
                // Not installed, or its engine isn't running.
            }
        }
        return null;
    }

    public async Task<string> RunPythonAsync(string code, IReadOnlyList<string> allowedDomains, CancellationToken cancellationToken)
    {
        await EnsureImageAsync(cancellationToken);
        var start = Start(["run", "-i", "--rm", "--device", "/dev/kvm", "--memory", "1g", "--cpus", "1", "--pids-limit", "128",
            .. allowedDomains.Count == 0 ? new[] { "--network", "none" } : [], Image]);
        using var process = Process.Start(start) ?? throw new InvalidOperationException($"Couldn't start {runtime}.");
        await process.StandardInput.WriteAsync(JsonSerializer.Serialize(new { code, domains = allowedDomains }));
        process.StandardInput.Close();
        var stdout = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderr = process.StandardError.ReadToEndAsync(cancellationToken);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(Timeout);
        try
        {
            await process.WaitForExitAsync(limit.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new InvalidOperationException($"The program ran longer than {Timeout.TotalSeconds:0} seconds and was stopped.");
        }

        var output = await stdout;
        if (process.ExitCode != 0 || output.Length == 0)
        {
            throw new InvalidOperationException($"The sandbox container failed: {(await stderr).Trim()}");
        }
        using var result = JsonDocument.Parse(output);
        var root = result.RootElement;
        return SandboxOutput.Format(root.GetProperty("exit_code").GetInt32(), root.GetProperty("stdout").GetString() ?? "", root.GetProperty("stderr").GetString() ?? "");
    }

    private async Task EnsureImageAsync(CancellationToken cancellationToken)
    {
        await _build.WaitAsync(cancellationToken);
        try
        {
            if (_built)
            {
                return;
            }
            using (var inspect = Process.Start(Start(["image", "inspect", Image]))!)
            {
                await inspect.WaitForExitAsync(cancellationToken);
                _built = inspect.ExitCode == 0;
            }
            if (!_built)
            {
                var context = Path.Combine(AppContext.BaseDirectory, "Sandbox");
                var result = await ProcessRunner.RunAsync(Start(["build", "-t", Image, context]), TimeSpan.FromMinutes(10));
                _built = result.StartsWith("exit code 0", StringComparison.Ordinal)
                    ? true
                    : throw new InvalidOperationException($"Couldn't build the sandbox image: {result}");
            }
        }
        finally
        {
            _build.Release();
        }
    }

    private ProcessStartInfo Start(IEnumerable<string> args)
    {
        var start = new ProcessStartInfo(runtime)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var arg in args)
        {
            start.ArgumentList.Add(arg);
        }
        return start;
    }
}
