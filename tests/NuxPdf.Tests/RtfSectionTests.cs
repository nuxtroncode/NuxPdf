using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>
/// What one section of an RTF file takes over from the one before it (NUXPDF-148). By the RTF specification a section
/// that defines no header shows the header of the section before it, and so with the footer. In the PDF it has none.
/// </summary>
public static class RtfSectionTests
{
    // An empty header or footer: a paragraph, as the specification asks for one, without text and a point high.
    private const string Empty = "\\pard\\plain\\sb0\\sa0\\sl-20\\slmult0\\fs2\\par\n";

    /// <summary>The sections of a file as they are written, from their \sectd to the next \sect.</summary>
    private static string[] SectionsOf(string rtf) =>
        Regex.Split(rtf, @"\\sect(?![a-z])").Select(part => part[part.IndexOf("\\sectd", StringComparison.Ordinal)..]).ToArray();

    /// <summary>What the header or the footer group of a section holds, or null when the section has no such group.</summary>
    private static string? GroupIn(string section, string word)
    {
        int start = section.IndexOf("{\\" + word + " ", StringComparison.Ordinal);
        if (start < 0) return null;
        int depth = 0;
        for (int i = start; i < section.Length; i++)
        {
            if (section[i] == '\\') i++;
            else if (section[i] == '{') depth++;
            else if (section[i] == '}' && --depth == 0) return section[(start + word.Length + 3)..i];
        }
        throw new InvalidOperationException("The group is not closed.");
    }

    /// <summary>What a reader of the file shows in each section: its own group, or else that of the section before it.</summary>
    private static List<string?> Shown(string rtf, string word)
    {
        var shown = new List<string?>();
        foreach (string section in SectionsOf(rtf)) shown.Add(GroupIn(section, word) ?? shown.LastOrDefault());
        return shown;
    }

    private static int Distance(string section, string word) => int.Parse(Regex.Match(section, @"\\" + word + @"(\d+)").Groups[1].Value);

    // One character for each section: H has a header, F a footer, B both, - neither.
    private static Document Sections(string sections)
    {
        var doc = new Document();
        for (int i = 0; i < sections.Length; i++)
        {
            var section = doc.AddSection();
            if (sections[i] is 'H' or 'B') section.Header.AddParagraph($"header{i}");
            if (sections[i] is 'F' or 'B') section.Footer.AddParagraph($"footer{i}");
            section.AddParagraph($"text{i}");
        }
        return doc;
    }

    private static void EachSectionShowsItsOwn(string sections)
    {
        string rtf = Sections(sections).ToRtf();
        Equal(sections.Length, SectionsOf(rtf).Length, "sections in the file");
        foreach (var (word, letter) in new[] { ("header", 'H'), ("footer", 'F') })
        {
            var shown = Shown(rtf, word);
            for (int i = 0; i < sections.Length; i++)
            {
                if (sections[i] == letter || sections[i] == 'B')
                    True(shown[i]!.Contains(word + i) && Regex.Matches(shown[i]!, word + @"\d").Count == 1, $"{sections}: section {i} shows its own {word}");
                else
                    True(shown[i] is null or Empty, $"{sections}: section {i} shows no {word}, and not \"{shown[i]}\"");
            }
        }
    }

    [Theory]
    [InlineData("H-")]
    [InlineData("-H")]
    [InlineData("H-H")]
    [InlineData("F-")]
    [InlineData("-F")]
    [InlineData("F-F")]
    [InlineData("B-")]
    [InlineData("-B")]
    [InlineData("B-B")]
    [InlineData("HF")]
    [InlineData("FH")]
    [InlineData("B--")]
    public static void ASectionDoesNotShowTheHeaderOrFooterOfTheOneBefore(string sections) => EachSectionShowsItsOwn(sections);

    [Fact]
    public static void EverySectionShowsItsOwnHeaderAndFooterInEveryOrderOfFour()
    {
        const string kinds = "-HFB";
        for (int n = 0; n < 256; n++)
            EachSectionShowsItsOwn(string.Concat(kinds[n & 3], kinds[n >> 2 & 3], kinds[n >> 4 & 3], kinds[n >> 6]));
    }

