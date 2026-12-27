using System.Text;
using NuxPdf;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// NUXPDF-214. A page drawn on a page looks as it does by itself, whatever was drawn before it: a form begins with the
/// graphics state it is drawn in (ISO 32000-1, 8.10.1). An opacity fades it as a whole. The pages are drawn by PDFBox.
/// </summary>
public static class PlacedPageStateTests
{
    private static readonly PdfFont Font = new(PdfFontFamily.Arimo.Regular, 12);
    private static readonly PdfPen Dashed = new(PdfColor.Red, 9) { DashPattern = [3, 2] };
    private static readonly (byte, byte, byte) White = (255, 255, 255), Black = (0, 0, 0);

    /// <summary>A page of 200 by 200 points of another program: its content, its resources but the font F1, and other entries.</summary>
    private static PdfDocument Page(string content, string resources = "", string entries = "", params string[] more) => PdfDocument.Open(RawPdf.Build("/Root 1 0 R",
        ["<</Type /Catalog /Pages 2 0 R>>", "<</Type /Pages /Count 1 /Kids [3 0 R]>>",
         $"<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Resources <</Font <</F1 <</Type /Font /Subtype /Type1 /BaseFont /Helvetica>>>> {resources}>> /Contents 4 0 R {entries}>>",
         RawPdf.Stream("", Encoding.Latin1.GetBytes(content)), .. more]));

    // All of it is black and one point wide, as nothing else is said: text, an area, a line, a frame, and outlined text.
    private const string Plain = "BT /F1 30 Tf 10 150 Td (Total 1,250) Tj ET 20 90 40 40 re f 80 130 m 190 130 l S 90 90 50 30 re S BT 1 Tr /F1 40 Tf 10 30 Td (Line) Tj ET";
    private const string Opaque = "/ExtGState <</GS0 <</Type /ExtGState /ca 1 /CA 1>>>>";

    private static PdfGraphics Sheet(PdfDocument on) => on.AddPage(new PageSize(200, 240)).Graphics;

    private static string Pixels(RenderedPage page, int fromRow, int toRow)
    {
        var all = new StringBuilder();
        for (int row = fromRow; row < toRow; row++)
            for (int column = 0; column < page.Width; column++) all.Append(page.Pixel(column, row)).Append(column == page.Width - 1 ? '\n' : ' ');
        return all.ToString();
    }

    private static List<PdfStream> Forms(PdfDictionary? resources)
    {
        var forms = (resources?.GetDict("XObject")?.Entries ?? []).Values.Select(value => value.Resolve()).OfType<PdfStream>().Where(form => form.Dictionary.GetName("Subtype") == "Form").ToList();
        return [.. forms, .. forms.SelectMany(form => Forms(form.Dictionary.GetDict("Resources")))];
    }

    // ---- what was drawn before ----------------------------------------------------------------------------

    /// <summary>What a program can have drawn on the same graphics before, in the strip at the top.</summary>
    private static readonly (string What, Action<PdfGraphics> Draw)[] Before =
    [
        ("white text", g => g.DrawString("Annex", Font, PdfColor.White, 10, 20)),
        ("an area", g => g.DrawRectangle(null, PdfColor.Blue, 0, 0, 200, 30)),
        ("a thick dashed line", g => g.DrawLine(Dashed, 0, 10, 200, 10)),
        ("a path of both", g => g.DrawEllipse(Dashed, PdfColor.Green, 10, 10, 50, 15)),
        ("imitated bold text", g => g.DrawString("Annex", new PdfFont(Font.Face, 24) { SyntheticBold = true }, PdfColor.Red, 10, 25)),
        ("a row of dots", g => g.DrawRow('.', 9, 7, new PdfFont(Font.Face, 12) { SyntheticBold = true }, PdfColor.Red, 10, 20)),
        ("a justified line", g => g.DrawSpacedString("a b c", Font, PdfColor.Red, 10, 20, 9, 0)),
        ("text in a rectangle", g => g.DrawText("one two", Font, PdfColor.Red, new PdfRect(0, 0, 30, 30))),
        ("a saved state", g => { g.DrawLine(Dashed, 0, 10, 200, 10); g.Save(); }),
        ("a restored state", g => { g.DrawLine(Dashed, 0, 10, 200, 10); g.Save(); g.DrawRectangle(null, PdfColor.Red, 0, 0, 9, 9); g.Restore(); }),
        ("an opacity taken back", g => { g.SetOpacity(0.3); g.DrawString("Annex", Font, PdfColor.Red, 10, 20); g.SetOpacity(1); }),
    ];

