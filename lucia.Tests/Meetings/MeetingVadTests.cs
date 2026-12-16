using FakeItEasy;
using lucia.AgentHost.Meetings;
using lucia.Wyoming.Models;
using lucia.Wyoming.Vad;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace lucia.Tests.Meetings;

public sealed class MeetingVadTests
{
    [Fact]
    public void WithoutTheVoicePipelinesVad_MeetingsLoadTheirOwnFromTheModelFolder()
    {
        var models = Directory.CreateTempSubdirectory("lucia-vad-");
        try
        {
            Directory.CreateDirectory(Path.Combine(models.FullName, "silero_vad_v5"));
            File.WriteAllBytes(Path.Combine(models.FullName, "silero_vad_v5", "silero_vad_v5.onnx"), [0]);
            using var services = new ServiceCollection()
                .AddSingleton(A.Fake<IModelChangeNotifier>())
                .AddSingleton<Microsoft.Extensions.Logging.ILoggerFactory>(NullLoggerFactory.Instance)
                .BuildServiceProvider();
            using var vad = new MeetingVad(services, Options.Create(new VadOptions { ModelBasePath = models.FullName }));

            Assert.True(vad.Engine?.IsReady);
        }
        finally
        {
            models.Delete(recursive: true);
        }
    }

    [Fact]
    public void WithTheVoicePipelinesVad_MeetingsShareIt()
    {
        var shared = A.Fake<IVadEngine>();
        using var services = new ServiceCollection().AddSingleton(shared).BuildServiceProvider();
        using var vad = new MeetingVad(services, Options.Create(new VadOptions()));

        Assert.Same(shared, vad.Engine);
    }
}
