using System.Buffers.Binary;
using System.Text;
using System.Xml.Linq;
using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// NUXPDF-191. Saving as PDF/A. Whether a file meets the standard is for veraPDF to say, which CI has look at the samples
/// (tests/validation/verapdf-pdfa-baseline.json). These tests hold what NuxPdf adds, what it refuses, and what it says then.
/// </summary>
public static class PdfATests
{
    private static readonly PdfFont Arimo = new(PdfFontFamily.Arimo.Regular, 12);
    private static readonly XNamespace Id = "http://www.aiim.org/pdfa/ns/id/";

    private static PdfDocument Made(Action<PdfDocument>? then = null, PdfALevel level = PdfALevel.A2u)
    {
        var pdf = new PdfDocument { PdfA = level };
        pdf.AddPage().Graphics.DrawString("To be kept", Arimo, PdfColor.Black, 40, 40);
        then?.Invoke(pdf);
        return pdf;
    }

    /// <summary>The message a save is refused with. Nothing may have been written by then.</summary>
    private static string Refused(PdfDocument pdf)
    {
        using var stream = new MemoryStream();
        var e = Assert.Throws<InvalidOperationException>(() => pdf.Save(stream));
        Equal(0L, stream.Length, "bytes written before the refusal");
        return e.Message;
    }

    /// <summary>The one thing that is in the way.</summary>
    private static string OnlyObstacle(PdfDocument pdf)
    {
        string message = Refused(pdf);
        const string start = "The document cannot be saved as PDF/A-2u, and nothing was saved. This is in the way:\n1. ";
        Assert.StartsWith(start, message);
        Assert.DoesNotContain("\n", message[start.Length..]);
        return message[start.Length..];
    }

    private static XDocument Xmp(PdfDocument pdf) => XDocument.Parse(Encoding.UTF8.GetString(((PdfStream)pdf.Catalog.Get("Metadata")!).Decode()));

    [Theory]
    [InlineData(PdfALevel.A2u, "2")]
    [InlineData(PdfALevel.A3u, "3")]
    public static void TheFileSaysWhatItIsAndDescribesItsColors(PdfALevel level, string part)
    {
        var saved = RoundTrip(Made(level: level));
        Equal(part, Xmp(saved).Descendants(Id + "part").Single().Value);
        Equal("U", Xmp(saved).Descendants(Id + "conformance").Single().Value);
        var intent = (PdfDictionary)saved.Catalog.GetArray("OutputIntents")!.Items.Single().Resolve();
        Equal("GTS_PDFA1", intent.GetName("S"));
        var profile = (PdfStream)intent.Get("DestOutputProfile")!;
        Equal(3, ((PdfNumber)profile.Dictionary.Get("N")!).Value, "colors of the profile");
        True(profile.Decode().AsSpan().SequenceEqual(SrgbProfile.Make()), "the profile is the one of NuxPdf");
    }

    [Fact]
    public static void TheProfileHasThePublishedNumbersOfSrgb()
    {
        byte[] profile = SrgbProfile.Make();
        Equal(profile.Length, BinaryPrimitives.ReadInt32BigEndian(profile), "the length it says");
        Equal("mntrRGB XYZ ", Encoding.ASCII.GetString(profile, 12, 12));
        Equal("acsp", Encoding.ASCII.GetString(profile, 36, 4));
        var tags = Enumerable.Range(0, BinaryPrimitives.ReadInt32BigEndian(profile.AsSpan(128))).ToDictionary(
            i => Encoding.ASCII.GetString(profile, 132 + 12 * i, 4),
            i => profile.AsSpan(BinaryPrimitives.ReadInt32BigEndian(profile.AsSpan(136 + 12 * i)), BinaryPrimitives.ReadInt32BigEndian(profile.AsSpan(140 + 12 * i))).ToArray());
        // By the W3C (CSS Color 4) the matrix of sRGB for the white point D50, which is 0.0002 bluer there than in an ICC profile.
        double[] Xyz(string tag) => [.. Enumerable.Range(0, 3).Select(i => BinaryPrimitives.ReadInt32BigEndian(tags[tag].AsSpan(8 + 4 * i)) / 65536.0)];
        foreach (var (tag, x, y, z) in new[] { ("rXYZ", 0.436066, 0.222493, 0.013924), ("gXYZ", 0.385151, 0.716887, 0.097081), ("bXYZ", 0.143078, 0.060617, 0.714099), ("wtpt", 0.964203, 1, 0.824905) })
            foreach (var (expected, actual) in new[] { x, y, z }.Zip(Xyz(tag))) True(Math.Abs(expected - actual) < 0.0002, $"{tag}: {actual} and not {expected}");
        // Half of what a screen can be set to is 21.4 % of the light.
        int Curve(int at) => BinaryPrimitives.ReadUInt16BigEndian(tags["rTRC"].AsSpan(12 + 2 * at));
        Equal((0, 0.2140, 65535), (Curve(0), Math.Round((Curve(127) + Curve(128)) / 2 / 65535.0, 4), Curve(255)));
        Equal((199, 458), (Curve(10), Curve(20)), "the straight part near black, and the start of the curve");
        True(tags["rTRC"].AsSpan().SequenceEqual(tags["gTRC"]) && tags["rTRC"].AsSpan().SequenceEqual(tags["bTRC"]), "one curve for all");
    }

