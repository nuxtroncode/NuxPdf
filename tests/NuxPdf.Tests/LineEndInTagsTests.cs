using System.Text;
using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// NUXPDF-204. Software that reads the tags gets the space at which a line is broken (ISO 32000-1, 14.8.2.5): it stands behind
/// the last letter of the line, and nothing on the page changes for it.
/// </summary>
public static class LineEndInTagsTests
{
    private const string Sentence = "Consulting services in March 2027, as agreed between the parties";

    /// <summary>Cousine at 10 points, 6 points for each character, in lines of <paramref name="characters"/>.</summary>
    private static Document Listing(int characters, bool tagged = true)
    {
        var doc = new Document { Font = PdfFontFamily.Cousine, FontSize = 10, Tagged = tagged };
        doc.AddSection().PageSetup = new PageSetup { Size = new PageSize(characters * 6 + 40.5, 400), Margins = new Margins(20) };
        return doc;
    }

    private static List<PageContent.Text> Texts(Document doc) => PageContent.OfAll(TestOutput.Record(doc.Render().ToArray())).SelectMany(page => page.Texts).ToList();

    /// <summary>What a reader of the tags gets, the lines divided by "|".</summary>
    private static string Read(Document doc) => string.Join("|", Texts(doc).Where(text => text.Artifact is null).Select(text => text.Read));

    /// <summary>All that is seen of a document and where, and its links.</summary>
    private static string Seen(Document doc)
    {
        var pdf = PdfDocument.Open(doc.Render().ToArray());
        var seen = new StringBuilder();
        foreach (var page in pdf.Pages)
        {
            var content = PageContent.Of(page);
            foreach (var t in content.Texts) seen.AppendLine($"{t.Shown} {t.X:F3} {t.Y:F3} {t.ShownRight:F3} {t.Size} {t.Font}");
            foreach (var l in content.Lines) seen.AppendLine($"{l.X1:F3} {l.Y1:F3} {l.X2:F3} {l.Y2:F3} {l.Width}");
            foreach (var link in page.Dictionary.GetArray("Annots")?.Items.Select(item => (PdfDictionary)item.Resolve()) ?? [])
                seen.AppendLine(string.Join(" ", link.GetArray("Rect")!.Items.Select(n => n.ToString())) + " " + link.GetText("Contents"));
        }
        return seen.ToString();
    }

    [Theory]
    [InlineData(TextAlignment.Left)]
    [InlineData(TextAlignment.Center)]
    [InlineData(TextAlignment.Right)]
    [InlineData(TextAlignment.Justify)]
    public static void EveryLineButTheLastEndsWithASpaceAndThePageIsTheSame(TextAlignment alignment)
    {
        Document Make(bool tagged)
        {
            var doc = Listing(22, tagged);
            var p = doc.Sections[0].AddParagraph();
            p.AddText("Consulting services in ").AddText("March 2027, as agreed ", new TextStyle { Underline = true }).AddLink("between the parties", "https://example.org/");
            p.Alignment = alignment;
            return doc;
        }

        Equal(Sentence, Read(Make(true)).Replace("|", ""));
        Equal(2, Texts(Make(true)).Count(text => text.Value.EndsWith(' ')), "lines that end with a space");
        Equal(0, Texts(Make(false)).Count(text => text.Value.EndsWith(' ')), "without tags");
        Equal(Seen(Make(false)), Seen(Make(true)), "what is seen, without tags and with them:");
    }

    /// <summary>The spaces inside a justified line are made wider. The one behind its last letter is not: it would cost some bytes in every line.</summary>
    [Fact]
    public static void TheSpaceAJustifiedLineEndsWithIsNotMadeWider()
    {
        var doc = Listing(22);
        doc.Sections[0].AddParagraph(Sentence).Alignment = TextAlignment.Justify;
        string content = ContentOf(RoundTrip(doc.Render()).Pages[0]);
        var arrays = Regex.Matches(content, @"\[[^\]]*\] TJ").Select(match => match.Value).ToList();
        True(arrays.Count > 0 && arrays.All(array => array.EndsWith(">] TJ", StringComparison.Ordinal) || array.EndsWith(")] TJ", StringComparison.Ordinal)), "no number after the last letters:\n" + string.Join("\n", arrays));
    }

