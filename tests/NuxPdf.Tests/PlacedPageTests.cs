using System.Text;
using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>NUXPDF-161. A page drawn on a page, <see cref="PdfGraphics.DrawPage(PdfPage, double, double, double, double)"/>: where it is, what comes along and what stays behind.</summary>
public static class PlacedPageTests
{
    private static readonly PdfFont Font = new(PdfFontFamily.Arimo.Regular, 12);

    /// <summary>A document with a page for each text, which stands at 20, 30.</summary>
    private static PdfDocument Pages(params string[] texts)
    {
        var pdf = new PdfDocument();
        foreach (string text in texts) pdf.AddPage(new PageSize(200, 100)).Graphics.DrawString(text, Font, PdfColor.Black, 20, 30);
        return pdf;
    }

    /// <summary>A file of one page of 200 by 100 points, with its content as the streams given: the entries of each and its data.</summary>
    private static byte[] Raw(string resources, params (string Entries, byte[] Data)[] streams) => RawPdf.Build("/Root 1 0 R",
        ["<</Type /Catalog /Pages 2 0 R>>", "<</Type /Pages /Count 1 /Kids [3 0 R]>>",
         $"<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 100] /Resources <<{resources}>> /Contents [{string.Concat(streams.Select((_, i) => $"{4 + i} 0 R "))}]>>",
         .. streams.Select(stream => RawPdf.Stream(stream.Entries, stream.Data))]);

    private static byte[] WithContent(params string[] contents) => Raw("/Font <</F1 <</Type /Font /Subtype /Type1 /BaseFont /Helvetica>>>>", [.. contents.Select(content => ("", Encoding.Latin1.GetBytes(content)))]);

    private static List<PdfStream> Forms(PdfPage page) => (page.Dictionary.GetDict("Resources")?.GetDict("XObject")?.Entries ?? []).Values
        .Select(value => value.Resolve()).OfType<PdfStream>().Where(stream => stream.Dictionary.GetName("Subtype") == "Form").ToList();

    private static string Content(PdfStream form) => Encoding.Latin1.GetString(form.Decode());

    private static readonly (byte, byte, byte) White = (255, 255, 255), Black = (0, 0, 0);

    // ---- where it is ----------------------------------------------------------------------------------

    /// <summary>Every rotation of the page on every rotation of the page beneath, cropped, over and under what is there, by PDFBox.</summary>
    [Fact]
    public static void AnyTurnedAndCroppedPageIsUprightOnAnyTurnedPage()
    {
        var source = PdfDocument.Open(GuideTests.CornerPages(0, 90, 180, 270));
        var target = new PdfDocument();
        foreach (int turned in new[] { 0, 90, 180, 270 })
            foreach (var layer in new[] { PdfContentLayer.Over, PdfContentLayer.Under })
                foreach (var page in source.Pages)
                {
                    var on = target.AddPage(new PageSize(400, 330));
                    on.Rotation = turned;
                    using (var first = on.CreateGraphics()) first.DrawRectangle(null, PdfColor.Black, 90, 80, 10, 10);
                    using var g = on.CreateGraphics(layer);
                    Near(150 * page.Height / page.Width, g.DrawPage(page, 20, 40, 150), "the height that is returned:");
                    g.DrawRectangle(null, PdfColor.Black, 200, 10, 10, 10);
                }
        var drawn = IndependentReader.RenderAll(TestOutput.Record(target.ToArray()));
        for (int i = 0; i < drawn.Count; i++)
        {
            string what = $"page {i};";
            var page = source.Pages[i % 4];
            double scale = 150 / page.Width, height = page.Height * scale;
            for (int corner = 0; corner < 4; corner++)
            {
                var (inX, inY) = (corner % 2 == 0 ? 4 : 146, corner / 2 == 0 ? 4 : height - 4);
                var color = GuideTests.Corners[corner];
                Equal(((byte)(color.R * 255), (byte)(color.G * 255), (byte)(color.B * 255)), drawn[i].Pixel((int)(20 + inX), (int)(40 + inY)), $"{what} corner {corner};");
                Equal(White, drawn[i].Pixel(corner % 2 == 0 ? 15 : 175, (int)(40 + inY)), $"{what} beside corner {corner};");
            }
            Equal(i / 4 % 2 == 0 ? (200, 200, 200) : Black, drawn[i].Pixel(95, 85), $"{what} what is in the middle of the page");
            Equal(Black, drawn[i].Pixel(205, 15), $"{what} what is drawn afterwards");
        }
        Equal(0, target.Warnings.Count + source.Warnings.Count, "warnings:");
        True(source.AsOpened, "the source is as it was opened");
    }

    [Fact]
    public static void ItIsStretchedToTheRectangleAndABoxWithoutUseIsPutRight()
    {
        var target = new PdfDocument();
        var g = target.AddPage(new PageSize(400, 400)).Graphics;
        g.DrawPage(Pages("x").Pages[0], 10, 20, 30, 200);
        Assert.Contains("q 30 0 0 -200 10 220 cm /UbP1 Do Q", g.ContentSoFar);
        // A sheet that no number of page content reaches is cut, as when the page is drawn on.
        foreach (bool stretched in new[] { false, true })
        {
            var source = PdfDocument.Open(RawPdf.Build("/Root 1 0 R", "<</Type /Catalog /Pages 2 0 R>>", "<</Type /Pages /Count 1 /Kids [3 0 R]>>", "<</Type /Page /Parent 2 0 R /MediaBox [0 0 9000000000 100]>>"));
            if (stretched) g.DrawPage(source.Pages[0], 0, 0, 9, 9);
            else Near(100.0 / 1073741823 * 1e6, g.DrawPage(source.Pages[0], 0, 0, 1e6), "height:");
            Equal(PdfWarningKind.PageSizeAssumed, source.Warnings.Single().Kind);
        }
    }

    // ---- once in the file, and again after a change -------------------------------------------------------

    [Fact]
    public static void APageOnManyPagesIsInTheFileOnce()
    {
        var source = PdfDocument.Open(Pages("the letterhead").ToArray());
        byte[] On(int pages)
        {
            var target = new PdfDocument { Reproducible = true };
            for (int i = 0; i < pages; i++) target.AddPage().Graphics.DrawPage(source.Pages[0], 0, 0, 200);
            return target.ToArray();
        }
        byte[] one = On(1), many = On(500);
        True(one.SequenceEqual(On(1)), "the same bytes every time");
        True(many.Length - one.Length < 500 * 200, $"500 pages take {many.Length:N0} bytes, and one {one.Length:N0}");
        Equal(1, PdfDocument.Open(many).Pages.SelectMany(Forms).Distinct(ReferenceEqualityComparer.Instance).Count(), "forms:");
        Equal(1, FontPrograms(many).Count, "fonts:");
    }

