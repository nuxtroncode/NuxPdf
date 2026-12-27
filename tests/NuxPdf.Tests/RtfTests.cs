using System.Text.RegularExpressions;
using System.Xml.Linq;
using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

public static class RtfTests
{
    [Fact]
    public static void RtfExport()
    {
        var doc = new Document { Title = "T{itle}" };
        var s = doc.AddSection();
        s.Footer.AddParagraph().AddText("Page ").AddPageNumber().AddText(" / ").AddPageCount();
        s.AddHeading("Caf\u00E9 \u2713 \\ {braces}");
        s.AddParagraph().AddText("plain ").AddBold("bold").AddLink(" link", "https://example.org/");
        s.AddBullet("item");
        var t = s.AddTable();
        t.AddColumn(100); t.AddColumn();
        t.AddHeaderRow("A", "B");
        t.AddRow().AddCell("tall", rowSpan: 2);
        t.Rows[^1].AddCell("x");
        t.AddRow("y");
        s.AddImage(PdfImage.FromFile(Asset("logo.png")), 60);
        string rtf = doc.ToRtf();
        True(rtf.StartsWith("{\\rtf1") && rtf.TrimEnd().EndsWith("}"), "is an RTF document");
        True(rtf.All(c => c < 128), "output is pure ASCII");
        int depth = 0; bool balanced = true;
        for (int i = 0; i < rtf.Length; i++)
        {
            if (rtf[i] == '\\') { i++; continue; }
            if (rtf[i] == '{') depth++;
            if (rtf[i] == '}' && --depth < 0) balanced = false;
        }
        True(balanced && depth == 0, "braces are balanced");
        True(rtf.Contains("Caf\\u233?") && rtf.Contains("\\u10003?") && rtf.Contains("\\\\ \\{braces\\}"), "text is escaped");
        True(rtf.Contains("{\\title T\\{itle\\}}"), "title written");
        True(rtf.Contains("\\fldinst PAGE}") && rtf.Contains("\\fldinst NUMPAGES}") && rtf.Contains("HYPERLINK \"https://example.org/\""), "fields written");
        True(rtf.Contains("\\trhdr") && rtf.Contains("\\clvmgf") && rtf.Contains("\\clvmrg"), "table header and vertical merge written");
        Equal(3, System.Text.RegularExpressions.Regex.Matches(rtf, @"\\row\b").Count, "three table rows");
        True(rtf.Contains("\\pngblip") && rtf.Contains("89504E47"), "image embedded");
        True(rtf.Contains("\\s1\\outlinelevel0"), "heading style applied");
    }

