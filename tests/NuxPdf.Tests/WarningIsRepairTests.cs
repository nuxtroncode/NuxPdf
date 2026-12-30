using System.Text;
using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>
/// PdfWarning.IsRepair tells a fault of a file from a note about a sound one, so that a program can log the first as
/// damage (NUXPDF-153).
/// </summary>
public static class WarningIsRepairTests
{
    private enum Answer { Repair, Note, Either }

    /// <summary>The answer for every kind of warning. A new kind is added here, and to <see cref="Notes"/> if it can be a note.</summary>
    private static readonly Dictionary<PdfWarningKind, Answer> Answers = new()
    {
        [PdfWarningKind.HeaderMisplaced] = Answer.Repair,
        [PdfWarningKind.CrossReferenceRebuilt] = Answer.Repair,
        [PdfWarningKind.TrailerRepaired] = Answer.Repair,
        [PdfWarningKind.LastSaveNotRead] = Answer.Repair,
        [PdfWarningKind.ObjectUnreadable] = Answer.Repair,
        [PdfWarningKind.ObjectRepaired] = Answer.Either,
        [PdfWarningKind.StreamLengthRepaired] = Answer.Repair,
        [PdfWarningKind.StreamNotDecoded] = Answer.Either,
        [PdfWarningKind.PageTreeNodeSkipped] = Answer.Repair,
        [PdfWarningKind.PageSizeAssumed] = Answer.Repair,
        [PdfWarningKind.PageRotationAssumed] = Answer.Repair,
        [PdfWarningKind.MetadataNotUpdated] = Answer.Either,
        [PdfWarningKind.OutlineRepaired] = Answer.Repair,
        [PdfWarningKind.OutlineItemSkipped] = Answer.Repair,
        [PdfWarningKind.WarningsOmitted] = Answer.Either,
        [PdfWarningKind.MissingCharacter] = Answer.Note,
        [PdfWarningKind.AttachmentsNotImported] = Answer.Note,
        [PdfWarningKind.TagsIncomplete] = Answer.Note,
        [PdfWarningKind.XfaFormNotRead] = Answer.Note,
        [PdfWarningKind.XfaFormRemoved] = Answer.Note,
        [PdfWarningKind.UsageRightsRemoved] = Answer.Note,
        [PdfWarningKind.FieldValueCut] = Answer.Note,
        [PdfWarningKind.ScriptNotSupported] = Answer.Note,
        [PdfWarningKind.FieldNotDrawn] = Answer.Note,
        [PdfWarningKind.FieldValueNotAllowed] = Answer.Note,
        [PdfWarningKind.FieldMayShowEmpty] = Answer.Note,
        [PdfWarningKind.AnnotationsNotDrawn] = Answer.Note,
        [PdfWarningKind.EntryLost] = Answer.Repair,
        [PdfWarningKind.BarcodeTooSmall] = Answer.Note,
        [PdfWarningKind.ChartIncomplete] = Answer.Note,
        [PdfWarningKind.ConformanceMarkRemoved] = Answer.Note,
        [PdfWarningKind.SignatureBroken] = Answer.Note,
        [PdfWarningKind.ImageIncomplete] = Answer.Note,
        [PdfWarningKind.Gs1ContentAsText] = Answer.Note,
        [PdfWarningKind.FontWeightNotDrawn] = Answer.Note,
        [PdfWarningKind.CommentTextCut] = Answer.Note,
        [PdfWarningKind.TextLooksReversed] = Answer.Note,
    };

    private const string Pages = "<</Type /Pages /Kids [3 0 R] /Count 1>>";

    /// <summary>A page with one field "f" of the size given. Object 5 is a font, and those from 6 on are the others.</summary>
    private static PdfDocument Form(string field, string acro = "", string catalog = "", string info = "", int width = 200, params string[] others) => PdfDocument.Open(RawPdf.Build("/Root 1 0 R" + info, [
        $"<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [{(field.Length > 0 ? "4 0 R" : "")}] /DR <</Font <</Helv 5 0 R>>>> /DA (/Helv 10 Tf 0 g) {acro}>> {catalog}>>", Pages,
        "<</Type /Page /Parent 2 0 R /MediaBox [0 0 300 300] /Resources <<>> /Annots [4 0 R]>>",
        $"<</Type /Annot /Subtype /Widget /F 4 /P 3 0 R /T (f) /Rect [10 10 {10 + width} 30] {field}>>",
        "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding>>", .. others]), new PdfOpenOptions { Strict = true });