    [Theory]
    [InlineData("-")]
    [InlineData("---")]
    [InlineData("B")]
    [InlineData("BBB")]
    [InlineData("HHH")]
    [InlineData("-HH")]
    [InlineData("-FF")]
    [InlineData("--B")]
    public static void NothingIsAddedWhereNoHeaderOrFooterGoesOn(string sections)
    {
        string rtf = Sections(sections).ToRtf();
        Equal(sections.Count(c => c is 'H' or 'B'), Regex.Matches(rtf, @"\{\\header ").Count, "headers");
        Equal(sections.Count(c => c is 'F' or 'B'), Regex.Matches(rtf, @"\{\\footer ").Count, "footers");
        True(!rtf.Contains(Empty), "no empty one");
        Equal(sections.Length, Regex.Matches(rtf, @"\\headery720\\footery720\n").Count, "the distances are as they are set");
    }

    [Fact]
    public static void ATableAndAPictureInAHeaderEndWithTheirSection()
    {
        var doc = new Document();
        var first = doc.AddSection();
        first.Header.AddTable().AddRow("Smith", "confidential");
        first.Header.AddImage(PdfImage.FromFile(Asset("logo.png")), 40);
        first.Footer.AddImage(PdfImage.FromFile(Asset("logo.png")), 40);
        first.AddParagraph("To Smith");
        doc.AddSection().AddParagraph("To Jones");
        var third = doc.AddSection();
        third.Header.AddTable().AddRow("Brown");
        third.AddParagraph("To Brown");

        string rtf = doc.ToRtf();
        var headers = Shown(rtf, "header");
        var footers = Shown(rtf, "footer");
        True(headers[0]!.Contains("Smith") && headers[0]!.Contains("\\row") && headers[0]!.Contains("\\pngblip"), "the first header is whole");
        True(footers[0]!.Contains("\\pngblip"), "the first footer is whole");
        Equal(Empty, headers[1], "the header of the second section");
        Equal(Empty, footers[1], "the footer of the second section");
        True(headers[2]!.Contains("Brown") && !headers[2]!.Contains("Smith"), "the third header is its own");
        Equal(Empty, footers[2], "the footer of the third section");
    }

    /// <summary>A table without rows or columns, or a frame without content, writes nothing. A group without a paragraph is no header.</summary>
    [Fact]
    public static void AHeaderOfWhichNothingIsWrittenEndsTheOneBeforeToo()
    {
        var doc = Sections("B-");
        doc.Sections[1].Header.AddTable();
        doc.Sections[1].Footer.AddTextFrame(0, 0, 100);
        string rtf = doc.ToRtf();
        Equal(Empty, Shown(rtf, "header")[1], "the header");
        Equal(Empty, Shown(rtf, "footer")[1], "the footer");
        Equal(2, Regex.Matches(rtf, @"\{\\header ").Count, "one header for each section");
        Equal(2, Regex.Matches(rtf, @"\{\\footer ").Count, "one footer for each section");
    }

    /// <summary>Where no header goes on, a group in which nothing is written stays as it was, and nothing is added.</summary>
    [Fact]
    public static void AHeaderOfWhichNothingIsWrittenIsAsBeforeWhereNoneGoesOn()
    {
        var doc = Sections("--");
        doc.Sections[0].Header.AddTextFrame(0, 0, 100);
        doc.Sections[1].Footer.AddTable();
        var sections = SectionsOf(doc.ToRtf());
        Equal("", GroupIn(sections[0], "header"), "the header of the first section");
        Equal(null, GroupIn(sections[0], "footer"), "the footer of the first section");
        Equal(null, GroupIn(sections[1], "header"), "the header of the second section");
        Equal("", GroupIn(sections[1], "footer"), "the footer of the second section");
        foreach (string section in sections)
        {
            Equal(720, Distance(section, "headery"), "the distance of the header");
            Equal(720, Distance(section, "footery"), "the distance of the footer");
        }
    }

