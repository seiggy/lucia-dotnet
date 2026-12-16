using System.Text;
using DocumentFormat.OpenXml.Packaging;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;
using Drawing = DocumentFormat.OpenXml.Drawing;
using Spreadsheet = DocumentFormat.OpenXml.Spreadsheet;
using Word = DocumentFormat.OpenXml.Wordprocessing;

namespace lucia.AgentHost.Attachments;

/// <summary>
/// Reads an attachment as text: plain text and code files directly, PDFs with PdfPig, and Word,
/// Excel, and PowerPoint files with the Open XML SDK. Images and other files have no text.
/// </summary>
public static class AttachmentTextExtractor
{
    /// <summary>Stored text is capped; the assistant pages through it with ReadAttachment.</summary>
    public const int MaxCharacters = 5_000_000;

    private static readonly HashSet<string> TextExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".md", ".markdown", ".csv", ".tsv", ".json", ".jsonl", ".xml", ".yaml", ".yml", ".toml", ".ini", ".log",
        ".html", ".htm", ".css", ".js", ".ts", ".tsx", ".jsx", ".cs", ".py", ".ps1", ".sh", ".sql", ".java", ".kt", ".go",
        ".rs", ".c", ".h", ".cpp", ".hpp", ".swift", ".rb", ".php", ".axaml", ".xaml", ".csproj", ".props", ".env", ".conf",
    };

    private static readonly Dictionary<string, string> ImageTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        [".png"] = "image/png",
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".gif"] = "image/gif",
        [".webp"] = "image/webp",
    };

    /// <summary>The kind and media type a file is handled as, from its name and the uploader's media type.</summary>
    public static (AttachmentKind Kind, string MediaType) Classify(string name, string? mediaType)
    {
        var extension = Path.GetExtension(name);
        if (ImageTypes.TryGetValue(extension, out var image))
        {
            return (AttachmentKind.Image, image);
        }
        return extension.ToLowerInvariant() switch
        {
            ".pdf" => (AttachmentKind.Document, "application/pdf"),
            ".docx" => (AttachmentKind.Document, "application/vnd.openxmlformats-officedocument.wordprocessingml.document"),
            ".xlsx" => (AttachmentKind.Document, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"),
            ".pptx" => (AttachmentKind.Document, "application/vnd.openxmlformats-officedocument.presentationml.presentation"),
            _ when TextExtensions.Contains(extension) || mediaType?.StartsWith("text/", StringComparison.OrdinalIgnoreCase) == true
                => (AttachmentKind.Text, string.IsNullOrWhiteSpace(mediaType) ? "text/plain" : mediaType),
            _ => (AttachmentKind.Other, string.IsNullOrWhiteSpace(mediaType) ? "application/octet-stream" : mediaType),
        };
    }

    /// <summary>The file's text and page count; null text when it has none or can't be read.</summary>
    public static (string? Text, int? Pages) Extract(string path, AttachmentKind kind, string name)
    {
        try
        {
            return kind switch
            {
                AttachmentKind.Text => (ReadText(path), null),
                AttachmentKind.Document => Path.GetExtension(name).ToLowerInvariant() switch
                {
                    ".pdf" => ReadPdf(path),
                    ".docx" => (ReadWord(path), null),
                    ".xlsx" => (ReadExcel(path), null),
                    ".pptx" => ReadPowerPoint(path),
                    _ => (null, null),
                },
                _ => (null, null),
            };
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // A damaged or protected file still attaches; the assistant just can't read it.
            return (null, null);
        }
    }

    private static string? ReadText(string path)
    {
        using var reader = new StreamReader(path, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var buffer = new char[MaxCharacters];
        var read = reader.ReadBlock(buffer, 0, buffer.Length);
        var text = new string(buffer, 0, read);
        // Binary with a text extension: NUL characters give it away.
        return text.Contains('\0') ? null : text;
    }

    private static (string?, int?) ReadPdf(string path)
    {
        using var document = PdfDocument.Open(path);
        var text = new StringBuilder();
        foreach (var page in document.GetPages())
        {
            text.Append("--- Page ").Append(page.Number).Append(" ---\n");
            text.Append(ContentOrderTextExtractor.GetText(page)).Append('\n');
            if (text.Length >= MaxCharacters)
            {
                break;
            }
        }
        return (Cap(text), document.NumberOfPages);
    }

    private static string? ReadWord(string path)
    {
        using var document = WordprocessingDocument.Open(path, false);
        var body = document.MainDocumentPart?.Document?.Body;
        return body is null ? null : Cap(new StringBuilder(string.Join('\n', body.Descendants<Word.Paragraph>().Select(p => p.InnerText))));
    }

    private static string? ReadExcel(string path)
    {
        using var document = SpreadsheetDocument.Open(path, false);
        var workbook = document.WorkbookPart;
        if (workbook is null)
        {
            return null;
        }
        var shared = workbook.SharedStringTablePart?.SharedStringTable?.Elements<Spreadsheet.SharedStringItem>().Select(s => s.InnerText).ToList() ?? [];
        var text = new StringBuilder();
        foreach (var sheet in workbook.Workbook?.Descendants<Spreadsheet.Sheet>() ?? [])
        {
            if (sheet.Id?.Value is not { } id || workbook.GetPartById(id) is not WorksheetPart part)
            {
                continue;
            }
            text.Append("--- Sheet ").Append(sheet.Name?.Value).Append(" ---\n");
            foreach (var row in part.Worksheet?.Descendants<Spreadsheet.Row>() ?? [])
            {
                text.AppendJoin('\t', row.Elements<Spreadsheet.Cell>().Select(cell =>
                    cell.DataType?.Value == Spreadsheet.CellValues.SharedString && int.TryParse(cell.InnerText, out var index) && index < shared.Count
                        ? shared[index]
                        : cell.InnerText)).Append('\n');
                if (text.Length >= MaxCharacters)
                {
                    return Cap(text);
                }
            }
        }
        return Cap(text);
    }

    private static (string?, int?) ReadPowerPoint(string path)
    {
        using var document = PresentationDocument.Open(path, false);
        var slides = document.PresentationPart?.SlideParts.ToList() ?? [];
        var text = new StringBuilder();
        for (var i = 0; i < slides.Count; i++)
        {
            text.Append("--- Slide ").Append(i + 1).Append(" ---\n");
            text.AppendJoin('\n', slides[i].Slide?.Descendants<Drawing.Text>().Select(t => t.Text) ?? []).Append('\n');
        }
        return (Cap(text), slides.Count);
    }

    private static string Cap(StringBuilder text) => text.Length > MaxCharacters ? text.ToString(0, MaxCharacters) : text.ToString();
}