    private static PdfDocument Set(PdfDocument doc, string value)
    {
        doc.Form["f"].SetValue(value);
        return doc;
    }

    private static PdfDocument Saved(PdfDocument doc)
    {
        doc.ToArray();
        return doc;
    }

    private static PdfDocument Drawn(string text)
    {
        var doc = new PdfDocument();
        doc.AddPage().Graphics.DrawString(text, new PdfFont(PdfFontFace.Helvetica, 10), PdfColor.Black, 10, 10);
        return doc;
    }

    /// <summary>Two pages, and the form if asked, with one list of resources; the content of the second is what is given.</summary>
    private static byte[] Shared(string form, string second) => RawPdf.Build("/Root 1 0 R",
        $"<</Type /Catalog /Pages 2 0 R {form}>>", "<</Type /Pages /Kids [3 0 R 4 0 R] /Count 2>>",
        "<</Type /Page /Parent 2 0 R /MediaBox [0 0 99 99] /Resources 5 0 R /Contents 8 0 R>>", "<</Type /Page /Parent 2 0 R /MediaBox [0 0 99 99] /Resources 5 0 R /Contents 9 0 R>>",
        "<</XObject <</A 6 0 R /B 7 0 R>>>>", RawPdf.Stream("/Type /XObject /Subtype /Form /BBox [0 0 9 9]", "0 0 9 9 re f"u8.ToArray()), RawPdf.Stream("/Type /XObject /Subtype /Form /BBox [0 0 9 9]", "0 0 5 5 re f"u8.ToArray()),
        RawPdf.Stream("", "/A Do"u8.ToArray()), second);

    private static PdfDocument WithoutPageTwo(byte[] file)
    {
        var doc = PdfDocument.Open(file);
        doc.RemovePage(1);
        return Saved(doc);
    }

