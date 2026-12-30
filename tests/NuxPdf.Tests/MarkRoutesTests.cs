using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// NUXPDF-229 and 231. Every public way to change a document that was opened takes out of it that it is PDF/A and PDF/UA. The members come from
/// docs/public-api.txt, so one that is added later has to be put in one of the two lists here before the tests pass.
/// </summary>
public static class MarkRoutesTests
{
    private static readonly PdfPen Pen = PdfPen.Black();
    private static readonly PdfRect Area = new(100, 100, 50, 20);

    private static Action<PdfDocument> Draw(Action<PdfGraphics> what) => pdf => what(pdf.Pages[0].Graphics);
    private static Action<PdfDocument> Path(Action<PdfPathBuilder> what) => Draw(g => g.DrawPath(Pen, null, what));
    private static Action<PdfDocument> Field(Action<PdfFormField> what) => pdf => what(pdf.Form!["name"]);
    private static Action<PdfDocument> Bookmark(Action<PdfOutlineItem> what) => pdf => what(pdf.Outline.Items[0]);
    private static Action<PdfDocument> Get(Func<PdfDocument, object?> what) => pdf => what(pdf);
    private static PdfDocument Other() => PdfDocument.Open(File);

    /// <summary>What leaves a file as it is, or changes nothing but the document information.</summary>
    private static readonly Dictionary<string, Action<PdfDocument>> Keeps = new()
    {
        // Refused for a document that was opened.
        ["PdfDocument.AttachInvoice"] = pdf => Throws<InvalidOperationException>(() => pdf.AttachInvoice([])),
        ["PdfDocument.CompressObjects"] = Get(pdf => pdf.CompressObjects),
        ["PdfDocument.CompressObjects set"] = pdf => pdf.CompressObjects = false,
        ["PdfDocument.Dispose"] = pdf => pdf.Dispose(),
        ["PdfDocument.ImportPages source"] = pdf => new PdfDocument().ImportPages(pdf),
        ["PdfDocument.Info"] = Get(pdf => pdf.Info),
        ["PdfDocument.Language"] = Get(pdf => pdf.Language),
        ["PdfDocument.MaxImageResolution"] = Get(pdf => pdf.MaxImageResolution),
        ["PdfDocument.MaxImageResolution set"] = pdf => pdf.MaxImageResolution = 200,
        ["PdfDocument.Merge(params"] = pdf => PdfDocument.Merge(pdf, Other()),
        ["PdfDocument.Merge(PdfImportOptions"] = pdf => PdfDocument.Merge(new PdfImportOptions(), pdf, Other()),
        ["PdfDocument.Pages"] = Get(pdf => pdf.Pages.Count),
        ["PdfDocument.PdfA"] = Get(pdf => pdf.PdfA),
        ["PdfDocument.PdfA set"] = pdf => pdf.PdfA = PdfALevel.None,
        ["PdfDocument.PdfUA"] = Get(pdf => pdf.PdfUA),
        ["PdfDocument.PdfUA set"] = pdf => pdf.PdfUA = PdfUALevel.None,
        ["PdfDocument.PrintScaling"] = Get(pdf => pdf.PrintScaling),
        ["PdfDocument.Reproducible"] = Get(pdf => pdf.Reproducible),
        ["PdfDocument.Reproducible set"] = pdf => pdf.Reproducible = true,
        ["PdfDocument.Save(Stream"] = pdf => pdf.Save(new MemoryStream()),
        ["PdfDocument.Save(string"] = pdf => ToAFile(path => { pdf.Save(path); return Task.CompletedTask; }),
        ["PdfDocument.SaveAsync(Stream"] = pdf => pdf.SaveAsync(new MemoryStream()).GetAwaiter().GetResult(),
        ["PdfDocument.SaveAsync(string"] = pdf => ToAFile(path => pdf.SaveAsync(path)),
        ["PdfDocument.Security"] = Get(pdf => pdf.Security),
        // The file is tagged, so it is refused. See StructureOfAFileWithoutTagsIsAChange.
        ["PdfDocument.Structure"] = pdf => Throws<PdfNotSupportedException>(() => _ = pdf.Structure),
        ["PdfDocument.ToArray"] = Get(pdf => pdf.ToArray()),
        ["PdfDocument.Warnings"] = Get(pdf => pdf.Warnings.Count),
        ["PdfDocumentInfo.Author"] = Get(pdf => pdf.Info.Author),
        ["PdfDocumentInfo.Author set"] = pdf => pdf.Info.Author = "New",
        ["PdfDocumentInfo.CreationDate"] = Get(pdf => pdf.Info.CreationDate),
        ["PdfDocumentInfo.CreationDate set"] = pdf => pdf.Info.CreationDate = DateTimeOffset.UnixEpoch,
        ["PdfDocumentInfo.Creator"] = Get(pdf => pdf.Info.Creator),
        ["PdfDocumentInfo.Creator set"] = pdf => pdf.Info.Creator = "New",
        ["PdfDocumentInfo.Keywords"] = Get(pdf => pdf.Info.Keywords),
        ["PdfDocumentInfo.Keywords set"] = pdf => pdf.Info.Keywords = "new, words",
        ["PdfDocumentInfo.ModificationDate"] = Get(pdf => pdf.Info.ModificationDate),
        ["PdfDocumentInfo.ModificationDate set"] = pdf => pdf.Info.ModificationDate = DateTimeOffset.UnixEpoch,
        ["PdfDocumentInfo.Producer"] = Get(pdf => pdf.Info.Producer),
        ["PdfDocumentInfo.Producer set"] = pdf => pdf.Info.Producer = "New",
        ["PdfDocumentInfo.Subject"] = Get(pdf => pdf.Info.Subject),
        ["PdfDocumentInfo.Subject set"] = pdf => pdf.Info.Subject = "New",
        ["PdfDocumentInfo.Title"] = Get(pdf => pdf.Info.Title),
        ["PdfDocumentInfo.Title set"] = pdf => pdf.Info.Title = "New",
        ["PdfGraphics.DrawPage source"] = pdf => new PdfDocument().AddPage().Graphics.DrawPage(pdf.Pages[0], 0, 0, 100),
        ["PdfPage.Comments"] = Get(pdf => pdf.Pages[0].Comments),
        ["PdfComment.Areas"] = Get(pdf => pdf.Pages[0].Comments[0].Areas),
        ["PdfComment.Author"] = Get(pdf => pdf.Pages[0].Comments[0].Author),
        ["PdfComment.Color"] = Get(pdf => pdf.Pages[0].Comments[0].Color),
        ["PdfComment.Date"] = Get(pdf => pdf.Pages[0].Comments[0].Date),
        ["PdfComment.Kind"] = Get(pdf => pdf.Pages[0].Comments[0].Kind),
        ["PdfComment.Prints"] = Get(pdf => pdf.Pages[0].Comments[0].Prints),
        ["PdfComment.Replies"] = Get(pdf => pdf.Pages[0].Comments[0].Replies),
        ["PdfComment.Status"] = Get(pdf => pdf.Pages[0].Comments[0].Status),
        ["PdfComment.Text"] = Get(pdf => pdf.Pages[0].Comments[0].Text),
        ["PdfComment.new"] = Get(_ => new PdfComment(PdfCommentKind.Note, "Not on a page")),
        ["PdfPage.Document"] = Get(pdf => pdf.Pages[0].Document),
        ["PdfPage.Height"] = Get(pdf => pdf.Pages[0].Height),
        ["PdfPage.ReadText"] = Get(pdf => pdf.Pages[0].ReadText().Text),
        ["PdfPage.Rotation"] = Get(pdf => pdf.Pages[0].Rotation),
        ["PdfPage.Size"] = Get(pdf => pdf.Pages[0].Size),
        ["PdfPage.Width"] = Get(pdf => pdf.Pages[0].Width),
        ["PdfSecurity.Algorithm"] = Get(pdf => pdf.Security.Algorithm),
        ["PdfSecurity.HasOwnerAccess"] = Get(pdf => pdf.Security.HasOwnerAccess),
        ["PdfSecurity.KeyLength"] = Get(pdf => pdf.Security.KeyLength),
        ["PdfSecurity.Permissions"] = Get(pdf => pdf.Security.Permissions),
        ["PdfSecurity.RemoveEncryption"] = pdf => pdf.Security.RemoveEncryption(),
        ["PdfSecurity.WasEncrypted"] = Get(pdf => pdf.Security.WasEncrypted),
        ["PdfSecurity.WillEncrypt"] = Get(pdf => pdf.Security.WillEncrypt),
    };

