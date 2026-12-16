namespace LuciaMemberApp.Services.DeviceTools.Skills;

/// <summary>
/// Finds Agent Skills (the Anthropic SKILL.md format) in this member's skills folders:
/// %USERPROFILE%\.lucia\skills and %USERPROFILE%\.claude\skills. The first skill with a
/// name wins. Rescanned on every read, so a skill dropped in a folder works on the next message.
/// </summary>
public static class SkillCatalog
{
    private const int MaxSkills = 50;

    public static IReadOnlyList<string> Folders { get; } =
    [
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".lucia", "skills"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "skills"),
    ];

    public static IReadOnlyList<Skill> Load()
    {
        var skills = new Dictionary<string, Skill>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in Folders.Where(Directory.Exists))
        {
            foreach (var folder in Directory.EnumerateDirectories(root).Order())
            {
                if (skills.Count >= MaxSkills)
                {
                    break;
                }
                if (Parse(folder) is { } skill)
                {
                    skills.TryAdd(skill.Name, skill);
                }
            }
        }
        return [.. skills.Values.OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase)];
    }

    public static Skill? Parse(string folder)
    {
        var file = Path.Combine(folder, "SKILL.md");
        if (!File.Exists(file))
        {
            return null;
        }

        var lines = File.ReadAllLines(file);
        string? name = null, description = null;
        var bodyStart = 0;
        if (lines.Length > 0 && lines[0].Trim() == "---")
        {
            for (var i = 1; i < lines.Length; i++)
            {
                if (lines[i].Trim() == "---")
                {
                    bodyStart = i + 1;
                    break;
                }
                var colon = lines[i].IndexOf(':');
                if (colon <= 0 || char.IsWhiteSpace(lines[i][0]))
                {
                    continue;
                }
                var value = lines[i][(colon + 1)..].Trim().Trim('"', '\'');
                switch (lines[i][..colon].Trim())
                {
                    case "name": name = value; break;
                    case "description": description = value; break;
                }
            }
        }

        name ??= Path.GetFileName(folder);
        return string.IsNullOrWhiteSpace(description)
            ? null
            : new Skill(name, description, folder, string.Join('\n', lines[bodyStart..]).Trim());
    }

    /// <summary>A path inside the skill's folder, or null when the path tries to leave it.</summary>
    public static string? Resolve(Skill skill, string relativePath)
    {
        var root = Path.GetFullPath(skill.Folder) + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(Path.Combine(skill.Folder, relativePath));
        return full.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? full : null;
    }
}
