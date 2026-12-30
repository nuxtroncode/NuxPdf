using System.IO.Compression;
using System.Text;
using NuxPdf;
using NuxPdf.Fonts;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// What an exception or a warning says: what was wrong, with the caller's own value, and what to do
/// (NUXPDF-59). Also the wrong arguments that used to come out as an exception of the framework.
/// </summary>
public static class ErrorMessageTests
{
    private static T Refused<T>(string? parameter, Action call, params string[] says) where T : Exception
    {
        var thrown = Assert.Throws<T>(call);
        if (thrown is ArgumentException argument) Assert.Equal(parameter, argument.ParamName);
        foreach (string part in says) Assert.Contains(part, thrown.Message);
        return thrown;
    }

    private static PdfDocument OnePage()
    {
        var doc = new PdfDocument();
        doc.AddPage();
        return doc;
    }

    // ---- opening --------------------------------------------------------------------------------

    private sealed class CannotBeRead : MemoryStream
    {
        public override bool CanRead => false;
    }

    [Fact]
    public static void EveryOpenOfAStreamThatCannotBeReadSaysSo()
    {
        const string Says = "The stream cannot be read: a PDF can only be opened from a stream that can.";
        Refused<ArgumentException>("stream", () => PdfDocument.Open(new CannotBeRead()), Says);
        Refused<ArgumentException>("stream", () => PdfDocument.Open(new CannotBeRead(), new PdfOpenOptions()), Says);
        Refused<ArgumentException>("stream", () => PdfDocument.OpenAsync(new CannotBeRead()), Says);
        Refused<ArgumentException>("stream", () => PdfDocument.OpenAsync(new CannotBeRead(), new PdfOpenOptions()), Says);
    }

    [Fact]
    public static void ALimitOfNothingIsRefusedAsANumberOfBytes()
    {
        Refused<ArgumentOutOfRangeException>("MaxDecodedSize", () => new PdfOpenOptions { MaxDecodedSize = 0 }, "MaxDecodedSize is a number of bytes");
    }

    private sealed class CannotSeek(byte[] data) : MemoryStream(data)
    {
        public override bool CanSeek => false;
    }

    [Fact]
    public static async Task NothingToOpenSaysSoAndOnlyAStreamThatStandsBehindItsDataIsToldOfPosition()
    {
        const string Nothing = "This is not a PDF file: there is nothing in it, not a single byte.";
        const string Position = Nothing + " The stream holds nothing from where it stands, so set Position to 0 before the call.";
        var written = new MemoryStream();
        OnePage().Save(written);
        Assert.Equal(Position, Assert.Throws<PdfFormatException>(() => PdfDocument.Open(written)).Message);
        Assert.Equal(Position, Assert.Throws<PdfFormatException>(() => PdfDocument.Open(written, new PdfOpenOptions())).Message);
        Assert.Equal(Position, (await Assert.ThrowsAsync<PdfFormatException>(() => PdfDocument.OpenAsync(written, cancellationToken: TestContext.Current.CancellationToken))).Message);
        Assert.Equal(Position, (await Assert.ThrowsAsync<PdfFormatException>(() => PdfDocument.OpenAsync(written, new PdfOpenOptions(), TestContext.Current.CancellationToken))).Message);

        string empty = Path.GetTempFileName();
        try
        {
            Assert.Equal(Nothing, Assert.Throws<PdfFormatException>(() => PdfDocument.Open(empty)).Message);
            Assert.Equal(Nothing, (await Assert.ThrowsAsync<PdfFormatException>(() => PdfDocument.OpenAsync(empty, cancellationToken: TestContext.Current.CancellationToken))).Message);
        }
        finally { File.Delete(empty); }
        foreach (var open in new Action[] { () => PdfDocument.Open(Array.Empty<byte>()), () => PdfDocument.Open(new MemoryStream()), () => PdfDocument.Open(new CannotSeek([])) })
            Assert.Equal(Nothing, Assert.Throws<PdfFormatException>(open).Message);

        written.Position = 0;
        Assert.Single(PdfDocument.Open(written).Pages);
    }

