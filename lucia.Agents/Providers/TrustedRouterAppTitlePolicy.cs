using System.ClientModel.Primitives;

namespace lucia.Agents.Providers;

/// <summary>
/// Names Lucia on TrustedRouter requests. Registered only on TrustedRouter clients.
/// </summary>
internal sealed class TrustedRouterAppTitlePolicy : PipelinePolicy
{
    public override void Process(PipelineMessage message, IReadOnlyList<PipelinePolicy> pipeline, int currentIndex)
    {
        message.Request.Headers.Set("X-Title", "Lucia");
        ProcessNext(message, pipeline, currentIndex);
    }

    public override ValueTask ProcessAsync(PipelineMessage message, IReadOnlyList<PipelinePolicy> pipeline, int currentIndex)
    {
        message.Request.Headers.Set("X-Title", "Lucia");
        return ProcessNextAsync(message, pipeline, currentIndex);
    }
}