    /// <summary>A document in order, or one without a file, that gives a warning of the kind.</summary>
    private static readonly Dictionary<PdfWarningKind, Func<PdfDocument>> Notes = new()
    {
        [PdfWarningKind.MissingCharacter] = () => Drawn("漢"),
        [PdfWarningKind.ScriptNotSupported] = () => { var doc = new PdfDocument(); doc.AddPage().Graphics.DrawString("\u0633\u0644\u0627\u0645", new PdfFont(PdfFontFace.FromFile(Asset("DejaVuSans.ttf")), 10), PdfColor.Black, 10, 10); return doc; },
        [PdfWarningKind.TagsIncomplete] = () =>
        {
            var (tagged, plain) = (new PdfDocument(), new PdfDocument());
            tagged.AddPage();
            _ = tagged.Structure;
            plain.AddPage();
            return PdfDocument.Merge(tagged, plain);
        },
        [PdfWarningKind.AttachmentsNotImported] = () =>
        {
            var source = PdfDocument.Open(RawPdf.Build("/Root 1 0 R", "<</Type /Catalog /Pages 2 0 R /Names <</EmbeddedFiles <</Names [(a) <</Type /Filespec /F (a.txt) /EF <</F 4 0 R>>>>]>>>>>>", Pages, "<</Type /Page /Parent 2 0 R /MediaBox [0 0 9 9]>>", RawPdf.Stream("/Type /EmbeddedFile", "text"u8.ToArray())));
            return PdfDocument.Merge(source);
        },
        [PdfWarningKind.XfaFormNotRead] = () => { var doc = Form("", "/XFA 6 0 R", others: RawPdf.Stream("", "<xdp/>"u8.ToArray())); _ = doc.Form; return doc; },
        [PdfWarningKind.XfaFormRemoved] = () => Set(Form("/FT /Tx", "/XFA 6 0 R", others: RawPdf.Stream("", "<xdp/>"u8.ToArray())), "a"),
        [PdfWarningKind.UsageRightsRemoved] = () => Saved(Form("/FT /Tx", catalog: "/Perms <</UR3 <</Type /Sig /Filter /Adobe.PPKLite /ByteRange [0 1 2 3] /Contents <30>>>>>")),
        [PdfWarningKind.SignatureBroken] = () => Saved(Form("/FT /Sig /V <</Type /Sig /Filter /Adobe.PPKLite /ByteRange [0 1 2 3] /Contents <30>>>")),
        [PdfWarningKind.FieldValueCut] = () => Set(Form("/FT /Tx", width: 20), "1,234,567.89"),
        [PdfWarningKind.CommentTextCut] = () => { var doc = new PdfDocument(); doc.AddPage().AddComment(new PdfRect(0, 0, 20, 8), new PdfComment(PdfCommentKind.Stamp, "Approved by all of us")); return doc; },
        [PdfWarningKind.FieldNotDrawn] = () => Set(Form("/FT /Tx"), "漢"),
        [PdfWarningKind.FieldValueNotAllowed] = () => Set(Form("/FT /Ch /Opt [(a)]"), "b"),
        [PdfWarningKind.FieldMayShowEmpty] = () =>
        {
            var doc = Form("/FT /Tx /Ff 4096");
            doc.Form.Font = new PdfFontFamily(PdfFontFace.FromBytes(TestFonts.WithCharacters(TestFonts.BuiltIn("Arimo-Regular"), "Siam", "นา")));
            return Set(doc, "นา");
        },
        [PdfWarningKind.AnnotationsNotDrawn] = () => { var doc = new PdfDocument(); doc.AddPage().Graphics.DrawPage(Form("/FT /Tx /V (filled in)").Pages[0], 0, 0, 100); return doc; },
        [PdfWarningKind.ChartIncomplete] = () => { var doc = new PdfDocument(); doc.AddPage().Graphics.DrawChart(NuxPdf.Layout.Chart.Pie(null, new[] { -1, 2 }, i => i, i => i), 0, 0, 200, 200); return doc; },
        [PdfWarningKind.Gs1ContentAsText] = () => { var doc = new PdfDocument(); doc.AddPage().Graphics.DrawQrCode("(10)A1234(21)5", 0, 0, 90); return doc; },
        [PdfWarningKind.TextLooksReversed] = () => { var doc = new PdfDocument(); doc.AddPage().Graphics.DrawString("\u05DD\u05D5\u05DC\u05E9", new PdfFont(PdfFontFamily.Arimo.Regular, 10), PdfColor.Black, 10, 10); return doc; },
        [PdfWarningKind.FontWeightNotDrawn] = () => { var doc = new PdfDocument(); doc.AddPage().Graphics.DrawString("AV", new PdfFont(PdfFontFace.FromBytes(VariableFont.With("gvar", _ => null)), 10), PdfColor.Black, 10, 10); return doc; },
        [PdfWarningKind.ImageIncomplete] = () =>
        {
            var doc = new PdfDocument { MaxImageResolution = 72 };
            byte[] photo = new TestJpeg { Width = 1200, Height = 900, Of = JpegMadeSmallerTests.Scene, Step = 1 }.ToFile();
            doc.AddPage().Graphics.DrawImage(PdfImage.FromFile(Asset(Path.Combine("svg", "left-out.svg"))), 0, 0, 100);
            doc.Pages[0].Graphics.DrawImage(PdfImage.FromBytes(photo[..(photo.Length / 2)]), 0, 0, 100);
            return Saved(doc);
        },
        [PdfWarningKind.BarcodeTooSmall] = () => { var doc = new PdfDocument(); doc.AddPage().Graphics.DrawQrCode("a", 0, 0, 9); return doc; },
        [PdfWarningKind.ConformanceMarkRemoved] = () =>
        {
            var made = new Document { PdfA = PdfALevel.A2u };
            made.AddSection().AddParagraph("a");
            var doc = PdfDocument.Open(made.ToArray(), new PdfOpenOptions { Strict = true });
            doc.AddPage();
            return Saved(doc);
        },
        [PdfWarningKind.MetadataNotUpdated] = () =>
        {
            var doc = Form("/FT /Tx", "/XFA 6 0 R", info: " /Info 7 0 R", others: [RawPdf.Stream("", "no xml"u8.ToArray()), "<</Title (Old)>>"]);
            doc.Info.Title = "New";
            return Saved(doc);
        },
        [PdfWarningKind.StreamNotDecoded] = () => WithoutPageTwo(Shared("/AcroForm <</Fields [] /DR 5 0 R>>", RawPdf.Stream("", "/B Do"u8.ToArray()))),
        [PdfWarningKind.ObjectRepaired] = () => PdfDocument.Merge(PdfDocument.Open(RawPdf.Build("/Root 1 0 R", "<</Type /Catalog /Pages 2 0 R /OCProperties <</OCGs [4 0 R] /D <<>> /Configs [<</Name (Other)>>]>>>>", Pages,
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 9 9] /Resources <</Properties <</P 4 0 R>>>>>>", "<</Type /OCG /Name (Layer)>>"))),
        [PdfWarningKind.WarningsOmitted] = () => Log(1005, repairs: 0),
    };

    /// <summary>A document whose log has a number of notes, and then a number of repairs.</summary>
    private static PdfDocument Log(int notes, int repairs)
    {
        var doc = new PdfDocument();
        for (int i = 0; i < notes; i++) doc.Log.Note(PdfWarningKind.FieldValueCut, "note " + i);
        for (int i = 0; i < repairs; i++) doc.Log.Add(PdfWarningKind.ObjectRepaired, "repair " + i);
        return doc;
    }

    [Fact]
    public static void EveryKindHasAnAnswer() => Assert.Equal(Enum.GetValues<PdfWarningKind>().Order(), Answers.Keys.Order());

    /// <summary>That the other kinds are repairs is held by DamagedFileTests, which damages a file for each and looks at every warning.</summary>
    [Fact]
    public static void EveryKindThatCanBeANoteIsOneInADocumentInOrder()
    {
        Assert.Equal(Answers.Where(one => one.Value != Answer.Repair).Select(one => one.Key).Order(), Notes.Keys.Order());
        foreach (var (kind, make) in Notes)
        {
            var of = make().Warnings.Where(warning => warning.Kind == kind).ToList();
            True(of.Count > 0, $"there is a {kind} warning");
            True(of.All(warning => !warning.IsRepair), $"{kind} is a note: {of[0].Message}");
        }
    }

    [Fact]
    public static void AFaultOfTheFileThatPagesComeFromIsARepairInTheDocumentTheyGoTo()
    {
        // The settings for layers are damaged.
        var layers = PdfDocument.Merge(PdfDocument.Open(RawPdf.Build("/Root 1 0 R", "<</Type /Catalog /Pages 2 0 R /OCProperties <</OCGs [4 0 R] /D <</OFF 5>>>>>>", Pages,
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 9 9] /Resources <</Properties <</P 4 0 R>>>>>>", "<</Type /OCG /Name (Layer)>>")));
        True(layers.Warnings.Single() is { Kind: PdfWarningKind.ObjectRepaired, IsRepair: true }, "damaged settings");
        // The content of a page that shares its list with one that goes is damaged, so nothing tells what it uses.
        var doc = PdfDocument.Open(Shared("", RawPdf.Stream("/Filter /FlateDecode", "no data"u8.ToArray())));
        var target = new PdfDocument();
        target.ImportPages(doc, 1, 1);
        target.ToArray();
        True(target.Warnings.Count > 0 && target.Warnings.All(warning => warning is { Kind: PdfWarningKind.StreamNotDecoded, IsRepair: true }), string.Join("\n", target.Warnings));
    }

    [Fact]
    public static void WarningsThatWereLeftOutAreARepairWhenOneOfThemIs()
    {
        True(Log(1000, repairs: 1).Warnings[^1] is { Kind: PdfWarningKind.WarningsOmitted, IsRepair: true }, "one repair was left out");
        True(Log(1200, repairs: 1).Warnings[^1] is { Kind: PdfWarningKind.WarningsOmitted, IsRepair: true }, "among notes");
        True(Log(1200, repairs: 0).Warnings[^1] is { Kind: PdfWarningKind.WarningsOmitted, IsRepair: false }, "notes alone");
    }

    [Fact]
    public static void ItIsNoPartOfWhetherTwoWarningsAreEqual() =>
        Equal(new PdfWarning(PdfWarningKind.ObjectRepaired, "a", 1, 2, isRepair: true), new PdfWarning(PdfWarningKind.ObjectRepaired, "a", 1, 2));
}
