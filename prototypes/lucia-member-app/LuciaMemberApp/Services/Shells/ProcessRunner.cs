using System.Diagnostics;
using System.Text;

namespace LuciaMemberApp.Services.Shells;

/// <summary>Runs a process to completion with a time limit and returns its exit code and capped output.</summary>
public static class ProcessRunner
{
    private const int MaxOutputChars = 16000;

    public static async Task<string> RunAsync(ProcessStartInfo start, TimeSpan timeout)
    {
        using var process = Process.Start(start) ?? throw new InvalidOperationException($"Couldn't start {start.FileName}.");
        if (start.RedirectStandardInput)
        {
            // Nothing is typed in; a command waiting for input gets end-of-file instead of hanging.
            process.StandardInput.Close();
        }
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        using var limit = new CancellationTokenSource(timeout);
        try
        {
            await process.WaitForExitAsync(limit.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new InvalidOperationException($"It ran longer than {timeout.TotalMinutes:0} minutes and was stopped.");
        }

        var text = new StringBuilder().Append("exit code ").Append(process.ExitCode).AppendLine();
        text.AppendLine(await stdout);
        var errors = await stderr;
        if (!string.IsNullOrWhiteSpace(errors))
        {
            text.AppendLine("stderr:").AppendLine(errors);
        }
        var output = text.ToString().Trim();
        return output.Length <= MaxOutputChars ? output : output[..MaxOutputChars] + "\n[truncated]";
    }
}
