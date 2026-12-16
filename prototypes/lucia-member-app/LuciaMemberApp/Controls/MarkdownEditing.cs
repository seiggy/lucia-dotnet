using Avalonia.Controls;

namespace LuciaMemberApp.Controls;

/// <summary>
/// Markdown formatting for a plain text box: wraps the selection (bold, italic, code, code block,
/// link) or prefixes its lines (lists, quotes), then selects what the member is likely to type next.
/// </summary>
public static class MarkdownEditing
{
    public static void Apply(TextBox box, string action)
    {
        switch (action)
        {
            case "bold": Wrap(box, "**", "**", "bold text"); break;
            case "italic": Wrap(box, "*", "*", "italic text"); break;
            case "code": Wrap(box, "`", "`", "code"); break;
            case "block": Wrap(box, "```\n", "\n```", "code"); break;
            case "list": PrefixLines(box, _ => "- "); break;
            case "numbered": PrefixLines(box, i => $"{i + 1}. "); break;
            case "quote": PrefixLines(box, _ => "> "); break;
            case "link": Link(box); break;
        }
    }

    /// <summary>Replaces the selection with <paramref name="value"/> and puts the caret after it.</summary>
    public static void Insert(TextBox box, string value)
    {
        var (text, start, end) = Selection(box);
        box.Text = text[..start] + value + text[end..];
        box.SelectionStart = box.SelectionEnd = box.CaretIndex = start + value.Length;
    }

    private static void Wrap(TextBox box, string before, string after, string placeholder)
    {
        var (text, start, end) = Selection(box);
        var inner = end > start ? text[start..end] : placeholder;
        box.Text = text[..start] + before + inner + after + text[end..];
        box.SelectionStart = start + before.Length;
        box.SelectionEnd = start + before.Length + inner.Length;
    }

    private static void PrefixLines(TextBox box, Func<int, string> prefix)
    {
        var (text, start, end) = Selection(box);
        var lineStart = text.LastIndexOf('\n', Math.Max(0, start - 1)) is var i && i >= 0 && start > 0 ? i + 1 : 0;
        var lineEnd = text.IndexOf('\n', end) is var j && j >= 0 ? j : text.Length;
        var block = string.Join('\n', text[lineStart..lineEnd].Split('\n').Select((line, index) => prefix(index) + line));
        box.Text = text[..lineStart] + block + text[lineEnd..];
        box.SelectionStart = box.SelectionEnd = box.CaretIndex = lineStart + block.Length;
    }

    private static void Link(TextBox box)
    {
        var (text, start, end) = Selection(box);
        var label = end > start ? text[start..end] : "link text";
        const string Url = "https://";
        var link = $"[{label}]({Url})";
        box.Text = text[..start] + link + text[end..];
        box.SelectionStart = start + label.Length + 3;
        box.SelectionEnd = box.SelectionStart + Url.Length;
    }

    private static (string Text, int Start, int End) Selection(TextBox box)
    {
        var text = box.Text ?? string.Empty;
        var start = Math.Clamp(Math.Min(box.SelectionStart, box.SelectionEnd), 0, text.Length);
        var end = Math.Clamp(Math.Max(box.SelectionStart, box.SelectionEnd), 0, text.Length);
        if (start == end)
        {
            start = end = Math.Clamp(box.CaretIndex, 0, text.Length);
        }
        return (text, start, end);
    }
}
