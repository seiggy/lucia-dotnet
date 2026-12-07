using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;
using FlaUI.UIA3;

namespace LuciaMemberApp.Services.DeviceTools.Windows;

/// <summary>
/// PROTOTYPE computer use for Windows over UI Automation. Lucia reads windows as numbered
/// accessibility trees and acts on those numbers, so every call is plain text the member,
/// the model, and the audit log can all read. Lucia's own window is never listed or touched.
/// </summary>
public sealed class WindowsComputerUse
{
    private const int MaxElements = 200;
    private const int MaxDepth = 14;
    private const int MaxText = 80;

    private static readonly Dictionary<string, string> KeyAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ctrl"] = "CONTROL", ["control"] = "CONTROL", ["shift"] = "SHIFT", ["alt"] = "ALT", ["win"] = "LWIN",
        ["enter"] = "RETURN", ["return"] = "RETURN", ["esc"] = "ESCAPE", ["escape"] = "ESCAPE", ["tab"] = "TAB",
        ["space"] = "SPACE", ["backspace"] = "BACK", ["delete"] = "DELETE", ["del"] = "DELETE", ["home"] = "HOME",
        ["end"] = "END", ["pageup"] = "PRIOR", ["pagedown"] = "NEXT", ["up"] = "UP", ["down"] = "DOWN",
        ["left"] = "LEFT", ["right"] = "RIGHT",
    };

    private readonly UIA3Automation _automation = new();
    private readonly Func<IReadOnlyList<string>> _allowedApps;
    private readonly Dictionary<string, List<AutomationElement>> _snapshots = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _titles = new(StringComparer.Ordinal);

    public WindowsComputerUse(Func<IReadOnlyList<string>> allowedApps)
    {
        _allowedApps = allowedApps;
        Tools =
        [
            new DeviceTool("ListWindows", "Lists the open windows on this computer with their IDs, titles, and apps.",
                """{"type":"object","properties":{}}""", false,
                _ => "Looked at your open windows", _ => OnUiaThread(ListWindows)),
            new DeviceTool("ReadWindow", "Reads a window's controls as numbered lines (role, name, value). Numbers are valid until the next read of that window.",
                """{"type":"object","properties":{"windowId":{"type":"string"}},"required":["windowId"]}""", false,
                args => $"Read \u201c{Title(Str(args, "windowId"))}\u201d", args => OnUiaThread(() => ReadWindow(Str(args, "windowId")))),
            new DeviceTool("FocusWindow", "Brings a window to the front.",
                """{"type":"object","properties":{"windowId":{"type":"string"}},"required":["windowId"]}""", true,
                args => $"Bring \u201c{Title(Str(args, "windowId"))}\u201d to the front", args => OnUiaThread(() => FocusWindow(Str(args, "windowId")))),
            new DeviceTool("LaunchApp", "Opens an app (like notepad or calc) or a Windows Settings page (an ms-settings: URI, like ms-settings:display). Only apps the device owner allows.",
                """{"type":"object","properties":{"app":{"type":"string"}},"required":["app"]}""", true,
                args => $"Open {Str(args, "app")}", args => Task.FromResult(LaunchApp(Str(args, "app")))),
            new DeviceTool("ClickElement", "Clicks, toggles, or selects a numbered element from the window's last read.",
                """{"type":"object","properties":{"windowId":{"type":"string"},"element":{"type":"integer"}},"required":["windowId","element"]}""", true,
                args => $"Click \u201c{ElementName(args)}\u201d in \u201c{Title(Str(args, "windowId"))}\u201d", args => OnUiaThread(() => ClickElement(args))),
            new DeviceTool("SetText", "Replaces the text in a numbered text field from the window's last read.",
                """{"type":"object","properties":{"windowId":{"type":"string"},"element":{"type":"integer"},"text":{"type":"string"}},"required":["windowId","element","text"]}""", true,
                args => $"Type \u201c{Clip(Str(args, "text"))}\u201d into \u201c{ElementName(args)}\u201d in \u201c{Title(Str(args, "windowId"))}\u201d", args => OnUiaThread(() => SetText(args))),
            new DeviceTool("PressKeys", "Presses a key combination in a window, like Ctrl+S, Enter, or Alt+F4.",
                """{"type":"object","properties":{"windowId":{"type":"string"},"keys":{"type":"string"}},"required":["windowId","keys"]}""", true,
                args => $"Press {Str(args, "keys")} in \u201c{Title(Str(args, "windowId"))}\u201d", args => OnUiaThread(() => PressKeys(Str(args, "windowId"), Str(args, "keys")))),
        ];
    }

    public IReadOnlyList<DeviceTool> Tools { get; }

    // UI Automation calls into other apps; keep them off Avalonia's UI thread.
    private static Task<string> OnUiaThread(Func<string> action) => Task.Run(action);

    private string ListWindows()
    {
        var lines = new StringBuilder();
        foreach (var window in _automation.GetDesktop().FindAllChildren(cf => cf.ByControlType(ControlType.Window)))
        {
            if (window.Properties.ProcessId.ValueOrDefault == Environment.ProcessId
                || window.Properties.IsOffscreen.ValueOrDefault
                || string.IsNullOrWhiteSpace(window.Properties.Name.ValueOrDefault))
            {
                continue;
            }

            var id = window.Properties.NativeWindowHandle.ValueOrDefault.ToString("X", CultureInfo.InvariantCulture);
            var title = window.Properties.Name.ValueOrDefault;
            _titles[id] = title;
            lines.AppendLine(CultureInfo.InvariantCulture, $"{id}  \u201c{title}\u201d  ({ProcessName(window.Properties.ProcessId.ValueOrDefault)})");
        }
        return lines.Length == 0 ? "No windows are open." : lines.ToString();
    }

    private string ReadWindow(string windowId)
    {
        var window = Window(windowId);
        var walker = _automation.TreeWalkerFactory.GetControlViewWalker();
        var elements = new List<AutomationElement>();
        var lines = new StringBuilder($"Window \u201c{Title(windowId)}\u201d:{Environment.NewLine}");

        void Visit(AutomationElement element, int depth)
        {
            for (var child = walker.GetFirstChild(element); child is not null && elements.Count < MaxElements; child = walker.GetNextSibling(child))
            {
                if (!child.Properties.IsOffscreen.ValueOrDefault)
                {
                    elements.Add(child);
                    lines.Append(' ', depth * 2).AppendLine(Describe(elements.Count - 1, child));
                }
                if (depth < MaxDepth)
                {
                    Visit(child, depth + 1);
                }
            }
        }

        Visit(window, 0);
        _snapshots[windowId] = elements;
        if (elements.Count >= MaxElements)
        {
            lines.AppendLine("(Stopped after 200 elements.)");
        }
        return lines.ToString();
    }

    private string FocusWindow(string windowId)
    {
        Window(windowId).SetForeground();
        return $"\u201c{Title(windowId)}\u201d is in front.";
    }

    private string LaunchApp(string app)
    {
        var allowed = _allowedApps().Any(entry => entry.EndsWith(':')
            ? app.StartsWith(entry, StringComparison.OrdinalIgnoreCase)
            : string.Equals(app, entry, StringComparison.OrdinalIgnoreCase));
        if (!allowed)
        {
            throw new InvalidOperationException($"The device owner hasn't allowed opening {app}.");
        }

        Process.Start(new ProcessStartInfo(app) { UseShellExecute = true });
        return $"Opened {app}. Call ListWindows to find its window.";
    }

    private string ClickElement(JsonElement args)
    {
        var element = Element(args);
        var patterns = element.Patterns;
        if (patterns.Invoke.IsSupported)
        {
            patterns.Invoke.Pattern.Invoke();
        }
        else if (patterns.Toggle.IsSupported)
        {
            patterns.Toggle.Pattern.Toggle();
        }
        else if (patterns.SelectionItem.IsSupported)
        {
            patterns.SelectionItem.Pattern.Select();
        }
        else if (patterns.ExpandCollapse.IsSupported)
        {
            patterns.ExpandCollapse.Pattern.Expand();
        }
        else
        {
            element.Click();
        }
        return $"Clicked \u201c{ElementName(args)}\u201d. Read the window again to see what changed.";
    }

    private string SetText(JsonElement args)
    {
        var element = Element(args);
        var text = Str(args, "text");
        if (element.Patterns.Value.IsSupported && !element.Patterns.Value.Pattern.IsReadOnly.ValueOrDefault)
        {
            element.Patterns.Value.Pattern.SetValue(text);
        }
        else
        {
            element.Focus();
            Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_A);
            Keyboard.Type(text);
        }
        return $"Typed into \u201c{ElementName(args)}\u201d.";
    }

    private string PressKeys(string windowId, string keys)
    {
        var codes = keys.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(Key).ToArray();
        Window(windowId).SetForeground();
        Keyboard.TypeSimultaneously(codes);
        return $"Pressed {keys}.";
    }

    private static VirtualKeyShort Key(string key)
    {
        var name = KeyAliases.TryGetValue(key, out var alias) ? alias
            : key.Length == 1 && char.IsLetterOrDigit(key[0]) ? $"KEY_{char.ToUpperInvariant(key[0])}"
            : key.ToUpperInvariant();
        return Enum.TryParse<VirtualKeyShort>(name, out var code)
            ? code
            : throw new InvalidOperationException($"Unknown key \u201c{key}\u201d.");
    }

    private AutomationElement Window(string windowId)
    {
        if (!long.TryParse(windowId, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var handle))
        {
            throw new InvalidOperationException("Use a window ID from ListWindows.");
        }
        var window = _automation.FromHandle(new IntPtr(handle));
        if (window.Properties.ProcessId.ValueOrDefault == Environment.ProcessId)
        {
            throw new InvalidOperationException("Lucia can't act on its own window.");
        }
        return window;
    }

    private AutomationElement Element(JsonElement args)
    {
        var windowId = Str(args, "windowId");
        var index = args.GetProperty("element").GetInt32();
        return _snapshots.TryGetValue(windowId, out var elements) && index >= 0 && index < elements.Count
            ? elements[index]
            : throw new InvalidOperationException("Read the window first, then use a number from that read.");
    }

    private string ElementName(JsonElement args)
    {
        var windowId = Str(args, "windowId");
        return args.TryGetProperty("element", out var e) && e.TryGetInt32(out var index)
            && _snapshots.TryGetValue(windowId, out var elements) && index >= 0 && index < elements.Count
            ? Label(elements[index])
            : $"element {e}";
    }

    private string Title(string windowId) => _titles.TryGetValue(windowId, out var title) ? title : $"window {windowId}";

    private static string Describe(int index, AutomationElement element)
    {
        var line = new StringBuilder(string.Create(CultureInfo.InvariantCulture, $"[{index}] {element.Properties.ControlType.ValueOrDefault} \u201c{Clip(element.Properties.Name.ValueOrDefault)}\u201d"));
        if (element.Patterns.Value.IsSupported && element.Patterns.Value.Pattern.Value.ValueOrDefault is { Length: > 0 } value)
        {
            line.Append(CultureInfo.InvariantCulture, $" value=\u201c{Clip(value)}\u201d");
        }
        if (element.Patterns.Toggle.IsSupported)
        {
            line.Append(CultureInfo.InvariantCulture, $" {element.Patterns.Toggle.Pattern.ToggleState.ValueOrDefault}");
        }
        if (!element.Properties.IsEnabled.ValueOrDefault)
        {
            line.Append(" (disabled)");
        }
        return line.ToString();
    }

    private static string Label(AutomationElement element) =>
        Clip(element.Properties.Name.ValueOrDefault) is { Length: > 0 } name ? name : element.Properties.ControlType.ValueOrDefault.ToString();

    private static string Clip(string? text) =>
        string.IsNullOrEmpty(text) ? string.Empty : text.Length <= MaxText ? text.ReplaceLineEndings(" ") : text[..(MaxText - 1)].ReplaceLineEndings(" ") + "\u2026";

    private static string Str(JsonElement args, string name) =>
        args.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : string.Empty;

    private static string ProcessName(int processId)
    {
        try
        {
            return Process.GetProcessById(processId).ProcessName;
        }
        catch (ArgumentException)
        {
            return "unknown app";
        }
    }
}