    [Fact]
    public static void AWrongPasswordSaysWhichPasswordsOpenTheFile()
    {
        var doc = OnePage();
        doc.Security.Encrypt("user", "owner");
        byte[] file = doc.ToArray();
        Refused<PdfPasswordException>(null, () => PdfDocument.Open(file, "User"), "not correct", "user password or its owner password", "capitals and small letters count");
    }

    [Theory]
    [InlineData("/Standard", "/Stendard", "the security handler 'Stendard'")]
    [InlineData("/V 5", "/V 9", "version 9 (/V)")]
    [InlineData("/R 6", "/R 9", "revision 9 (/R)")]
    public static void EncryptionThatIsNotSupportedSaysHowTheFileCanStillBeRead(string was, string becomes, string says)
    {
        var doc = OnePage();
        doc.Security.Encrypt("", "owner");
        string file = Encoding.Latin1.GetString(doc.ToArray());
        int at = file.IndexOf(was, StringComparison.Ordinal);
        Assert.True(at >= 0, was);
        byte[] changed = Encoding.Latin1.GetBytes(file.Remove(at, was.Length).Insert(at, becomes));
        Refused<PdfNotSupportedException>(null, () => PdfDocument.Open(changed), says, "save a copy of it in the program that made it");
    }

    [Fact]
    public static void AnEmptyOwnerPasswordSaysWhatItIsFor()
    {
        foreach (string? owner in new[] { null, "" })
            Refused<ArgumentException>("ownerPassword", () => OnePage().Security.Encrypt("user", owner!), "ownerPassword is null or empty", "lifts the restrictions", "one that differs from the user password.");
    }

    [Fact]
    public static void AStreamThatCannotBeWrittenToIsRefusedBySaveToo()
    {
        Refused<ArgumentException>("stream", () => OnePage().Save(new MemoryStream(new byte[10], writable: false)), "The stream cannot be written to");
    }

    [Fact]
    public static void ContentThatUnpacksToTooMuchSaysThatTheLimitStays()
    {
        var packed = new MemoryStream();
        using (var deflate = new ZLibStream(packed, CompressionLevel.Fastest, leaveOpen: true))
        {
            var spaces = new byte[1 << 20];
            spaces.AsSpan().Fill((byte)' ');
            for (int i = 0; i < 65; i++) deflate.Write(spaces);
        }
        var doc = OnePage();
        var stream = new PdfStream(new PdfDictionary { ["Filter"] = new PdfName("FlateDecode") }, packed.ToArray());
        doc.Pages[0].Dictionary["Contents"] = new PdfRef(stream);
        var opened = PdfDocument.Open(doc.ToArray());
        opened.Pages[0].Graphics.DrawLine(PdfPen.Black(), 0, 0, 1, 1);
        opened.ToArray();
        Assert.Contains(opened.Warnings, w => w.Message.Contains("bytes, which is more than NuxPdf reads here. This limit cannot be raised."));
    }

    // ---- pages ----------------------------------------------------------------------------------

    [Fact]
    public static void AnIndexWithoutAPageSaysHowManyPagesThereAre()
    {
        var doc = OnePage();
        Refused<ArgumentOutOfRangeException>("index", () => doc.RemovePage(5), "There is no page at 5: the document has 1 page, counted from 0.");
        Refused<ArgumentOutOfRangeException>("index", () => doc.RemovePage(-1), "There is no page at -1");
        Refused<ArgumentOutOfRangeException>("index", () => _ = doc.Pages[1], "There is no page at 1: the document has 1 page");
        Refused<ArgumentOutOfRangeException>("index", () => _ = ((IList<PdfPage>)doc.Pages)[-1], "There is no page at -1");
        Refused<ArgumentOutOfRangeException>("index", () => doc.InsertPage(2, PageSize.A4), "A page cannot be inserted at 2: the document has 1 page, so index is 0 to 1.");
        Refused<ArgumentOutOfRangeException>("index", () => doc.InsertPage(-1, PageSize.A4), "at -1");
        Assert.Single(doc.Pages);
        doc.InsertPage(1, PageSize.A4);
        Assert.Equal(2, doc.Pages.Count);
    }

