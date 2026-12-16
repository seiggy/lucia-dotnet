namespace LuciaMemberApp.Services.Sandbox;

/// <summary>A place Lucia can run Python in isolation. Each runs code in a Hyperlight micro-VM.</summary>
public interface ICodeSandbox
{
    string Id { get; }

    string Name { get; }

    /// <summary>What the model is told about the sandbox: packages, network, and persistence.</summary>
    string Capabilities { get; }

    Task<string> RunPythonAsync(string code, IReadOnlyList<string> allowedDomains, CancellationToken cancellationToken);
}
