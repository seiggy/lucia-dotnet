using lucia.Wyoming.Stt;

namespace lucia.Tests.Meetings;

internal sealed class MarkerSttEngine(IReadOnlyDictionary<float, string> texts) : ISttEngine
{
    public bool IsReady => true;

    public ISttSession CreateSession() => new MarkerSttSession(texts);
}
