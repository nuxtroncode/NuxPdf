using System.Text;
using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// NUXPDF-214. A page drawn on a page looks as it does by itself, whatever was drawn before it: a form begins with the
/// graphics state it is drawn in (ISO 32000-1, 8.10.1). An opacity fades it as a whole. Nor does imitated bold text take the dashes of a line. The pages are drawn by PDFBox.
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
        // The same with nothing restored afterwards, which would hide what the call left.
        PdfGraphics? refused = null;
        Equal(fill, After(g =>
        {
            refused = g;
            Text(g);
            Assert.Throws<InvalidTimeZoneException>(() => g.DrawPath(Dashed, null, _ => { Line(g); g.SetOpacity(0.5); throw new InvalidTimeZoneException(); }));
        }), "after a refused call in the same state:");
        Equal(1, Forms(refused!.Page.Dictionary.GetDict("Resources")).Count, "forms, as the opacity was taken back too:");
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

    /// <summary>
    /// NUXPDF-215: what lies outside a page that is a transparency group by itself showed in some readers where the page was drawn turned,
    /// with an opacity or as an isolated group or a knockout group, or with something see-through on it. PDFBox shows two
    /// pixels of it at the edge of a group that has no clip around it. Other pages are drawn as they were.
    /// </summary>
    [Theory]
    [InlineData("", 1, false)]
    [InlineData("", 0.5, false)]
    [InlineData("/Group <</S /Transparency>>", 1, true)]
    [InlineData("/Group <</S /Transparency>>", 0.5, true)]
    [InlineData("/Group <</S /Transparency /I true>>", 0.5, true)]
    [InlineData("/Group <</S /Transparency /I true>>", 1, true)]
    [InlineData("/Group <</S /Transparency /K true>>", 1, true)]
    [InlineData("/Group <</S /Other>>", 0.5, false)]
    public static void NothingOutsideATurnedPageIsShown(string group, double opacity, bool clipped)
    {
        // The page is the middle of what is drawn on it.
        var page = Page("0 0 200 200 re f", "", "/CropBox [50 50 150 150] " + group).Pages[0];
        var target = new PdfDocument();
        var g = target.AddPage(new PageSize(200, 200)).Graphics;
        g.Rotate(20, 100, 100);
        if (opacity < 1) g.SetOpacity(opacity);
        g.DrawPage(page, 50, 50, 100, 100);
        Equal(clipped, g.ContentSoFar.Contains(" cm -0.005 -0.005 1.01 1.01 re W n /UbP1 Do Q"), "a clip half a point outside its edge:");
        var drawn = IndependentReader.Render(TestOutput.Record(target.ToArray()));
        var (cos, sin) = (Math.Cos(Math.PI / 9), Math.Sin(Math.PI / 9));
        int inside = 0;
        for (int row = 0; row < 200; row++)
            for (int column = 0; column < 200; column++)
            {
                double x = column + 0.5 - 100, y = row + 0.5 - 100, from = Math.Max(Math.Abs(cos * x + sin * y), Math.Abs(cos * y - sin * x));
                if (from > (clipped ? 52 : 55)) Equal(White, drawn.Pixel(column, row), $"outside the page, at {column}, {row}:");
                else if (from < 48 && drawn.Pixel(column, row).R is var gray && Math.Abs(gray - 255 * (1 - opacity)) < 2) inside++;
            }
        True(inside > 9000, $"{inside} pixels of the page are shown");
    }

    /// <summary>
    /// An upright page has no clip, whatever its opacity: readers cut it off right, and two clips on the same edge made white lines between
    /// pages that touch. Nor does the clip of a turned one lie on that edge.
    /// </summary>
    [Fact]
    public static void PagesThatTouchHaveNoClipOnTheirEdge()
    {
        var page = Page("0 0 200 200 re f", "", "/Group <</S /Transparency>>").Pages[0];
        string Clip(Action<PdfGraphics> before, double width = 50, double height = 50)
        {
            var g = Sheet(new PdfDocument());
            before(g);
            g.DrawPage(page, 0, 0, width, height);
            return System.Text.RegularExpressions.Regex.Match(g.ContentSoFar, @"cm ([^c]*re) W n /UbP1").Groups[1].Value;
        }
        Equal("", Clip(_ => { }), "upright:");
        Equal("", Clip(g => g.SetOpacity(0.5)), "with an opacity:");
        Equal("", Clip(g => { g.Translate(9, 9); g.Scale(2, -3); g.Rotate(90); }), "a quarter turn, mirrored:");
        Equal("", Clip(g => { g.Rotate(30); g.Rotate(60, 100, 100); }), "a quarter in two turns:");
        Equal("", Clip(g => { g.Save(); g.Rotate(30); g.Restore(); }), "a turn that was restored:");
        Equal("", Clip(g => Assert.Throws<InvalidTimeZoneException>(() => g.DrawPath(PdfPen.Black(), null, _ => { g.Rotate(30); throw new InvalidTimeZoneException(); }))), "a turn that was refused:");
        Equal("-0.01 -0.005 1.02 1.01 re", Clip(g => g.Rotate(30), 50, 100), "turned:");
        Equal("-0.005 -0.005 1.01 1.01 re", Clip(g => { g.Scale(2, 2); g.Rotate(30); }), "turned and scaled:");
        True(Clip(g => g.Transform(1, 0, 0.5, 1, 0, 0)).Length > 0, "skewed");

        // Twenty pages that touch, on fractions of a point: no line between them is lighter than without a group.
        var target = new PdfDocument();
        foreach (var source in new[] { Page("0 g -1000 -1000 3000 3000 re f", "", "/CropBox [50 50 150 150]"), Page("0 g -1000 -1000 3000 3000 re f", "", "/CropBox [50 50 150 150] /Group <</S /Transparency>>") })
        {
            var g = target.AddPage(new PageSize(360, 300)).Graphics;
            for (int i = 0; i < 5; i++) for (int k = 0; k < 4; k++) g.DrawPage(source.Pages[0], 20.3 + i * 60.37, 20.6 + k * 60.37, 60.37, 60.37);
        }
        var drawn = IndependentReader.RenderAll(TestOutput.Record(target.ToArray()));
        int white = Enumerable.Range(24, 234).Count(row => drawn[1].Pixel(50, row).R > 200) + Enumerable.Range(24, 290).Count(column => drawn[1].Pixel(column, 50).R > 200);
        Equal(0, white, "white pixels across the seams:");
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

    // ---- imitated bold text ---------------------------------------------------------------------------------

    /// <summary>Bold text is imitated with an outline, which takes no dashes from a pen that drew before it.</summary>
    [Fact]
    public static void ImitatedBoldTextHasNoDashes()
    {
        var bold = new PdfFont(Font.Face, 80) { SyntheticBold = true };
        var calls = new (string What, Action<PdfGraphics> Draw)[]
        {
            ("DrawString", g => g.DrawString("Bo", bold, PdfColor.Black, 10, 120)),
            ("DrawRow", g => g.DrawRow('B', 3, 60, bold, PdfColor.Black, 10, 120)),
            ("DrawText", g => g.DrawText("Bo", bold, PdfColor.Black, new PdfRect(10, 50, 190, 150))),
        };
        var target = new PdfDocument();
        foreach (var (_, draw) in calls)
            foreach (var pen in new[] { new PdfPen(PdfColor.Red, 9), Dashed })
            {
                var g = Sheet(target);
                g.DrawLine(pen, 0, 10, 200, 10);
                draw(g);
            }
        var drawn = IndependentReader.RenderAll(TestOutput.Record(target.ToArray())).Select(page => Pixels(page, 40, 240)).ToList();
        for (int i = 0; i < calls.Length; i++)
        {
            True(drawn[2 * i].Contains("(0, 0, 0)"), calls[i].What + " draws something");
            True(drawn[2 * i] == drawn[2 * i + 1], calls[i].What + " looks the same after a dashed pen");
        }
    }

    /// <summary>The dashes are set back where the page has them at that moment, and nothing is written where it has none.</summary>
    [Fact]
    public static void DashesAreSetBackOnlyWhereTheyAreLeft()
    {
        var bold = new PdfFont(Font.Face, 12) { SyntheticBold = true };
        void Line(PdfGraphics g) => g.DrawLine(Dashed, 0, 10, 200, 10);
        void Solid(PdfGraphics g) => g.DrawLine(PdfPen.Black(), 0, 10, 200, 10);
        void Text(PdfGraphics g) => g.DrawString("x", bold, PdfColor.Black, 10, 20);
        bool SetBack(Action<PdfGraphics> before)
        {
            var g = Sheet(new PdfDocument());
            before(g);
            int from = g.ContentSoFar.Length;
            Text(g);
            string text = g.ContentSoFar[from..];
            True(text.Contains("0.36 w 2 Tr ") || text.Contains("0.36 w [] 0 d 2 Tr "), text);
            return text.Contains(" d ");
        }
        foreach (var (what, wanted, before) in new (string, bool, Action<PdfGraphics>)[]
                 {
                     ("at first", false, _ => { }),
                     ("after a solid line", false, Solid),
                     ("after a dashed line", true, Line),
                     ("after a dashed line and a solid one", false, g => { Line(g); Solid(g); }),
                     ("after other bold text", false, g => { Line(g); Text(g); }),
                     ("in a saved state", true, g => { Line(g); g.Save(); }),
                     ("where the dashes are restored", true, g => { Line(g); g.Save(); Text(g); g.Restore(); }),
                     ("where they went with the state", false, g => { g.Save(); Line(g); g.Restore(); }),
                     ("after a refused dashed line", false, g => Assert.Throws<ArgumentOutOfRangeException>(() => g.DrawLine(Dashed, 0, double.NaN, 1, 1))),
                     ("after a refused solid line", true, g => { Line(g); Assert.Throws<ArgumentOutOfRangeException>(() => g.DrawLine(PdfPen.Black(), 0, double.NaN, 1, 1)); }),
                     ("after a refused dashed path", false, g => Assert.Throws<InvalidTimeZoneException>(() => g.DrawPath(Dashed, null, _ => { Line(g); throw new InvalidTimeZoneException(); }))),
                     ("after a refused path with bold text", true, g => { Line(g); Assert.Throws<InvalidTimeZoneException>(() => g.DrawPath(null, null, _ => { Text(g); throw new InvalidTimeZoneException(); })); }),
                     ("after a refused solid path", true, g => { Line(g); Assert.Throws<InvalidTimeZoneException>(() => g.DrawPath(PdfPen.Black(), null, _ => throw new InvalidTimeZoneException())); }),
                 })
            Equal(wanted, SetBack(before), what + ", dashes are set back:");
    }

    /// <summary>In a document, bold text of a family without a bold face comes after dashed rules, borders of paragraphs and those of tables.</summary>
    [Fact]
    public static void BoldTextOfADocumentHasNoDashesOfItsRulesAndBorders()
    {
        byte[] With(double[]? dashes)
        {
            var pen = new PdfPen(PdfColor.Red, 2) { DashPattern = dashes };
            var doc = new Document { Font = new PdfFontFamily(PdfFontFamily.Arimo.Regular), FontSize = 40 };
            var section = doc.AddSection();
            section.Add(new HorizontalLine { Pen = pen });
            section.AddParagraph().AddBold("Rule");
            var framed = section.AddParagraph();
            framed.Borders = Borders.All(pen);
            framed.AddBold("Frame");
            var table = section.AddTable();
            table.Border = pen;
            for (int row = 0; row < 2; row++)
                foreach (var cell in table.AddRow("", "").Cells) cell.AddParagraph().AddBold("Cell");
            section.AddParagraph().AddBold("After");
            return TestOutput.Record(doc.Render().ToArray());
        }
        // The rules and borders are red, and differ. The text is black.
        static string Black(byte[] file)
        {
            var page = IndependentReader.Render(file);
            var dark = new StringBuilder();
            for (int row = 0; row < page.Height; row++)
                for (int column = 0; column < page.Width; column++) if (page.Pixel(column, row) is { R: < 200 } pixel) dark.Append($"{column},{row}:{pixel.R} ");
            return dark.ToString();
        }
        string solid = Black(With(null));
        True(solid.Length > 10_000, "there is text");
        True(solid == Black(With([3, 6])), "the text looks the same with dashed rules and borders");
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
