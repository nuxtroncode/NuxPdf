using System.Diagnostics;
using System.Globalization;
using System.Text;
using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>
/// Where a line may break (NUXPDF-74): after spaces, after a hyphen or a slash between letters, after a dash before
/// a letter, at a soft hyphen and at a zero-width space; never beside a character that holds its neighbours
/// together; and a word wider than its line is cut after a character that ends a piece of an address. The rules
/// are listed in the guide's page on text and paragraphs, under "Where a line breaks". "Whole" in a test means a
/// word has no place to break.
/// </summary>
public static class LineBreakTests
{
    private const double Left = 72;
    private static readonly ResolvedStyle Arimo = new(PdfFontFamily.Arimo, 11, PdfColor.Black, false, false, false);
    /// <summary>Cousine at 10 points: every character is 6 points wide (6.001), so a width is a number of characters.</summary>
    private static readonly ResolvedStyle Listing = new(PdfFontFamily.Cousine, 10, PdfColor.Black, false, false, false);

    internal static List<LineFragment> Laid(Paragraph paragraph, double width, ResolvedStyle? style = null) =>
        LayoutEngine.LayoutParagraph(paragraph, width, new LayoutContext(), style ?? Arimo).OfType<LineFragment>().ToList();

    /// <summary>The text of each line, the lines joined by "|"; a soft hyphen shows as "~".</summary>
    private static string Lines(Paragraph paragraph, double width, ResolvedStyle? style = null) =>
        string.Join("|", Laid(paragraph, width, style).Select(line => string.Concat(line.Pieces.Select(piece => piece.Text)).Replace('\u00AD', '~')));

    private static string Lines(string text, double width, ResolvedStyle? style = null) => Lines(new Paragraph(text), width, style);

    /// <summary>
    /// The lines of "a " and the text in Cousine, in room for one character more than the text: the text does
    /// not fit after "a", and any part of it up to its last character does.
    /// </summary>
    private static string AfterA(string text) => Lines("a " + text, Listing.ToFont().MeasureWidth(text) + 6.5, Listing);

    private static PageContent Page(Document doc) => PageContent.OfAll(TestOutput.Record(doc.Render().ToArray()))[0];

    // ---- rules 2, 3 and 10: hyphens, slashes and dashes ------------------------------------------------------

    [Fact]
    public static void AHyphenedWordBreaksOnlyAfterItsHyphens()
    {
        Equal("state-of-the-art-|technology-|demonstration-|programme", Lines("state-of-the-art-technology-demonstration-programme", 100));
        Equal("Coldwater-|Kingsbridge", Lines("Coldwater-Kingsbridge", 100));
        // U+2010, the hyphen, is a hyphen; U+2011, the non-breaking hyphen, is not a place to break.
        Equal("a well\u2010|known", AfterA("well\u2010known"));
        Equal("a|well\u2011known", AfterA("well\u2011known"));
    }

    [Theory]
    [InlineData("e-mail")]
    [InlineData("T-shirt")]
    [InlineData("X-ray")]
    [InlineData("USB-C")]
    [InlineData("U-Bahn")]
    [InlineData("13-Dec-2026")]
    [InlineData("2026-12-13")]
    [InlineData("12/13/2026")]
    [InlineData("555-0100")]
    [InlineData("+1-800-FLOWERS")]
    [InlineData("AB-1234-C")]
    [InlineData("COVID-19")]
    [InlineData("2-in-1")]
    [InlineData("-5")]
    [InlineData("x-5")]
    [InlineData("10-12")]
    [InlineData("10\u201312")]
    [InlineData("$5-$10")]
    [InlineData("c/o")]
    [InlineData("km/h")]
    [InlineData("n/a")]
    [InlineData("24/7")]
    [InlineData("3/4")]
    [InlineData("I/O")]
    // A hyphen that starts a word, two slashes, a dash before a closing mark, and the characters that hold their neighbours together.
    [InlineData("-minded")]
    [InlineData("ab//cd")]
    [InlineData("\u201CWait\u2014\u201D")]
    [InlineData("end\u2014)")]
    [InlineData("half\u00A0done")]
    [InlineData("half\u202Fdone")]
    [InlineData("half\u2060done")]
    [InlineData("half\u2011done")]
    [InlineData("half\u2060-done")]
    [InlineData("half\u00AD\u00A0done")]
    [InlineData("half\u200B\u2060done")]
    [InlineData("half\u2060\u00ADdone")]
    // A soft hyphen with nothing before it.
    [InlineData("\u00ADhalfdone")]
    // A zero-width space beside a narrow no-break space.
    [InlineData("half\u202F\u200Bdone")]
    [InlineData("half\u200B\u202Fdone")]
    public static void TheseStayWhole(string word)
    {
        Equal("a|" + word.Replace('\u00AD', '~'), AfterA(word));
    }

