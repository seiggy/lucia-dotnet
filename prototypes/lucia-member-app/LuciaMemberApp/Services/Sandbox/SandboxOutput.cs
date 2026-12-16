using System.Text;

namespace LuciaMemberApp.Services.Sandbox;

/// <summary>Formats a sandbox run the same way for every backend, capped for the model.</summary>
public static class SandboxOutput
{
    private const int MaxChars = 16000;

    public static string Format(int exitCode, string stdout, string stderr)
    {
        var text = new StringBuilder().Append("exit code ").Append(exitCode).AppendLine().AppendLine(stdout);
        if (!string.IsNullOrWhiteSpace(stderr))
        {
            text.AppendLine("stderr:").AppendLine(stderr);
        }
        var output = text.ToString().Trim();
        return output.Length <= MaxChars ? output : output[..MaxChars] + "\n[truncated]";
    }
}