    /// <summary>What is drawn on the source after a call shows from the next call on, and not before, whether its resources are objects of their own or not.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public static void AChangedPageIsDrawnAsItIsNow(bool opened)
    {
        var source = Pages("first");
        if (opened)
        {
            var resources = source.Pages[0].Dictionary;
            resources.GetDict("Resources")!["Font"] = new PdfRef(resources.GetDict("Resources")!.GetDict("Font")!);
            resources["Resources"] = new PdfRef(resources.GetDict("Resources")!);
            source = PdfDocument.Open(source.ToArray());
        }
        var target = new PdfDocument();
        void Draw() => target.AddPage().Graphics.DrawPage(source.Pages[0], 0, 0, 200);
        Draw();
        // The same font with other letters, another one, and a picture. The graphics are still open.
        source.Pages[0].Graphics.DrawString("SECOND", Font, PdfColor.Black, 20, 50);
        source.Pages[0].Graphics.DrawString("Third", new PdfFont(PdfFontFamily.Tinos.Regular, 12), PdfColor.Black, 20, 70);
        source.Pages[0].Graphics.DrawImage(PdfImage.FromFile(Asset("logo.png")), 100, 40, 40);
        Draw();
        Draw();
        source.Pages[0].Rotation = 90;
        Draw();
        source.Pages[0].Dictionary["CropBox"] = new PdfArray(0, 0, 100, 100);
        Draw();
        // Something that the page does not use makes a new form, and stays behind.
        source.Pages[0].Dictionary.GetDict("Resources")!.GetDict("Font")!["Mine"] = new PdfRef(new PdfDictionary { ["Subtype"] = new PdfName("Type1") });
        Draw();

        byte[] saved = TestOutput.Record(target.ToArray());
        var pages = PdfDocument.Open(saved).Pages;
        var forms = pages.Select(page => Forms(page).Single()).ToList();
        Equal(5, forms.Distinct(ReferenceEqualityComparer.Instance).Count(), "forms:");
        True(ReferenceEquals(forms[1], forms[2]), "a page that did not change has one form");
        Equal(opened ? "1 3 3 3 3 3" : "1 2 2 2 2 2", string.Join(" ", forms.Select(form => form.Dictionary.GetDict("Resources")!.GetDict("Font")!.Entries.Count)), "fonts of each:");
        True(forms[0].Dictionary.GetDict("Resources")!.GetDict("XObject") is null or { Entries.Count: 0 }, "the first has no picture");
        if (IndependentReader.Name is null) return;
        Equal("first", IndependentReader.TextOf(saved, page: 1));
        foreach (string text in new[] { "first", "SECOND", "Third" }) Assert.Contains(text, IndependentReader.TextOf(saved, page: 3));
    }

    [Fact]
    public static void PagesOfOneDocumentAreDrawnOnEachOther()
    {
        var pdf = Pages("Alpha", "Beta", "Gamma");
        var (a, b) = (pdf.Pages[0], pdf.Pages[1]);
        var refused = Assert.Throws<ArgumentException>(() => a.Graphics.DrawPage(a, 0, 0, 100));
        Equal("page", refused.ParamName);
        b.Graphics.DrawPage(a, 100, 0, 100);
        a.Graphics.DrawPage(b, 100, 0, 100);
        pdf.Pages[2].Graphics.DrawPage(a, 100, 0, 100);
        pdf.RemovePage(0);
        byte[] saved = TestOutput.Record(pdf.ToArray());
        RoundTrip(pdf);
        if (IndependentReader.Name is null) return;
        Equal("Beta, Alpha", string.Join(", ", Regex.Matches(IndependentReader.TextOf(saved, page: 1), "Alpha|Beta").Select(m => m.Value).Distinct().Order(StringComparer.Ordinal).Reverse()));
        // Gamma has Alpha, with Beta on it, with the Alpha that was on Beta.
        Equal(2, Regex.Count(IndependentReader.RawTextOf(saved, page: 2), "Alpha"), "the page as it was at each call:");
    }

    /// <summary>The form of a page has lists of names of its own, or two pages that are drawn on each other would hold one another.</summary>
    [Fact]
    public static void WhatIsDrawnOnAPageLaterIsNotAmongTheNamesOfItsForm()
    {
        var pdf = Pages("Alpha", "Beta");
        var (a, b) = (pdf.Pages[0], pdf.Pages[1]);
        a.Graphics.DrawImage(PdfImage.FromFile(Asset("logo.png")), 0, 0, 9);
        b.Graphics.DrawPage(a, 0, 0, 100);
        a.Graphics.DrawPage(b, 0, 0, 100);
        Equal(1, Forms(b).Single().Dictionary.GetDict("Resources")!.GetDict("XObject")!.Entries.Count, "names in the form:");
        RoundTrip(pdf);
    }

    /// <summary>Pages of a file can share their resources. The name of the form is added to them, which is no change of the page.</summary>
    [Fact]
    public static void APageIsThereOnceOnPagesThatShareItsResources()
    {
        const int pages = 20;
        byte[] file = RawPdf.Build("/Root 1 0 R", ["<</Type /Catalog /Pages 2 0 R>>", $"<</Type /Pages /Count {pages} /MediaBox [0 0 200 100] /Resources 3 0 R /Kids [{string.Concat(Enumerable.Range(5, pages).Select(i => $"{i} 0 R "))}]>>",
            "<</Font <</F1 <</Type /Font /Subtype /Type1 /BaseFont /Helvetica>>>>>>", RawPdf.Stream("", "BT /F1 9 Tf 20 20 Td (the letterhead) Tj ET"u8.ToArray()),
            .. Enumerable.Range(0, pages).Select(i => $"<</Type /Page /Parent 2 0 R{(i == 0 ? " /Contents 4 0 R" : "")}>>")]);
        PdfDocument Drawn(bool other, Action<PdfDocument, int> between)
        {
            var source = PdfDocument.Open(file);
            var target = other ? new PdfDocument() : source;
            for (int i = 1; i < pages; i++)
            {
                var g = other ? target.AddPage(new PageSize(200, 100)).Graphics : source.Pages[i].Graphics;
                g.DrawPage(source.Pages[0], 0, 0, 200);
                // Another font and another state for each page, in the list that all share.
                source.Pages[i].Graphics.SetOpacity(i / 100.0);
                between(source, i);
            }
            return RoundTrip(target);
        }
        int Count(PdfDocument saved) => saved.Pages.SelectMany(Forms).Distinct(ReferenceEqualityComparer.Instance).Count();
        foreach (bool other in new[] { false, true })
        {
            Equal(1, Count(Drawn(other, (_, _) => { })), "forms:");
            Equal(2, Count(Drawn(other, (source, i) => { if (i == 9) source.Pages[0].Graphics.DrawLine(PdfPen.Black(), 0, 0, 9, 9); })), "forms, with something drawn on the page between two calls:");
            Equal(2, Count(Drawn(other, (source, i) =>
            {
                if (i == 9) source.Pages[0].Dictionary.GetDict("Resources")!.GetDict("Font")!["F1"] = new PdfRef(new PdfDictionary { ["Type"] = new PdfName("Font"), ["Subtype"] = new PdfName("Type1"), ["BaseFont"] = new PdfName("Courier") });
            })), "forms, with a font replaced between two calls:");
        }
    }