    [Theory]
    [InlineData("Mon\u2013Fri", "a Mon\u2013|Fri")]
    [InlineData("end\u2014or", "a end\u2014|or")]
    [InlineData("and/or", "a and/|or")]
    [InlineData("TCP/IP", "a TCP/|IP")]
    [InlineData("in\\out", "a in\\|out")]
    [InlineData("long-term", "a long-|term")]
    // A letter with its combining marks is one letter: an E with an acute accent made of two characters, which the font has
    // as one, and an x, which it does not.
    [InlineData("Saint-E\u0301tienne", "a Saint-|\u00C9tienne")]
    [InlineData("Saint-\u00C9tienne", "a Saint-|\u00C9tienne")]
    [InlineData("we\u0301-ab", "a w\u00E9-|ab")]
    [InlineData("wx\u0301-ab", "a wx\u0301-|ab")]
    public static void TheseBreakAfterTheirHyphenSlashOrDash(string word, string expected)
    {
        Equal(expected, AfterA(word));
    }

    [Fact]
    public static void ASentenceWithDashesBreaksAfterThem()
    {
        Equal("the end\u2014|or so", Lines("the end\u2014or so", 50));
        Equal("Mon\u2013|Fri", Lines("Mon\u2013Fri", 30));
        // A dash before a closing quote stays with it, and with the word before it.
        Equal("\u201CWait\u2014\u201D|she said", Lines("\u201CWait\u2014\u201D she said", 50));
    }

    // ---- rule 8: a part wider than a line ----------------------------------------------------------------

    [Theory]
    [InlineData("https://example.org/reports/2026/quarterly/summary/index.html")]
    [InlineData("https://example.org/search?q=line+breaking&lang=en&page=2#results")]
    [InlineData("firstname.lastname@department.example.org")]
    [InlineData("C:\\Users\\Public\\Documents\\Reports\\2026\\summary.pdf")]
    [InlineData("\\\\server\\share\\folder\\file.txt")]
    [InlineData("3f2504e0-4f89-11d3-9a0c-0305e82c3301")]
    public static void AnAddressInANarrowColumnIsCutAfterTheCharactersThatEndItsPieces(string address)
    {
        var lines = Laid(new Paragraph(address), 100);
        var texts = lines.Select(line => string.Concat(line.Pieces.Select(piece => piece.Text))).ToList();
        string shown = string.Join(" | ", texts);
        True(texts.Count >= 2, $"the address takes several lines: {shown}");
        Equal(address, string.Concat(texts), "nothing is lost or added:");
        for (int i = 0; i < texts.Count - 1; i++)
        {
            string text = texts[i];
            True(LineEnds.Contains(text[^1]), $"line {i + 1} \"{text}\" ends after one of the characters of rule 8: {shown}");
            True(!(text[^1] is '/' or '\\' && texts[i + 1][0] == text[^1]), $"line {i + 1} \"{text}\" ends between two slashes: {shown}");
        }
        Assert.All(lines, line => True(line.Pieces[^1].X + line.Pieces[^1].Width <= 100.01, "a line fits its column"));
    }

    private const string LineEnds = "/\\-.,:;@_?&=#";