    [Theory]
    // At spaces, however many.
    [InlineData("aaaa bbbb cccc", "aaaa bbbb |cccc")]
    [InlineData("aaaa bbbb    cccc", "aaaa bbbb |cccc")]
    // At a line break of the program, whatever makes it, and at none that ends the paragraph.
    [InlineData("one\ntwo", "one |two")]
    [InlineData("one\u2028two\u2029three", "one |two |three")]
    [InlineData("one\n", "one")]
    [InlineData("one\n\ntwo", "one |two")]
    [InlineData("one\n\n", "one")]
    // Nor before a line that starts with a space of its own.
    [InlineData("one  \r\n  two", "one|  two")]
    [InlineData("one\n\n two", "one| two")]
    [InlineData("one\n\t two", "one| two")]
    // A word whose last character shows nothing and is alone on the next line.
    [InlineData("0123456789\u200B\nb", "0123456789 |b")]
    [InlineData("a\n\u200B\nb", "a ||b")]
    // At a tab, whose line has text or not. A space in front of it is not doubled.
    [InlineData("a\tbbbbbbbb", "a |bbbbbbbb")]
    [InlineData("a \tbbbbbbbb", "a |bbbbbbbb")]
    [InlineData("\tbbbbbbbb", "bbbbbbbb")]
    // Nor is one that only a character that shows nothing follows.
    [InlineData("aaaa bbb \u200B cccc", "aaaa bbb |cccc")]
    // Not inside a word: at a hyphen, a slash, a dash, a soft hyphen, a zero-width space, or where it is cut.
    [InlineData("quarterly-report", "quarterly-|report")]
    [InlineData("input/output", "input/|output")]
    [InlineData("before\u2014afterwards", "before\u2014|afterwards")]
    [InlineData("disagree\u00ADments", "disagree|\u00AD|ments")]
    [InlineData("disagree\u200Bments", "disagree|ments")]
    [InlineData("0123456789abcd", "0123456789|abcd")]
    // The word that is divided has a space before it and after it all the same.
    [InlineData("a quarterly-report b", "a |quarterly-|report b")]
    public static void ALineEndsWithASpaceWhereAWordEnds(string text, string read)
    {
        var doc = Listing(10);
        doc.Sections[0].AddParagraph(text);

        Equal(read, Read(doc));
    }

    [Fact]
    public static void ItHoldsWhereverAParagraphIs()
    {
        const string Text = "aaaa bbbb cccc";
        var doc = Listing(24);
        var section = doc.Sections[0];
        section.AddHeading(Text).RightIndent = 84;
        section.AddBullet(Text).RightIndent = 66;
        section.AddNumbered(1, Text).RightIndent = 66;
        var bordered = section.AddParagraph(Text);
        (bordered.Borders, bordered.RightIndent) = (new Borders { Top = PdfPen.Black() }, 84);
        var table = section.AddTable();
        table.AddColumn(68);
        table.AddHeaderRow(Text);
        table.AddRow(Text);
        section.AddTextFrame(0, 300, 64).Content.AddParagraph(Text);
        var pdf = doc.Render();

        var lines = PageContent.OfAll(pdf.ToArray()).SelectMany(page => page.Texts).Where(text => text.Tag != "Lbl").ToList();
        Equal("H1 H1 LBody LBody P TH TD P", string.Join(" ", lines.Where(text => text.Value.EndsWith(' ')).Select(text => text.Tag)));
        Equal(string.Concat(Enumerable.Repeat(Text, 7)), string.Concat(lines.Select(text => text.Read)));
        Equal(Text, pdf.Outline.Items.Single().Title, "the bookmark");
    }

    [Fact]
    public static void AParagraphOverTwoPagesIsReadWithASpaceBetweenThem()
    {
        var doc = Listing(10);
        doc.Sections[0].AddParagraph(string.Join(" ", Enumerable.Range(1000, 100)));
        var pages = PageContent.OfAll(doc.Render().ToArray());

        True(pages.Count > 1, "two pages");
        Equal(string.Join(" ", Enumerable.Range(1000, 100)), string.Concat(pages.SelectMany(page => page.Texts).Select(text => text.Read)));
    }

    [Fact]
    public static void DecorationHasNoSuchSpace()
    {
        var doc = Listing(13);
        var section = doc.Sections[0];
        section.Header.AddParagraph("head head head");
        section.Footer.AddParagraph("foot foot foot");
        var table = section.AddTable();
        table.AddColumn(68);
        table.AddHeaderRow("aaaa bbbb cccc");
        for (int i = 0; i < 40; i++) table.AddRow("row");
        var decoration = Texts(doc).Where(text => text.Artifact != null).ToList();

        True(decoration.Any(text => text.Value == "aaaa bbbb"), "the header row is repeated");
        Assert.DoesNotContain(decoration, text => text.Value.EndsWith(' '));
    }

    [Fact]
    public static void TextThatAProgramTagsItselfHasThem()
    {
        var pdf = new PdfDocument();
        var g = pdf.AddPage().Graphics;
        var font = new PdfFont(PdfFontFamily.Cousine.Regular, 10);
        g.DrawText("aaaa bbbb cccc", font, PdfColor.Black, new PdfRect(20, 20, 61, 100));
        g.BeginMarkedContent(pdf.Structure.Root.AddChild("P"));
        g.DrawText("aaaa bbbb cccc", font, PdfColor.Black, new PdfRect(20, 120, 61, 100));
        g.EndMarkedContent();

        Equal("aaaa bbbb|cccc|aaaa bbbb |cccc", string.Join("|", PageContent.OfAll(pdf.ToArray())[0].Texts.Select(text => text.Read)));
    }

