using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;

namespace LuciaMemberApp.Services;

/// <summary>
/// Keeps one copy of the app running per user session and install folder. A second launch hands
/// its arguments (such as a lucia://pair link) to the running copy, which comes to the front, and
/// then exits. Different install folders, like a dev build beside the installed app, and the phone
/// preview each count as their own app.
/// </summary>
public sealed class SingleInstance : IDisposable
{
    private readonly Mutex _mutex;
    private readonly string _pipeName;
    private readonly CancellationTokenSource _stop = new();

    private SingleInstance(Mutex mutex, string pipeName)
    {
        _mutex = mutex;
        _pipeName = pipeName;
    }

    /// <summary>The running copy got a launch: the arguments that launch was given.</summary>
    public event Action<string[]>? Activated;

    /// <summary>Claims this session's copy, or hands the arguments to the running one and returns null.</summary>
    public static SingleInstance? TryClaim(string[] args)
    {
        var key = Key(args.Contains("--phone"));
        var mutex = new Mutex(initiallyOwned: true, $@"Local\LuciaMemberApp-{key}", out var created);
        if (created)
        {
            var instance = new SingleInstance(mutex, $"LuciaMemberApp-{key}");
            _ = Task.Run(instance.ListenAsync);
            return instance;
        }
        mutex.Dispose();
        Forward(args, $"LuciaMemberApp-{key}");
        return null;
    }

    public void Dispose()
    {
        _stop.Cancel();
        _mutex.ReleaseMutex();
        _mutex.Dispose();
    }

    private static void Forward(string[] args, string pipeName)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            pipe.Connect(TimeSpan.FromSeconds(3));
            using var writer = new StreamWriter(pipe, Encoding.UTF8);
            writer.Write(string.Join('\n', args));
        }
        catch (Exception ex) when (ex is TimeoutException or IOException)
        {
            // The running copy is starting or closing; it stays the only one either way.
        }
    }

    private async Task ListenAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                await using var pipe = new NamedPipeServerStream(_pipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(_stop.Token);
                using var reader = new StreamReader(pipe, Encoding.UTF8);
                var text = await reader.ReadToEndAsync(_stop.Token);
                Activated?.Invoke(text.Split('\n', StringSplitOptions.RemoveEmptyEntries));
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (IOException)
            {
                // A launch that gave up mid-way; wait for the next one.
            }
        }
    }

    // One copy per install folder, so the installed app and a dev build don't block each other.
    private static string Key(bool phonePreview) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(AppContext.BaseDirectory.ToLowerInvariant())))[..16]
        + (phonePreview ? "-phone" : string.Empty);
}
