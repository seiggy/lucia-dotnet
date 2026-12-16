using System.Text.Json.Serialization;

namespace lucia.Agents.Meetings;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum MeetingStatus
{
    Live,
    Completed,

    /// <summary>The connection dropped; the record holds what was captured before it did.</summary>
    Interrupted,
}