    [Fact]
    public static void AWordWithoutSuchCharactersIsCutAfterTheLastCharacterThatFits()
    {
        // Ten characters to a line. A "." that ends the fifth character is in the second half of what fits, and the
        // word is cut after it; one that ends the fourth is not, and the word is cut after the tenth.
        Equal("aaaa.|bbbbbbbbbb|bbbbbbb", Lines("aaaa.bbbbbbbbbbbbbbbbb", 60.01, Listing));
        Equal("aaa.bbbbbb|bbbbbbbbbb|bb", Lines("aaa.bbbbbbbbbbbbbbbbbb", 60.01, Listing));
        // Nine characters to a line. Two slashes are not cut apart where another character of the list is in the
        // second half: "abcdef." and not "abcdef.h/".
        Equal("abcdef.|h//ijklmn|op", Lines("abcdef.h//ijklmnop", 54.01, Listing));
        Equal("ab//|cd", Lines("ab//cd", 30.01, Listing));
        // At least one character to a line, also where none fits, and a character with its combining marks is one.
        Equal("W|W|W", Lines("WWW", 3));
        Equal("\u00E9\u0302|\u00E9", Lines("e\u0301\u0302e\u0301", 1));
        Equal("x\u0301\u0302|x\u0301", Lines("x\u0301\u0302x\u0301", 1));
        // Never inside a surrogate pair.
        Equal("\U0001D400\U0001D400|\U0001D400", Lines("\U0001D400\U0001D400\U0001D400", 12.01, Listing));
        // In a cell the word is cut, so that no line is wider than its column.
        var lines = Laid(new Paragraph("Supercalifragilisticexpialidocious"), 80);
        True(lines.Count >= 2, "the word is cut");
        Assert.All(lines, line => True(line.Pieces[^1].X + line.Pieces[^1].Width <= 80.01, "a part fits its column"));
    }

    [Fact]
    public static void EveryLineOfACutWordStartsAtItsLeftEdge()
    {
        // "LAVA" and "VAVA..." in one style are one word, kerned where the two runs meet, and cut in lines as wide as
        // "LAVA". The runs meet at a line's start, which has no kerning; and so has every other line.
        var word = new Paragraph();
        word.AddText("LAVA").AddText("VAVAVAVAVAVA");
        var lines = Laid(word, Arimo.ToFont().MeasureWidth("LAVA") + 0.005);
        True(lines.Count >= 4 && string.Concat(lines[0].Pieces.Select(piece => piece.Text)) == "LAVA", "the word is cut after \"LAVA\"");
        Assert.All(lines, line => Equal((0.0, 0.0), (line.Pieces[0].Kern, line.Pieces[0].X), "the kerning and the place of the first part of a line:"));
    }

    [Fact]
    public static void AWordThatIsCutStartsALineAndGoesOnAfterItsLastPart()
    {
        // The word does not fit after "go", so it starts a line; the text after it goes on on its last line.
        Equal("go|aaaaaaaaaa|aaa to it", Lines("go aaaaaaaaaaaaa to it", 60.01, Listing));
        // A word with a place to break: its first part stays after "go", and the rest is cut.
        Equal("go aaa-|bbbbbbbbbb|bbbbb", Lines("go aaa-bbbbbbbbbbbbbbb", 60.01, Listing));
        // Runs of different formatting in one word are cut as one word.
        var paragraph = new Paragraph();
        paragraph.AddBold("aaaaaaa").AddText("bbbbbbb");
        Equal("aaaaaaabbb|bbbb", Lines(paragraph, 60.01, Listing));
    }

    // ---- rule 4: the soft hyphen ---------------------------------------------------------------------------

    [Fact]
    public static void ASoftHyphenIsNothingUntilALineBreaksAtIt()
    {
        var doc = new Document();
        var section = doc.AddSection();
        section.AddParagraph("co\u00ADoperation");
        section.AddParagraph("cooperation");
        var narrow = section.AddParagraph("the co\u00ADoperation");
        narrow.RightIndent = 468 - 60;
        byte[] pdf = TestOutput.Record(doc.Render().ToArray());
        var texts = PageContent.OfAll(pdf)[0].Texts;

        // Wide: nothing drawn for it, and the word as wide as without it.
        Equal("cooperation|cooperation", string.Join("|", texts.Take(2).Select(text => text.Value)));
        Near(texts[1].Width, texts[0].Width, "with a soft hyphen the word is as wide as without:");
        // Narrow: "co-" and "operation". The hyphen is drawn after "co" and is read as the soft hyphen.
        Equal("the co|-|operation", string.Join("|", texts.Skip(2).Select(text => text.Value)));
        var hyphen = texts[3];
        Equal("\u00AD", hyphen.ActualText, "the hyphen stands for:");
        Near(texts[2].Right, hyphen.X, "the hyphen follows the text at");
        True(hyphen.Right <= Left + 60.01, $"the hyphen fits on its line: it ends at {hyphen.Right}");
        Equal((string?)null, texts[2].ActualText, "the text before it stands for itself:");
    }