    [Fact]
    public static void RtfIsTheSameUnderEveryCulture()
    {
        // A web application often gives each request the culture of its visitor. A bullet hangs in its indent,
        // which is a negative length, and Swedish, Norwegian and Finnish write the minus sign as U+2212.
        static string Produce()
        {
            var doc = new Document();
            var s = doc.AddSection();
            s.AddBullet("item");
            var hanging = s.AddParagraph("A hanging indent, 1,5 and 2.5.");
            hanging.LeftIndent = 24.5;
            hanging.FirstLineIndent = -24.5;
            hanging.LineSpacing = 1.15;
            s.AddTable().AddRow("a", "b");

            // Values nobody means to set, in the other places where the writer puts a number that can be negative:
            // the space above a paragraph, and the depth of a table of contents.
            // What a word processor makes of them is its affair; the file must still be the same file.
            var odd = s.AddParagraph("Odd values.");
            odd.TextStyle.Color = new PdfColor(0.2, 0.5, 0.9);
            odd.SpaceBefore = -3;
            s.AddTableOfContents().MaxLevel = -2;
            return doc.ToRtf();
        }
        var saved = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
            string expected = Produce();
            True(expected.Contains("\\fi-490") && expected.Contains("\\fi-360"), "sanity: the two negative indents are written with an ASCII minus sign");
            foreach (string negative in new[] { "\\sb-60", "TOC \\\\o \"1--2\"" })
                True(expected.Contains(negative), $"sanity: the file holds {negative}, a negative number with an ASCII minus sign");
            foreach (var name in new[] { "sv-SE", "nb-NO", "fi-FI", "de-DE", "fr-FR", "tr-TR", "ar-SA", "fa-IR" })
            {
                System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo(name);
                string rtf = Produce();
                True(rtf.All(c => c < 128), "output is pure ASCII under " + name);
                Equal(expected, rtf, "culture " + name);
            }
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = saved; }
    }

    [Fact]
    public static void TheReadmeAndTheDocumentationCommentsSayThatRtfExportIsExperimental()
    {
        // The output has been looked at only briefly in Microsoft Word, so wherever a developer meets the export it says so.
        string readme = File.ReadAllText(Path.Combine(GuideSamples.RepositoryRoot, "README.md")).Replace("\r\n", "\n");
        Assert.Contains("## RTF\n\n**RTF export is experimental.**", readme);

        // Every public method of Document that writes RTF, those added later included.
        var comments = XDocument.Load(Path.ChangeExtension(typeof(Document).Assembly.Location, ".xml")).Descendants("member").ToList();
        var methods = typeof(Document).GetMethods().Where(method => method.Name.Contains("Rtf")).ToList();
        True(methods.Count >= 3, "ToRtf, SaveRtf and SaveRtfAsync");
        foreach (var method in methods)
        {
            string name = "M:NuxPdf.Layout.Document." + method.Name;
            var comment = comments.SingleOrDefault(member => ((string)member.Attribute("name")!).Split('(')[0] == name);
            True(comment != null, $"{method.Name} has a documentation comment");
            Assert.Contains("RTF export is experimental", comment!.Value);
        }
    }

    // ---- from the code review; a test with a KnownDefect trait starts to fail when its ticket is fixed ----

    [Fact]
    public static void ADoubleQuoteInALinkAddressDoesNotEndTheRtfField()
    {
        var doc = new Document();
        doc.AddSection().AddParagraph().AddLink("search", "https://example.org/?q=\"x\"");
        // The address is written in quotes inside the field instruction, so its own quotes must be escaped or encoded.
        string instruction = Regex.Match(doc.ToRtf(), @"HYPERLINK ([^}]*)\}").Groups[1].Value;
        True(instruction.StartsWith("\"https://example.org/?q="), "the link is written as a HYPERLINK field");

        // Before NUXPDF-29: HYPERLINK "https://example.org/?q="x"" - the address ended at the second quote.
        Assert.Equal(2, Regex.Matches(instruction, @"(?<!\\)""").Count);
        Assert.Equal("\"https://example.org/?q=%22x%22\"", instruction);
    }

    [Theory]
    [InlineData("https://example.org/a\\b", "https://example.org/a%5Cb")]
    [InlineData("https://example.org/{x}", "https://example.org/%7Bx%7D")]
    [InlineData("https://example.org/}}{\\par}{\\b ", "https://example.org/%7D%7D%7B%5Cpar%7D%7B%5Cb%20")]
    [InlineData("docs/übersicht.pdf", "docs/%C3%BCbersicht.pdf")]
    [InlineData("docs/%C3%BCbersicht.pdf", "docs/%C3%BCbersicht.pdf")]
    [InlineData("https://www.nuxpdf.com", "https://www.nuxpdf.com")]
    public static void ALinkAddressIsWrittenIntoTheRtfFieldAsAUri(string given, string written)
    {
        var doc = new Document();
        doc.AddSection().AddParagraph().AddText("before ").AddLink("the link", given).AddText(" after");
        string rtf = doc.ToRtf();
        True(rtf.Contains("{\\field{\\*\\fldinst HYPERLINK \"" + written + "\"}{\\fldrslt {"), "the field holds the encoded address: " + rtf);
        // Groups still pair up, so the text after the link is not swallowed by the field or lost.
        int depth = 0;
        for (int i = 0; i < rtf.Length; i++)
        {
            if (rtf[i] == '\\') { i++; continue; }
            if (rtf[i] == '{') depth++;
            if (rtf[i] == '}') { depth--; True(depth >= 0, "a group is closed that was not opened, at " + i); }
        }
        Equal(0, depth, "every group is closed;");
        int field = rtf.IndexOf("the link}}}", StringComparison.Ordinal);
        True(field > 0 && rtf.IndexOf(" after}", field, StringComparison.Ordinal) > field, "the text after the link follows the field: " + rtf);
    }

    // ---- bookmarks (NUXPDF-140) ----

    /// <summary>The words of the paragraph a link to the bookmark leads to, and how often its name is defined.</summary>
    private static (string Words, int Times) Target(string rtf, string bookmark)
    {
        var starts = Regex.Matches(rtf, @"\{\\\*\\bkmkstart bm_" + bookmark + @"_\d+\}[^\n]*");
        return (string.Join("|", starts.Select(start => Regex.Match(start.Value, @"\{\\f\d[^ ]* ([^}]*)\}").Groups[1].Value)), starts.Count);
    }

    [Fact]
    public static void ABookmarkThatTwoParagraphsHaveIsDefinedOnceAtTheLastInTheText()
    {
        var doc = new Document();
        var first = doc.AddSection();
        first.AddParagraph().AddInternalLink("go", "twice").AddPageReference("header");
        first.AddParagraph("one").Bookmark = "twice";
        first.AddTable().AddRow().AddCell().AddParagraph("two").Bookmark = "twice";
        first.AddTextFrame(0, 0, 100).Content.AddParagraph("three").Bookmark = "twice";
        first.Header.AddParagraph("above").Bookmark = "header";
        first.Footer.AddParagraph("below").Bookmark = "header";
        first.Footer.AddParagraph("foot").Bookmark = "both";
        var second = doc.AddSection();
        second.Header.AddParagraph("later").Bookmark = "header";
        second.Header.AddParagraph("head").Bookmark = "twice";
        second.AddParagraph("text").Bookmark = "both";
        string rtf = doc.ToRtf();
        Equal(("three", 1), Target(rtf, "twice"), "the last in the text");
        Equal(("above", 1), Target(rtf, "header"), "the first in a header or footer, where the text has none");
        Equal(("text", 1), Target(rtf, "both"), "the text before a footer");
    }

    [Fact]
    public static void AParagraphThatIsInTheDocumentTwiceDefinesItsBookmarksOnce()
    {
        var doc = new Document();
        var section = doc.AddSection();
        var heading = section.AddHeading("Shared");
        heading.Bookmark = "shared";
        section.Blocks.Add(heading);
        string rtf = doc.ToRtf();
        Equal(2, Regex.Matches(rtf, @"Shared\}").Count, "the text is there twice");
        Equal(("Shared", 1), Target(rtf, "shared"), "its own bookmark");
        Equal(1, Regex.Matches(rtf, @"\\bkmkstart _Toc000001\}").Count, "that of a heading");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void AParagraphThatIsInAHeaderAndInTheTextHasItsBookmarksInTheText(bool inALaterSection)
    {
        // NUXPDF-198: they were in the header. In the PDF links lead to the text.
        var doc = new Document();
        var section = doc.AddSection();
        var heading = section.Header.AddHeading("Shared");
        heading.Bookmark = "shared";
        section.Footer.AddParagraph("Below").Bookmark = "footer";
        section.AddParagraph().AddInternalLink("go", "shared");
        (inALaterSection ? doc.AddSection() : section).AddTable().AddRow().AddCell().Blocks.Add(heading);
        string rtf = doc.ToRtf();
        int header = rtf.IndexOf("{\\header ", StringComparison.Ordinal), text = rtf.IndexOf("\\intbl", StringComparison.Ordinal);
        Equal(("Shared", 1), Target(rtf, "shared"), "its own bookmark");
        Equal(1, Regex.Matches(rtf, @"\\bkmkstart _Toc\d+\}[^\n]*Shared").Count, "that of a heading");
        True(header >= 0 && rtf.IndexOf("\\bkmkstart bm_shared", StringComparison.Ordinal) > text && Regex.Match(rtf, @"\\bkmkstart _Toc\d+\}[^\n]*Shared").Index > text, "both are in the cell");
        Equal(("Below", 1), Target(rtf, "footer"), "one that is in a footer only");
    }

    private static int[] CellEdges(double?[] columns, double padding = 4, double textWidth = 468)
    {
        var doc = new Document { Font = PdfFontFamily.Helvetica };
        doc.PageSetup.Margins = new Margins(72, (612 - textWidth) / 2, 72, (612 - textWidth) / 2);
        var table = doc.AddSection().AddTable();
        table.CellPadding = padding;
        foreach (var width in columns) table.Columns.Add(new TableColumn { Width = width });
        table.AddRow(columns.Select(_ => "Text").ToArray());
        return Regex.Matches(doc.ToRtf(), @"\\cellx(\d+)").Select(match => int.Parse(match.Groups[1].Value)).ToArray();
    }

    [Theory]
    [InlineData(new double[] { 468, 0 }, 4, "8976 9360")]        // of 488 points, made narrower to the 468 there are
    [InlineData(new double[] { 300, 0, 300 }, 4, "4529 4831 9360")]
    [InlineData(new double[] { 460, 0 }, 4, "8970 9360")]        // eight points are the padding alone
    [InlineData(new double[] { 450, 0 }, 4, "9000 9360")]        // enough for the content, and as it was
    [InlineData(new double[] { 100, 0, 0 }, 4, "2000 5680 9360")]
    public static void AColumnThatTheOthersLeaveNothingHasRoomForALetter(double[] columns, double padding, string edges) =>
        // NUXPDF-198: its cells had no width, and a word processor shows nothing of them. 0 stands for a column without a width.
        Equal(edges, string.Join(" ", CellEdges(columns.Select(width => width == 0 ? (double?)null : width).ToArray(), padding)));

    [Fact]
    public static void ColumnsWithoutWidthsShareASmallTableAsBefore() =>
        Equal("40 80 120", string.Join(" ", CellEdges([null, null, null], textWidth: 6)));

    [Fact]
    public static void NoColourHasANumberThatRtfCannotHold()
    {
        // NUXPDF-198: the numbers go up to 32,767. The colours are all different, and more than there are numbers.
        var doc = new Document { Font = PdfFontFamily.Helvetica };
        var section = doc.AddSection();
        const int count = 40_000;
        PdfColor Colour(int i) => PdfColor.FromRgb((byte)(i % 199), (byte)(i / 199 % 199), (byte)(255 - i % 251));
        for (int i = 0; i < count; i++) section.AddParagraph("").AddText("x", new TextStyle { Color = Colour(i) });
        string rtf = doc.ToRtf();
        var table = Regex.Matches(rtf, @"\\red(\d+)\\green(\d+)\\blue(\d+);").Select(match => Enumerable.Range(1, 3).Select(part => int.Parse(match.Groups[part].Value)).ToArray()).ToList();
        True(table.Count is > 28_000 and <= 32_766, $"{table.Count} colours in the table");
        var used = Regex.Matches(rtf, @"\\cf(\d+) x").Select(match => int.Parse(match.Groups[1].Value)).ToList();
        Equal(count, used.Count);
        for (int i = 0; i < count; i++)
        {
            var given = Colour(i);
            int[] parts = table[used[i] - 1], wanted = [(int)Math.Round(given.R * 255), (int)Math.Round(given.G * 255), (int)Math.Round(given.B * 255)];
            int off = Enumerable.Range(0, 3).Max(part => Math.Abs(parts[part] - wanted[part]));
            True(off <= (i < 28_000 ? 0 : 9), $"colour {i} is {string.Join(" ", parts)} and not {string.Join(" ", wanted)}");
        }
    }

    [Fact]
    public static void NoMeasureIsMoreThanAWordProcessorTakes()
    {
        // NUXPDF-198: a spacer without an end was a line of -2,147,483,647 twips.
        var doc = new Document { Font = PdfFontFamily.Helvetica };
        var section = doc.AddSection();
        section.AddSpacer(double.PositiveInfinity);
        section.AddSpacer(5000);
        section.AddSpacer(700);
        section.AddHorizontalLine().SpaceBefore = double.PositiveInfinity;
        var table = section.AddTable();
        (table.SpaceBefore, table.SpaceAfter) = (double.PositiveInfinity, double.PositiveInfinity);
        var cell = table.AddRow().AddCell("cell");
        cell.AddSpacer(5000);
        cell.AddSpacer(700);
        var frame = section.AddTextFrame(0, 0, 100).Content;
        frame.AddSpacer(double.PositiveInfinity);
        frame.AddSpacer(700);
        frame.AddSpacer(600);
        section.AddParagraph("text").LineHeight = 5000;
        string rtf = doc.ToRtf();
        // Space that fills the page ends it. Where it cannot, in a cell or a text frame, space too tall for a page is a point high.
        Equal("20 20 20 20 20 1 20 20 12000 31680", string.Join(" ", Regex.Matches(rtf, @"\\sl-(\d+)").Select(match => match.Groups[1].Value)));
        True(Regex.Matches(rtf, @"\\[a-z]+(-?\d+)").All(match => Math.Abs(long.Parse(match.Groups[1].Value)) <= 31_680), "no number is larger");
    }

    [Theory]
    [InlineData("a\nb", "a\\line b")]
    [InlineData("a\u2028b\u2029c", "a\\line b\\line c")]
    [InlineData("a\n", "a")]
    [InlineData("a\r\n", "a")]
    [InlineData("a\r", "a")]
    [InlineData("a\u2029", "a")]
    [InlineData("a\n\n", "a\\line ")]
    [InlineData("a\r\r\n", "a\\line ")]
    [InlineData("a\r\r", "a\\line ")]
    [InlineData("a\r\r  ", "a\\line   ")]
    [InlineData("a\n  ", "a  ")]
    [InlineData("a\r\n  ", "a  ")]
    [InlineData("a\r  ", "a  ")]
    [InlineData("\n", "")]
    [InlineData("a\n b", "a\\line  b")]
    public static void AParagraphHasTheLinesOfThePdf(string text, string expected)
    {
        var doc = new Document { Font = PdfFontFamily.Helvetica };
        doc.AddSection().AddParagraph(text);
        Equal(expected, Regex.Match(doc.ToRtf(), @"\\pard\\plain[^{]*\{\\f0\\fs22\\cf1 (.*)\}\\par").Groups[1].Value);
    }

    [Theory]
    [InlineData(new[] { "a", "\n" }, 0)]
    [InlineData(new[] { "a\r", "\n" }, 0)]
    [InlineData(new[] { "a\r", "  " }, 0)]
    [InlineData(new[] { "a\r", "\n  ", "" }, 0)]
    [InlineData(new[] { "a", "break" }, 0)]
    [InlineData(new[] { "a\r", "break" }, 0)]
    [InlineData(new[] { "a", "break", " " }, 0)]
    [InlineData(new[] { "a", "break", "break" }, 1)]
    [InlineData(new[] { "a\n", "break" }, 1)]
    [InlineData(new[] { "a", "break", "b" }, 1)]
    [InlineData(new[] { "a\r", "b" }, 1)]
    public static void ALineBreakThatEndsAParagraphOfSeveralTextsIsNotWritten(string[] texts, int breaks)
    {
        var doc = new Document { Font = PdfFontFamily.Helvetica };
        var p = doc.AddSection().AddParagraph();
        foreach (string text in texts) if (text == "break") p.AddLineBreak(); else p.AddText(text);
        Equal(breaks, Regex.Count(doc.ToRtf(), @"\\line "));
    }

    [Fact]
    public static void TheTitleAndAMarkerAreOneLine()
    {
        var doc = new Document { Title = "One\r\ntwo\nthree\rfour\u2028five", Author = "A\nB", Subject = "C\u2029D" };
        doc.AddSection().AddParagraph("text").ListMarker = "1\n2";
        string rtf = doc.ToRtf();
        Assert.Contains("{\\title One two three four five}", rtf);
        Assert.Contains("{\\author A B}{\\subject C D}", rtf);
        Assert.Contains("1 2\\tab }", rtf);
        Assert.DoesNotContain("\\line ", rtf);
    }

    [Fact]
    public static void WhereTheMarginsLeaveNoWidthColumnsAndPicturesStillHaveOne()
    {
        var doc = new Document { PageSetup = new PageSetup { Size = new PageSize(100, 300), Margins = new Margins(60) } };
        var s = doc.AddSection();
        var t = s.AddTable();
        t.AddColumn(); t.AddColumn(30);
        t.AddRow("a", "b");
        s.AddImage(PdfImage.FromFile(Asset("logo.png")));
        var edges = Regex.Matches(doc.ToRtf(), @"\\cellx(-?\d+)").Select(m => int.Parse(m.Groups[1].Value)).ToList();
        True(edges.Count == 2 && edges[0] > 0 && edges[1] > edges[0], $"the edges of the cells: {string.Join(", ", edges)}");
        Assert.Matches(@"\\picwgoal[1-9]", doc.ToRtf());
    }
}