    // ---- a call that is refused -------------------------------------------------------------------------------

    [Fact]
    public static void ARefusedCallLeavesNothingBehind()
    {
        var source = Pages("never drawn");
        source.Security.Encrypt("", "owner", PdfPermissions.All & ~PdfPermissions.CopyContent);
        var locked = PdfDocument.Open(source.ToArray());
        var strict = PdfDocument.Open(Raw("", ("/Filter /FlateDecode", [1, 2, 3, 4, 5, 6, 7, 8])), new PdfOpenOptions { Strict = true });
        // Protected as well, and allowed out: what is refused then must not make the target ask for a protection.
        strict.Security.Encrypt("", "owner", PdfPermissions.All);
        var target = new PdfDocument();
        var g = target.AddPage().Graphics;
        g.DrawLine(PdfPen.Black(), 0, 0, 9, 9);
        string before = g.ContentSoFar;
        foreach (double bad in new[] { double.NaN, double.PositiveInfinity, 3e9 })
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => g.DrawPage(source.Pages[0], bad, 0, 10, 10));
            Assert.Throws<ArgumentOutOfRangeException>(() => g.DrawPage(source.Pages[0], 0, bad, 10, 10));
            Assert.Throws<ArgumentOutOfRangeException>(() => g.DrawPage(source.Pages[0], 0, 0, bad, 10));
            Assert.Throws<ArgumentOutOfRangeException>(() => g.DrawPage(source.Pages[0], 0, 0, 10, bad));
            Assert.Throws<ArgumentOutOfRangeException>(() => g.DrawPage(source.Pages[0], 0, 0, bad));
        }
        Assert.Throws<ArgumentNullException>(() => g.DrawPage(null!, 0, 0, 10));
        Assert.Contains("draw its pages", Assert.Throws<PdfPasswordException>(() => g.DrawPage(locked.Pages[0], 0, 0, 10)).Message);
        for (int i = 0; i < 2; i++) Assert.Throws<PdfFormatException>(() => g.DrawPage(strict.Pages[0], 0, 0, 10));
        Equal(before, g.ContentSoFar);
        // It saves without being asked for a protection: nothing of a protected document came.
        var saved = RoundTrip(target).Pages[0];
        Equal(0, Forms(saved).Count, "forms:");
        Equal(0, target.Warnings.Count, "warnings:");
        g = target.Pages[0].Graphics;
        g.Dispose();
        Assert.Throws<ObjectDisposedException>(() => g.DrawPage(source.Pages[0], 0, 0, 10));
    }

    [Fact]
    public static void ProtectionIsAskedForAsWithAnImport()
    {
        var source = Pages("protected");
        source.Security.Encrypt("user", "owner", PdfPermissions.All);
        byte[] file = source.ToArray();
        var target = new PdfDocument();
        target.AddPage().Graphics.DrawPage(PdfDocument.Open(file, "owner").Pages[0], 0, 0, 100);
        Assert.Contains("RemoveEncryption", Assert.Throws<InvalidOperationException>(() => target.ToArray()).Message);
        target.Security.RemoveEncryption();
        if (IndependentReader.Name is not null) Equal("protected", IndependentReader.TextOf(target.ToArray()));
        // A document that was opened without its owner password is not saved with a page drawn on it.
        var locked = PdfDocument.Open(file, "user");
        locked.Pages[0].Graphics.DrawPage(Pages("open").Pages[0], 0, 0, 100);
        Assert.Throws<PdfPasswordException>(() => locked.ToArray());
    }

    // ---- content that is not in order -----------------------------------------------------------------------------

    /// <summary>What a page leaves open or closes too often reaches nothing outside: a square that is drawn afterwards is where it belongs, and the page is still seen.</summary>
    [Theory]
    [InlineData("0 0 20 20 re f")]
    [InlineData("0 0 20", "20 re f")]
    [InlineData("0 0 20 20 re f q 3 0 0 3 50 50 cm q 0 0 1 1 re W n")]
    [InlineData("Q Q Q 0 0 20 20 re f Q q Q Q 5 0 0 5 9 9 cm")]
    [InlineData("0 0 20 20 re f BT /F1 12 Tf 5 0 0 5 40 40 Tm (open) Tj")]
    [InlineData("/Span BMC 0 0 20 20 re f /P <</MCID 0>> BDC BT /Span BMC")]
    [InlineData("0 0 20 20 re f 100 0 20 20 re")]
    [InlineData("0 0 20 20 re f q (a string that does not end")]
    [InlineData("0 0 20 20 re f q [1 2 << /A")]
    [InlineData("0 0 20 20 re f % a comment at the end Q")]
    [InlineData("0 0 20 20 re f BI /W 1 /H 1 /BPC 8 /CS /G ID \u00ff EI Q Q")]
    public static void ContentThatIsOutOfOrderReachesNothingOutside(params string[] streams)
    {
        var target = new PdfDocument();
        var g = target.AddPage(new PageSize(200, 200)).Graphics;
        var source = PdfDocument.Open(WithContent(streams));
        g.DrawPage(source.Pages[0], 0, 0, 200);
        g.DrawRectangle(null, PdfColor.FromRgb(255, 0, 0), 100, 150, 20, 20);
        byte[] saved = TestOutput.Record(target.ToArray());
        string content = Content(Forms(PdfDocument.Open(saved).Pages[0]).Single());
        // Read again, it leaves nothing open, and restores nothing that it did not save.
        var end = ContentEnd.Of(Encoding.Latin1.GetBytes(content));
        True(end is { Unclosed: 0, ExtraRestores.Count: 0, Closing.Length: 0 }, $"the content is in order: {content}");
        Equal(0, source.Warnings.Count, "warnings:");
        var page = IndependentReader.Render(saved);
        Equal(Black, page.Pixel(10, 90), "the page;");
        Equal((255, 0, 0), page.Pixel(110, 160), "what is drawn afterwards;");
        Equal(White, page.Pixel(95, 160), "beside it;");
    }

    /// <summary>One viewer runs the Q of "5Q" and another does not: for each there is a saved state in front, which is restored at the end.</summary>
    [Fact]
    public static void ARestoreThatOnlySomeViewersRunHasAStateToRestore()
    {
        var g = new PdfDocument().AddPage().Graphics;
        g.DrawPage(PdfDocument.Open(WithContent("0 0 9 9 re f 5Q 5Q")).Pages[0], 0, 0, 100);
        string content = Content(Forms(g.Page).Single());
        True(content.StartsWith("q q 0 0 9 9 re f", StringComparison.Ordinal) && content.EndsWith("5Q 5Q\nQ Q ", StringComparison.Ordinal), content);
    }

    [Fact]
    public static void DamagedContentIsWarnedOfAndContentThatCannotBeReadIsRefused()
    {
        var target = new PdfDocument();
        var g = target.AddPage().Graphics;
        var whole = PdfStream.Create(Encoding.ASCII.GetBytes("0 0 20 20 re f " + string.Concat(Enumerable.Range(0, 3000).Select(i => $"{i} ")))).RawData.ToArray();
        var damaged = PdfDocument.Open(Raw("", ("/Filter /FlateDecode", whole[..^40])));
        g.DrawPage(damaged.Pages[0], 0, 0, 100);
        Equal(PdfWarningKind.StreamNotDecoded, damaged.Warnings.Single().Kind);
        Equal(0, target.Warnings.Count, "warnings of the target:");
        Assert.StartsWith("0 0 20 20 re f", Content(Forms(g.Page).Single()));

        var unknown = PdfDocument.Open(Raw("", ("/Filter /NoSuchFilter", whole)));
        string message = Assert.Throws<PdfNotSupportedException>(() => g.DrawPage(unknown.Pages[0], 0, 0, 100)).Message;
        True(message.StartsWith("Page 1 of another document cannot be drawn", StringComparison.Ordinal) && message.Contains("ImportPages", StringComparison.Ordinal), message);

        // More than the file may unpack to is refused as everywhere, and more than is read here too.
        var small = PdfDocument.Open(Raw("", ("/Filter /FlateDecode", whole)), new PdfOpenOptions { MaxDecodedSize = 5000 });
        Assert.Contains("MaxDecodedSize", Assert.Throws<PdfFormatException>(() => g.DrawPage(small.Pages[0], 0, 0, 100)).Message);
        var spaces = PdfStream.Create(Encoding.ASCII.GetBytes(new string(' ', 40_000_000))).RawData.ToArray();
        var bomb = PdfDocument.Open(RawPdf.Build("/Root 1 0 R", "<</Type /Catalog /Pages 2 0 R>>", "<</Type /Pages /Count 1 /Kids [3 0 R]>>",
            $"<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 100] /Contents [{string.Concat(Enumerable.Repeat("4 0 R ", 1000))}]>>", RawPdf.Stream("/Filter /FlateDecode", spaces)));
        long bytes = ThreadCpu.Cost(() => Assert.Throws<PdfNotSupportedException>(() => g.DrawPage(bomb.Pages[0], 0, 0, 100))).Bytes;
        True(bytes < 600_000_000, $"a page that unpacks to 40 GB takes {bytes:N0} bytes");
        Equal(1, Forms(g.Page).Count, "forms on the page:");
    }

    // ---- tags ---------------------------------------------------------------------------------------------------

    /// <summary>Decoration by itself, and one figure in a tag. What the page has marked as decoration is not marked so inside a figure: PDF/UA forbids it.</summary>
    [Fact]
    public static void ItIsDecorationUnlessItIsTagged()
    {
        PdfDocument Tagged()
        {
            var doc = new Document { Title = "Tagged", Language = "en" };
            var section = doc.AddSection();
            section.Footer.AddParagraph("a footer");
            section.AddHeading("a heading", 1);
            return doc.Render();
        }
        var source = Tagged();
        Assert.Contains("/Artifact", ContentOf(source.Pages[0]));
        string On(PdfDocument target, Action<PdfGraphics> draw)
        {
            using (var g = target.Pages[0].CreateGraphics()) draw(g);
            var form = Forms(target.Pages[0]).Single();
            Assert.DoesNotContain("/Artifact", Content(form));
            True(!form.Dictionary.ContainsKey("StructParents"), "the form is not among the tags");
            return Regex.Match(ContentOf(target.Pages[0]), @"[^\n]*\n(?=q [^\n]*UbP1)[^\n]*\n[^\n]*\n").Value;
        }
        var page = source.Pages[0];
        double height = 100 * page.Height / page.Width;
        string expected = $"q 100 0 0 -{PdfNumber.Format(height)} 0 {PdfNumber.Format(height)} cm /UbP1 Do Q\n";
        Equal("/Artifact BMC\n" + expected + "EMC\n", On(Tagged(), g => g.DrawPage(page, 0, 0, 100)));
        Equal("/Artifact BMC\n" + expected + "EMC\n", On(Tagged(), g => { g.BeginArtifact(); g.DrawPage(page, 0, 0, 100); g.EndMarkedContent(); }), "in an artifact there is one;");
        Equal("/Artifact BMC\n" + expected + "EMC\n", On(PdfDocument.Open(Tagged().ToArray()), g => g.DrawPage(page, 0, 0, 100)), "and in a file that was tagged already;");
        string figure = On(Tagged(), g =>
        {
            var element = g.Page.Document.Structure.Root.AddChild("Figure");
            element.AltText = "A page";
            g.BeginMarkedContent(element);
            g.DrawPage(page, 0, 0, 100);
            g.EndMarkedContent();
        });
        True(Regex.IsMatch(figure, @"^/Figure <</MCID \d+>> BDC\n" + Regex.Escape(expected) + "EMC\n$"), figure);
        // Inside a string, a dictionary or the data of a picture the word stays.
        foreach (string kept in new[]
                 {
                     "(/Artifact BMC) Tj /P <</Artifact /Artifact>> BDC EMC /Artifact /Artifact Do BI /W 9 /H 9 ID /Artifact BMC EI",
                     "BI /W 32 /H 1 /BPC 8 /CS /G ID \u0001 EI /Artifact BMC EMC abcdef EI", // the first EI is in the data
                 })
        {
            var h = new PdfDocument().AddPage().Graphics;
            h.DrawPage(PdfDocument.Open(WithContent(kept)).Pages[0], 0, 0, 10);
            Assert.Contains(kept, Content(Forms(h.Page).Single()));
        }
    }

    /// <summary>The name behind the tag can be Artifact too. It is that of a layer, which would show if it were another name.</summary>
    [Fact]
    public static void ALayerThatIsNamedArtifactStaysHidden()
    {
        var file = Encoding.Latin1.GetBytes(Encoding.Latin1.GetString(Layered).Replace("/Properties <</H 5 0 R", "/Properties <</Artifact 5 0 R").Replace("/OC /H BDC", "/OC /Artifact BDC"));
        var target = new PdfDocument();
        var g = target.AddPage(new PageSize(200, 100)).Graphics;
        g.DrawPage(PdfDocument.Open(file).Pages[0], 0, 0, 200);
        var drawn = IndependentReader.Render(TestOutput.Record(target.ToArray()));
        Equal((White, Black), (drawn.Pixel(25, 75), drawn.Pixel(125, 75)), "the hidden layer, and the other;");
        foreach (var (content, expected) in new[]
                 {
                     ("/Artifact /Artifact BDC EMC", "/Span     /Artifact BDC EMC"), ("/Artifact BMC EMC", "/Span     BMC EMC"), ("/Artifact <</Artifact /Artifact>> BDC EMC", "/Span     <</Artifact /Artifact>> BDC EMC"),
                     ("/OC /Artifact /Artifact BDC EMC", "/OC /Artifact /Artifact BDC EMC"), ("/Artifact /A /B BDC EMC", "/Artifact /A /B BDC EMC"), ("/A /Artifact BMC EMC", "/A /Artifact BMC EMC"),
                 })
        {
            var on = new PdfDocument().AddPage().Graphics;
            on.DrawPage(PdfDocument.Open(WithContent(content)).Pages[0], 0, 0, 10);
            Assert.StartsWith(expected, Content(Forms(on.Page).Single()));
        }
    }

    // ---- layers ---------------------------------------------------------------------------------------------------

    private static readonly byte[] Layered = RawPdf.Build("/Root 1 0 R",
        "<</Type /Catalog /Pages 2 0 R /OCProperties <</OCGs [5 0 R 6 0 R] /D <</OFF [5 0 R]>>>>>>", "<</Type /Pages /Count 2 /Kids [3 0 R 7 0 R]>>",
        "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 100] /Resources <</Properties <</H 5 0 R /S 6 0 R>>>> /Contents 4 0 R>>",
        RawPdf.Stream("", "/OC /H BDC 0 0 50 50 re f EMC /OC /S BDC 100 0 50 50 re f EMC"u8.ToArray()),
        "<</Type /OCG /Name (Hidden)>>", "<</Type /OCG /Name (Shown)>>", "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 100]>>");

    [Fact]
    public static void AHiddenLayerStaysHidden()
    {
        void Check(PdfDocument target, int page)
        {
            byte[] saved = TestOutput.Record(target.ToArray());
            var settings = PdfDocument.Open(saved).Catalog.GetDict("OCProperties")!;
            Equal("Hidden", string.Join(", ", settings.GetDict("D")!.GetArray("OFF")!.Items.Select(layer => ((PdfDictionary)layer.Resolve()).GetText("Name")).Distinct()), "layers that are hidden:");
            var drawn = IndependentReader.Render(saved, page);
            Equal((White, Black), (drawn.Pixel(25, 75), drawn.Pixel(125, 75)), "the hidden layer, and the other;");
        }
        var source = PdfDocument.Open(Layered);
        var target = new PdfDocument();
        target.AddPage(new PageSize(200, 100)).Graphics.DrawPage(source.Pages[0], 0, 0, 200);
        Check(target, 1);
        // The page goes, and with a save its layers. The next call brings both again.
        target.AddPage(new PageSize(200, 100));
        target.RemovePage(0);
        True(!PdfDocument.Open(target.ToArray()).Catalog.ContainsKey("OCProperties"), "control: the layers went");
        target.Pages[0].Graphics.DrawPage(source.Pages[0], 0, 0, 200);
        Check(target, 1);
        // The same for a page of the document itself.
        var removed = source.Pages[0];
        source.RemovePage(0);
        True(!PdfDocument.Open(source.ToArray()).Catalog.ContainsKey("OCProperties"), "control: the layers went here too");
        source.Pages[0].Graphics.DrawPage(removed, 0, 0, 200);
        Check(source, 1);
    }

    [Fact]
    public static void ALayerThatIsHiddenAfterACallIsHiddenInTheNext()
    {
        var source = PdfDocument.Open(Layered);
        var off = source.Catalog.GetDict("OCProperties")!.GetDict("D")!;
        off["OFF"] = new PdfArray();
        var target = new PdfDocument();
        var g = target.AddPage().Graphics;
        g.DrawPage(source.Pages[0], 0, 0, 200);
        True(target.Catalog.GetDict("OCProperties")!.GetDict("D")!.GetArray("OFF") is null or { Count: 0 }, "control: shown");
        off["OFF"] = new PdfArray(new[] { source.Catalog.GetDict("OCProperties")!.GetArray("OCGs")!.Items[0] });
        g.DrawPage(source.Pages[0], 0, 0, 200);
        Equal(1, target.Catalog.GetDict("OCProperties")!.GetDict("D")!.GetArray("OFF")!.Count, "layers that are hidden:");
    }

    // ---- what stays behind -------------------------------------------------------------------------------------------

    /// <summary>
    /// Resources that name what is none: each of these has a marker, which is looked for in everything that the saved
    /// file leads to, unpacked. What they name besides comes along, a picture named Metadata and a font named EF among them.
    /// </summary>
    [Fact]
    public static void NothingOfTheSourceAsADocumentComesAlong()
    {
        static string Stream(string entries, string data) => RawPdf.Stream(entries, Encoding.Latin1.GetBytes(data));
        byte[] file = RawPdf.Build("/Root 1 0 R /Info 13 0 R",
            "<</Type /Catalog /Pages 2 0 R /AcroForm 14 0 R /Outlines 15 0 R /StructTreeRoot 16 0 R /Names 17 0 R /Metadata 11 0 R /Dests 41 0 R /Secret (SECRET-CATALOG)>>",
            "<</Type /Pages /Count 3 /Kids [3 0 R 4 0 R 28 0 R]>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 100] /Contents 18 0 R /Annots [19 0 R] /Metadata 11 0 R /PieceInfo <</A <</Private (SECRET-PIECE)>>>> /AF [7 0 R] /AA <</O <</S /JavaScript /JS (SECRET-ACTION)>>>> /Thumb 20 0 R /StructParents 0 "
                + "/Resources <</XObject <</Metadata 10 0 R /X1 1 0 R /X2 4 0 R /X3 5 0 R /X4 6 0 R /X5 7 0 R /X6 8 0 R /X7 11 0 R /X8 12 0 R /X9 13 0 R /X10 14 0 R /X11 15 0 R /X12 16 0 R /X13 17 0 R /X14 19 0 R /X15 21 0 R /X16 22 0 R /X17 27 0 R /X18 30 0 R /X19 31 0 R /X20 32 0 R /X21 33 0 R /X22 34 0 R /X23 35 0 R /X24 36 0 R /X25 25 0 R /X26 26 0 R /Im 39 0 R>> "
                + "/Font <</EF 9 0 R /F 9 0 R /P1 33 0 R /P2 34 0 R /P3 36 0 R /P4 37 0 R>> /Properties <</M1 33 0 R /M2 34 0 R /M3 35 0 R /M4 36 0 R /M5 <</MCID 0 /Elem 34 0 R /Lang (kept-language)>>>> /Pattern 5 0 R /Shading 14 0 R /ColorSpace 4 0 R /ExtGState <</G1 38 0 R /G2 33 0 R /G3 34 0 R /G4 35 0 R /G5 36 0 R>> /ProcSet 19 0 R /A 22 0 R /B 6 0 R /C 26 0 R>>>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 100] /Contents 23 0 R /Annots [5 0 R 22 0 R]>>",
            "<</Type /Annot /Subtype /Widget /FT /Tx /T (other) /V (SECRET-OTHER-PAGE-VALUE) /Rect [0 0 9 9] /P 4 0 R>>",
            "<</FT /Tx /T (nowhere) /V (SECRET-VALUE-OF-NO-PAGE)>>",
            "<</Type /Filespec /F (a.txt) /Desc (SECRET-FILE) /EF <</F 12 0 R>>>>", "<</F (SECRET-FILE-WITHOUT-TYPE) /EF <</F 24 0 R>>>>",
            "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica>>",
            Stream("/Type /XObject /Subtype /Form /BBox [0 0 9 9] /StructParents 3 /StructParent 4 /AF [7 0 R] /Metadata 25 0 R /PieceInfo <</A <</Private (SECRET-PIECE-OF-A-FORM)>>>> /Resources <</Font <</EF 9 0 R /F 9 0 R>>>>", "BT /EF 9 Tf (a form named Metadata) Tj ET"),
            Stream("/Type /Metadata /Subtype /XML", "SECRET-METADATA"), Stream("/Type /EmbeddedFile", "SECRET-ATTACHMENT"), "<</Title (SECRET-TITLE)>>",
            "<</Fields [5 0 R 6 0 R] /XFA 24 0 R /DA (SECRET-FORM)>>", "<</First 29 0 R /Name (SECRET-OUTLINES)>>", "<</K 21 0 R /Note (SECRET-TAG-ROOT)>>", "<</EmbeddedFiles <</Names [(SECRET-NAME) 7 0 R]>>>>",
            // The page names all of it: what it does not name would stay behind for that (NUXPDF-166).
            Stream("", "/Metadata Do BT /EF 9 Tf 20 20 Td (the page) Tj ET % /X1 /X2 /X3 /X4 /X5 /X6 /X7 /X8 /X9 /X10 /X11 /X12 /X13 /X14 /X15 /X16 /X17 /X18 /X19 /X20 /X21 /X22 /X23 /X24 /X25 /X26 /Im /F /P1 /P2 /P3 /P4 /M1 /M2 /M3 /M4 /M5 /G1 /G2 /G3 /G4 /G5"), "<</Type /Annot /Subtype /Text /Rect [0 0 9 9] /Contents (SECRET-NOTE)>>",
            Stream("/Subtype /Image /Width 1 /Height 1 /BitsPerComponent 8 /ColorSpace /DeviceGray", "SECRET-THUMBNAIL"), "<</Type /StructElem /S /P /ActualText (SECRET-TAG)>>",
            "<</Subtype /Text /Contents (SECRET-NOTE-WITHOUT-TYPE) /Rect [0 0 9 9]>>", Stream("", "(SECRET-OTHER-PAGE) Tj"), Stream("", "SECRET-XFA"), Stream("", "SECRET-METADATA-WITHOUT-TYPE"),
            "<</Type /StructTreeRoot /G <</Note (SECRET-SECOND-TAG-ROOT)>>>>", "<</Type /Catalog /Note (SECRET-SECOND-CATALOG)>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 100] /Resources <</Font 1 0 R /ColorSpace 41 0 R /Properties 4 0 R /ExtGState 1 0 R>>>>", "<</Title (SECRET-BOOKMARK)>>", Stream("/Type /Metadata /Subtype /XML", "SECRET-METADATA-OF-A-PICTURE"),
            "<</Type /Filespec /F (SECRET-NAME-OF-A-FILE)>>", "<</Type /Outlines /Note (SECRET-SECOND-OUTLINES)>>",
            // The same without a type, named as pictures, fonts, states and marks, and inside things that are drawn with.
            "<</Title (SECRET-BOOKMARK-AS-A-MARK) /Parent 15 0 R /Dest [4 0 R /Fit]>>", "<</S /P /P 16 0 R /Alt (SECRET-TAG-WITHOUT-TYPE) /K 0>>", "<</S /JavaScript /JS (SECRET-SCRIPT)>>",
            "<</EF <</F 24 0 R>> /Desc (SECRET-FILE-WITHOUT-A-NAME)>>",
            "<</Type /Font /Subtype /Type1 /BaseFont /Courier /Metadata 25 0 R /Private 36 0 R>>", "<</Type /ExtGState /CA 1 /Hidden 33 0 R /Font [37 0 R 9]>>",
            Stream("/Type /XObject /Subtype /Image /Width 1 /Height 1 /ColorSpace /DeviceGray /BitsPerComponent 8 /OPI <</1.3 <</F (SECRET-OPI)>>>> /F 36 0 R /Alternates [<</Image 40 0 R /Note 33 0 R>>]", "A"),
            Stream("/Subtype /Image /Width 1 /Height 1 /ColorSpace /DeviceGray /BitsPerComponent 8", "the other picture"),
            "<</There [/Fit (SECRET-DESTINATION)]>>");
        var secrets = Regex.Matches(Encoding.Latin1.GetString(file), "SECRET-[A-Z-]+").Select(match => match.Value).Distinct().ToList();
        True(secrets.Count >= 25, $"control: {secrets.Count} markers");
        string InAll(byte[] pdf) => PageTests.Reachable(pdf).Text;
        string before = InAll(file);
        True(secrets.TrueForAll(secret => before.Contains(secret, StringComparison.Ordinal)), "control: each is found in the source");
        foreach (bool asOpened in new[] { true, false })
        {
            var source = PdfDocument.Open(file);
            if (!asOpened) _ = source.Catalog;
            var target = new PdfDocument();
            var g = target.AddPage().Graphics;
            g.DrawPage(source.Pages[0], 0, 0, 200);
            g.DrawPage(source.Pages[2], 0, 100, 200);
            byte[] saved = TestOutput.Record(target.ToArray());
            string after = InAll(saved);
            Equal("", string.Join(", ", secrets.Where(secret => after.Contains(secret, StringComparison.Ordinal))), "what came along:");
            Equal(1, PageTests.Reachable(saved).PageObjects, "pages:");
            foreach (string kept in new[] { "a form named Metadata", "the other picture", "kept-language" }) Assert.Contains(kept, after);
            var fonts = Forms(PdfDocument.Open(saved).Pages[0]).SelectMany(form => form.Dictionary.GetDict("Resources")!.GetDict("XObject")?.Get("Metadata") is PdfStream inner ? new[] { form.Dictionary, inner.Dictionary } : []).ToList();
            Equal("EF F P4, EF F", string.Join(", ", fonts.Select(form => string.Join(" ", form.GetDict("Resources")!.GetDict("Font")!.Entries.Keys))), "fonts of the page and of the form in it:");
            Equal("BBox Length Resources Subtype Type", string.Join(" ", fonts[1].Entries.Keys.Order(StringComparer.Ordinal)), "what the form in it keeps:");
            if (IndependentReader.Name is not null) Assert.Contains("the page", IndependentReader.TextOf(saved));
        }
    }

    /// <summary>What a page is drawn with comes along with everything that the format gives it, one of each kind.</summary>
    [Fact]
    public static void EverythingThatDrawsComesAlong()
    {
        static string Stream(string entries, string data) => RawPdf.Stream(entries, Encoding.Latin1.GetBytes(data));
        const string tint = "<</FunctionType 2 /Domain [0 1] /C0 [1 1 1] /C1 [1 0 0] /N 1>>";
        byte[] file = RawPdf.Build("/Root 1 0 R",
            "<</Type /Catalog /Pages 2 0 R>>", "<</Type /Pages /Count 1 /Kids [3 0 R]>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 100] /Contents 4 0 R /Resources 5 0 R /Group <</S /Transparency /CS /DeviceRGB /I true /K false>>>>",
            // A letter of a Type 3 font, a tiling, a shading, a separation, an indexed picture with a soft mask, a form with a soft mask as a state.
            Stream("", "BT /T3 20 Tf 0 80 Td (a) Tj ET /Pattern cs /Tile scn 20 80 20 20 re f /Shade scn 40 80 20 20 re f /Spot cs 1 scn 60 80 20 20 re f q 20 0 0 20 80 80 cm /Im Do Q q /Soft gs 0 0 1 rg 100 80 20 20 re f Q /Many cs 1 0 scn 120 80 20 20 re f"),
            "<</Font 6 0 R /Pattern <</Tile 7 0 R /Shade <</PatternType 2 /Shading 8 0 R /Matrix [1 0 0 1 0 0]>>>> /ColorSpace <</Spot 9 0 R /Many [/DeviceN [/A /B] /DeviceRGB 13 0 R <</Subtype /DeviceN /Colorants <</A 9 0 R>> /MixingHints <</Solidities <</A 1>>>>>>]>> /XObject <</Im 10 0 R>> /ExtGState <</Soft <</SMask <</S /Luminosity /G 12 0 R>> /HT <</Type /Halftone /HalftoneType 5 /Default <</HalftoneType 1 /Frequency 60 /Angle 45 /SpotFunction /Round>> /Note (left)>>>>>> /ProcSet [/PDF]>>",
            "<</T3 <</Type /Font /Subtype /Type3 /FontBBox [0 0 1 1] /FontMatrix [1 0 0 1 0 0] /FirstChar 97 /LastChar 97 /Widths [1] /Encoding <</Differences [97 /square]>> /CharProcs <</square 14 0 R>> /Resources 5 0 R>>>>",
            Stream("/Type /Pattern /PatternType 1 /PaintType 1 /TilingType 1 /BBox [0 0 5 5] /XStep 5 /YStep 5 /Resources 5 0 R", "0 1 0 rg 0 0 5 5 re f"),
            $"<</ShadingType 2 /ColorSpace /DeviceRGB /Coords [40 0 60 0] /Extend [true true] /Function <</FunctionType 3 /Domain [0 1] /Bounds [0.5] /Encode [0 1 0 1] /Functions [{tint.Replace("[1 1 1]", "[1 0 0]")} {tint.Replace("[1 1 1]", "[1 0 0]")}]>>>>",
            $"[/Separation /Spot /DeviceRGB {tint}]",
            Stream("/Type /XObject /Subtype /Image /Width 1 /Height 1 /BitsPerComponent 8 /ColorSpace [/Indexed /DeviceRGB 0 <00FF00>] /SMask 11 0 R /F []", "\0"),
            Stream("/Type /XObject /Subtype /Image /Width 1 /Height 1 /BitsPerComponent 8 /ColorSpace /DeviceGray", "\u00ff"),
            Stream("/Type /XObject /Subtype /Form /BBox [0 0 200 100] /Group <</S /Transparency /CS /DeviceGray>>", "1 g 0 0 200 100 re f"),
            Stream("/FunctionType 4 /Domain [0 1 0 1] /Range [0 1 0 1 0 1]", "{pop pop 1 0 1}"), Stream("", "1 0 d0 0 0 1 1 re f"));
        var expected = IndependentReader.Render(file);
        foreach (bool touched in new[] { false, true })
        {
            var source = PdfDocument.Open(file);
            if (touched) _ = source.Catalog;
            var target = new PdfDocument();
            target.AddPage(new PageSize(200, 100)).Graphics.DrawPage(source.Pages[0], 0, 0, 200);
            byte[] saved = TestOutput.Record(target.ToArray());
            var drawn = IndependentReader.Render(saved);
            (byte, byte, byte)[] colors = [Black, (0, 255, 0), (255, 0, 0), (255, 0, 0), (0, 255, 0), (0, 0, 255), (255, 0, 255)];
            for (int i = 0; i < colors.Length; i++)
            {
                Equal(colors[i], expected.Pixel(10 + 20 * i, 10), $"control: thing {i};");
                Equal(colors[i], drawn.Pixel(10 + 20 * i, 10), $"thing {i};");
            }
            var form = Forms(PdfDocument.Open(saved).Pages[0]).Single();
            Equal("Transparency DeviceRGB True", $"{form.Dictionary.GetDict("Group")!.GetName("S")} {form.Dictionary.GetDict("Group")!.GetName("CS")} {(form.Dictionary.GetDict("Group")!.Get("I") as PdfBool)?.Value}", "the group of the page:");
            // The filters by their short name, which some viewers read: none here.
            True(((PdfStream)form.Dictionary.GetDict("Resources")!.GetDict("XObject")!.Get("Im")!).Dictionary.ContainsKey("F"), "/F, where it names filters");
            var halftone = form.Dictionary.GetDict("Resources")!.GetDict("ExtGState")!.GetDict("Soft")!.GetDict("HT")!;
            Equal("Default HalftoneType Type", string.Join(" ", halftone.Entries.Keys.Order(StringComparer.Ordinal)));
        }
    }

    /// <summary>The catalog is known by what it is, also where it does not say so and is named in a new way.</summary>
    [Fact]
    public static void ACatalogWithoutATypeStaysBehindToo()
    {
        var source = Pages("x");
        source.Catalog.Remove("Type");
        source.Catalog["Secret"] = new PdfString("SECRET-CATALOG"u8.ToArray());
        source.Pages[0].Dictionary.GetDict("Resources")!["XObject"] = new PdfDictionary { ["X"] = new PdfRef(source.Catalog) };
        source.Pages[0].Dictionary["Contents"] = new PdfRef(PdfStream.Create("/X Do"u8.ToArray()));
        var target = new PdfDocument();
        target.AddPage().Graphics.DrawPage(source.Pages[0], 0, 0, 100);
        Assert.DoesNotContain("SECRET", PageTests.Reachable(target.ToArray()).Text);
    }

    /// <summary>Dictionaries that lead back to themselves by a reference come as they are, and one that holds itself or is nested too deep is refused, each time.</summary>
    [Fact]
    public static void ResourcesWithoutAnEndAreRefusedOrCopied()
    {
        var target = new PdfDocument();
        var g = target.AddPage().Graphics;
        var ring = PdfDocument.Open(Raw("/XObject 3 0 R /Font 3 0 R /ExtGState <</G 5 0 R>>", ("", "0 0 9 9 re f"u8.ToArray()), ("/Resources 5 0 R /Self <</Again 5 0 R>>", [])));
        g.DrawPage(ring.Pages[0], 0, 0, 100);
        RoundTrip(target);
        g = target.Pages[0].Graphics;
        foreach (int depth in new[] { 0, 200 })
        {
            var source = Pages("x");
            var resources = source.Pages[0].Dictionary.GetDict("Resources")!;
            if (depth == 0)
            {
                // Of a kind of which everything comes, used or not.
                var space = new PdfArray();
                space.Items.Add(space);
                resources["ColorSpace"] = new PdfDictionary { ["Ring"] = space };
            }
            else
            {
                PdfObject inner = new PdfArray(1.0);
                for (int i = 0; i < depth; i++) inner = new PdfArray(new[] { inner });
                resources["ColorSpace"] = new PdfDictionary { ["Deep"] = new PdfRef(inner) };
            }
            for (int i = 0; i < 2; i++)
            {
                string message = Assert.Throws<InvalidOperationException>(() => g.DrawPage(source.Pages[0], 0, 0, 100)).Message;
                Assert.Contains("cannot be drawn on another", message);
            }
        }
        // The same in the resources of a form in the page, and a font there that a source in strict mode cannot read.
        foreach (bool strict in new[] { false, true })
        {
            var source = PdfDocument.Open(RawPdf.Build("/Root 1 0 R", "<</Type /Catalog /Pages 2 0 R>>", "<</Type /Pages /Count 1 /Kids [3 0 R]>>",
                "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 100] /Contents 7 0 R /Resources <</XObject <</X 4 0 R>>>>>>",
                RawPdf.Stream("/Type /XObject /Subtype /Form /BBox [0 0 9 9] /Resources 5 0 R", []), "<</ExtGState <</G 6 0 R>>>>", strict ? "<</Type /ExtGState /LW ) >>" : "<</Type /ExtGState>>", RawPdf.Stream("", "/X Do"u8.ToArray())), new PdfOpenOptions { Strict = strict });
            if (!strict)
            {
                var state = new PdfDictionary();
                state["SMask"] = state;
                ((PdfStream)source.Pages[0].Dictionary.GetDict("Resources")!.GetDict("XObject")!.Get("X")!).Dictionary.GetDict("Resources")!.GetDict("ExtGState")!["G"] = state;
            }
            for (int i = 0; i < 3; i++) Assert.ThrowsAny<Exception>(() => g.DrawPage(source.Pages[0], 0, 0, 100));
        }
        Equal(1, Forms(g.Page).Count, "forms:");
    }

    // ---- the warning of what is not drawn ------------------------------------------------------------------------------

    [Theory]
    [InlineData("/Subtype /Link /Border [0 0 1]", 0)]
    [InlineData("/Subtype /Popup /AP <</N 5 0 R>>", 0)]
    [InlineData("/Subtype /Link /AP <</N 5 0 R>>", 0)]
    [InlineData("/Subtype /Text", 1)]
    [InlineData("/Subtype /Square /C [1 0 0]", 1)]
    [InlineData("/Subtype /FreeText /Contents (a) /DA (/Helv 12 Tf)", 1)]
    [InlineData("/Subtype /Square /F 2", 0)]
    [InlineData("/Subtype /Stamp", 0)]
    [InlineData("/Subtype /Stamp /AP <</N 5 0 R>>", 1)]
    [InlineData("/Subtype /Stamp /AP <</N 5 0 R>> /F 2", 0)]
    [InlineData("/Subtype /Stamp /AP <</N 5 0 R>> /F 32", 0)]
    [InlineData("/Subtype /Stamp /AP <</N 5 0 R>> /F 36", 1)]
    [InlineData("/Subtype /Widget /FT /Tx /T (a) /AP <</N 5 0 R>>", 0)]
    [InlineData("/Subtype /Widget /FT /Tx /T (a) /V () /AP <</N 5 0 R>>", 0)]
    [InlineData("/Subtype /Widget /FT /Tx /T (a) /V (filled in)", 1)]
    [InlineData("/Subtype /Widget /Parent <</FT /Tx /T (a) /V (filled in)>>", 1)]
    [InlineData("/Subtype /Widget /FT /Tx /T (a) /AP <</N 5 0 R>> /MK <</BC [0]>>", 1)]
    [InlineData("/Subtype /Widget /FT /Btn /T (a) /V /Yes /AS /Yes /AP <</N <</Yes 5 0 R>>>>", 1)]
    [InlineData("/Subtype /Widget /FT /Btn /T (a) /V /Off /AS /Off /AP <</N <</Yes 5 0 R>>>>", 0)]
    public static void AWarningSaysOnceThatSomethingVisibleIsLeftOut(string annotation, int warnings)
    {
        var source = PdfDocument.Open(RawPdf.Build("/Root 1 0 R", "<</Type /Catalog /Pages 2 0 R>>", "<</Type /Pages /Count 3 /Kids [3 0 R 6 0 R 7 0 R]>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 100]>>", $"<</Type /Annot /Rect [0 0 50 50] {annotation}>>",
            RawPdf.Stream("/Type /XObject /Subtype /Form /BBox [0 0 50 50]", "0 0 50 50 re f"u8.ToArray()), "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 100] /Annots [4 0 R]>>", "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 100] /Annots [4 0 R]>>"));
        var target = new PdfDocument();
        var g = target.AddPage().Graphics;
        g.DrawPage(source.Pages[0], 0, 0, 100);
        Equal(0, target.Warnings.Count, "of a page without any:");
        for (int i = 0; i < 2; i++) g.DrawPage(source.Pages[1], 0, 0, 100);
        g.DrawPage(source.Pages[2], 0, 0, 100);
        Equal(warnings, target.Warnings.Count, "warnings:");
        if (warnings > 0) True(target.Warnings[0].Kind == PdfWarningKind.AnnotationsNotDrawn && target.Warnings[0].Message.StartsWith("Page 2 of another document was drawn on a page without 1 thing that", StringComparison.Ordinal), target.Warnings[0].Message);
        Equal(0, source.Warnings.Count, "warnings of the source:");
    }

    [Fact]
    public static void AFormThatIsFlattenedIsDrawnWithItsValues()
    {
        var source = PdfDocument.Open(Asset("form.pdf"));
        source.Form["name"].SetValue("Ada Lovelace");
        source.Form.Flatten();
        var target = new PdfDocument();
        target.AddPage().Graphics.DrawPage(source.Pages[0], 0, 0, 500);
        Equal(0, target.Warnings.Count, "warnings:");
        if (IndependentReader.Name is not null) Assert.Contains("Ada Lovelace", IndependentReader.TextOf(target.ToArray()));
    }
}