    [Fact]
    public static void SetBackToNoneTheDocumentIsAsItWas()
    {
        var pdf = Made(p => { p.Reproducible = true; p.Pages[0].AddLink(new PdfRect(10, 10, 50, 50), "https://example.org/"); });
        pdf.PdfA = PdfALevel.None;
        byte[] plain = pdf.ToArray();
        Assert.DoesNotContain("pdfaid", Encoding.Latin1.GetString(plain));
        pdf.PdfA = PdfALevel.A3u;
        byte[] kept = pdf.ToArray();
        True(kept.AsSpan().SequenceEqual(pdf.ToArray()), "the same bytes on every save");
        True(!kept.AsSpan().SequenceEqual(plain), "another file");
        pdf.PdfA = PdfALevel.None;
        True(plain.AsSpan().SequenceEqual(pdf.ToArray()), "nothing is left of PDF/A");
    }

    [Fact]
    public static void ALinkIsMarkedAsPrintedInTheFileAlone()
    {
        var pdf = Made(p => p.Pages[0].AddLink(new PdfRect(10, 10, 50, 50), "https://example.org/"));
        static PdfObject? Flags(PdfDocument of) => ((PdfDictionary)of.Pages[0].Dictionary.GetArray("Annots")!.Items.Single().Resolve()).Get("F");
        Equal(4, ((PdfNumber)Flags(RoundTrip(pdf))!).Value);
        True(Flags(pdf) is null, "the document keeps its link as it was");
    }

    [Fact]
    public static void AFlowingDocumentHandsItOnAndEverythingItCanHoldIsAllowed()
    {
        var doc = new Document { Title = "Report", Author = "A", PdfA = PdfALevel.A3u };
        var section = doc.AddSection();
        section.Footer.AddParagraph("Page ").AddPageNumber().AddText(" of ").AddPageCount();
        section.AddHeading("Report");
        section.AddParagraph("See ").AddLink("example.org", "https://example.org/").AddText(" for more.").AddFootnote("A note.");
        section.AddBullet("One");
        section.AddImage(PdfImage.FromFile(Asset("logo.png")), 90).AltText = "Logo";
        section.AddImage(PdfImage.FromFile(Asset("photo.jpg")), 90).AltText = "Photo";
        section.AddQrCode("https://example.org/", 80).AltText = "The address";
        section.AddBarChart("Sales", new[] { 3, 5, 4 }, n => "Month " + n, n => n).AddLine("Before", n => n - 1).AddTarget("Goal", 4);
        section.AddLineChart("Visits", new[] { 3, 5, 4 }, n => "Week " + n, n => n).Filled = true;
        section.AddPieChart("Shares", new[] { 3, 5, 4 }, n => "Part " + n, n => n).Ring = true;
        section.AddWaterfallChart("Cash", new[] { 5, 3, -4 }, n => "Step " + n, n => n);
        section.AddGanttChart("Plan", new[] { 3, 5, 9 }, n => "Task " + n, n => new DateOnly(2027, 1, n), n => n == 9 ? null : new DateOnly(2027, 1, 2 * n), n => n == 5).Today = new DateTime(2027, 1, 7);
        section.AddHeatMap("Visitors", Enumerable.Range(0, 9), n => "Column " + n % 3, n => "Row " + n / 3, n => n == 4 ? null : n - 3);
        section.AddProgressBar(5, 4);
        var table = section.AddTable();
        table.AddColumn();
        table.AddHeaderRow("Item");
        table.AddRow("Bell");
        section.AddTextField("name", "Name").Value = "Ann";
        section.AddCheckBox("agreed", "Agreed").IsChecked = true;
        section.AddDropDown("country", ["France", "Ireland"], "Country").Value = "Ireland";
        section.AddRadioButton("kind", "single", "Single");
        var pdf = doc.Render();
        Equal(PdfALevel.A3u, pdf.PdfA);
        Equal("3", Xmp(RoundTrip(pdf)).Descendants(Id + "part").Single().Value);
        // Its field is filled and made part of the page afterwards.
        pdf.Form!["name"].SetValue("Joe");
        Equal("Joe", RoundTrip(pdf).Form!["name"].Value);
        pdf.Form.Flatten();
        Equal("3", Xmp(RoundTrip(pdf)).Descendants(Id + "part").Single().Value);
    }