    [Theory]
    [InlineData(5, -1, "start", "Pages cannot be imported from index 5: source has 1 page, counted from 0.")]
    [InlineData(-1, 1, "start", "from index -1")]
    [InlineData(2, -1, "start", "from index 2")]
    [InlineData(int.MaxValue, 1, "start", "from index 2147483647")]
    [InlineData(0, 2, "count", "2 pages cannot be imported from index 0: source has 1 page, so count is at most 1 there, or -1 for all the rest.")]
    [InlineData(1, 1, "count", "1 page cannot be imported from index 1")]
    [InlineData(1, int.MaxValue, "count", "count is at most 0 there")]
    public static void AnImportOfPagesThatAreNotThereNamesTheArgument(int start, int count, string parameter, string says)
    {
        var into = new PdfDocument();
        Refused<ArgumentOutOfRangeException>(parameter, () => into.ImportPages(OnePage(), start, count), says);
        Assert.Empty(into.Pages);
    }

    [Fact]
    public static void TheEndOfADocumentIsStillAPlaceToImportNothingFrom()
    {
        Assert.Empty(new PdfDocument().ImportPages(OnePage(), 1));
        Assert.Empty(new PdfDocument().ImportPages(OnePage(), 1, 0));
        Assert.Single(new PdfDocument().ImportPages(OnePage(), 0, -7));
    }

    [Fact]
    public static void ImportingADocumentIntoItselfSaysHowToCopyAPageAndThatWorks()
    {
        var doc = OnePage();
        Refused<ArgumentException>("source", () => doc.ImportPages(doc), "cannot import its own pages", "ToArray()");
        doc.ImportPages(PdfDocument.Open(doc.ToArray()));
        Assert.Equal(2, doc.Pages.Count);
    }

    [Fact]
    public static void ANullAmongTheDocumentsToMergeIsNamed()
    {
        Refused<ArgumentNullException>("documents", () => PdfDocument.Merge(OnePage(), null!), "documents[1] is null");
    }

    [Fact]
    public static void StructureOfATaggedFileSaysHowToDrawOnItInstead()
    {
        var made = new Document();
        made.AddSection().AddParagraph("text");
        var doc = PdfDocument.Open(made.Render().ToArray());
        Refused<PdfNotSupportedException>(null, () => _ = doc.Structure, "tagged already", "without BeginMarkedContent", "BeginArtifact marks");
        var g = doc.Pages[0].Graphics;
        g.BeginArtifact();
        g.DrawLine(PdfPen.Black(), 0, 0, 10, 10);
        g.EndMarkedContent();
        Assert.NotEmpty(doc.ToArray());
    }

    // ---- drawing --------------------------------------------------------------------------------

    [Fact]
    public static void ARefusedNumberSaysWhereToLookForIt()
    {
        var g = OnePage().Pages[0].Graphics;
        var thrown = Assert.Throws<ArgumentOutOfRangeException>(() => g.DrawLine(PdfPen.Black(), double.NaN, 0, 1, 1));
        Assert.Contains("Look for the value among the positions and sizes the call was given; for a layout document, among its page size, font sizes, margins, indents, spacing and widths.", thrown.Message);
    }

    [Fact]
    public static void AnElementOfAnotherDocumentSaysHowToMakeOneForThisDocument()
    {
        var element = OnePage().Structure.Root.AddChild("P");
        Refused<ArgumentException>("element", () => OnePage().Pages[0].Graphics.BeginMarkedContent(element),
            "for example with Page.Document.Structure.Root.AddChild(\"P\"), and draw for that.");
    }

    [Fact]
    public static void DrawingWithAClosedGraphicsSaysWhereANewOneComesFrom()
    {
        var doc = OnePage();
        var g = doc.Pages[0].Graphics;
        g.Dispose();
        var thrown = Assert.Throws<ObjectDisposedException>(() => g.Save());
        Assert.Equal(nameof(PdfGraphics), thrown.ObjectName);
        Assert.Contains("PdfPage.Graphics or CreateGraphics", thrown.Message);
        doc.Pages[0].Graphics.Save();   // what to do
    }