    /// <summary>
    /// An empty header goes on as any other does. Each section has its own all the same, because its distance goes by
    /// the margins of that section.
    /// </summary>
    [Fact]
    public static void AnEmptyOneIsWrittenInEverySectionAfterAHeaderAndStaysInsideItsMargin()
    {
        var doc = Sections("B--");
        doc.Sections[2].PageSetup = new PageSetup { Margins = new Margins(20, 72, 10, 72), HeaderDistance = 36, FooterDistance = 36 };
        var sections = SectionsOf(doc.ToRtf());
        foreach (string section in sections[1..])
        {
            Equal(Empty, GroupIn(section, "header"), "the header");
            Equal(Empty, GroupIn(section, "footer"), "the footer");
        }
        Equal(380, Distance(sections[2], "headery"), "the distance of the third header");
        Equal(180, Distance(sections[2], "footery"), "the distance of the third footer");
    }

    /// <summary>A word processor may move the text for a header that reaches beyond the margin, so an empty one stays inside a margin of a point or more.</summary>
    [Theory]
    [InlineData(72, 60, 36, 36, 36)]
    [InlineData(36, 60, 36, 35, 36)]
    [InlineData(60, 36, 36, 36, 35)]
    [InlineData(20, 10, 36, 19, 9)]
    [InlineData(0, 0, 36, 0, 0)]
    public static void AnEmptyHeaderOrFooterStaysInsideItsMargin(double top, double bottom, double distance, double header, double footer)
    {
        var doc = Sections("B-B");
        doc.PageSetup = new PageSetup { Margins = new Margins(top, 72, bottom, 72), HeaderDistance = distance, FooterDistance = distance };
        var sections = SectionsOf(doc.ToRtf());
        foreach (var (word, empty) in new[] { ("headery", header), ("footery", footer) })
        {
            Equal((int)(distance * 20), Distance(sections[0], word), "the distance of the first section");
            Equal((int)(empty * 20), Distance(sections[1], word), "the distance of the empty one");
            Equal((int)(distance * 20), Distance(sections[2], word), "the distance of the third section");
        }
    }

    /// <summary>Everything else that is set for a section is written with each, after \sectd, which sets the rest back.</summary>
    [Fact]
    public static void APageSetupDoesNotGoOnIntoTheNextSection()
    {
        var doc = Sections("---");
        doc.Sections[0].PageSetup = new PageSetup { Size = PageSize.A4, Landscape = true, Margins = new Margins(10, 20, 30, 40), HeaderDistance = 5, FooterDistance = 6 };
        var sections = SectionsOf(doc.ToRtf());
        True(sections[0].StartsWith("\\sectd\\sbkpage\\pgwsxn16838\\pghsxn11906\\lndscpsxn\\marglsxn800\\margrsxn400\\margtsxn200\\margbsxn600\\headery100\\footery120\n"), "the first section: " + sections[0][..150]);
        foreach (string section in sections[1..])
            True(section.StartsWith("\\sectd\\sbkpage\\pgwsxn12240\\pghsxn15840\\marglsxn1440\\margrsxn1440\\margtsxn1440\\margbsxn1440\\headery720\\footery720\n"), "a later section: " + section[..150]);
    }

    // ---- page breaks (NUXPDF-152) ----