    /// <summary>What changes a document, or gives something it can be changed with at any time after.</summary>
    private static readonly Dictionary<string, Action<PdfDocument>> Changes = new()
    {
        ["PdfDocument.AddMetadata"] = pdf => pdf.AddMetadata("urn:own", "own", new Dictionary<string, string> { ["A"] = "1" }),
        ["PdfDocument.AddPage()"] = pdf => pdf.AddPage(),
        ["PdfDocument.AddPage(PageSize"] = pdf => pdf.AddPage(PageSize.A4),
        ["PdfDocument.AttachFile"] = pdf => pdf.AttachFile("a.txt", []),
        ["PdfDocument.Catalog"] = pdf => pdf.Catalog.Set("Own", 1L),
        ["PdfDocument.Form"] = Get(pdf => pdf.Form),
        ["PdfDocument.ImportPages(PdfDocument source, int"] = pdf => pdf.ImportPages(Other()),
        ["PdfDocument.ImportPages(PdfDocument source, PdfImportOptions"] = pdf => pdf.ImportPages(Other(), new PdfImportOptions()),
        ["PdfDocument.InsertPage"] = pdf => pdf.InsertPage(0, PageSize.A4),
        ["PdfDocument.Language set"] = pdf => pdf.Language = "fr",
        ["PdfDocument.MovePage"] = pdf => pdf.MovePage(0, 1),
        ["PdfDocument.Outline"] = Get(pdf => pdf.Outline),
        ["PdfDocument.PrintScaling set"] = pdf => pdf.PrintScaling = false,
        ["PdfDocument.RemovePage"] = pdf => pdf.RemovePage(1),
        ["PdfDocument.Trailer"] = pdf => pdf.Trailer.Set("Own", 1L),
        ["PdfForm.Fields"] = Get(pdf => pdf.Form!.Fields),
        ["PdfForm.FindField"] = Get(pdf => pdf.Form!.FindField("name")),
        ["PdfForm.Font"] = Get(pdf => pdf.Form!.Font),
        ["PdfForm.Font set"] = pdf => pdf.Form!.Font = PdfFontFamily.Tinos,
        ["PdfForm.Flatten"] = pdf => pdf.Form!.Flatten(),
        ["PdfForm.Item"] = Field(_ => { }),
        ["PdfFormField.Dictionary"] = Field(f => f.Dictionary.Set("Own", 1L)),
        ["PdfFormField.IsChecked"] = Field(f => _ = f.IsChecked),
        ["PdfFormField.IsReadOnly"] = Field(f => _ = f.IsReadOnly),
        ["PdfFormField.MaxLength"] = Field(f => _ = f.MaxLength),
        ["PdfFormField.Name"] = Field(f => _ = f.Name),
        ["PdfFormField.Options"] = Field(f => _ = f.Options),
        ["PdfFormField.SetChecked"] = pdf => pdf.Form!["box"].SetChecked(true),
        ["PdfFormField.SetValue"] = Field(f => f.SetValue("New")),
        ["PdfFormField.States"] = Field(f => _ = f.States),
        ["PdfFormField.Type"] = Field(f => _ = f.Type),
        ["PdfFormField.Value"] = Field(f => _ = f.Value),
        ["PdfGraphics.BeginArtifact()"] = Draw(g => { g.BeginArtifact(); g.DrawLine(Pen, 0, 0, 9, 9); g.EndMarkedContent(); }),
        ["PdfGraphics.BeginArtifact(PdfArtifactKind"] = Draw(g => { g.BeginArtifact(PdfArtifactKind.Header); g.DrawLine(Pen, 0, 0, 9, 9); g.EndMarkedContent(); }),
        ["PdfGraphics.BeginMarkedContent"] = pdf => { try { pdf.Pages[0].Graphics.BeginMarkedContent(pdf.Structure.Root); } catch (PdfNotSupportedException) { } },
        ["PdfGraphics.ClipRectangle"] = Draw(g => g.ClipRectangle(0, 0, 9, 9)),
        ["PdfGraphics.Dispose"] = pdf => pdf.Pages[0].CreateGraphics().Dispose(),
        ["PdfGraphics.DrawBarcode"] = Draw(g => g.DrawBarcode("123", BarcodeType.Code128, 9, 9, 100, 40, showText: false)),
        ["PdfGraphics.DrawEllipse"] = Draw(g => g.DrawEllipse(Pen, null, 0, 0, 9, 9)),
        ["PdfGraphics.DrawImage(PdfImage image, double x, double y, double width)"] = Draw(g => g.DrawImage(PdfImage.FromFile(Asset("logo.png")), 0, 0, 9)),
        ["PdfGraphics.DrawImage(PdfImage image, double x, double y, double width, double height)"] = Draw(g => g.DrawImage(PdfImage.FromFile(Asset("logo.png")), 0, 0, 9, 9)),
        ["PdfGraphics.DrawLine"] = Draw(g => g.DrawLine(Pen, 0, 0, 9, 9)),
        ["PdfGraphics.DrawPage(PdfPage page, double x, double y, double width)"] = pdf => pdf.Pages[0].Graphics.DrawPage(pdf.Pages[1], 0, 0, 100),
        ["PdfGraphics.DrawPage(PdfPage page, double x, double y, double width, double height)"] = pdf => pdf.Pages[0].Graphics.DrawPage(Other().Pages[1], 0, 0, 100, 100),
        ["PdfGraphics.DrawPath"] = Path(p => p.MoveTo(0, 0).LineTo(9, 9)),
        ["PdfGraphics.DrawPolygon"] = Draw(g => g.DrawPolygon(Pen, null, (0, 0), (9, 9), (0, 9))),
        ["PdfGraphics.DrawDataMatrix"] = Draw(g => g.DrawDataMatrix("a", 0, 0, 90)),
        ["PdfGraphics.DrawQrCode(string text, double x, double y, double width, QrErrorCorrection errorCorrection = QrErrorCorrection.Medium"] = Draw(g => g.DrawQrCode("a", 0, 0, 90)),
        ["PdfGraphics.DrawQrCode(string text, double x, double y, double width, QrErrorCorrection errorCorrection)"] = Draw(g => g.DrawQrCode("a", 0, 0, 90, QrErrorCorrection.High)),
        ["PdfGraphics.DrawChart"] = Draw(g => g.DrawChart(Chart.Bar(null, new[] { 1, 2 }, i => i, i => i), 0, 0, 200, 150)),
        ["PdfGraphics.DrawRectangle(PdfPen? pen, PdfColor? fill, PdfRect"] = Draw(g => g.DrawRectangle(null, PdfColor.Red, Area)),
        ["PdfGraphics.DrawRectangle(PdfPen? pen, PdfColor? fill, double"] = Draw(g => g.DrawRectangle(null, PdfColor.Red, 0, 0, 9, 9)),
        ["PdfGraphics.DrawRoundedRectangle"] = Draw(g => g.DrawRoundedRectangle(Pen, null, 0, 0, 9, 9, 2)),
        ["PdfGraphics.DrawString"] = Draw(g => g.DrawString("PAID", new PdfFont(PdfFontFace.Helvetica, 40), PdfColor.Red, 100, 700)),
        ["PdfGraphics.DrawText"] = Draw(g => g.DrawText("PAID", new PdfFont(PdfFontFace.Helvetica, 9), PdfColor.Red, Area)),
        ["PdfGraphics.EndMarkedContent"] = Draw(g => { g.BeginArtifact(); g.EndMarkedContent(); }),
        ["PdfGraphics.MeasureString"] = Draw(g => g.MeasureString("a", new PdfFont(PdfFontFace.Helvetica, 9))),
        ["PdfGraphics.Page"] = Draw(g => _ = g.Page),
        ["PdfGraphics.Restore"] = Draw(g => { g.Save(); g.Restore(); }),
        ["PdfGraphics.Rotate(double degrees)"] = Draw(g => g.Rotate(9)),
        ["PdfGraphics.Rotate(double degrees, double"] = Draw(g => g.Rotate(9, 9, 9)),
        ["PdfGraphics.Save"] = Draw(g => g.Save()),
        ["PdfGraphics.Scale"] = Draw(g => g.Scale(2, 2)),
        ["PdfGraphics.SetOpacity"] = Draw(g => g.SetOpacity(0.5)),
        ["PdfGraphics.Transform"] = Draw(g => g.Transform(1, 0, 0, 1, 9, 9)),
        ["PdfGraphics.Translate"] = Draw(g => g.Translate(9, 9)),
        ["PdfOutline.Add"] = pdf => pdf.Outline.Add("New", pdf.Pages[0]),
        ["PdfOutline.Items"] = pdf => pdf.Outline.Items.Clear(),
        ["PdfOutlineItem.Add"] = pdf => pdf.Outline.Items[0].Add("New", pdf.Pages[0]),
        ["PdfOutlineItem.Children"] = Bookmark(b => _ = b.Children),
        ["PdfOutlineItem.Dictionary"] = Bookmark(b => b.Dictionary.Set("Own", 1L)),
        ["PdfOutlineItem.Expanded"] = Bookmark(b => _ = b.Expanded),
        ["PdfOutlineItem.Expanded set"] = Bookmark(b => b.Expanded = !b.Expanded),
        ["PdfOutlineItem.Page"] = Bookmark(b => _ = b.Page),
        ["PdfOutlineItem.Page set"] = pdf => pdf.Outline.Items[0].Page = pdf.Pages[1],
        ["PdfOutlineItem.Title"] = Bookmark(b => _ = b.Title),
        ["PdfOutlineItem.Title set"] = Bookmark(b => b.Title = "New"),
        ["PdfOutlineItem.Top"] = Bookmark(b => _ = b.Top),
        ["PdfOutlineItem.Top set"] = Bookmark(b => b.Top = 9),
        ["PdfOutlineItem.new"] = pdf => pdf.Outline.Items.Add(new PdfOutlineItem("New", pdf.Pages[0])),
        ["PdfComment.Remove"] = pdf => pdf.Pages[0].Comments[0].Remove(),
        ["PdfComment.Reply"] = pdf => pdf.Pages[0].Comments[0].Reply("Yes"),
        ["PdfPage.AddComment(IEnumerable"] = pdf => pdf.Pages[0].AddComment([Area, Area], new PdfComment(PdfCommentKind.Highlight, "New")),
        ["PdfPage.AddComment(PdfRect"] = pdf => pdf.Pages[0].AddComment(Area, new PdfComment(PdfCommentKind.Note, "New")),
        ["PdfPage.AddField"] = pdf => pdf.Pages[0].AddField(Area, new TextField("new")),
        ["PdfPage.AddLink(PdfRect area, PdfPage"] = pdf => pdf.Pages[0].AddLink(Area, pdf.Pages[1]),
        ["PdfPage.AddLink(PdfRect area, string"] = pdf => pdf.Pages[0].AddLink(Area, "https://example.org/"),
        ["PdfPage.CreateGraphics"] = pdf => { using var g = pdf.Pages[0].CreateGraphics(PdfContentLayer.Under); g.DrawRectangle(null, PdfColor.Red, Area); },
        ["PdfPage.Dictionary"] = pdf => pdf.Pages[0].Dictionary.Set("Own", 1L),
        ["PdfPage.Graphics"] = Draw(_ => { }),
        ["PdfPage.Rotation set"] = pdf => pdf.Pages[0].Rotation = 90,
        ["PdfPage.Size set"] = pdf => pdf.Pages[0].Size = PageSize.A5,
        ["PdfPathBuilder.Close"] = Path(p => p.MoveTo(0, 0).LineTo(9, 9).Close()),
        ["PdfPathBuilder.CurveTo"] = Path(p => p.MoveTo(0, 0).CurveTo(1, 2, 3, 4, 5, 6)),
        ["PdfPathBuilder.LineTo"] = Path(p => p.MoveTo(0, 0).LineTo(9, 9)),
        ["PdfPathBuilder.MoveTo"] = Path(p => p.MoveTo(0, 0)),
        ["PdfPathBuilder.Rectangle"] = Path(p => p.Rectangle(0, 0, 9, 9)),
        ["PdfSecurity.Encrypt"] = pdf => pdf.Security.Encrypt("", "change-me"),
    };

