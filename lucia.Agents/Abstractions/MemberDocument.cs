namespace lucia.Agents.Abstractions;

/// <summary>
/// A member's saved item, such as a custom agent or an automation, kept as JSON. <see cref="Shared"/>
/// items are visible to the whole family; only their owner can change or delete them.
/// </summary>
public sealed record MemberDocument(string Collection, string Id, string OwnerId, bool Shared, DateTimeOffset UpdatedAt, string Data);
