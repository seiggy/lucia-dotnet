using lucia.Agents.Abstractions;
using lucia.Agents.Family;
using lucia.Agents.Meetings;

namespace lucia.AgentHost.Meetings;

/// <summary>
/// Writes a meeting's notes with the orchestrator's model, under the member's model controls,
/// budgets, and usage tracking. A model outage leaves a placeholder rather than losing the meeting.
/// </summary>
public sealed partial class MeetingNotesWriter(
    ActionBroker broker,
    IChatClientResolver models,
    IAgentDefinitionRepository definitions,
    ILogger<MeetingNotesWriter> logger)
{
    public async Task<MeetingNotes> WriteAsync(FamilyMember member, Meeting meeting)
    {
        try
        {
            using var scope = MemberActionScope.Begin(member, broker);
            var orchestrator = await definitions.GetAgentDefinitionAsync("orchestrator", CancellationToken.None).ConfigureAwait(false);
            var client = await models.ResolveAsync(orchestrator?.ModelConnectionName, CancellationToken.None).ConfigureAwait(false);
            return await MeetingNotesGenerator.GenerateAsync(client, meeting, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            LogNotesFailed(logger, exception, meeting.Id);
            return new MeetingNotes("Lucia couldn't write notes for this meeting. The transcript is saved.", [], []);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Notes could not be written for meeting {MeetingId}")]
    private static partial void LogNotesFailed(ILogger logger, Exception exception, string meetingId);
}