    [Fact]
    public static void WhatIsDrawnWithoutLowLevelObjectsIsAllowed()
    {
        var pdf = Made(p =>
        {
            p.Language = "en-US";
            p.PrintScaling = false;
            var g = p.Pages[0].Graphics;
            g.SetOpacity(0.5);
            g.DrawImage(PdfImage.FromFile(Asset("i-rgba8-33x17.png")), 10, 10, 50);
            g.DrawChart(Chart.Bar("Sales", new[] { 1, 2 }, i => i, i => i), 50, 300, 300, 200);
            var second = p.AddPage();
            p.Pages[0].AddLink(new PdfRect(10, 10, 50, 50), second);
            p.Outline.Add("Second", second);
            p.Pages[0].AddField(new PdfRect(100, 600, 200, 20), new TextField("reference"));
            var part = p.Structure.Root.AddChild("P");
            second.Graphics.BeginMarkedContent(part);
            second.Graphics.DrawString("Tagged", Arimo, PdfColor.Black, 40, 40);
            second.Graphics.EndMarkedContent();
        });
        RoundTrip(pdf);
    }

    [Fact]
    public static void DocumentsMadeHereCanBePutTogether()
    {
        PdfDocument a = Made(), b = Made();
        var merged = PdfDocument.Merge(a, b);
        merged.PdfA = PdfALevel.A2u;
        merged.AddPage().Graphics.DrawPage(a.Pages[0], 50, 50, 300, 400);
        Equal(3, RoundTrip(merged).Pages.Count);
    }

    // ---- what is in the way ----