    [Fact]
    public static void ALineBreaksAtASoftHyphenOnlyWhereItsHyphenFits()
    {
        // "abcdefgh co" is eleven characters and fits in room for eleven; with its hyphen it does not, so the line
        // breaks at the space. In room for twelve it breaks at the soft hyphen.
        Equal("abcdefgh|co~op", Lines("abcdefgh co\u00ADop", 66.02, Listing));
        Equal("abcdefgh co~-|op", Lines("abcdefgh co\u00ADop", 72.02, Listing));
        // Of several, the last at which the line fits with its hyphen.
        Equal("extra~ordi~-|nary", Lines("extra\u00ADordi\u00ADnary", 72.01, Listing));
        // A soft hyphen at the start of a word is no place to break, and neither is one at its end.
        Equal("a|~word", Lines("a \u00ADword", 30.01, Listing));
        Equal("a|word~", Lines("a word\u00AD", 30.01, Listing));
    }

    [Fact]
    public static void AnotherReaderFindsTheHyphenatedWordAndNoStrayCharacters()
    {
        var doc = new Document();
        var paragraph = doc.AddSection().AddParagraph("Their co\u00ADoperation with the well\u2011known Saint-E\u0301tienne team began on 13\u00A0Dec.");
        paragraph.RightIndent = 468 - 80;
        byte[] pdf = TestOutput.Record(doc.Render().ToArray());
        var texts = PageContent.OfAll(pdf)[0].Texts;
        True(texts.Any(text => text.ActualText == "\u00AD"), "a line breaks at the soft hyphen");

        // Read by this library's reader with the hyphen as what it stands for, and without the line ends, the text is the paragraph's.
        string read = string.Concat(texts.Select(text => text.ActualText ?? text.Value));
        Equal("Theirco\u00ADoperationwiththewell\u2011knownSaint-\u00C9tienneteambeganon13\u00A0Dec.", read.Replace(" ", ""));
        // Another reader finds every word, the hyphenated one with its two parts.
        string other = IndependentReader.TextOf(pdf);
        foreach (string word in new[] { "Their", "co", "operation", "Saint-", "team began on" }) Assert.Contains(word, other);
    }

    // ---- rules 5, 6 and 9: characters that only steer the layout ---------------------------------------------

    [Theory]
    [InlineData("Arimo")]
    [InlineData("Cousine")]
    [InlineData("Helvetica")]
    public static void CharactersThatOnlySteerTheLayoutNeverReachTheFont(string font)
    {
        var family = font switch { "Arimo" => PdfFontFamily.Arimo, "Cousine" => PdfFontFamily.Cousine, _ => PdfFontFamily.Helvetica };
        var face = family.Regular;
        var doc = new Document { Font = family, FontSize = 10 };
        var section = doc.AddSection();
        string[] samples = ["ab\u200Bcd", "ab\u2060cd", "ab\u2011cd", "ab\u2010cd", "ab\u202Fcd", "ab\u00ADcd"];
        foreach (string sample in samples) section.AddParagraph(sample);
        var texts = Page(doc).Texts;

        // A face that has a hyphen or a narrow no-break space of its own draws it; another draws "-" and its no-break space.
        static string Drawn(PdfFontFace face, string sample) => string.Concat(sample.EnumerateRunes().Select(rune => face.Steered(rune.Value)).Where(cp => cp >= 0).Select(char.ConvertFromUtf32));
        Equal(string.Join("|", samples.Select(sample => Drawn(face, sample))), string.Join("|", texts.Select(text => text.Value)));
        Assert.All(texts, text => True(!text.Value.Contains('?') && !text.Value.Contains('\uFFFD'), $"\"{text.Value}\" has no stand-in character"));
        if (font == "Cousine") Equal("abcd|abcd|ab-cd|ab-cd|ab\u00A0cd|abcd", string.Join("|", texts.Select(text => text.Value)));
        if (font == "Arimo") Equal("abcd|abcd|ab\u2011cd|ab\u2010cd|ab\u202Fcd|abcd", string.Join("|", texts.Select(text => text.Value)));
        // Each is as wide as the characters drawn for it, and those that are not drawn have no width. The file gives no widths for Helvetica.
        var size = new PdfFont(face, 10);
        if (font == "Helvetica") Assert.All(texts, text => Equal(double.NaN, text.Width));
        else for (int i = 0; i < samples.Length; i++) Near(size.MeasureWidth(Drawn(face, samples[i])), texts[i].Width, $"\"{samples[i]}\" is as wide as what is drawn:");
        if (font != "Helvetica") Near(size.MeasureWidth("abcd"), texts[0].Width, "the zero-width space has no width:");

        // A line breaks at the zero-width space, and at no other of them.
        var style = new ResolvedStyle(family, 10, PdfColor.Black, false, false, false);
        foreach (string sample in samples.Take(5))
        {
            // The room of the whole line less a point: "x ab" and its break character fit, and the sample alone does.
            double room = size.MeasureWidth("x " + Drawn(face, sample)) - 1;
            bool breaks = sample[2] is '\u200B' or '\u2010';
            Equal(breaks ? "x " + sample[..3] + "|cd" : "x|" + sample, Lines("x " + sample, room, style), $"{(int)sample[2]:X4}:");
        }
    }

