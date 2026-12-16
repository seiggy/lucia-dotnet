namespace LuciaMemberApp.Services.DeviceTools.Skills;

/// <summary>An Agent Skill: a folder with a SKILL.md whose front matter names and describes it.</summary>
public sealed record Skill(string Name, string Description, string Folder, string Body);