    [Fact]
    public static void EachObstacleIsNamedWithItsPageAndWhatToDo()
    {
        var standard = new PdfFont(PdfFontFace.Helvetica, 12);
        void SecondPage(PdfDocument pdf, Action<PdfGraphics> draw) => draw(pdf.AddPage().Graphics);
        void Is(string expected, Action<PdfDocument> then) => Equal(expected, OnlyObstacle(Made(then)));

        Is("Page 2 has text in Helvetica, a standard font, which is not in the file. Use PdfFontFamily.Arimo, whose letters are as wide, or a font of your own.",
            p => { SecondPage(p, g => g.DrawString("a", standard, PdfColor.Black, 1, 20)); SecondPage(p, g => g.DrawString("b", standard, PdfColor.Black, 1, 20)); });
        Is("Page 2 has text in Times-Italic, a standard font, which is not in the file. Use PdfFontFamily.Tinos, whose letters are as wide, or a font of your own.",
            p => SecondPage(p, g => g.DrawString("a", new PdfFont(PdfFontFace.TimesItalic, 12), PdfColor.Black, 1, 20)));
        Is("Page 2 has text in Courier, a standard font, which is not in the file. Use PdfFontFamily.Cousine, whose letters are as wide, or a font of your own.",
            p => SecondPage(p, g => g.DrawString("a", new PdfFont(PdfFontFace.Courier, 12), PdfColor.Black, 1, 20)));
        Is("Page 2 has a character that its font lacks (Arimo-Regular). Use a font that has it. PdfDocument.Warnings (of what Render() gives, for a Document) names the character.",
            p => SecondPage(p, g => g.DrawString("\u4E2D", Arimo, PdfColor.Black, 1, 20)));
        Is("Page 2 has a JPEG picture in CMYK, the colors of a printing press. NuxPdf writes PDF/A with the colors of a screen. Save the picture as RGB.",
            p => { for (int i = 0; i < 2; i++) SecondPage(p, g => g.DrawImage(PdfImage.FromBytes(HostileFiles.Jpeg(64, 48, 4, 4000)), 1, 1, 50)); });
        Is("The document has a name of more than 127 bytes, such as the name of a font or of a tag: \"" + new string('é', 30) + "...\". Make it shorter.",
            p => SecondPage(p, g => { g.BeginMarkedContent(p.Structure.Root.AddChild(new string('é', 64))); g.DrawString("a", Arimo, PdfColor.Black, 1, 20); g.EndMarkedContent(); }));
        Is("Page 2 is 2 by 100 points. Give it a size of 3 to 14,400 points each way.", p => p.AddPage(new PageSize(2, 100)));
        Is("Page 2 is 100 by 14400.5 points. Give it a size of 3 to 14,400 points each way.", p => p.AddPage(new PageSize(100, 14400.5)));
        Is("Page 2 has 26 calls of Graphics.Save() in one another. Call Restore() before the next: at most 25 are possible.",
            p => SecondPage(p, g => { for (int i = 0; i < 26; i++) g.Save(); }));
        Is("Page 2 has a line of text of 16,001 characters. Divide it: at most 16,000 are possible in one line.",
            p => SecondPage(p, g => g.DrawString(new string('a', 16001), Arimo, PdfColor.Black, 1, 20)));
        Is("The document has a text of 32,770 bytes (/Title), such as a title, a description, the address of a link or the value of a field. Make it shorter: at most 32,767 are possible.",
            p => p.Info.Title = new string('\u4E2D', 16384));
        Is("Page 1 has a text of 32,768 bytes (/URI), such as a title, a description, the address of a link or the value of a field. Make it shorter: at most 32,767 are possible.",
            p => p.Pages[0].AddLink(new PdfRect(1, 1, 9, 9), "https://example.org/" + new string('a', 32748)));
        // It is in three places of the file.
        string attached = Refused(Made(p => p.AttachFile(new string('n', 40000), []), PdfALevel.A3u));
        Assert.Contains("This is in the way:\n1. The document has a text of 40,000 bytes (/", attached);
        Is("The document is protected with a password, which PDF/A does not allow. Leave out Security.Encrypt.", p => p.Security.Encrypt("a", "b"));
        Is("A low-level object of the document was asked for, with Catalog, Trailer, a Dictionary or the Attributes of a tag for one, and NuxPdf does not check what a program changes there. Make the document without them.",
            p => p.Catalog.Set("Requirements", 1L));
    }

    [Fact]
    public static void WhatIsJustWithinTheLimitsIsAllowed()
    {
        RoundTrip(Made(p =>
        {
            p.AddPage(new PageSize(3, 14400));
            var g = p.AddPage().Graphics;
            for (int i = 0; i < 40; i++) { g.Save(); g.Restore(); }
            for (int i = 0; i < 25; i++) g.Save();
            g.DrawString(new string('a', 16000), Arimo, PdfColor.Black, 1, 20);
            p.Info.Title = new string('a', 32767);
        }));
    }

