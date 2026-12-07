namespace lucia.Agents.Harness;

/// <summary>
/// The device run a request belongs to, carried through agent and tool execution.
/// </summary>
public sealed class DeviceRunScope : IDisposable
{
    private static readonly AsyncLocal<DeviceRunScope?> s_current = new();
    private readonly DeviceRunScope? _previous;
    private bool _disposed;

    private DeviceRunScope(DeviceRun run)
    {
        _previous = s_current.Value;
        Run = run;
        s_current.Value = this;
    }

    public DeviceRun Run { get; }

    public static DeviceRun? Current => s_current.Value?.Run;

    public static DeviceRunScope Begin(DeviceRun run) => new(run);

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        s_current.Value = _previous;
        _disposed = true;
    }
}