    /// <summary>PDF/UA allows these, and they change nothing that the reader of a file gets: Encrypt with all permissions, as here. For fewer see PdfAMarkTests.</summary>
    private static readonly HashSet<string> KeepPdfUa = ["PdfDocument.AddMetadata", "PdfSecurity.Encrypt"];

    /// <summary>Types that no opened document gives, and that take none: values, fonts, pictures and what is thrown.</summary>
    private static readonly HashSet<string> NotOfADocument =
    [
        "PdfPageText", "PdfTextLine", "PdfWord", "PdfFoundText", "LanguageFonts", "PageSize", "PaymentCode", "PdfColor", "PdfException", "PdfFont", "PdfFontCollection", "PdfFontFace", "PdfFontFamily", "PdfFontNotFoundException", "PdfFormatException", "PdfImage",
        "PdfImageOptions", "PdfImportOptions", "PdfNotSupportedException", "PdfOpenOptions", "PdfPasswordException", "PdfPen", "PdfRect", "PdfSize", "PdfSkippedFontFile", "PdfUnit", "Gs1Content", "PdfWarning",
        // A file that has tags of its own gives no tree to change: asking for it is refused, or it is one of PdfDocument.Structure, which counts.
        "PdfStructureTree", "PdfStructureElement",
    ];