    [Fact]
    public static void WhatAPageDrawnOrImportedHasCounts()
    {
        var deep = Made(p => { for (int i = 0; i < 20; i++) p.Pages[0].Graphics.Save(); });
        Assert.StartsWith("Page 2 has 26 calls", OnlyObstacle(Made(p =>
        {
            var g = p.AddPage().Graphics;
            for (int i = 0; i < 6; i++) g.Save();
            g.DrawPage(deep.Pages[0], 0, 0, 100, 100);
        })));
        var tooDeep = Made(p => { for (int i = 0; i < 27; i++) p.Pages[0].Graphics.Save(); });
        Assert.StartsWith("Page 2 has 27 calls", OnlyObstacle(Made(p => p.ImportPages(tooDeep))));
        var lacks = Made(p => p.Pages[0].Graphics.DrawString("\u4E2D", Arimo, PdfColor.Black, 1, 20));
        Assert.StartsWith("Page 1 has a character", OnlyObstacle(lacks));
        Assert.StartsWith("Page 2 has a character", OnlyObstacle(Made(p => p.AddPage().Graphics.DrawPage(lacks.Pages[0], 0, 0, 100, 100))));
        lacks.AddPage();
        lacks.RemovePage(0);
        RoundTrip(lacks);
    }

    [Fact]
    public static void WhatCameOutOfAFileIsRefusedAndThePageNamed()
    {
        // What else is wrong with it is not looked for.
        byte[] file = Made(p => p.Pages[0].Graphics.DrawString("a", new PdfFont(PdfFontFace.Helvetica, 12), PdfColor.Black, 1, 20), PdfALevel.None).ToArray();
        var opened = PdfDocument.Open(file);
        opened.PdfA = PdfALevel.A2u;
        Equal("The document was opened from a file. NuxPdf saves as PDF/A only what it made itself, as it does not check what is in a file. Save it with PdfA left at PdfALevel.None.", OnlyObstacle(opened));
        Assert.StartsWith("Page 2 was imported from a document that was opened from a file, or from one whose low-level objects were asked for.", OnlyObstacle(Made(p => p.ImportPages(PdfDocument.Open(file)))));
        Assert.StartsWith("A page was drawn on a page of this document, with DrawPage, that came from a document that was opened from a file, or", OnlyObstacle(Made(p => p.AddPage().Graphics.DrawPage(PdfDocument.Open(file).Pages[0], 0, 0, 100, 100))));
        // The page named is one that came out of the file, and not one of a document made here.
        Assert.StartsWith("Page 3 was imported", OnlyObstacle(Made(p => { p.ImportPages(Made()); p.ImportPages(PdfDocument.Open(file)); })));
        // Its form fields, its layers and the like came with it, and need not go with it.
        Equal("Pages were imported and removed again that came from a document that was opened from a file, or from one whose low-level objects were asked for. NuxPdf does not check what is in them. What came with them can still be in the document. Make it without importing them.",
            OnlyObstacle(Made(p => { p.ImportPages(PdfDocument.Open(file)); p.RemovePage(1); })));
        string both = Refused(Made(p => { p.ImportPages(PdfDocument.Open(file)); p.Pages[0].Graphics.DrawPage(PdfDocument.Open(file).Pages[0], 0, 0, 100, 100); }));
        Assert.Contains("1. Page 2 was imported from", both);
        Assert.Contains("2. A page was drawn on", both);
        // By way of a document that was made here.
        var between = Made(p => p.ImportPages(PdfDocument.Open(file)));
        Assert.StartsWith("Page 2 was imported", OnlyObstacle(Made(p => p.ImportPages(between))));
        var changed = Made();
        _ = changed.Pages[0].Dictionary;
        Assert.StartsWith("Page 2 was imported", OnlyObstacle(Made(p => p.ImportPages(changed))));
    }

    [Fact]
    public static void AFieldThatCannotShowItsValueIsRefused()
    {
        var pdf = Made(p => p.Pages[0].AddField(new PdfRect(100, 600, 200, 20), new TextField("name")));
        pdf.Form!["name"].SetValue("\u4E2D");
        Equal("The document has a form field with a value that could not be drawn, and leaves that to the viewer. PdfDocument.Warnings (of what Render() gives, for a Document) names the field and says why.", OnlyObstacle(pdf));
        pdf.Form["name"].SetValue("Ann");
        RoundTrip(pdf);
    }

