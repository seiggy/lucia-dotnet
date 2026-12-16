using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using lucia.AgentHost.Attachments;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Time.Testing;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace lucia.Tests.Attachments;

/// <summary>
/// Files and images a member attaches to a chat: stored per member, read as text when they can
/// be, handed to the model as images or text, and deleted after the retention period.
/// </summary>
public sealed class AttachmentTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("lucia-attachments-").FullName;
    private readonly FakeTimeProvider _time = new(DateTimeOffset.Parse("2026-12-08T12:00:00Z"));

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private AttachmentStore Store(long maxBytes = 1_000_000) => new(new AttachmentOptions { Path = _root, MaxBytes = maxBytes }, _time);

    private static MemoryStream Bytes(string text) => new(Encoding.UTF8.GetBytes(text));

    [Fact]
    public async Task TextFile_IsStoredForItsMemberOnly_AndReadable()
    {
        var store = Store();

        var saved = await store.SaveAsync("alex", "notes.md", "text/markdown", Bytes("# Groceries\n- eggs"), CancellationToken.None);

        Assert.Equal(AttachmentKind.Text, saved.Kind);
        Assert.Equal("notes.md", saved.Name);
        Assert.NotNull(store.Find("alex", saved.Id));
        Assert.Null(store.Find("sam", saved.Id));
        Assert.Null(store.Find("alex", "../alex/" + saved.Id));
        Assert.Equal("# Groceries\n- eggs", await store.ReadTextAsync(saved, 0, 100, CancellationToken.None));
    }

    [Fact]
    public async Task AFileOverTheLimit_IsRejectedAndNothingIsKept()
    {
        var store = Store(maxBytes: 10);

        await Assert.ThrowsAsync<AttachmentTooLargeException>(() =>
            store.SaveAsync("alex", "big.txt", "text/plain", Bytes("more than ten bytes"), CancellationToken.None));

        Assert.Empty(Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task Pdf_AndWordDocuments_AreReadAsText()
    {
        var store = Store();
        var pdf = new PdfDocumentBuilder();
        var font = pdf.AddStandard14Font(Standard14Font.Helvetica);
        pdf.AddPage(UglyToad.PdfPig.Content.PageSize.A4).AddText("Quarterly revenue grew", 12, new UglyToad.PdfPig.Core.PdfPoint(50, 700), font);
        pdf.AddPage(UglyToad.PdfPig.Content.PageSize.A4).AddText("Second page", 12, new UglyToad.PdfPig.Core.PdfPoint(50, 700), font);

        var savedPdf = await store.SaveAsync("alex", "report.pdf", "application/pdf", new MemoryStream(pdf.Build()), CancellationToken.None);
        var savedDocx = await store.SaveAsync("alex", "plan.docx", null, new MemoryStream(WordDocument("Ship the beta on Friday")), CancellationToken.None);

        Assert.Equal(AttachmentKind.Document, savedPdf.Kind);
        Assert.Equal(2, savedPdf.Pages);
        Assert.Contains("Quarterly revenue grew", await store.ReadTextAsync(savedPdf, 0, 1000, CancellationToken.None));
        Assert.Equal(AttachmentKind.Document, savedDocx.Kind);
        Assert.Contains("Ship the beta on Friday", await store.ReadTextAsync(savedDocx, 0, 1000, CancellationToken.None));
    }

    [Fact]
    public async Task ExpiredAttachments_AreRemoved()
    {
        var store = Store();
        var old = await store.SaveAsync("alex", "old.txt", "text/plain", Bytes("old"), CancellationToken.None);
        _time.Advance(TimeSpan.FromDays(8));
        var fresh = await store.SaveAsync("alex", "new.txt", "text/plain", Bytes("new"), CancellationToken.None);

        store.RemoveExpired();

        Assert.Null(store.Find("alex", old.Id));
        Assert.NotNull(store.Find("alex", fresh.Id));
    }

    [Fact]
    public async Task Images_GoToTheModelAsImages_OnlyWhenItCanSeeThem()
    {
        var store = Store();
        var photo = await store.SaveAsync("alex", "porch.png", "image/png", new MemoryStream([0x89, 0x50, 0x4E, 0x47]), CancellationToken.None);

        var seeing = await AttachmentPrompt.BuildAsync(store, [photo], supportsVision: true, inlineCharacters: 1000, CancellationToken.None);
        var blind = await AttachmentPrompt.BuildAsync(store, [photo], supportsVision: false, inlineCharacters: 1000, CancellationToken.None);

        Assert.Contains(seeing, content => content is DataContent { MediaType: "image/png" });
        Assert.DoesNotContain(blind, content => content is DataContent);
        Assert.Contains("can't see images", string.Concat(blind.OfType<TextContent>().Select(t => t.Text)));
    }

    [Fact]
    public async Task LongDocuments_AreInlinedInPart_AndTheRestIsReadableThroughTheTool()
    {
        var store = Store();
        var text = string.Concat(Enumerable.Range(0, 500).Select(i => $"line {i:000}\n"));
        var saved = await store.SaveAsync("alex", "log.txt", "text/plain", Bytes(text), CancellationToken.None);

        var contents = await AttachmentPrompt.BuildAsync(store, [saved], supportsVision: false, inlineCharacters: 100, CancellationToken.None);
        var inline = string.Concat(contents.OfType<TextContent>().Select(t => t.Text));
        var tool = new ReadAttachmentFunction(store, "alex");
        var more = await tool.InvokeAsync(new AIFunctionArguments { ["attachmentId"] = saved.Id, ["offset"] = 3600 });
        var stranger = await new ReadAttachmentFunction(store, "sam").InvokeAsync(new AIFunctionArguments { ["attachmentId"] = saved.Id });

        Assert.Contains("line 000", inline);
        Assert.DoesNotContain("line 499", inline);
        Assert.Contains("ReadAttachment", inline);
        Assert.Contains("line 400", more?.ToString());
        Assert.DoesNotContain("line", stranger?.ToString());
    }

    private static byte[] WordDocument(string text)
    {
        using var stream = new MemoryStream();
        using (var document = WordprocessingDocument.Create(stream, WordprocessingDocumentType.Document))
        {
            var main = document.AddMainDocumentPart();
            main.Document = new Document(new Body(new Paragraph(new Run(new Text(text)))));
        }
        return stream.ToArray();
    }
}
