using lucia.Wyoming.Models;
using lucia.Wyoming.Vad;
using Microsoft.Extensions.Options;

namespace lucia.AgentHost.Meetings;

/// <summary>
/// Speech detection for meetings. Shares the voice pipeline's engine when it has one; the
/// appliance turns that pipeline's VAD off by default, so otherwise meetings load their own
/// from the VAD model folder, once, on first use.
/// </summary>
public sealed class MeetingVad(IServiceProvider services, IOptions<VadOptions> options) : IDisposable
{
    private readonly Lazy<(IVadEngine? Engine, bool Owned)> _engine = new(() =>
    {
        if (services.GetService<IVadEngine>() is { } shared)
        {
            return (shared, false);
        }

        var settings = options.Value;
        var own = new VadOptions
        {
            ModelPath = string.IsNullOrWhiteSpace(settings.ModelPath) ? Path.Combine(settings.ModelBasePath, settings.ActiveModel) : settings.ModelPath,
            Threshold = settings.Threshold,
            MinSpeechDuration = settings.MinSpeechDuration,
            MinSilenceDuration = settings.MinSilenceDuration,
            SampleRate = settings.SampleRate,
        };
        if (!Directory.Exists(own.ModelPath) && !File.Exists(own.ModelPath))
        {
            own.ModelPath = settings.ModelBasePath;
        }

        return (new SherpaVadEngine(
            Options.Create(own),
            services.GetRequiredService<IModelChangeNotifier>(),
            services.GetRequiredService<ILoggerFactory>().CreateLogger<SherpaVadEngine>()), true);
    });

    public IVadEngine? Engine => _engine.Value.Engine;

    public void Dispose()
    {
        if (_engine.IsValueCreated && _engine.Value is { Owned: true, Engine: IDisposable owned })
        {
            owned.Dispose();
        }
    }
}