    // One character for each block:
    // P a paragraph, B one that starts a new page, | a page break, S a spacer, s one of no height,
    // I a picture, L a line, C a table of contents, T a table, n one without space before it,
    // t a table without rows, r one with a row without cells, c the same with a column,
    // F a text frame, f one that shows nothing, b one with only a border, g one with only a table without cells,
    // h one with nothing but a page break, x one with page breaks between its paragraphs.
    // E a spacer without an end, e one as tall as the text of a page, a a table with such space behind it, q one with it in front.
    // A slash starts a new section, and H puts page breaks in its header.
    private static Document Pages(string blocks)
    {
        var doc = new Document();
        var section = doc.AddSection();
        foreach (char kind in blocks)
            switch (kind)
            {
                case 'P': section.AddParagraph("p"); break;
                case 'B': section.AddParagraph("b").PageBreakBefore = true; break;
                case '|': section.AddPageBreak(); break;
                case 'S': section.AddSpacer(5); break;
                case 's': section.AddSpacer(0); break;
                case 'E': section.AddSpacer(double.PositiveInfinity); break;
                case 'e': section.AddSpacer(648); break;   // the height of the text of a page
                case 'a': var after = section.AddTable(); after.SpaceAfter = 1000; after.AddRow("a"); break;
                case 'q': var before = section.AddTable(); before.SpaceBefore = 5000; before.AddRow("q"); break;
                case 'T': section.AddTable().AddRow("t"); break;
                case 't': section.AddTable().AddColumn(20); break;
                case 'I': section.AddImage(PdfImage.FromFile(Asset("logo.png")), 20); break;
                case 'L': section.AddHorizontalLine(); break;
                case 'C': section.AddTableOfContents(); break;
                case 'n': var table = section.AddTable(); table.SpaceBefore = 0; table.AddRow("n"); break;
                case 'r': section.AddTable().AddRow(); break;
                case 'c': var columns = section.AddTable(); columns.AddColumn(20); columns.AddRow(); break;
                case 'g': section.AddTextFrame(0, 0, 50).Content.AddTable().AddRow(); break;
                case 'h': section.AddTextFrame(0, 0, 50).Content.AddPageBreak(); break;
                case 'x': WithBreaks(section.AddTextFrame(0, 0, 50).Content); break;
                case 'H': WithBreaks(section.Header); break;
                case 'F': section.AddTextFrame(0, 0, 50).Content.AddParagraph("f"); break;
                case 'f': section.AddTextFrame(0, 0, 50); break;
                case 'b': section.AddTextFrame(0, 0, 50).Border = new PdfPen(PdfColor.Black); break;
                case '/': section = doc.AddSection(); break;
            }
        return doc;

        static void WithBreaks(BlockContainer content)
        {
            content.AddParagraph("x");
            content.AddPageBreak();
            content.AddParagraph("x").PageBreakBefore = true;
        }
    }

    /// <summary>The RTF of a document has one page for each section and one for each page break, as long as nothing fills a page.</summary>
    private static void HasThePagesOfThePdf(string blocks)
    {
        var doc = Pages(blocks);
        string rtf = doc.ToRtf();
        Equal(doc.Render().Pages.Count, SectionsOf(rtf).Length + Regex.Matches(rtf, @"\\page(bb)?(?![a-z])").Count, $"pages of \"{blocks}\"");
    }

    [Theory]
    [InlineData("B")]
    [InlineData("P/B")]
    [InlineData("P|B")]
    [InlineData("P||P")]
    [InlineData("|P")]
    [InlineData("P/|P")]
    [InlineData("sB")]
    [InlineData("SB")]
    [InlineData("tB")]
    [InlineData("TB")]
    [InlineData("fB")]
    [InlineData("FB")]
    [InlineData("bB")]
    [InlineData("rB")]
    [InlineData("cB")]
    [InlineData("gB")]
    [InlineData("hB")]
    [InlineData("x")]
    [InlineData("PxP")]
    [InlineData("Px|P")]
    [InlineData("HP")]
    [InlineData("P|s|S|b|P|/|/P|")]
    [InlineData("PEP")]
    [InlineData("PE")]
    [InlineData("E")]
    [InlineData("EP")]
    [InlineData("PEEP")]
    [InlineData("PESP")]
    [InlineData("PELP")]
    [InlineData("PE|P")]
    [InlineData("P|EP")]
    [InlineData("PEB")]
    [InlineData("PEFP")]
    [InlineData("PeP/eP/E/P")]
    [InlineData("aP")]
    [InlineData("a")]
    [InlineData("Pq")]
    [InlineData("q")]
    [InlineData("P/qa")]
    public static void ThereIsNoPageBreakWhereThePageIsStillEmpty(string blocks) => HasThePagesOfThePdf(blocks);

    [Fact]
    public static void BlocksInAnyOrderHaveThePagesOfThePdf()
    {
        var random = new Random(152);
        for (int n = 0; n < 2000; n++) HasThePagesOfThePdf(new string(random.GetItems("PB|SsTntrcFfbgxhH/EPa".AsSpan(), 1 + random.Next(9))));
    }