    [Fact]
    public static void SpacesAreAPlaceToBreakAlsoBesideACharacterThatHoldsItsNeighbours()
    {
        // Room for five characters. A character that holds its neighbours together forbids a break beside itself, not
        // at the spaces next to it (rule 1).
        Equal("a b|c", Lines("a b  c", 30.01, Listing));
        Equal("a b|\u00A0c", Lines("a b \u00A0c", 30.01, Listing));
        Equal("a b\u2060|c", Lines("a b\u2060  c", 30.01, Listing));
        Equal("ab\u2011|cd", Lines("ab\u2011 cd", 30.01, Listing));
        Equal("ab\u202F|cd", Lines("ab\u202F cd", 30.01, Listing));
        Equal("ab|\u202Fcd", Lines("ab \u202Fcd", 30.01, Listing));
    }

    [Fact]
    public static void AHyphenAtTheEndOfALineCountsInItsWidth()
    {
        // Placed to the right, the hyphen drawn at a soft hyphen ends at the right edge, as the text of a line does.
        var right = new Paragraph("co\u00ADoperation") { Alignment = TextAlignment.Right };
        var lines = Laid(right, 30.01, Listing);
        Equal("co~-", string.Concat(lines[0].Pieces.Select(piece => piece.Text)).Replace('\u00AD', '~'));
        Near(30.01, lines[0].Pieces[^1].X + lines[0].Pieces[^1].Width, "the right end of the hyphen");

        // After a tab to a stop that text ends at, the hyphen ends at the stop: it is a part of the text after the tab.
        var tabbed = new Paragraph("a\tco\u00ADoperation");
        tabbed.TabStops.Add(new TabStop(48, TabAlignment.Right));
        lines = Laid(tabbed, 60.01, Listing);
        Equal("-", lines[0].Pieces[^1].Text);
        Near(48, lines[0].Pieces[^1].X + lines[0].Pieces[^1].Width, "the right end of the hyphen after the tab");
    }

    // ---- rule 7: across runs and fields --------------------------------------------------------------------

    [Fact]
    public static void TheRulesHoldAcrossRunsAndFields()
    {
        // "well-" in bold and "known" not: the hyphen has two letters on each side, in two runs.
        var mixed = new Paragraph();
        mixed.AddText("a ").AddBold("well-").AddText("known");
        Equal("a well-|known", Lines(mixed, 45, Listing));
        var mixedPieces = Laid(mixed, 45, Listing);
        True(mixedPieces[0].Pieces[^1].Style.Bold && !mixedPieces[1].Pieces[0].Style.Bold, "the parts keep their formatting");

        // A page number is digits: "page-" before it stays with it.
        var field = new Paragraph();
        field.AddText("a page-").AddPageNumber();
        Equal("a|page-1", Lines(field, 45, Listing));
        // A soft hyphen in a run of its own, between two others.
        var soft = new Paragraph();
        soft.AddText("a co").AddText("\u00AD", new TextStyle { Italic = true }).AddText("operation");
        Equal("a co~-|operation", Lines(soft, 54.02, Listing));
    }