    [Fact]
    public static void WhatWasDrawnBeforeChangesNothingInIt()
    {
        var page = Page(Plain).Pages[0];
        var target = new PdfDocument();
        Sheet(target).DrawPage(page, 0, 40, 200);
        foreach (var (_, draw) in Before)
        {
            var g = Sheet(target);
            draw(g);
            g.DrawPage(page, 0, 40, 200);
        }
        var drawn = IndependentReader.RenderAll(TestOutput.Record(target.ToArray()));
        string alone = Pixels(drawn[0], 40, 240);
        True(alone.Contains("(0, 0, 0)"), "the page is black");
        for (int i = 0; i < Before.Length; i++) True(alone == Pixels(drawn[i + 1], 40, 240), $"after {Before[i].What} the page looks as it does by itself");
    }

    /// <summary>All of the state that a page's own content can leave behind, for a page drawn over it and under it.</summary>
    [Fact]
    public static void WhatThePageBeneathLeavesBehindChangesNothingInIt()
    {
        var page = Page(Plain).Pages[0];
        const string left = "/G gs 1 0 0 rg 0 1 0 RG 9 w 1 J 1 j 1 M [5 5] 0 d /Perceptual ri 50 i 7 Tc 7 Tw 50 Tz 9 TL 5 Ts 3 Tr /F1 5 Tf .5 0 0 .5 9 9 cm q";
        const string state = "/ExtGState <</G <</ca .3 /CA .3 /BM /Multiply /SA true /OP true /op true /OPM 1 /SMask <</S /Alpha /G 5 0 R>>>>>>";
        var pages = new List<byte[]>();
        foreach (string content in new[] { "", left })
            foreach (var layer in new[] { PdfContentLayer.Over, PdfContentLayer.Under })
            {
                var target = Page(content, state, "", RawPdf.Stream("/Type /XObject /Subtype /Form /BBox [0 0 1 1] /Group <</S /Transparency>>", []));
                using (var g = target.Pages[0].CreateGraphics(layer)) g.DrawPage(page, 0, 0, 200);
                pages.Add(target.ToArray());
            }
        var drawn = pages.Select(file => Pixels(IndependentReader.Render(TestOutput.Record(file)), 0, 200)).ToList();
        True(drawn[0].Contains("(0, 0, 0)"), "the page is black");
        True(drawn.TrueForAll(one => one == drawn[0]), "the page looks the same on each");
    }

    /// <summary>Only what was changed is set back, so a letterhead that comes first takes no more than before.</summary>
    [Fact]
    public static void OnlyWhatWasChangedIsSetBack()
    {
        var page = Page(Plain).Pages[0];
        string After(Action<PdfGraphics> draw)
        {
            var g = Sheet(new PdfDocument());
            draw(g);
            int before = g.ContentSoFar.Length;
            g.DrawPage(page, 0, 0, 200);
            return g.ContentSoFar[before..].Replace("/Artifact BMC\nq 200 0 0 -200 0 200 cm ", "").Replace("/UbP1 Do Q\nEMC\n", "");
        }
        const string fill = "0 g ", line = "0 G 1 w [] 0 d ";
        void Text(PdfGraphics g) => g.DrawString("x", Font, PdfColor.White, 10, 20);
        void Line(PdfGraphics g) => g.DrawLine(Dashed, 0, 10, 200, 10);
        Equal("", After(_ => { }), "at first:");
        Equal(fill, After(Text), "after text:");
        Equal(line, After(Line), "after a line:");
        Equal(fill + line, After(g => { Text(g); Line(g); }), "after both:");
        Equal("", After(g => { g.Save(); Text(g); Line(g); g.Restore(); }), "after both were restored:");
        Equal(line, After(g => { Line(g); g.Save(); Text(g); g.Restore(); g.Restore(); }), "a line before the state was saved:");
        Equal("", After(g => g.DrawPage(page, 0, 0, 9)), "after a page:");
        // A call that is refused takes back what its callback did, and the states it restored.
        Equal(fill, After(g =>
        {
            Text(g);
            g.Save();
            Assert.Throws<InvalidTimeZoneException>(() => g.DrawPath(Dashed, null, _ => { g.Restore(); g.Restore(); Line(g); throw new InvalidTimeZoneException(); }));
            g.Restore();
        }), "after a refused call:");
    }

