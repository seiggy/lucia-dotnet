namespace LuciaMemberApp.Models;

public sealed record MemberSummary(string Id, string? DisplayName, string? Role, CodeExecutionInfo? CodeExecution = null);