    [Theory]
    [InlineData("#FFF", "'#FFF' is not a color.")]
    [InlineData("", "'' is not a color.")]
    [InlineData("#GGGGGG", "'#GGGGGG' is not a color.")]
    [InlineData("#-1-1-1", "'#-1-1-1' is not a color.")]
    [InlineData("+1+1+1", "'+1+1+1' is not a color.")]
    [InlineData(" 12345", "' 12345' is not a color.")]
    [InlineData("12345 ", "'12345 ' is not a color.")]
    [InlineData("1234 5", "'1234 5' is not a color.")]
    [InlineData("#1 2 3 ", "'#1 2 3 ' is not a color.")]
    [InlineData("12345\t", "'12345?' is not a color.")]
    [InlineData("1\u00002\u00003\u0000", "'1?2?3?' is not a color.")]
    [InlineData("12\u202834\u2029\n", "'12?34??' is not a color.")]
    [InlineData("##1A2B3C", "'##1A2B3C' is not a color.")]
    [InlineData("######1A2B3C", "'######1A2B3C' is not a color.")]
    [InlineData("1A2B3C#", "'1A2B3C#' is not a color.")]
    [InlineData("0x1234", "'0x1234' is not a color.")]
    [InlineData("\uFF11\uFF12\uFF13\uFF14\uFF15\uFF16", "'\uFF11\uFF12\uFF13\uFF14\uFF15\uFF16' is not a color.")]
    [InlineData("#0123456789012345678901234567890", "'#0123456789012345678...' is not a color.")]
    [InlineData("#012345678901234567\U0001F600zz", "'#012345678901234567...' is not a color.")]
    public static void TextThatIsNoColorIsShownWithWhatAColorLooksLike(string hex, string says)
    {
        var thrown = Refused<FormatException>(null, () => PdfColor.FromHex(hex), says, "six hexadecimal digits", "#1A2B3C");
        Assert.Null(thrown.InnerException);
    }

    [Fact]
    public static void WhatWasAColorStillIs()
    {
        foreach (string hex in new[] { "#1A2B3C", "1a2b3c" })
            Assert.Equal(PdfColor.FromRgb(0x1A, 0x2B, 0x3C), PdfColor.FromHex(hex));
    }

    [Fact]
    public static void NullWhereAnObjectIsNeededNamesTheArgument()
    {
        var doc = OnePage();
        var page = doc.Pages[0];
        var font = new PdfFont(PdfFontFamily.Helvetica.Regular, 10);
        Refused<ArgumentNullException>("url", () => page.AddLink(new PdfRect(0, 0, 1, 1), (string)null!));
        Assert.False(page.Dictionary.ContainsKey("Annots"));
        Refused<ArgumentNullException>("hex", () => PdfColor.FromHex(null!));
        Refused<ArgumentNullException>("face", () => new PdfFont(null!, 10));
        Refused<ArgumentNullException>("text", () => font.MeasureWidth(null!));
        Refused<ArgumentNullException>("text", () => page.Graphics.MeasureString(null!, font));
        Refused<ArgumentNullException>("font", () => page.Graphics.MeasureString("x", null!));
        Refused<ArgumentNullException>("text", () => PdfString.FromText(null!));
        Refused<ArgumentNullException>("data", () => PdfStream.Create(null!));
        Refused<ArgumentNullException>("dict", () => new PdfStream(null!, default));
        Refused<ArgumentNullException>("numbers", () => new PdfArray((double[])null!));
        Assert.Empty(PdfStream.Create(null!, compress: false).RawData.ToArray());   // accepted as before
    }

    // ---- fonts and images -----------------------------------------------------------------------

    [Fact]
    public static void AFaceIndexOutOfACollectionGivesTheRange()
    {
        byte[] collection = File.ReadAllBytes(Asset("DejaVuSubset.ttc"));
        Refused<ArgumentOutOfRangeException>("faceIndex", () => new TrueTypeFontFace(collection, 9), "The collection contains 2 fonts, so faceIndex is 0 to 1.");
    }

    [Fact]
    public static void AFontStreamAtItsEndSaysSo()
    {
        var stream = new MemoryStream(File.ReadAllBytes(Asset("DejaVuSans.ttf")));
        stream.Position = stream.Length;
        Refused<PdfNotSupportedException>(null, () => new PdfFontCollection().AddStream(stream, "Body"), "The stream 'Body' holds nothing from where it stands, at or beyond its end.", "Set Position to 0");
        stream.Position = 0;
        new PdfFontCollection().AddStream(stream);
    }