    [Fact]
    public static void AHeadingWithASoftHyphenHasABookmarkTitleWithoutIt()
    {
        var doc = new Document();
        var section = doc.AddSection();
        section.AddHeading("Co\u00ADoperation\u200B and the word\u2060joiner");
        section.AddParagraph().AddLink("co\u00ADop", "https://example.org/");
        var pdf = PdfDocument.Open(TestOutput.Record(doc.Render().ToArray()));

        Equal("Cooperation and the wordjoiner", pdf.Catalog.GetDict("Outlines")!.GetDict("First")!.GetText("Title"));
        var link = (NuxPdf.Objects.PdfDictionary)pdf.Pages[0].Dictionary.GetArray("Annots")!.Items[0].Resolve();
        Equal("coop", link.GetText("Contents"), "the label of a link:");
    }

    // ---- everywhere a paragraph is ------------------------------------------------------------------------

    [Theory]
    [InlineData("cell")]
    [InlineData("label")]
    [InlineData("frame")]
    [InlineData("header")]
    [InlineData("footer")]
    [InlineData("contents")]
    public static void TheRulesHoldWhereverAParagraphIs(string where)
    {
        // Room for eleven characters wherever the text is: the margins leave 66 points, and so do the column and the frame.
        var doc = new Document { Font = PdfFontFamily.Cousine, FontSize = 10 };
        doc.PageSetup.Margins = new Margins(72, 612 - 72 - 66, 72, 72);
        var section = doc.AddSection();
        Table Sheet() { var table = section.AddTable(); table.AddColumn(66); table.CellPadding = 0; return table; }
        static TableRow ExactRow(Table table) { var row = table.AddRow(""); row.Height = 72; return row; }
        const string text = "a well-known co\u00ADoperation";
        if (where == "contents")
        {
            section.AddTableOfContents();
            section.AddPageBreak();
            section.AddHeading(text, 1);
        }
        else
        {
            BlockContainer container = where switch
            {
                "cell" => Sheet().AddRow("")[0],
                "label" => ExactRow(Sheet())[0],
                "frame" => section.AddTextFrame(0, 300, 66).Content,
                "header" => section.Header,
                _ => section.Footer,
            };
            container.AddParagraph(text);
        }
        var texts = Page(doc).Texts.Where(t => t.Value != ".").ToList();
        string all = string.Join("|", texts.Select(t => t.Value));

        Assert.Contains("a well-|known co|-|operation", all);
        True(texts.Single(t => t.Value == "-").ActualText == "\u00AD", "the hyphen at the soft hyphen stands for it: " + all);
    }

    // ---- random and hostile text ---------------------------------------------------------------------------

    /// <summary>What random paragraphs are made of: letters with and without combining marks, digits, every character the rules name, and spaces. The last is not in Arimo, and is left out of what is drawn.</summary>
    private static readonly string[] Alphabet =
    [
        "a", "b", "e", "n", "o", "r", "t", "W", "E\u0301", "x\u0301", "\u00C9", "1", "0", "-", "/", "\\", "\u2010", "\u2011", "\u2013", "\u2014",
        "\u00AD", "\u00AD", "\u200B", "\u2060", "\u00A0", "\u202F", ".", ":", "@", "_", "?", "&", "=", "#", "\u201D", " ", " ", " ", "\U0001D400",
    ];

    /// <summary>The characters that are never drawn.</summary>
    private static string Visible(string text) => text.Replace("\u00AD", "").Replace("\u200B", "").Replace("\u2060", "").Replace(" ", "");

    /// <summary>
    /// A text without what is never drawn, and with one space where it has several. A no-break space counts as one: the two
    /// have the same glyph in Arimo, which stands for the one that was drawn first.
    /// </summary>
    private static string Words(string text) => string.Join(" ", text.Replace("\u00AD", "").Replace("\u200B", "").Replace("\u2060", "").Split([' ', '\u00A0', '\u202F'], StringSplitOptions.RemoveEmptyEntries));

    /// <summary>Whether a text is no more than one character with its combining marks, as rule 8 puts on a line where nothing fits.</summary>
    private static bool OneCharacter(string text) => new StringInfo(Visible(text)).LengthInTextElements <= 1;