    /// <summary>NUXPDF-194 with this: a character may come from a fallback font, and one that no font has as an outline is in the way.</summary>
    [Fact]
    public static void ACharacterOfAFallbackFontIsAllowed()
    {
        const string Check = "\u2713", Kanji = "\u5C71";
        byte[] dejaVu = File.ReadAllBytes(Asset("DejaVuSans.ttf"));
        var checks = PdfFontFace.FromBytes(TestFonts.WithCharacters(dejaVu, "Test Checks", Check));
        var color = PdfFontFace.FromBytes(TestFonts.WithEmptyGlyphs(dejaVu, "Test Color", Kanji + Check, Kanji + Check, "COLR"));
        PdfDocument With(string text, params PdfFontFace[] others) =>
            Made(p => p.AddPage().Graphics.DrawString("a " + text, others.Length == 0 ? Arimo : Arimo.WithFallback(others), PdfColor.Black, 1, 20));
        RoundTrip(With(Check, checks));
        RoundTrip(With(Check, color, checks));
        foreach (var lacks in new[] { With(Check), With(Kanji, checks), With(Check, color), With(Kanji, color, checks) })
            Assert.StartsWith("Page 2 has a character that its font lacks (Arimo-Regular).", OnlyObstacle(lacks));

        Document Laid(string text) { var doc = new Document { PdfA = PdfALevel.A2u, Font = PdfFontFamily.Arimo.WithFallback(new PdfFontFamily(color), new PdfFontFamily(checks)) }; doc.AddSection().AddParagraph("a " + text); return doc; }
        RoundTrip(Laid(Check).Render());
        Assert.StartsWith("Page 1 has a character that its font lacks", OnlyObstacle(Laid(Kanji).Render()));
    }

    /// <summary>NUXPDF-193 and 195 with this: notes in the text, in cells and in a header row, and sums carried from page to page.</summary>
    [Theory]
    [InlineData(PdfALevel.A2u, true)]
    [InlineData(PdfALevel.A3u, true)]
    [InlineData(PdfALevel.A3u, false)]
    public static void CarriedRowsAndFootnotesInOneDocumentAreAllowed(PdfALevel level, bool tagged)
    {
        var checks = new PdfFontFamily(PdfFontFace.FromBytes(File.ReadAllBytes(Asset("DejaVuSans.ttf"))));
        var doc = new Document { Title = "Ledger", Language = "en", PdfA = level, Tagged = tagged, Font = PdfFontFamily.Arimo.WithFallback(checks) };
        var section = doc.AddSection();
        section.AddHeading("Ledger").AddFootnote("A note of a heading, with \u2713 from another font.");
        section.AddParagraph("All sums").AddFootnote(new Paragraph("See ").AddLink("the rules", "https://example.org/")).AddText(" are made up.");
        var table = section.AddTable();
        table.AddColumn();
        table.AddColumn(100, TextAlignment.Right);
        table.AddHeaderRow("Text").AddCell().AddParagraph("Amount").AddFootnote("On every page.");
        var carried = table.AddCarriedForwardRow("Carried forward \u2713");
        carried.AddCell().AddParagraph().AddCarriedValue();
        var brought = table.AddBroughtForwardRow("Brought forward");
        brought.AddCell().AddParagraph().AddCarriedValue();
        for (int i = 1; i <= 120; i++)
        {
            var row = table.AddRow("Payment");
            var amount = row.AddCell().AddParagraph("10.00");
            if (i % 17 == 0) amount.AddFootnote("Paid late.");
            else amount.AddText("\u2007", new TextStyle { Superscript = true });
            row.CarriedValues.Add(PdfWarningLog.Say($"{i * 10:N2}"));
        }
        var pdf = doc.Render();
        Assert.Empty(pdf.Warnings);
        var saved = RoundTrip(pdf);
        True(saved.Pages.Count > 2, "over several pages");
        Assert.Contains(PageContent.Of(saved.Pages[1]).Texts, text => text.Value.StartsWith("Brought", StringComparison.Ordinal));
        if (level == PdfALevel.A3u)
        {
            pdf.AttachFile("ledger.csv", "a;b"u8.ToArray(), "text/csv");
            RoundTrip(pdf);
        }
    }

