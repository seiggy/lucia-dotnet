using System.ComponentModel;
using System.Text;
using lucia.Agents.Abstractions;
using Microsoft.Extensions.AI;

namespace lucia.Agents.Meetings;

/// <summary>
/// Read-only meeting search for the assistant, bound to one member. It can never see another
/// member's meetings because the member is fixed when the tool is built, not chosen by the model.
/// </summary>
public sealed class MeetingRecall(IMeetingStore meetings, string memberId)
{
    public const string ToolName = "SearchMeetings";

    private const int MaxResults = 5;

    public AIFunction AsTool() => AIFunctionFactory.Create(SearchAsync, ToolName);

    [Description("Search the user's recorded meetings by words, people, or account. Returns titles, dates, accounts, summaries, outcomes, and next steps.")]
    public async Task<string> SearchAsync(
        [Description("Words to look for, such as a topic or a person's name. Leave empty for the latest meetings.")] string? query = null,
        [Description("Only meetings for this account or customer.")] string? account = null,
        CancellationToken cancellationToken = default)
    {
        var found = await meetings.ListAsync(memberId, query, account, MaxResults, cancellationToken).ConfigureAwait(false);
        if (found.Count == 0)
        {
            return "No meetings matched.";
        }

        var text = new StringBuilder();
        foreach (var meeting in found)
        {
            text.Append("## ").Append(meeting.Title).Append(" (").Append(meeting.StartedAt.ToString("yyyy-MM-dd HH:mm 'UTC'")).AppendLine(")");
            if (meeting.Account is { } a) text.Append("Account: ").AppendLine(a);
            text.Append("People: ").AppendLine(string.Join(", ", meeting.Speakers.Select(s => s.Label)));
            if (meeting.Notes is { } notes)
            {
                text.Append("Summary: ").AppendLine(notes.Summary);
                foreach (var outcome in notes.Outcomes) text.Append("- Outcome: ").AppendLine(outcome);
                foreach (var step in notes.NextSteps)
                {
                    text.Append("- Next step: ").Append(step.Task);
                    if (step.Owner is { } owner) text.Append(" (owner: ").Append(owner).Append(')');
                    if (step.Due is { } due) text.Append(" (due: ").Append(due).Append(')');
                    text.AppendLine();
                }
            }
            text.AppendLine();
        }
        return text.ToString();
    }
}