    /// <summary>
    /// After a page break the first paragraph starts the page itself: one that only holds the break would leave an empty
    /// line there. Only where no paragraph follows there is one, a point high.
    /// </summary>
    [Theory]
    [InlineData("P|P", true)]
    [InlineData("PB", true)]
    [InlineData("P|S", true)]
    [InlineData("P|I", true)]
    [InlineData("P|L", true)]
    [InlineData("P|C", true)]
    [InlineData("P|F", true)]
    [InlineData("P|T", true)]
    [InlineData("P|n", false)]
    [InlineData("P|", false)]
    [InlineData("P|b|P", false)]
    public static void NoEmptyLineIsAtTheTopOfAPageAfterAPageBreak(string blocks, bool byTheNextParagraph)
    {
        string rtf = Pages(blocks).ToRtf();
        const string alone = "\\pard\\plain\\sb0\\sa0\\sl-20\\slmult0\\fs2\\page\\par\n";
        Equal(!byTheNextParagraph, rtf.Contains(alone), "a paragraph for the break alone");
        Equal(byTheNextParagraph || blocks.EndsWith('P'), Regex.IsMatch(rtf, @"\\pard(\\plain)?\\pagebb(?![a-z])"), "a paragraph that starts a page");
        True(!rtf.Replace(alone, "").Contains("\\page\\"), "no other break");
        if (blocks == "P|n") Assert.Contains(alone + "\\trowd", rtf);
    }

    [Fact]
    public static void AStyleThatStartsEachChapterOnANewPageLeavesNoPageEmpty()
    {
        var doc = new Document();
        doc.Styles.Heading(1).PageBreakBefore = true;
        var section = doc.AddSection();
        section.AddHeading("One");
        section.AddParagraph("text");
        section.AddHeading("Two");
        doc.AddSection().AddHeading("Three");
        Equal(1, Regex.Matches(doc.ToRtf(), @"\\page(bb)?(?![a-z])").Count, "the break before the second chapter only");
    }

    /// <summary>By the specification a section has one paragraph or more. LibreOffice needs a character in it as well.</summary>
    [Theory]
    [InlineData("/P", 0)]
    [InlineData("P/", 1)]
    [InlineData("P/|/P", 1)]
    [InlineData("P/f/P", 1)]
    public static void ASectionInWhichNothingIsWrittenHasAParagraph(string blocks, int empty)
    {
        var sections = SectionsOf(Pages(blocks).ToRtf());
        for (int i = 0; i < sections.Length; i++) Equal(i == empty, sections[i].EndsWith("720\n\\pard\\plain\\sb0\\sa0\\sl-20\\slmult0\\fs2 \\~\\par\n" + (i < sections.Length - 1 ? "" : "}\n")), $"section {i} holds only the empty paragraph");
    }

    /// <summary>
    /// The specification: "To mix portrait and landscape sections within a document, the \landscape control should not be
    /// used so that the default for a section is portrait, which may be overridden by the \lndscpsxn control."
    /// </summary>
    [Theory]
    [InlineData("L", true)]
    [InlineData("LL", true)]
    [InlineData("LP", false)]
    [InlineData("LLP", false)]
    [InlineData("PL", false)]
    [InlineData("PP", false)]
    public static void TheFileAsAWholeIsInLandscapeOnlyWhenEverySectionIs(string sections, bool whole)
    {
        var doc = Sections(sections);
        for (int i = 0; i < sections.Length; i++) doc.Sections[i].PageSetup = new PageSetup { Landscape = sections[i] == 'L' };
        string rtf = doc.ToRtf();
        Equal(whole, rtf.Contains("\\landscape"), "the file as a whole");
        var written = SectionsOf(rtf);
        for (int i = 0; i < sections.Length; i++) Equal(sections[i] == 'L', written[i].Contains("\\lndscpsxn"), $"section {i}");
    }

