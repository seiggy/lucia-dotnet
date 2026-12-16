using System.Text;
using System.Text.Json;
using LuciaMemberApp.Services.Shells;

namespace LuciaMemberApp.Services.DeviceTools.Skills;

/// <summary>
/// Agent Skills as device tools, with progressive disclosure: ReadSkill's description lists each
/// skill's name and one-line description; Lucia reads the full SKILL.md only when a skill fits,
/// then reads its other files or runs its scripts as the instructions say.
/// </summary>
public static class SkillTools
{
    private const int MaxFileChars = 64000;

    public static IReadOnlyList<DeviceTool> Create(IReadOnlyList<Skill> skills, ShellChoice shells, bool allowScripts)
    {
        if (skills.Count == 0)
        {
            return [];
        }

        var catalog = new StringBuilder("Reads an installed skill's instructions (SKILL.md) and lists its files. Read a skill when the request matches its description, then follow it. Skills on this computer:");
        foreach (var skill in skills)
        {
            catalog.Append("\n- ").Append(skill.Name).Append(": ").Append(Clip(skill.Description, 240));
        }

        if (!allowScripts)
        {
            catalog.Append("\nSkill scripts can't run on this computer. Where a skill's script is plain Python, run its logic with RunPython instead, if that tool is available.");
        }

        List<DeviceTool> tools =
        [
            new DeviceTool("ReadSkill", catalog.ToString(),
                """{"type":"object","properties":{"skill":{"type":"string"}},"required":["skill"]}""", false,
                args => $"Read the {Str(args, "skill")} skill",
                args => Task.FromResult(Read(Find(Str(args, "skill"))))),
            new DeviceTool("ReadSkillFile", "Reads a text file from a skill's folder, such as a reference document its SKILL.md points to. The path is relative to the skill folder.",
                """{"type":"object","properties":{"skill":{"type":"string"},"path":{"type":"string"}},"required":["skill","path"]}""", false,
                args => $"Read {Str(args, "path")} from the {Str(args, "skill")} skill",
                args => Task.FromResult(ReadFile(Find(Str(args, "skill")), Str(args, "path")))),
        ];
        if (!allowScripts)
        {
            return tools;
        }
        tools.Add(
            new DeviceTool("RunSkillScript", "Runs a script from a skill's folder (.py, .ps1, .sh, .js, .cmd) with arguments, and returns its exit code and output. The user approves every run.",
                """{"type":"object","properties":{"skill":{"type":"string"},"script":{"type":"string","description":"Path relative to the skill folder, like scripts/fill.py"},"args":{"type":"array","items":{"type":"string"}}},"required":["skill","script"]}""", true,
                args => $"Run {Str(args, "script")} {string.Join(' ', Args(args))} from the {Str(args, "skill")} skill".TrimEnd(),
                args => SkillScriptRunner.RunAsync(Find(Str(args, "skill")), Str(args, "script"), Args(args), shells)));
        return tools;

        Skill Find(string name) =>
            SkillCatalog.Load().FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException($"There's no skill named \"{name}\" on this computer.");
    }

    private static string Read(Skill skill)
    {
        var files = Directory.EnumerateFiles(skill.Folder, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(skill.Folder, f).Replace('\\', '/'))
            .Where(f => f != "SKILL.md")
            .Order()
            .Take(200);
        return $"# Skill: {skill.Name}\n\n{skill.Body}\n\n## Files in this skill\n{string.Join('\n', files.Select(f => $"- {f}"))}";
    }

    private static string ReadFile(Skill skill, string relative)
    {
        var path = SkillCatalog.Resolve(skill, relative);
        if (path is null || !File.Exists(path))
        {
            throw new InvalidOperationException($"\"{relative}\" isn't a file in the {skill.Name} skill.");
        }
        var text = File.ReadAllText(path);
        if (text.Contains('\0'))
        {
            throw new InvalidOperationException($"\"{relative}\" is a binary file; run a script to work with it.");
        }
        return text.Length <= MaxFileChars ? text : text[..MaxFileChars] + "\n[truncated]";
    }

    private static string Str(JsonElement args, string name) =>
        args.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : throw new KeyNotFoundException(name);

    private static string[] Args(JsonElement args) =>
        args.TryGetProperty("args", out var value) && value.ValueKind == JsonValueKind.Array
            ? [.. value.EnumerateArray().Select(a => a.ToString())]
            : [];

    private static string Clip(string text, int max) => text.Length <= max ? text : text[..max] + "…";
}