    [Fact]
    public static void RandomParagraphsFitTheirColumnsAndLoseNothing()
    {
        var random = new Random(74);
        int cases = LongRun.Cases(3000), laidOut = 0, rendered = 0, cut = 0, hyphens = 0;
        for (int n = 0; n < cases; n++)
        {
            laidOut++;
            bool render = n % 20 == 0;
            var paragraph = new Paragraph { Alignment = (TextAlignment)random.Next(4) };
            var input = new StringBuilder();
            for (int runs = 1 + random.Next(4); runs > 0; runs--)
            {
                var text = new StringBuilder();
                for (int k = random.Next(80); k > 0; k--) text.Append(Alphabet[random.Next(Alphabet.Length - (render ? 1 : 0))]);
                if (text.Length == 0) continue;
                input.Append(text.ToString().Replace("E\u0301", "\u00C9"));   // drawn as the one character
                var style = new TextStyle { Bold = random.Next(2) == 0, Italic = random.Next(3) == 0, Underline = random.Next(4) == 0, FontSize = 6 + random.Next(14) };
                if (random.Next(6) == 0) paragraph.AddLink(text.ToString(), "https://example.org/", style); else paragraph.AddText(text.ToString(), style);
                if (random.Next(8) == 0) { paragraph.AddPageNumber(); input.Append('1'); }
            }
            // A narrow column, and now and then one with no room at all.
            double width = random.Next(5) == 0 ? random.NextDouble() * 4 : 1 + random.NextDouble() * 150, room = Math.Max(1, width);
            string what = $"case {n}, {width:F2} points: \"{input}\"";

            var lines = Laid(paragraph, width);
            foreach (var line in lines)
            {
                string text = string.Concat(line.Pieces.Select(piece => piece.Text));
                double end = line.Pieces.Count == 0 ? 0 : line.Pieces.Max(piece => piece.X + piece.Width);
                True(end <= room + 0.01 || OneCharacter(text), $"a line of {end:F2} points: \"{text}\", {what}");
                for (int i = 0; i < line.Pieces.Count; i++)
                {
                    if (!line.Pieces[i].IsHyphen) continue;
                    hyphens++;
                    True(i == line.Pieces.Count - 1 && i > 0 && line.Pieces[i - 1].Text.EndsWith('\u00AD'), $"a hyphen ends a line after a soft hyphen: \"{text}\", {what}");
                }
            }
            string laid = string.Concat(lines.SelectMany(line => line.Pieces).Where(piece => !piece.IsHyphen).Select(piece => piece.Text));
            Equal(input.ToString().Replace(" ", ""), laid.Replace(" ", ""), $"the text of the lines, without spaces, {what}:");
            if (lines.Count > 1 && lines.Any(line => line.Pieces.Count > 0 && !line.Pieces.Any(piece => piece.IsSpace) && line.Pieces[^1].Text is [.., var last] && char.IsLetterOrDigit(last))) cut++;
            if (!render) continue;

            // On the page: every run of text ends inside the column, and the text read back is what was given.
            rendered++;
            var doc = new Document { Tagged = n % 40 == 0 };
            paragraph.RightIndent = 468 - width;
            doc.AddSection().Add(paragraph);
            var texts = PageContent.OfAll(TestOutput.Record(doc.Render().ToArray())).SelectMany(page => page.Texts).Where(text => text.Artifact is null).ToList();
            foreach (var text in texts) True(text.ShownRight <= Left + room + 0.02 || OneCharacter(text.Value), $"\"{text.Value}\" ends at {text.ShownRight - Left:F2} on the page, {what}");
            Assert.All(texts.Where(text => text.ActualText == "\u00AD"), text => Equal("-", text.Value, "what stands for a soft hyphen:"));
            // A letter with a mark is several glyphs, and the whole of it is said at the first.
            texts = texts.Where((text, i) => text.ActualText is null or "\u00AD" || !text.Value.StartsWith('\u0301') && text.Value.Length > 0).ToList();
            Equal(Visible(input.ToString()), Visible(string.Concat(texts.Select(text => text.ActualText ?? text.Value))), $"the text read back, {what}:");
            // By the tags the words are apart too, and none is divided (NUXPDF-204).
            if (doc.Tagged) Equal(Words(input.ToString()), Words(string.Concat(texts.Select(text => text.Read))), $"the words by the tags, {what}:");
        }
        // A full run lays out all 3,000 (the literal is on purpose).
        Equal(LongRun.Cases(3000), laidOut, "paragraphs laid out");
        if (!LongRun.Quick) Equal(3000, laidOut, "paragraphs laid out in a full run");
        True(rendered >= cases / 20 && hyphens > 0 && cut > 0, $"the cases cover what they are for: {rendered} drawn, {hyphens} hyphens, {cut} with words cut");
    }
}

