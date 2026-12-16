namespace lucia.Agents.Harness;

/// <summary>A member's custom agent for this run: its name and the instructions added after Lucia's own.</summary>
public sealed record HarnessAgentProfile(string Name, string Instructions);