    [Theory]
    [InlineData("GIF89a", "it begins as a GIF image does")]
    [InlineData("BM123456", "it begins as a BMP image does")]
    [InlineData("II*\0rest", "it begins as a TIFF image does")]
    [InlineData("MM\0*rest", "it begins as a TIFF image does")]
    [InlineData("RIFF1234WEBP", "it begins as a WebP image does")]
    [InlineData("%PDF-1.7", "it begins as a PDF file does")]
    [InlineData("\u001F\u008B\b\0", "it begins as a file packed with gzip does. A packed SVG picture (.svgz) has to be unpacked first.")]
    [InlineData("<html><p>a</p></html>", "If it is an image, convert it to PNG or JPEG.")]
    [InlineData("hello", "If it is an image, convert it to PNG or JPEG.")]
    public static void WhatIsNoImageSaysWhatItLooksLike(string start, string says)
    {
        Refused<PdfNotSupportedException>(null, () => PdfImage.FromBytes(Encoding.Latin1.GetBytes(start)), "not a JPEG, PNG or SVG image", says);
    }

    [Fact]
    public static void OnlyAnImageStreamThatStandsBehindItsDataIsToldOfPosition()
    {
        const string Nothing = "There is no image to load: the data is empty.";
        var stream = new MemoryStream(new byte[10]) { Position = 10 };
        Assert.Equal(Nothing + " The stream holds nothing from where it stands, so set Position to 0 before the call.",
            Assert.Throws<PdfNotSupportedException>(() => PdfImage.FromStream(stream)).Message);
        Assert.Equal(Nothing, Assert.Throws<PdfNotSupportedException>(() => PdfImage.FromStream(new MemoryStream())).Message);
        Assert.Equal(Nothing, Assert.Throws<PdfNotSupportedException>(() => PdfImage.FromBytes([])).Message);
        string empty = Path.GetTempFileName();
        try { Assert.Equal(Nothing, Assert.Throws<PdfNotSupportedException>(() => PdfImage.FromFile(empty)).Message); }
        finally { File.Delete(empty); }
    }

    [Theory]
    [InlineData(new byte[] { 0x89 }, "byte")]
    [InlineData(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, "4 bytes")]
    [InlineData(new byte[] { 0x89, 0x50, 0x4E, 0x47, 13, 10, 26, 10 }, "8 bytes")]
    [InlineData(new byte[] { 0xFF, 0xD8 }, "2 bytes")]
    [InlineData(new byte[] { 0xFF, 0xD8, 0xFF }, "3 bytes")]
    public static void AnImageCutOffInItsSignatureSaysThatTheDataEnds(byte[] data, string after)
    {
        Assert.Equal($"This is not a whole JPEG or PNG image: the data ends after its first {after}.",
            Assert.Throws<PdfNotSupportedException>(() => PdfImage.FromBytes(data)).Message);
    }

    // ---- forms ----------------------------------------------------------------------------------

    private static PdfForm Form() => PdfDocument.Open(Asset("form.pdf")).Form;

    [Fact]
    public static void AFieldThatIsNotThereListsTheFieldsThatAre()
    {
        Refused<KeyNotFoundException>(null, () => _ = Form()["nmae"], "no field named 'nmae'", "Its fields are: 'name', ", "'color'", "FindField gives null");
    }

    [Fact]
    public static void WhatAFieldCannotBeGivenSaysWhatItCan()
    {
        var form = Form();
        Refused<ArgumentNullException>("value", () => form["name"].SetValue(null!), "Give an empty string", "SetChecked(false)");
        Refused<InvalidOperationException>(null, () => form["name"].SetChecked(true), "'name' is not a check box: it is of the type PdfFieldType.Text.", "with SetValue");
        Refused<ArgumentException>("value", () => form["color"].SetValue("purple"), "Field 'color' has no state 'purple'. Available: red, blue.");
        var turned = PdfDocument.Open(Asset("form.pdf"));
        turned.Form["name"].SetValue("سلام");
        Refused<PdfNotSupportedException>(null, () => turned.Form.Flatten(), "To keep these fields, do not call Flatten, or change what stands in the way. Nothing has been changed.");
        var other = GuideExceptionTests.OtherFields();
        Refused<InvalidOperationException>(null, () => other["button"].SetValue("x"), "'button' cannot be given a value", "PdfFieldType.PushButton, which SetValue cannot set.", "check boxes and radio groups");
        var refused = Refused<InvalidOperationException>(null, () => other["button"].SetChecked(true), "PdfFieldType.PushButton");
        Assert.DoesNotContain("SetValue", refused.Message);
    }