    [Fact]
    public static void AFontWithoutASpaceDrawsNothingForIt()
    {
        var doc = Listing(10);
        // Of all characters only "!" to "~".
        byte[] map = HostileFiles.CharacterMapOfGroups([(0x21, 0x7E, 4)]);
        doc.Font = new PdfFontFamily(PdfFontFace.FromBytes(HostileFiles.WithTable(File.ReadAllBytes(Asset("DejaVuSans.ttf")), "cmap", map)));
        doc.Sections[0].AddParagraph("one\ntwo");

        Equal("one|two", Read(doc));
        Equal(0, doc.Warnings.Count, "warnings");
    }

    // ---- tabs ------------------------------------------------------------------------------------------------

    [Theory]
    // One space for a tab, and for several.
    [InlineData("Name\tvalue", "Name |value")]
    [InlineData("a\tb\tc", "a |b |c")]
    [InlineData("a\t\t\tb", "a |b")]
    // None where a space stands before the tab or after it, nor before the first text or behind the last.
    [InlineData("a \tb", "a |b")]
    [InlineData("a\t b", "a| b")]
    [InlineData("\ta", "a")]
    [InlineData("a\t", "a")]
    [InlineData("a\t\nb", "a |b")]
    [InlineData("a\n\tb", "a |b")]
    // What shows nothing is no text.
    [InlineData("a\t\u200B\tb", "a ||b")]
    [InlineData("\u200B\tb", "|b")]
    // Letters from right to left are read in this order, and each part is on the page as it is seen.
    [InlineData("\u05D0\u05D1\t\u05D2", " |\u05D1\u05D0|\u05D2")]
    public static void ATabIsReadAsOneSpace(string text, string read)
    {
        Document Make(bool tagged)
        {
            var doc = Listing(60, tagged);
            doc.Sections[0].AddParagraph(text);
            return doc;
        }

        Equal(read, Read(Make(true)));
        // In text from right to left the added space is at the left, and one of the program's own before a tab looks like an added one to PageContent.Shown.
        if (!text.Contains(" \t") && !text.Contains('\u05D0')) Equal(Seen(Make(false)), Seen(Make(true)), "what is seen, without tags and with them:");
        Equal(read.Count(c => c == ' ') - text.Count(c => c == ' '), Texts(Make(true)).Sum(t => t.Value.Count(c => c == ' ')) - Texts(Make(false)).Sum(t => t.Value.Count(c => c == ' ')), "spaces that only the tags have");
    }

    [Theory]
    [InlineData(TabAlignment.Left)]
    [InlineData(TabAlignment.Center)]
    [InlineData(TabAlignment.Right)]
    public static void TheSpaceOfATabMovesNothing(TabAlignment alignment)
    {
        Document Make(bool tagged)
        {
            var doc = Listing(40, tagged);
            var p = doc.Sections[0].AddParagraph();
            p.Alignment = TextAlignment.Justify;
            p.TabStops.Add(new TabStop(120, alignment, TabLeader.Dots));
            var underlined = new TextStyle { Underline = true };
            p.AddText("Name", underlined).AddText("\t", underlined).AddText("12.50", underlined).AddText("\n").AddLink("a\tlink", "https://example.org/").AddText("\twith more words than one line of the page has room for");
            return doc;
        }

        Equal("Name 12.50 a link with more words than one line of the page has room for", Read(Make(true)).Replace("|", ""));
        Equal(Seen(Make(false)), Seen(Make(true)), "what is seen, without tags and with them:");
    }

    [Fact]
    public static void AnEntryOfAContentsListIsReadWithASpaceBeforeItsPageAndWithoutTheDots()
    {
        var doc = Listing(40);
        doc.Sections[0].AddTableOfContents();
        doc.Sections[0].AddHeading("Scope");

        var texts = Texts(doc).Where(text => text.Tag != "H1").ToList();
        Equal("Scope |1", string.Join("|", texts.Where(text => text.Artifact is null).Select(text => text.Read)));
        True(texts.Any(text => text.Artifact != null && text.Value.StartsWith("...", StringComparison.Ordinal)), "the dots are decoration");
    }

    [Fact]
    public static void ThatNothingIsDrawnBetweenTheTextAndTheTabMakesNoDifference()
    {
        var doc = Listing(40);
        var bold = new TextStyle { Bold = true };
        doc.Sections[0].AddParagraph("a").AddText("\u200B", bold).AddText("\tb").AddText(" ", bold).AddText("\tc");

        Equal("a b c", Read(doc).Replace("|", ""));
    }

    [Fact]
    public static void ATabInDecorationIsNoSpace()
    {
        var doc = Listing(40);
        doc.Sections[0].Header.AddParagraph("Name\tvalue");
        doc.Sections[0].AddParagraph("text");

        Equal("Name|value|text", string.Join("|", Texts(doc).Select(text => text.Value)));
    }
}
