using System.Text;

namespace lucia.Agents.Meetings;

/// <summary>
/// The lowercase text stores match meeting searches against.
/// </summary>
public static class MeetingSearchText
{
    public static string For(Meeting meeting)
    {
        var text = new StringBuilder()
            .AppendLine(meeting.Title)
            .AppendLine(meeting.Account);
        foreach (var speaker in meeting.Speakers)
        {
            text.AppendLine(speaker.Label);
        }
        if (meeting.Notes is { } notes)
        {
            text.AppendLine(notes.Summary);
            foreach (var outcome in notes.Outcomes)
            {
                text.AppendLine(outcome);
            }
            foreach (var step in notes.NextSteps)
            {
                text.Append(step.Task).Append(' ').AppendLine(step.Owner);
            }
        }
        foreach (var segment in meeting.Segments)
        {
            text.AppendLine(segment.Text);
        }
        return text.ToString().ToLowerInvariant();
    }

    /// <summary>A LIKE pattern for a literal search term, escaping wildcards with '\'.</summary>
    public static string LikePattern(string query) =>
        "%" + query.Trim().ToLowerInvariant().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
}