    // ---- opacity ------------------------------------------------------------------------------------------

    /// <summary>A page that sets its own opacity to 1, as many programs write each of theirs, and one with something covered on it. Neither shows more than its half.</summary>
    [Fact]
    public static void AnOpacityFadesThePageAsAWhole()
    {
        // Red, covered by blue on its right half, and a line over both.
        const string covered = "1 0 0 rg 20 20 160 160 re f 0 0 1 rg 100 20 80 160 re f 10 w 20 100 m 180 100 l S";
        var sources = new[]
        {
            Page(covered), Page("q /GS0 gs " + covered + " Q", Opaque),
            Page("/GS0 gs " + covered, Opaque, "/Group <</Type /Group /S /Transparency /CS /DeviceRGB>>"), new PdfDocument(),
        };
        var own = sources[^1].AddPage(new PageSize(200, 200)).Graphics;
        own.DrawRectangle(null, PdfColor.FromRgb(255, 0, 0), 20, 20, 160, 160);
        own.DrawRectangle(null, PdfColor.FromRgb(0, 0, 255), 100, 20, 80, 160);
        own.DrawLine(PdfPen.Black(10), 20, 100, 180, 100);
        var target = new PdfDocument();
        foreach (var source in sources)
        {
            var g = Sheet(target);
            // Between two with an opacity, the page as it is.
            foreach (double opacity in new[] { 0.5, 1, 0.2 })
            {
                g.Save();
                if (opacity < 1) g.SetOpacity(opacity);
                g.DrawPage(source.Pages[0], 0, opacity == 0.5 ? 0 : opacity == 1 ? 70 : 140, 60);
                g.Restore();
            }
        }
        byte[] file = TestOutput.Record(target.ToArray());
        var drawn = IndependentReader.RenderAll(file);
        for (int i = 0; i < drawn.Count; i++)
            foreach (var (top, opacity) in new[] { (0, 0.5), (70, 1.0), (140, 0.2) })
            {
                double paper = 255 * (1 - opacity);
                foreach (var (column, row, wanted) in new[] { (15, 15, (255, paper, paper)), (45, 15, (paper, paper, 255.0)), (15, 30, (paper, paper, paper)), (45, 30, (paper, paper, paper)), (2, 2, (255, 255, 255)) })
                {
                    var (r, g, b) = drawn[i].Pixel(column, top + row);
                    True(Math.Abs(r - wanted.Item1) < 3 && Math.Abs(g - wanted.Item2) < 3 && Math.Abs(b - wanted.Item3) < 3, $"source {i}, opacity {opacity}, at {column}, {row}: {(r, g, b)} and not {wanted}");
                }
            }
        // The page itself is one form for all three, and a second one that only draws it comes where it is no group already.
        Equal("2,2,1,2", string.Join(",", PdfDocument.Open(file).Pages.Select(page => Forms(page.Dictionary.GetDict("Resources")).Distinct(ReferenceEqualityComparer.Instance).Count())), "forms:");
    }

    [Fact]
    public static void AFadedLetterheadIsInTheFileOnce()
    {
        var source = Page(Plain);
        byte[] On(int pages, double opacity)
        {
            var target = new PdfDocument { Reproducible = true, CompressObjects = false };
            for (int i = 0; i < pages; i++) { var g = Sheet(target); g.SetOpacity(opacity); g.DrawPage(source.Pages[0], 0, 0, 200); }
            return target.ToArray();
        }
        byte[] opaque = On(300, 1), faded = On(300, 0.2);
        Equal(1, PdfDocument.Open(opaque).Pages.SelectMany(page => Forms(page.Dictionary.GetDict("Resources"))).Distinct(ReferenceEqualityComparer.Instance).Count(), "forms, opaque:");
        Equal(2, PdfDocument.Open(faded).Pages.SelectMany(page => Forms(page.Dictionary.GetDict("Resources"))).Distinct(ReferenceEqualityComparer.Instance).Count(), "forms, faded:");
        True(faded.Length - opaque.Length < 600, $"300 faded pages take {faded.Length:N0} bytes, and opaque ones {opaque.Length:N0}");
    }