/// <summary>
/// How the time of laying out a long word grows with its length. Times are compared, so nothing else may run
/// meanwhile: the test runs with the guide samples, which nothing else runs beside.
/// </summary>
[Collection(GuideCollection.Name)]
public static class LineBreakTimeTests
{
    [Fact]
    public static void TheTimeALongWordTakesGrowsInStepWithItsLength()
    {
        // The fastest of three runs, so that a garbage collection in one run does not count. A run
        // that takes longer than a moment is not repeated: noise does not matter there, and a slow layout stays quick to find.
        static double Seconds(string text, double width)
        {
            double fastest = double.MaxValue;
            for (int run = 0; run < 3 && (run == 0 || fastest < 0.2); run++)
            {
                // Aggressive: the memory goes back to the system. The collector of the tests would otherwise keep much of
                // what the quiet regions below took (8 GB on a machine with 128 GB, 2 GB where 8 GB is allowed), and the
                // tests after this one, and the Java they start, may then find too little.
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
                // Without a collection in the run where the memory allows: one that falls in a run of one length and not
                // of another makes their times differ by more than the work does.
                bool quiet;
                try { quiet = GC.TryStartNoGCRegion(200_000_000); } catch (InvalidOperationException) { quiet = false; }
                // The processor time of this thread, which the layout runs on: a busy machine does not lengthen it.
                // The system counts that time in steps of about a sixtieth of a second, so a layout shorter than 0.1 s is
                // repeated until the time is long enough to read, and the time of one layout is the mean.
                double started = ThreadCpu.Seconds(), elapsed;
                int times = 0;
                List<LineFragment> lines;
                do
                {
                    lines = LineBreakTests.Laid(new Paragraph(text), width);
                    times++;
                    elapsed = ThreadCpu.Seconds() - started;
                } while (elapsed < 0.1 && times < 500);
                fastest = Math.Min(fastest, elapsed / times);
                // Tests that run at the same time may have ended the region with a collection of their own.
                if (quiet) try { GC.EndNoGCRegion(); } catch (InvalidOperationException) { }
                True(lines.Count >= 1, "the text is laid out");
            }
            return fastest;
        }
        var cases = new (string Name, Func<int, string> Text, double Width)[]
        {
            ("a word", n => new string('a', n), 100),
            ("a column of no width", n => new string('a', n), 0),
            ("soft hyphens", n => new string('\u00AD', n), 100),
            ("syllables with soft hyphens", n => string.Concat(Enumerable.Repeat("ab\u00AD", n / 3)), 100),
            ("hyphens between letters", n => string.Concat(Enumerable.Repeat("ab-", n / 3)), 100),
            ("slashes", n => new string('/', n), 100),
            ("zero-width spaces between letters", n => string.Concat(Enumerable.Repeat("a\u200B", n / 2)), 0),
            ("combining marks", n => string.Concat(Enumerable.Repeat("e\u0301", n / 2)), 100),
        };
        foreach (var (name, text, width) in cases)
        {
            // The code is compiled again, faster, once it has run for a while: that is over before anything is measured.
            for (int warm = 0; warm < 3; warm++) Seconds(text(10_000), width);
            // Twice the text takes about twice the time where the time grows in step with the length, and four times
            // where it grows with the square of it. Below two hundredths of a second a time says too little to compare.
            double previous = Seconds(text(10_000), width);
            foreach (int length in new[] { 20_000, 40_000 })
            {
                // Where two programs share the memory, a text that no longer fits the cache can take more than twice
                // as long for no fault of the layout. A growth that is not there again in a second and third pair
                // of measurements is that; a layout that grows with the square of the length shows it every time.
                double time = Seconds(text(length), width);
                // The processor time is exact, so the floor applies to both times of a pair: where the shorter text took
                // less than two hundredths of a second, the pair says too little to compare (the cost of the memory
                // the text takes is then a larger part of the time than the work).
                for (int again = 0; again < 2 && time >= 3 * previous && time >= 0.02 && previous >= 0.02; again++)
                {
                    previous = Seconds(text(length / 2), width);
                    time = Seconds(text(length), width);
                }
                InTime(time < 3 * previous || time < 0.02 || previous < 0.02, $"{name}: {length / 2:N0} characters took {previous:F4} s and {length:N0} took {time:F4} s");
                previous = time;
            }
            InTime(previous < 1, $"{name}: 40,000 characters took {previous:F3} s");
        }
    }
}