    private const string PdfUa = "http://www.aiim.org/pdfua/ns/id/";
    private static readonly byte[] File = Made();

    private static byte[] Made()
    {
        var doc = new Document { Title = "Kept", Language = "en", PdfA = PdfALevel.A3u };
        var section = doc.AddSection();
        section.AddHeading("To be kept");
        section.AddTextField("name", "Name");
        section.AddCheckBox("box", "Box");
        section.AddPageBreak();
        section.AddParagraph("The second page");
        var pdf = doc.Render();
        pdf.Pages[0].AddComment(Area, new PdfComment(PdfCommentKind.Note, "Old"));
        pdf.AddMetadata(PdfUa, "pdfuaid", new Dictionary<string, string> { ["part"] = "1" });
        return pdf.ToArray();
    }

    private static void ToAFile(Func<string, Task> save)
    {
        string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "nuxpdf-mark-" + Guid.NewGuid().ToString("N") + ".pdf");
        try { save(path).GetAwaiter().GetResult(); }
        finally { System.IO.File.Delete(path); }
    }

    /// <summary>Which of the two a file says.</summary>
    private static string Says(byte[] file, string password = "")
    {
        string packet = System.Text.Encoding.UTF8.GetString(((PdfStream)PdfDocument.Open(file, password).Catalog.Get("Metadata")!).Decode());
        return string.Join(" and ", new[] { ("<pdfaid:part>", "PDF/A"), ("<pdfuaid:part>", "PDF/UA") }.Where(mark => packet.Contains(mark.Item1, StringComparison.Ordinal)).Select(mark => mark.Item2));
    }

    [Fact]
    public static void EveryMemberIsInOneOfTheLists()
    {
        string api = System.IO.File.ReadAllText(System.IO.Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "docs", "public-api.txt"));
        // NuxPdf.Signing takes the bytes of a file, not a document: it adds to them and leaves the metadata as it is.
        var lines = api.Split('\n').Where(line => line.StartsWith("NuxPdf.", StringComparison.Ordinal) && !Regex.IsMatch(line, @"^NuxPdf\.(Layout|Objects|Signing)\.")).Select(line => line["NuxPdf.".Length..]).ToList();
        var enums = lines.Where(line => line.Contains("enum of")).Select(line => line[..line.IndexOf(':')]).ToHashSet();
        True(lines.Count > 300 && enums.Count > 10, "control: the list was read");
        var wanted = new List<string>();
        foreach (string line in lines)
        {
            var type = Regex.Match(line, @"^(\w+)(\.|: )");
            // The line of the type itself, what an enum has, and what opens or makes a document.
            if (type.Groups[2].Value != "." || enums.Contains(type.Groups[1].Value) || NotOfADocument.Contains(type.Groups[1].Value)) continue;
            if (Regex.IsMatch(line, @"^PdfDocument\.(Open|OpenAsync|new)\(")) continue;
            wanted.Add(line);
            if (line.Contains("set; }", StringComparison.Ordinal)) wanted.Add(line[..line.IndexOf(':')] + " set");
        }
        var keys = Keeps.Keys.Concat(Changes.Keys).Where(key => !key.EndsWith(" source", StringComparison.Ordinal)).ToList();
        bool Is(string line, string key) => key.EndsWith(" set", StringComparison.Ordinal) || line.EndsWith(" set", StringComparison.Ordinal) ? line == key
            : line.StartsWith(key, StringComparison.Ordinal) && (key.Contains('(') || line[key.Length] is '(' or ':' or '[');
        var missing = wanted.Where(line => keys.Count(key => Is(line, key)) != 1).ToList();
        True(missing.Count == 0, "Say in one of the lists whether an opened file still says that it is PDF/A after each of these:\n" + string.Join("\n", missing));
        var stale = keys.Where(key => wanted.Count(line => Is(line, key)) != 1).ToList();
        True(stale.Count == 0, "Each of these has to name one member:\n" + string.Join("\n", stale));
    }

    public static TheoryData<string> AllKeeps => new(Keeps.Keys);
    public static TheoryData<string> AllChanges => new(Changes.Keys);

    // The file is opened, or opened and saved, before the member is called, and saved twice after.
    private static void Try(Action<PdfDocument> call, string keeps)
    {
        foreach (bool savedBefore in new[] { false, true })
            foreach (bool reproducible in new[] { false, true })
            {
                string when = $"saved before: {savedBefore}, reproducible: {reproducible}";
                var pdf = PdfDocument.Open(File);
                pdf.Reproducible = reproducible;
                if (savedBefore) Equal("PDF/A and PDF/UA", Says(pdf.ToArray()), "control: a save keeps them");
                call(pdf);
                if (pdf.Security.WillEncrypt) pdf.Reproducible = false;
                for (int save = 1; save <= 2; save++) Equal(keeps, Says(pdf.ToArray(), pdf.Security.WillEncrypt ? "change-me" : ""), $"{when}, save {save}: what it says");
                var told = pdf.Warnings.Where(w => w.Kind == PdfWarningKind.ConformanceMarkRemoved).Select(w => w.Message).ToList();
                Equal(keeps.Contains("PDF/A") ? 0 : 1, told.Count(message => message.Contains(" says that it is PDF/A-3U,")), when + ": warnings of PDF/A");
                Equal(keeps.Contains("PDF/UA") ? 0 : 1, told.Count(message => message.Contains(" says that it is PDF/UA-1,")), when + ": warnings of PDF/UA");
                True(told.Count <= 2, when + ": no others");
            }
    }

    [Theory]
    [MemberData(nameof(AllKeeps))]
    public static void WhatChangesNothingKeepsIt(string member) => Try(Keeps[member], keeps: "PDF/A and PDF/UA");

    [Theory]
    [MemberData(nameof(AllChanges))]
    public static void WhatChangesTheDocumentTakesItOut(string member) => Try(Changes[member], keeps: KeepPdfUa.Contains(member) ? "PDF/UA" : "");
}