    /// <summary>
    /// A page that multiplies with what is beneath it does so where it has no opacity. With one its group is not isolated, which says the
    /// same for that part. PDFBox does not look for it in a form that is no group itself, so that is read here and not drawn.
    /// </summary>
    [Fact]
    public static void APageStillBlendsWithWhatIsBeneath()
    {
        var page = Page("/M gs 1 0 0 rg 0 0 200 200 re f", "/ExtGState <</M <</BM /Multiply>>>>").Pages[0];
        var target = new PdfDocument();
        var g = Sheet(target);
        g.DrawRectangle(null, PdfColor.FromRgb(0, 0, 255), 0, 0, 100, 240);
        g.DrawPage(page, 0, 0, 200);
        Equal(Black, IndependentReader.Render(TestOutput.Record(target.ToArray())).Pixel(50, 50), "red multiplied with blue:");
        g = Sheet(target);
        g.SetOpacity(0.5);
        g.DrawPage(page, 0, 0, 200);
        var group = Forms(g.Page.Dictionary.GetDict("Resources"))[0].Dictionary.GetDict("Group")!;
        Equal("S,Type", string.Join(",", group.Entries.Keys.Order(StringComparer.Ordinal)), "neither isolated (/I) nor a knockout group (/K):");
    }

    /// <summary>A page with a faded page on it is drawn on another, and imported, as any page is.</summary>
    [Fact]
    public static void AFadedPageComesAlongWithThePageItIsOn()
    {
        var middle = new PdfDocument();
        var g = Sheet(middle);
        g.SetOpacity(0.5);
        g.DrawPage(Page("20 20 160 160 re f 1 g 20 20 160 160 re f 0 0 1 rg 60 60 80 80 re f").Pages[0], 0, 0, 200);
        middle = PdfDocument.Open(middle.ToArray());
        var target = new PdfDocument();
        Sheet(target).DrawPage(middle.Pages[0], 0, 0, 200);
        target.ImportPages(middle);
        foreach (var page in IndependentReader.RenderAll(TestOutput.Record(target.ToArray())))
        {
            Equal(White, page.Pixel(30, 30), "what is covered:");
            True(page.Pixel(100, 100) is { B: 255, R: > 124 and < 131 }, $"the middle: {page.Pixel(100, 100)}");
        }
    }

    // ---- fields -------------------------------------------------------------------------------------------

    /// <summary>The drawing of a field that sets no color stays black when the form is flattened, whatever the page and what is drawn on it leave behind.</summary>
    [Fact]
    public static void AFlattenedFieldLooksAsItDidByItself()
    {
        var source = PdfDocument.Open(RawPdf.Build("/Root 1 0 R",
            "<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [5 0 R]>>>>", "<</Type /Pages /Count 1 /Kids [3 0 R]>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Resources <</ExtGState <</G <</ca .3 /CA .3>>>>>> /Contents 4 0 R /Annots [5 0 R]>>",
            RawPdf.Stream("", "/G gs 1 0 0 rg 1 0 0 RG 9 w [5 5] 0 d q"u8.ToArray()),
            "<</Type /Annot /Subtype /Widget /FT /Btn /T (a) /F 4 /Rect [50 50 150 150] /AS /On /V /On /AP <</N <</On 6 0 R>>>>>>",
            RawPdf.Stream("/Type /XObject /Subtype /Form /BBox [0 0 100 100]", "0 0 50 100 re f 60 50 m 100 50 l S"u8.ToArray())));
        var g = source.Pages[0].Graphics;
        g.SetOpacity(0.2);
        g.DrawRectangle(Dashed, PdfColor.Green, 0, 0, 20, 20);
        source.Form!.Flatten();
        var drawn = IndependentReader.Render(TestOutput.Record(source.ToArray()));
        Equal(Black, drawn.Pixel(70, 100), "the area:");
        Equal(White, drawn.Pixel(130, 103), "beside the line, which is one point wide:");
        True(Enumerable.Range(112, 36).All(column => drawn.Pixel(column, 99) != White || drawn.Pixel(column, 100) != White), "the line has no gaps");
    }
}