    [Fact]
    public static void NamesAndStatesOfAFileAreShownCutAndWithoutCharactersThatBreakTheLine()
    {
        const string Name = "na\u001b[2J\r\n\u0085\u2028mé 漢";
        var doc = PdfDocument.Open(Asset("form.pdf"));
        var fields = doc.Catalog.GetDict("AcroForm")!.GetArray("Fields")!.Items.Select(item => (PdfDictionary)item.Resolve()).ToList();
        fields.Single(f => ((PdfString)f.Get("T")!).ToText() == "name")["T"] = PdfString.FromText(Name);
        var box = fields.Single(f => ((PdfString)f.Get("T")!).ToText() == "agree");
        var normal = box.GetDict("AP")!.GetDict("N")!;
        var on = normal["Yes"]!;
        normal.Remove("Yes");
        normal["On\n" + new string('x', 80)] = on;
        var form = PdfDocument.Open(doc.ToArray()).Form;

        var unknown = Refused<KeyNotFoundException>(null, () => _ = form["zz"], "'na?[2J????mé 漢'");
        var state = Refused<ArgumentException>("value", () => form["agree"].SetValue("no\tpe"), "has no state 'no?pe'. Available: On?" + new string('x', 57) + "....");
        var kind = Refused<InvalidOperationException>(null, () => form[Name].SetChecked(true), "Field 'na?[2J????mé 漢' is not a check box");
        foreach (var thrown in new Exception[] { unknown, state, kind })
            Assert.DoesNotContain(thrown.Message, c => char.IsControl(c) && c is not ('\r' or '\n') || c == '\u2028');
    }

    // ---- layout ---------------------------------------------------------------------------------

    public static TheoryData<string, string> NullsOfALayout => new()
    {
        { "Paragraph", "text" }, { "AddParagraph", "text" }, { "AddText", "text" }, { "AddBold", "text" }, { "AddItalic", "text" },
        { "AddHeading", "text" }, { "AddBullet", "text" }, { "AddNumbered", "text" }, { "AddLink", "text" }, { "AddInternalLink", "text" },
        { "AddImage", "image" }, { "ImageBlock", "image" }, { "Pen", "Pen" }, { "Paragraph.TextStyle", "TextStyle" }, { "Row.TextStyle", "TextStyle" },
        { "Table.TextStyle", "TextStyle" }, { "Document.PageSetup", "PageSetup" }, { "Document.Font", "value" },
        { "Cell.TextStyle", "TextStyle" }, { "Frame.TextStyle", "TextStyle" }, { "AddCell", "text" }, { "AddRow", "cells" }, { "AddHeaderRow", "cells" },
    };

    [Theory]
    [MemberData(nameof(NullsOfALayout))]
    public static void ANullInALayoutDocumentIsRefusedByTheCallThatGivesIt(string call, string parameter)
    {
        var section = new Document().AddSection();
        var table = section.AddTable();
        table.AddColumn();
        var paragraph = new Paragraph();
        int before = section.Blocks.Count;
        Action give = call switch
        {
            "Paragraph" => () => new Paragraph((string)null!),
            "AddParagraph" => () => section.AddParagraph(null!),
            "AddText" => () => paragraph.AddText(null!),
            "AddBold" => () => paragraph.AddBold(null!),
            "AddItalic" => () => paragraph.AddItalic(null!),
            "AddHeading" => () => section.AddHeading(null!),
            "AddBullet" => () => section.AddBullet(null!),
            "AddNumbered" => () => section.AddNumbered(1, null!),
            "AddLink" => () => paragraph.AddLink(null!, "https://example.com"),
            "AddInternalLink" => () => paragraph.AddInternalLink(null!, "b"),
            "AddImage" => () => section.AddImage(null!),
            "ImageBlock" => () => new ImageBlock(null!),
            "Pen" => () => new HorizontalLine().Pen = null!,
            "Paragraph.TextStyle" => () => paragraph.TextStyle = null!,
            "Table.TextStyle" => () => table.TextStyle = null!,
            "Document.PageSetup" => () => new Document().PageSetup = null!,
            "Document.Font" => () => new Document().Font = null!,
            "Row.TextStyle" => () => new TableRow().TextStyle = null!,
            "Cell.TextStyle" => () => new TableCell().TextStyle = null!,
            "Frame.TextStyle" => () => new TextFrame().TextStyle = null!,
            "AddCell" => () => table.AddRow().AddCell(null!),
            "AddRow" => () => table.AddRow((string[])null!),
            _ => () => table.AddHeaderRow((string[])null!),
        };
        Refused<ArgumentNullException>(parameter, give);
        Assert.Equal(before, section.Blocks.Count);
    }