    [Theory]
    [InlineData(0, false, 20)]
    [InlineData(6, false, 120)]
    [InlineData(6, true, 120)]
    public static void ATableThatALaterSectionBeginsWithHasAParagraphWithACharacterInFrontOfIt(double before, bool pageBreak, int height)
    {
        // NUXPDF-198: LibreOffice put the table on the last page of the section before.
        var doc = new Document();
        for (int i = 0; i < 3; i++)
        {
            var section = doc.AddSection();
            if (pageBreak) section.AddPageBreak();   // on an empty page it does nothing
            section.AddTable().SpaceBefore = before;
            section.Blocks.OfType<Table>().Single().AddRow("cell");
            section.AddTable().AddRow("another");
        }
        var sections = SectionsOf(doc.ToRtf());
        for (int i = 0; i < sections.Length; i++)
        {
            string text = sections[i][(sections[i].IndexOf("720\n", StringComparison.Ordinal) + 4)..];
            Equal(i > 0, Regex.IsMatch(text, @"^\\pard(\\plain)?\\sb0\\sa0\\sl-" + height + @"\\slmult0\\fs2 \\~\\par\n\\trowd"), $"section {i} begins with it");
            Equal(i > 0 ? 1 : 0, Regex.Matches(text, @"\\~").Count, $"section {i} has it once");
        }
    }

    [Theory]
    [InlineData("S")]
    [InlineData("s")]
    [InlineData("L")]
    [InlineData("SLs")]
    [InlineData("t")]
    public static void ATableBehindBlankSpaceAtTheStartOfALaterSectionHasOneToo(string blank)
    {
        // NUXPDF-202: LibreOffice put the table, and the blank space, on the last page of the section before.
        var sections = SectionsOf(Pages("P/" + blank + "nT/" + blank + "|n/P" + blank + "n").ToRtf());
        const string character = "\\pard\\plain\\sb0\\sa0\\sl-20\\slmult0\\fs2 \\~\\par\n";
        Assert.Contains(character + "\\trowd", sections[1]);
        Equal("0 1 1 0", string.Join(" ", sections.Select(section => Regex.Matches(section, @"\\~").Count)), "once in each that begins so");
    }

    /// <summary>
    /// Each letter of a section is a block: t text, e a blank paragraph, s a spacer, 0 one of no height, l a line, f a frame with a blank paragraph,
    /// n a list item without text, | a page break.
    /// </summary>
    [Theory]
    [InlineData("s", true)]
    [InlineData("0", true)]
    [InlineData("l", true)]
    [InlineData("eesl", true)]
    [InlineData("f", true)]
    [InlineData("e|t", true)]
    [InlineData("|e|t", true)]   // the first page break does nothing on an empty page
    [InlineData("s|s", true)]
    [InlineData("et", false)]
    [InlineData("n", false)]
    [InlineData("t|e", false)]
    [InlineData("t|e|t", false)]
    public static void ABlankFirstPageOfALaterSectionHasACharacter(string blocks, bool given)
    {
        // NUXPDF-198: LibreOffice left such a page out.
        var doc = new Document();
        for (int i = 0; i < 2; i++)
        {
            var section = doc.AddSection();
            section.Header.AddParagraph("header");
            foreach (char block in blocks)
                switch (block)
                {
                    case 't': section.AddParagraph("text"); break;
                    case 'e': section.AddParagraph(" "); break;
                    case 's': section.AddSpacer(12); break;
                    case '0': section.AddSpacer(0); break;
                    case 'l': section.AddHorizontalLine(); break;
                    case 'f': section.AddTextFrame(0, 0, 40).AddParagraph(""); break;
                    case 'n': section.AddParagraph("").ListMarker = "1."; break;
                    case '|': section.AddPageBreak(); break;
                }
        }
        var sections = SectionsOf(doc.ToRtf());
        const string character = "\\pard\\plain\\sb0\\sa0\\sl-20\\slmult0\\fs2 \\~\\par\n";
        Assert.DoesNotContain("\\~", sections[0]);
        Equal(given ? 1 : 0, Regex.Matches(sections[1], @"\\~").Count);
        if (!given) return;
        // It is on that page: in front of what starts the next one, or at the end.
        string first = Regex.Split(sections[1], @"\\pard\\plain(\\pagebb|\\sb0\\sa0\\sl-20\\slmult0\\fs2\\page|\\sb0\\sa0\\sl-20\\slmult0\\fs2\\pagebb)|\\pard\\pagebb")[0];
        Assert.EndsWith(character, first.TrimEnd('}', '\n') + "\n");
    }
}