    [Fact]
    public static void AttributesOfATagAreALowLevelObject()
    {
        void Tagged(PdfDocument pdf, Action<PdfStructureElement> then)
        {
            var tag = pdf.Structure.Root.AddChild("P");
            then(tag);
            var g = pdf.Pages[0].Graphics;
            g.BeginMarkedContent(tag);
            g.DrawString("a", Arimo, PdfColor.Black, 1, 20);
            g.EndMarkedContent();
        }
        const string LowLevel = "A low-level object of the document was asked for";
        Assert.StartsWith(LowLevel, OnlyObstacle(Made(p => Tagged(p, tag => tag.Attributes = new PdfDictionary()))));
        // There are none to hand out, and none are given.
        RoundTrip(Made(p => Tagged(p, tag => { _ = tag.Attributes; tag.Attributes = null; })));
    }

    [Fact]
    public static void AMergedDocumentIsPdfAWhereAllOfThemAre()
    {
        var both = PdfDocument.Merge(Made(), Made());
        Equal(PdfALevel.A2u, both.PdfA);
        RoundTrip(both);
        Equal(PdfALevel.A3u, PdfDocument.Merge(Made(level: PdfALevel.A3u)).PdfA);
        Equal(PdfALevel.None, PdfDocument.Merge(Made(), Made(level: PdfALevel.A3u)).PdfA);
        Equal(PdfALevel.None, PdfDocument.Merge(Made(), PdfDocument.Open(Made().ToArray())).PdfA);
        Equal(PdfALevel.None, PdfDocument.Merge().PdfA);
    }

    [Fact]
    public static void EverythingThatIsInTheWayIsNamedAtOnce()
    {
        var pdf = Made(p =>
        {
            p.Security.Encrypt("a", "b");
            p.Pages[0].Graphics.DrawString("a", new PdfFont(PdfFontFace.Helvetica, 12), PdfColor.Black, 1, 20);
            p.Pages[0].Graphics.DrawString("a", new PdfFont(PdfFontFace.HelveticaBold, 12), PdfColor.Black, 1, 20);
            p.AddPage(new PageSize(2, 100));
        });
        string message = Refused(pdf);
        Assert.StartsWith("The document cannot be saved as PDF/A-2u, and nothing was saved. 4 things are in the way, each named with the first page that has it:\n1. The document is protected", message);
        Assert.Contains("Page 1 has text in Helvetica,", message);
        Assert.Contains("Page 1 has text in Helvetica-Bold,", message);
        Assert.Contains("\n4. Page 2 is 2 by 100 points.", message);
        // Protected and out of a file as well.
        var opened = PdfDocument.Open(Made().ToArray());
        opened.PdfA = PdfALevel.A3u;
        opened.Security.Encrypt("a", "b");
        Assert.Contains("PDF/A-3u, and nothing was saved. 2 things are in the way", Refused(opened));

        var many = Made(p => { for (int i = 1; i <= 25; i++) p.AddPage(new PageSize(2, i + 0.5)); });
        message = Refused(many);
        Assert.Contains(" 25 things ", message);
        Assert.Contains("\n20. Page 21 ", message);
        Assert.DoesNotContain("\n21. ", message);
        Assert.EndsWith("\nThe other 5 are not listed.", message);
    }

    [Fact]
    public static async Task ARefusedSaveLeavesTheFileThatIsThereAndTheDocument()
    {
        string path = Path.Combine(Directory.CreateTempSubdirectory("nuxpdf-pdfa-").FullName, "kept.pdf");
        try
        {
            File.WriteAllText(path, "before");
            var pdf = Made(p => p.Pages[0].Graphics.DrawString("a", new PdfFont(PdfFontFace.Helvetica, 12), PdfColor.Black, 1, 20));
            Assert.Throws<InvalidOperationException>(() => pdf.Save(path));
            await Assert.ThrowsAsync<InvalidOperationException>(() => pdf.SaveAsync(path, TestContext.Current.CancellationToken));
            Equal("before", File.ReadAllText(path));
            pdf.PdfA = PdfALevel.None;
            True(RoundTrip(pdf).Catalog.GetArray("OutputIntents") is null, "nothing is left of the try");
        }
        finally { Directory.Delete(Path.GetDirectoryName(path)!, recursive: true); }
    }
}