    /// <summary>
    /// Every property of the layout model that can be set and does not say that it may be null. One that is added later is
    /// tried too: null is refused where it is given, and not by a NullReferenceException when the document is saved.
    /// </summary>
    [Fact]
    public static void NoPropertyOfTheLayoutTakesANullThatItDoesNotSayItTakes()
    {
        var nullability = new System.Reflection.NullabilityInfoContext();
        object[] made = [new Document(), new Section(), new PageSetup(), new Paragraph(), new HorizontalLine(), new Spacer(1), new ImageBlock(PdfImage.FromFile(Asset("logo.png"))), new TableOfContents(),
            new TextFrame(), new Table(), new TableColumn(), new TableRow(), new TableCell(), new Borders(), new TextStyle(), new Document().Styles.Add("s"), new Table<string>(System.Globalization.CultureInfo.InvariantCulture)];
        var tried = new List<string>();
        foreach (object of in made)
            foreach (var property in of.GetType().GetProperties().Where(p => p.SetMethod is { IsPublic: true } && !p.PropertyType.IsValueType && p.GetIndexParameters().Length == 0))
            {
                if (nullability.Create(property).WriteState == System.Reflection.NullabilityState.Nullable) continue;
                tried.Add(property.DeclaringType!.Name + "." + property.Name);
                var thrown = Assert.Throws<System.Reflection.TargetInvocationException>(() => property.SetValue(of, null));
                Assert.IsType<ArgumentNullException>(thrown.InnerException);
            }
        Assert.Contains("Document.PageSetup", tried);
        Assert.Contains("Table.TextStyle", tried);
    }

    [Fact]
    public static void ANullAmongTheTextsOfARowIsNamedAndNoRowIsAdded()
    {
        var table = new Document().AddSection().AddTable();
        Refused<ArgumentNullException>("cells", () => table.AddRow("a", null!), "cells[1] is null. Give an empty string for an empty cell.");
        Refused<ArgumentNullException>("cells", () => table.AddHeaderRow(null!, "b"), "cells[0] is null");
        Assert.Empty(table.Rows);
        Assert.Equal(0, table.HeaderRowCount);
    }

    [Fact]
    public static void ARowWithAnExactHeightThatDoesNotFitSaysWhatToChange()
    {
        var doc = new Document();
        var table = doc.AddSection().AddTable();
        table.AddColumn();
        table.AddRow("a").Height = 2000;
        doc.Render();
        Assert.Contains(doc.Warnings, w => w.Message.EndsWith("Give the row a smaller Height, or a MinHeight instead.", StringComparison.Ordinal));
    }

    [Fact]
    public static void JoinedRowsWithoutRoomSayWhatToChange()
    {
        var doc = new Document();
        var table = doc.AddSection().AddTable();
        table.AddColumn();
        table.AddColumn();
        var first = table.AddRow();
        first.AddCell("joined", rowSpan: 2);
        first.AddCell("x").TextStyle.FontSize = 900;
        table.AddRow("y");
        doc.Render();
        Assert.Contains(doc.Warnings, w => w.Message.Contains("is joined to other rows") && w.Message.EndsWith("Give the page more room, or put less into the row.", StringComparison.Ordinal));
    }
}
