using lucia.Wyoming.Vad;

namespace lucia.Tests.Meetings;

internal sealed class ScriptedVadEngine(Func<IVadSession> createSession) : IVadEngine
{
    public bool IsReady => true;

    public IVadSession CreateSession() => createSession();
}
