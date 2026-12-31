using System.Text;
using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// NUXPDF-247. What <see cref="BlockContainer.AddMarkdown"/> makes of a text: the blocks, their tags and their look, what is left out and what is said of it, wherever a text can be added.
/// How a text is read is in <see cref="MarkdownReaderTests"/>.
/// </summary>
public static class MarkdownTests
{
    private static readonly PdfImage Logo = PdfImage.FromFile(Asset("logo.png"));

    private static Document Doc(out Section section)
    {
        var doc = new Document { Title = "Title", Language = "en-GB", PdfUA = PdfUALevel.UA1 };
        section = doc.AddSection();
        return doc;
    }

    /// <summary>The tags of a document with this text alone. It is saved as PDF/UA-1, which refuses headings that leave out a level and tags that do not fit.</summary>
    private static string Tags(string text, int headingLevel = 1, Func<string, PdfImage?>? images = null)
    {
        var doc = Doc(out var section);
        section.AddMarkdown(text, headingLevel, images);
        return TagTree.Of(TestOutput.Record(doc.ToArray()))["Document[".Length..^1];
    }

    /// <summary>The file, without what is new each time.</summary>
    private static byte[] Bytes(Document doc)
    {
        var pdf = doc.Render();
        pdf.Reproducible = true;
        return pdf.ToArray();
    }

    private static List<LayoutWarning> LeftOut(Document doc)
    {
        doc.Render();
        return doc.Warnings.Where(warning => warning.Kind == LayoutWarningKind.MarkdownLeftOut).ToList();
    }

    private static string[] LeftOut(string text, Func<string, PdfImage?>? images = null)
    {
        var doc = Doc(out var section);
        section.AddMarkdown(text, images: images);
        return LeftOut(doc).Select(warning => warning.Message).ToArray();
    }

    // ---- tags ---------------------------------------------------------------------------------

    [Theory]
    [InlineData("- a\n- b\n  - c\n  - d\n- e", "L[LI[Lbl[\"•\"] LBody[P[\"a\"]]] LI[Lbl[\"•\"] LBody[P[\"b\"] L[LI[Lbl[\"•\"] LBody[P[\"c\"]]] LI[Lbl[\"•\"] LBody[P[\"d\"]]]]]] LI[Lbl[\"•\"] LBody[P[\"e\"]]]]")]
    [InlineData("1. a\n\n   b\n2. c", "L[LI[Lbl[\"1.\"] LBody[P[\"a\"] P[\"b\"]]] LI[Lbl[\"2.\"] LBody[P[\"c\"]]]]")]
    [InlineData("- a\n\n1) b", "L[LI[Lbl[\"•\"] LBody[P[\"a\"]]]] L[LI[Lbl[\"1)\"] LBody[P[\"b\"]]]]")]
    [InlineData("- - a\n-\n- # b", "L[LI[Lbl[\"•\"] LBody[L[LI[Lbl[\"•\"] LBody[P[\"a\"]]]]]] LI[Lbl[\"•\"]] LI[Lbl[\"•\"] LBody[H1[\"b\"]]]]")]
    [InlineData("- > a\n  >\n  > b\n\n  c", "L[LI[Lbl[\"•\"] LBody[BlockQuote[P[\"a\"] P[\"b\"]] P[\"c\"]]]]")]
    [InlineData("> a\n>\n> - b\n>\n> > c\n\nd", "BlockQuote[P[\"a\"] L[LI[Lbl[\"•\"] LBody[P[\"b\"]]]] BlockQuote[P[\"c\"]]] P[\"d\"]")]
    [InlineData("- ~~~\n  a\n  ~~~\n- |b|\n  |-|\n  |c|", "L[LI[Lbl[\"•\"] LBody[Div[P[\"a\"]]]] LI[Lbl[\"•\"] LBody[Table[TR[TH[\"b\"]] TR[TD[\"c\"]]]]]]")]
    [InlineData("a [b *c*](https://d.example)", "P[\"a \" Link[\"b c\" @1 @1]]")]
    [InlineData("- [ ] a\n- [x] b\n- [X]  *c*\n- [ ]\n- [y] d\n\n1. [x] e", "L[LI[Lbl[\"\u2610\"] LBody[P[\"a\"]]] LI[Lbl[\"\u2611\"] LBody[P[\"b\"]]] LI[Lbl[\"\u2611\"] LBody[P[\"c\"]]] LI[Lbl[\"•\"] LBody[P[\"[ ]\"]]] LI[Lbl[\"•\"] LBody[P[\"[y] d\"]]]] L[LI[Lbl[\"1.\"] LBody[P[\"[x] e\"]]]]")]
    public static void WhatIsInAnotherIsTaggedSo(string text, string tags) => Assert.Equal(tags, Tags(text));

    [Fact]
    public static void AListGoesOnOverPagesAndEndsWhereSomethingElseIsPutIn()
    {
        var doc = Doc(out var section);
        var made = section.AddMarkdown(string.Concat(Enumerable.Range(1, 90).Select(i => $"{i}. a\n    - b\n")));
        var pdf = PdfDocument.Open(doc.ToArray());
        Assert.True(pdf.Pages.Count > 2);
        string tags = TagTree.Of(pdf);
        Equal(91, tags.Split("L[LI[").Length - 1, "one list, and one in each of its items");

        // The program puts a paragraph of its own behind the second item: what follows is a new list, read after it.
        section.Blocks.Insert(section.Blocks.IndexOf(made[4]), new Paragraph("mine"));
        tags = TagTree.Of(doc.ToArray());
        Equal(92, tags.Split("L[LI[").Length - 1, "two lists, and one in each item");
        Assert.Contains("]]]] P[\"mine\"] L[LI[Lbl[\"3.\"] LBody[P[\"a\"] L[", tags);
    }

    [Fact]
    public static void TwoTextsAndTheProgramsOwnItemsAreListsOfTheirOwn()
    {
        var doc = Doc(out var section);
        section.AddMarkdown("- a");
        section.AddMarkdown("- b");
        section.AddBullet("c");
        section.AddMarkdown("- d");
        Equal(4, TagTree.Of(doc.ToArray()).Split("L[LI[Lbl[\"•\"] LBody[").Length - 1);
    }

    [Theory]
    [InlineData("# a\n### b\n# c\n###### d\n### e\n## f", 1, "H1 H2 H1 H2 H2 H2")]
    [InlineData("### a\n# b\n## c\n### d", 2, "H2 H2 H3 H4")]
    [InlineData("# a\n## b\n### c", 5, "H5 H6 H6")]
    [InlineData("# a\n## \n## <b></b>\n### b", 0, "H1 H2")]
    [InlineData("# a", 9, "H6")]
    public static void NoHeadingLeavesOutALevel(string text, int level, string expected)
    {
        var doc = new Document();
        var made = doc.AddSection().AddMarkdown(text, level);
        Assert.Equal(expected, string.Join(' ', made.OfType<Paragraph>().Where(p => p.Style != null).Select(p => p.Style!.Replace("Heading", "H"))));
    }

    // ---- places -------------------------------------------------------------------------------

    [Fact]
    public static void ItWorksWhereverAParagraphCanBeAdded()
    {
        const string text = "# a\n\n- b\n  - <i>c</i>\n\n> d\n\n~~~\ne\n~~~\n\n|f|\n|-|\n|g|\n";
        var doc = new Document { Title = "Title" };
        var section = doc.AddSection();
        var cell = section.AddTable().AddRow().AddCell();
        BlockContainer[] places = [section, section.Header, section.Footer, section.FirstPageHeader, cell, section.AddSideBySide().AddBox(), section.AddTextFrame(200, 300, 150).Content, section.AddKeepTogether()];
        foreach (var place in places)
        {
            int before = place.Blocks.Count;
            var made = place.AddMarkdown(text);
            Assert.Equal(made, place.Blocks.Skip(before));
            Equal(6, made.Count);
            Assert.Throws<NotSupportedException>(() => ((IList<Block>)made).Clear());
        }
        // The header of the first page takes the place of the other one, which needs a second page to be on.
        section.AddPageBreak();
        section.AddParagraph("h");
        var file = TestOutput.Record(doc.ToArray());
        var said = doc.Warnings.Where(warning => warning.Kind == LayoutWarningKind.MarkdownLeftOut).ToList();
        Assert.Equal(places.ToHashSet(), said.Select(warning => (BlockContainer)warning.Source!).ToHashSet());
        Equal(places.Length, said.Count);
        string tags = TagTree.Of(file);
        Equal(6, tags.Split("LBody[P[\"b\"] L[LI[Lbl[\"•\"] LBody[P[\"c\"]").Length - 1, "a list in a list in the text, the header of the first page, the cell, the box, the frame and the kept blocks");
        Assert.Contains("\\trowd", doc.ToRtf());
        Assert.Contains("List item", doc.GetLayout().ToString());
    }

    [Fact]
    public static void AQuotationAloneInACellIsOne()
    {
        var doc = Doc(out var section);
        section.AddTable().AddRow().AddCell().AddMarkdown("> a");
        Assert.Contains("TD[BlockQuote[P[\"a\"]]]", TagTree.Of(doc.ToArray()));
    }

    // ---- look ---------------------------------------------------------------------------------

    [Fact]
    public static void TheIndentsFitTheNumbersAndHaveAnEnd()
    {
        static double[] Indents(string text) => new Document().AddSection().AddMarkdown(text).OfType<Paragraph>().Select(p => p.LeftIndent).ToArray();
        Assert.Equal([18, 36, 36, 18], Indents("- a\n  - b\n  - c\n- d"));
        Assert.Equal([24, 24], Indents("9. a\n10. b"));
        Assert.True(Indents(string.Concat(Enumerable.Repeat("999999999. ", 20)) + "a").Max() is 360);
        // A program that adds the same by hand has the same page, apart from the tags.
        var (one, other) = (new Document { Tagged = false }, new Document { Tagged = false });
        one.AddSection().AddMarkdown("# a\n\nb **c**\n\n- d\n- e\n\n---");
        var by = other.AddSection();
        by.AddHeading("a");
        by.AddParagraph("b ").AddBold("c");
        by.AddBullet("d");
        by.AddBullet("e").SpaceAfter = new Paragraph().SpaceAfter;
        by.AddHorizontalLine();
        Assert.Equal(Bytes(other), Bytes(one));
    }

    [Theory, InlineData("- "), InlineData("> "), InlineData("999999999. "), InlineData("- > ")]
    public static void InANarrowCellTheTextStaysInIt(string mark)
    {
        var doc = Doc(out var section);
        var table = section.AddTable();
        table.AddColumn(60);
        table.AddRow().AddCell().AddMarkdown(string.Concat(Enumerable.Repeat(mark, 20 / mark.Split(' ').Length)) + "ab\n\n" + string.Concat(Enumerable.Repeat("+ ", 12)) + "\n" + new string(' ', 30) + "x\n");
        var texts = PageContent.OfAll(doc.ToArray()).SelectMany(page => page.Texts).ToList();
        Assert.Contains(texts, text => text.Value == "ab");
        Assert.Contains(texts, text => text.Value == "x" && text.Font.Contains("Cousine"));
        Assert.DoesNotContain(doc.Warnings, warning => warning.Kind is LayoutWarningKind.ColumnWithoutRoom or LayoutWarningKind.TableMadeNarrower);
        // The marker of a point is as wide as its number, whatever there is for it.
        Assert.All(texts.Where(text => !text.Value.Contains('9')), text => Assert.InRange(text.Right, 72, 72 + 60));
    }

    [Fact]
    public static void TheIndentOfTheStyleQuoteTakesThePlaceOfTheUsualOne()
    {
        var doc = new Document();
        var section = doc.AddSection();
        double[] Indents() => section.AddMarkdown("> a\n> - b\n>\n> > c").Cast<Paragraph>().Select(p => p.LeftIndent).ToArray();
        var quote = doc.Styles.Add("Quote");
        Assert.Equal([12, 30, 24], Indents());
        quote.LeftIndent = 40;
        Assert.Equal([40, 58, 52], Indents());
    }

    [Fact]
    public static void StylesNamedQuoteAndCodeAreTaken()
    {
        const string text = "> a\n\n`b`\n\n    c\n";
        var doc = new Document();
        var plain = doc.AddSection().AddMarkdown(text);
        var (quote, code) = (doc.Styles.Add("Quote"), doc.Styles.Add("Code"));
        code.Font = PdfFontFamily.Tinos;
        var styled = doc.AddSection().AddMarkdown(text);
        Assert.Null(((Paragraph)plain[0]).ParagraphStyle);
        Assert.NotNull(((Paragraph)plain[0]).Borders);
        Assert.Same(quote, ((Paragraph)styled[0]).ParagraphStyle);
        Assert.Null(((Paragraph)styled[0]).Borders);
        Assert.Same(code, ((Paragraph)((SideBySide)styled[2]).Boxes[^1].Blocks[0]).ParagraphStyle);
        string[] Fonts(int page) => PageContent.Of(PdfDocument.Open(doc.ToArray()).Pages[page]).Texts.Where(one => one.Value is "b" or "c").Select(one => one.Font).ToArray();
        Assert.All(Fonts(0), font => Assert.Contains("Cousine", font));
        Assert.All(Fonts(1), font => Assert.Contains("Tinos", font));
    }

    [Fact]
    public static void CodeIsMarkedAndNothingElse()
    {
        var made = new Document().AddSection().AddMarkdown("a `b` [`c`](https://d.example) e\n\n    f\n    g\n");
        var inlines = made.SelectMany(block => block is Paragraph p ? p.Inlines : ((Paragraph)((SideBySide)block).Boxes[^1].Blocks[0]).Inlines).Where(inline => inline.Kind == InlineKind.Text);
        Assert.Equal(["b", "c", "f", "g"], inlines.Where(inline => inline.IsCode).Select(inline => inline.Text));
        Assert.Equal(["a ", " ", " e"], inlines.Where(inline => !inline.IsCode).Select(inline => inline.Text));
    }

    [Fact]
    public static void ALongBlockOfCodeGoesOnOnTheNextPage()
    {
        var doc = Doc(out var section);
        section.AddMarkdown("```\n" + string.Concat(Enumerable.Range(0, 200).Select(i => $"  line{i}\n")) + "```\n");
        var pages = PageContent.OfAll(doc.ToArray());
        Assert.True(pages.Count > 2);
        Assert.Equal(Enumerable.Range(0, 200).Select(i => $"line{i}"), pages.SelectMany(page => page.Texts).Select(text => text.Value.Trim()).Where(text => text.Length > 0));
    }

    [Fact]
    public static void RowsThatAreCutShortDoNotMakeAMillionCells()
    {
        var table = Assert.IsType<Table>(Assert.Single(new Document().AddSection().AddMarkdown(string.Concat(Enumerable.Repeat("a|", 40)) + "\n" + string.Concat(Enumerable.Repeat("-|", 40)) + "\n" + string.Concat(Enumerable.Repeat("b\n", 5000)))));
        Equal(5001, table.Rows.Count);
        Assert.All(table.Rows, row => Equal(40, row.Cells.Sum(cell => cell.ColumnSpan)));
        Assert.True(table.Rows.Sum(row => row.Cells.Count) < 12_000);
    }

    // ---- what is left out ---------------------------------------------------------------------

    [Fact]
    public static void AMarkerAboveACodeBlockStaysWithIt()
    {
        var blocks = new Document().AddSection().AddMarkdown("- a\n- ```\n  code\n  ```\n-\n");
        // "a", the marker of the second point, its code, and the marker of the point that is empty.
        Assert.Equal([false, true, false], blocks.OfType<Paragraph>().Select(p => p.KeepWithNext));
        Assert.IsType<SideBySide>(blocks[2]);
    }

    [Fact]
    public static void EachKindThatIsLeftOutHasOneWarning()
    {
        string text = "a <b>c</b><!-- z --><style>y</style> [d](file:///e) [f](javascript:g) ![h](i.png) <br> j\n\n" + string.Concat(Enumerable.Repeat("> ", 21)) + "k";
        Assert.Equal(
        [
            "HTML in a Markdown text was left out: \"<b>\", the first of 2. The words between such tags are there.",
            "A comment, a script or a style in a Markdown text was left out with all that is in it: \"<!-- z -->\", the first of 2.",
            "A link in a Markdown text leads to \"file:///e\", the first of 2. Its words are there without the link: only addresses with http, https and mailto are linked, of 2,000 characters at most and of a million together.",
            "A picture in a Markdown text was left out: \"i.png\". If it has a description, that is there in its place. A picture is shown when the \"images\" of AddMarkdown gives it and it stands in a paragraph of its own.",
            "Lists or quotations in a Markdown text are more than 20 deep in one another. Those that are deeper are there as text, with their marks.",
        ], LeftOut(text));
        Assert.StartsWith("P[\"a c d f h j\"] BlockQuote[", Tags(text));
        Assert.Empty(LeftOut("a<br>b<BR />c\n\n<br/>\n\nd [e](https://f.example)"));
    }

    [Fact]
    public static void AWarningIsWhereTheTextWouldBe()
    {
        var doc = Doc(out var section);
        section.AddMarkdown("# a\n\nb");
        section.AddPageBreak();
        section.AddMarkdown("c\n\n<div>d</div>\n\n" + string.Concat(Enumerable.Repeat("e\n\n", 100)) + "![](f)");
        var said = LeftOut(doc);
        Assert.Equal([2, doc.Render().Pages.Count], said.Select(warning => warning.PageNumber));
        Assert.All(said, warning => Assert.Same(section, warning.Source));
        // Nothing twice, however often it is drawn, and nothing of a paragraph that the program took out.
        var header = new Document { Title = "Title" };
        var one = header.AddSection();
        var made = one.Header.AddMarkdown("a <b>");
        one.AddParagraph("x");
        one.AddPageBreak();
        one.AddParagraph("y");
        Equal(1, Assert.Single(LeftOut(header)).PageNumber);
        one.Header.Blocks.Remove(made[0]);
        Assert.Empty(LeftOut(header));
    }

    [Theory, InlineData("<div></div>"), InlineData("<!-- a -->"), InlineData("<!-- a\n\nb -->"), InlineData("[a]: https://b.example"), InlineData("[//]: # (a comment)"), InlineData("![](a)"), InlineData("[](a:b)")]
    public static void ATextOfWhichNothingIsLeftStillHasItsWarning(string text)
    {
        var doc = Doc(out var section);
        section.AddParagraph("before");
        section.AddMarkdown(text);
        section.AddParagraph("after");
        Assert.Single(LeftOut(doc));
        var without = Doc(out section);
        section.AddParagraph("before");
        section.AddParagraph("after");
        double Y(Document one) => PageContent.Of(PdfDocument.Open(one.ToArray()).Pages.Single()).Texts.Single(word => word.Value == "after").Y;
        Assert.True(Math.Abs(Y(doc) - Y(without)) < 0.1, "the paragraph with the warning takes room");
        Assert.Equal("P[\"before\"] P[\"after\"]", TagTree.Of(doc.ToArray())["Document[".Length..^1]);
    }

    [Fact]
    public static void ATextWithoutAnythingAddsNothing()
    {
        var section = new Document().AddSection();
        foreach (string text in new[] { "", " \n\t\n", "#", "```\n```" }) Assert.Empty(section.AddMarkdown(text));
        Assert.Empty(section.Blocks);
        Assert.Equal("markdown", Assert.Throws<ArgumentNullException>(() => section.AddMarkdown(null!)).ParamName);
    }

    [Theory]
    [InlineData("https://a.example/b?c=d#e", true), InlineData("HTTP://a.example", true), InlineData("mailto:a@b.example?subject=c", true)]
    [InlineData("javascript:alert(1)", false), InlineData("JavaScript&colon;alert(1)", false), InlineData("&#106;avascript:a", false), InlineData("file:///a", false), InlineData("//a.example/b", false)]
    [InlineData("a.html", false), InlineData("#a", false), InlineData("data:text/html,a", false), InlineData("tel:123", false), InlineData("https:", false), InlineData("vbscript:a", false)]
    [InlineData("\\\\\\\\server\\share", false), InlineData("https&#10;://a.example", false), InlineData(" https://a.example", false), InlineData("https://a.example/&#1;", false), InlineData("ftp://a.example", false)]
    public static void OnlyThreeKindsOfAddressAreLinked(string address, bool linked)
    {
        var doc = Doc(out var section);
        section.AddMarkdown($"[words](<{address}>)");
        var pdf = PdfDocument.Open(doc.ToArray());
        Equal(linked ? 1 : 0, pdf.Pages[0].Dictionary.GetArray("Annots")?.Count ?? 0, address);
        Equal(linked ? 0 : 1, doc.Warnings.Count);
        Assert.Equal("words", Assert.Single(PageContent.Of(pdf.Pages[0]).Texts).Value);
        Equal(linked, doc.ToRtf().Contains("HYPERLINK"));
    }

    [Fact]
    public static void AddressesHaveALengthAndAnEnd()
    {
        static int Links(string text, out Document doc)
        {
            doc = Doc(out var section);
            section.AddMarkdown(text);
            return section.Blocks.OfType<Paragraph>().Sum(p => p.Inlines.Count(inline => inline.Link != null));
        }
        string address = "https://a.example/" + new string('b', 2000 - 18);
        Equal(1, Links($"[a]({address})", out _));
        Equal(0, Links($"[a]({address}b)", out var tooLong));
        Assert.Single(LeftOut(tooLong));
        // One address that is defined once and used 2,000 times.
        Equal(500, Links($"[a]: {address}\n\n" + string.Concat(Enumerable.Repeat("[a] ", 2000)), out var many));
        Assert.Contains("the first of 1500.", Assert.Single(LeftOut(many)).Message);
    }

    [Theory]
    [InlineData("a@b.example?subject=c%20d&attach=/etc/passwd&BODY=e&cc=f@g.example&bcc=h@i.example&to=j", "a@b.example?subject=c%20d&BODY=e&cc=f@g.example&bcc=h@i.example")]
    [InlineData("a@b.example?attach=c", "a@b.example")]
    [InlineData("a@b.example?%61ttach=c&amp;subject", "a@b.example?subject")]
    [InlineData("a@b.example", "a@b.example")]
    public static void ALinkToAMailboxHasTheLetterAlone(string address, string kept)
    {
        var made = Assert.IsType<Paragraph>(Assert.Single(new Document().AddSection().AddMarkdown($"[words](mailto:{address})")));
        Assert.Equal("mailto:" + kept, Assert.Single(made.Inlines).Link);
    }

    // ---- words --------------------------------------------------------------------------------

    /// <summary>All that the blocks show, with "/" for a line that ends in a paragraph and "|" between blocks and cells.</summary>
    private static string Shown(IEnumerable<Block> blocks) => string.Join('|', blocks.Select(block => block switch
    {
        Paragraph p => (p.ListMarker is { } marker ? marker + " " : "") + string.Concat(p.Inlines.Select(inline => inline.Kind == InlineKind.LineBreak ? "/" : inline.Text)),
        SideBySide side => Shown(side.Boxes[^1].Blocks),
        Table table => Shown(table.Rows.SelectMany(row => row.Cells).SelectMany(cell => cell.Blocks)),
        ImageBlock image => image.AltText ?? "",
        _ => "",
    }));
    private static string Shown(string text) => Shown(new Document().AddSection().AddMarkdown(text));

    [Theory]
    // Names in angle brackets, and HTML around words.
    [InlineData("Dear <name>,\n\nuse List<T> and Task<int>.", "Dear <name>,|use List<T> and Task<int>.", 0)]
    [InlineData("<p>Clause 1 is **valid**.</p>", "Clause 1 is valid.", 1)]
    [InlineData("<div>\n  a\n</div>\nb", "a|b", 1)]
    [InlineData("<h1>a</h1>b<center>c</center>", "a/b/c", 1)]
    [InlineData("<details>\n<summary>More</summary>\n\n- a\n\n</details>", "More|• a", 1)]
    [InlineData("<table><tr><td>a</td><td>b</td></tr><tr><th> c</th><th>d</th></tr></table>", "a b/c d", 1)]
    [InlineData("| a |\n|---|\n| <ul><li>b</li><li>`c`</li></ul> |", "a|b/c", 1)]
    [InlineData("a <br> b<br/>\nc<b> d</b>", "a /b/c d", 1)]
    [InlineData("<span style=\"display:none\">a</span><img src=b>", "a", 1)]
    [InlineData("a <script>b</script><style>c</style><!-- d -->e", "a e", 1)]
    [InlineData("a <!-- b\n\nc", "a <!-- b|c", 0)]
    [InlineData("<!-- a\n\nb --> c", "c", 1)]
    // Definitions.
    [InlineData("[Note]: important", "[Note]: important", 0)]
    [InlineData("[Note]: important\n[1]: https://a.example\n[Other]: <x c>\nd", "[Note]: important [Other]: <x c> d", 1)]
    [InlineData("[Note]: important\n===\n\n[a]: b\n-\n|-|", "[Note]: important ===|[a]: b|-", 0)]
    [InlineData("[a]: https://a.example\n[a]: twice\n\n[b][a]", "a: twice|b", 0)]
    [InlineData("[Note]: important\n\n[Note]", "Note", 1)]
    [InlineData("a\n\n[//]: # (not for the reader)", "a", 1)]
    // Tables.
    [InlineData("|a|b|\n|-|-|\n|1|2|3|\n|1|`x|y`|", "a|b|1|2 | 3|1|x | y", 0)]
    public static void WordsStayOrAreToldOf(string text, string shown, int warnings)
    {
        Assert.Equal(shown, Shown(text));
        Equal(warnings, LeftOut(text).Length);
        Tags(text);
    }

    [Fact]
    public static void NoWordIsLostWithoutAWarning()
    {
        int lost = 0;
        for (int i = 0; i < LongRun.Cases(4000); i++)
        {
            // Every word is there once, by its number. In half of the texts nothing takes words away: they have no comment, no script, and no address that words can be in.
            bool plain = i % 2 == 0;
            string text = RandomDocuments.MarkdownWithNumberedWords(new Random(i), plain, out int words);
            var doc = new Document();
            var section = doc.AddSection();
            string shown = Shown(section.AddMarkdown(text, images: name => name == "logo" ? Logo : null));
            var missing = Enumerable.Range(0, words).Select(n => $"w{n}w").Where(word => !shown.Contains(word)).ToList();
            // The language of a block of code is behind its fence.
            missing.RemoveAll(word => System.Text.RegularExpressions.Regex.IsMatch(text, $"(```|~~~)[^\r\n]*{word}"));
            if (missing.Count == 0) continue;
            lost++;
            Assert.True(!plain && LeftOut(doc).Exists(warning => !warning.Message.StartsWith("Lists") && (!warning.Message.StartsWith("HTML in") || text.Contains("<a href="))), $"Text {i} lost {string.Join(", ", missing)} without a warning:\n{text}\n----\n{shown}");
        }
        Assert.True(lost > 1, "no text lost a word: they have too little that can be left out");
    }

    [Fact]
    public static void StruckOutTextHasALineThroughIt()
    {
        var made = Assert.IsType<Paragraph>(Assert.Single(new Document().AddSection().AddMarkdown("a ~~b **c** [d](https://e.example)~~ f")));
        Assert.Equal(["b ", "c", " ", "d"], made.Inlines.Where(inline => inline.Style?.Strikethrough == true).Select(inline => inline.Text));
        Assert.Equal(["a ", " f"], made.Inlines.Where(inline => inline.Style?.Strikethrough != true).Select(inline => inline.Text));
    }

    [Fact]
    public static void ACheckboxIsDrawnWhateverTheFontHas()
    {
        var doc = Doc(out var section);
        section.AddMarkdown("- [ ] a\n- [x] b\n");
        byte[] file = TestOutput.Record(doc.ToArray()); // PDF/UA refuses a character that the font lacks
        Assert.Empty(doc.Warnings);
        var page = PageContent.Of(PdfDocument.Open(file).Pages.Single());
        Assert.Equal(["\u2610", "a", "\u2611", "b"], page.Texts.Select(text => text.Read));
        Equal(2, page.Lines.Count(line => line.X1 != line.X2 && line.Y1 != line.Y2), "strokes of the tick");
        Assert.Contains("\\u9744", doc.ToRtf());
        Assert.Contains("\u2611 b", doc.GetLayout().ToString());
        // One that the program gives another marker has that one.
        ((Paragraph)section.Blocks[0]).ListMarker = "-";
        Assert.Contains("Lbl[\"-\"]", TagTree.Of(doc.ToArray()));
        // Without tags, and in a header.
        var plain = new Document { Tagged = false };
        plain.AddSection().Header.AddMarkdown("- [x] a");
        plain.Sections[0].AddParagraph("b");
        Assert.Contains("\u2611", PageContent.OfAll(plain.ToArray())[0].Texts.Select(text => text.Read));
    }

    [Fact]
    public static void NoLineEndOrTabOfATextIsLeftInARun()
    {
        var made = new Document().AddSection().AddMarkdown("a&#10;b\fc&#9;d \u2028e `f\u000Bg`\n\n    h\u0085i\fj\n");
        var inlines = made.SelectMany(block => block is Paragraph p ? p.Inlines : ((Paragraph)((SideBySide)block).Boxes[^1].Blocks[0]).Inlines).ToList();
        Assert.All(inlines, inline => Equal(InlineKind.Text, inline.Kind));
        Assert.Equal("a b c d  e f gh i j", string.Concat(inlines.Select(inline => inline.Text)));
    }

    [Fact]
    public static void NoWarningSpeaksOfABoxThatTheProgramNeverMade()
    {
        var doc = Doc(out var section);
        var table = section.AddTable();
        table.AddColumn(60);
        table.AddRow().AddCell().AddMarkdown("- a\n\n      unbreakable\n");
        var narrow = section.AddTable();
        narrow.AddColumn(9);
        narrow.AddRow().AddCell().AddMarkdown("    unbreakable");
        doc.Render();
        Assert.Contains(doc.Warnings, warning => warning.Message.StartsWith("\"unbreakable\" in a block of code in a cell of another table on page 1, the one that begins"));
        Assert.Contains(doc.Warnings, warning => warning.Message.StartsWith("A block of code in a cell of another table on page 1"));
        Assert.All(doc.Warnings, warning => Assert.DoesNotContain("box", warning.Message, StringComparison.OrdinalIgnoreCase));
    }

    // ---- pictures -----------------------------------------------------------------------------

    [Fact]
    public static void PicturesComeOnlyFromTheProgram()
    {
        var asked = new List<string>();
        PdfImage? Give(string address) { asked.Add(address); return address == "logo" ? Logo : null; }
        const string text = "![A *logo*](logo)\n\n![](logo)\n\n- ![In a list](logo)\n\n![Not there](/etc/passwd)\n\nIn a line: ![b](logo)";
        Assert.Equal("Figure[\"\"] L[LI[Lbl[\"•\"] LBody[Figure[\"\"]]]] P[\"Not there\"] P[\"In a line: b\"]", Tags(text, images: Give));
        Assert.Equal(["logo", "/etc/passwd"], asked);
        Assert.Contains("\"/etc/passwd\", the first of 2.", Assert.Single(LeftOut(text, Give)));
        Assert.Equal(["A logo", "", "In a list"], new Document().AddSection().AddMarkdown(text, images: Give).OfType<ImageBlock>().Select(image => image.AltText));
        // What is left out of the description of a picture that is there is told of too.
        Assert.StartsWith("HTML in a Markdown text was left out: \"<b>\", the first of 2.", Assert.Single(LeftOut("![a <b>c</b>](logo)", Give)));
    }

    [Fact]
    public static void WhatThePicturesThrowComesOutAndNothingIsAdded()
    {
        var section = new Document().AddSection();
        Assert.Equal("no such picture", Assert.Throws<IOException>(() => section.AddMarkdown("a\n\n![b](c)", images: _ => throw new IOException("no such picture"))).Message);
        Assert.Empty(section.Blocks);
    }

    // ---- any text -----------------------------------------------------------------------------

    [Fact]
    public static void AnyTextCanBeLaidOut()
    {
        int cases = LongRun.Cases(600), warned = 0;
        for (int i = 0; i < cases; i++)
        {
            var r = new Random(i);
            var doc = new Document { Title = "Title", Tagged = i % 4 != 0 };
            if (i % 3 == 0) doc.PageSetup = new PageSetup { Size = new PageSize(150 + r.Next(300), 150 + r.Next(500)), Margins = new Margins(20) };
            doc.AddSection();
            doc.AddSection();
            var texts = RandomDocuments.AddMarkdown(doc, r, Logo);
            try
            {
                byte[] file = Bytes(doc);
                if (i % 20 == 0) TestOutput.Record(file);
                warned += doc.Warnings.Count(warning => warning.Kind == LayoutWarningKind.MarkdownLeftOut);
                Assert.Equal(file, Bytes(doc));
                doc.ToRtf();
            }
            catch (Exception e) { throw new Exception($"Text {i}: {e.Message}\n{string.Join("\n----\n", texts)}", e); }
        }
        Assert.True(warned > cases, $"{warned} warnings: the texts have little that is left out");
    }

    [Fact]
    public static void NoTextStopsAFileOfPdfUA()
    {
        int saved = 0;
        for (int i = 0; i < LongRun.Cases(300); i++)
        {
            var doc = Doc(out var section);
            // The font has every character but those of right-to-left writing, the emoji and broken ones, which PDF/UA refuses in any text.
            string text = RandomDocuments.Markdown(new Random(i));
            text = new string(text.Where(c => !char.IsSurrogate(c) && c is not ('\u05D0' or '\0')).ToArray()).Replace("&#0;", "").Replace("&#x202E;", "");
            section.AddHeading("a");
            section.AddMarkdown(text, 2, name => Logo);
            byte[] file = doc.ToArray();
            if (i % 10 == 0) TestOutput.Record(file);
            saved++;
        }
        Assert.True(saved > 1);
    }

    [Fact]
    public static void ThreadsReadTextsAtTheSameTime()
    {
        string Made(int i)
        {
            var doc = Doc(out var section);
            section.AddMarkdown(RandomDocuments.Markdown(new Random(i)).Replace("\0", "") + "\n\n- &copy; <div> `a`");
            doc.PdfUA = PdfUALevel.None;
            return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Bytes(doc)));
        }
        var alone = Enumerable.Range(0, 40).Select(Made).ToArray();
        var together = new string[alone.Length];
        Parallel.For(0, alone.Length, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i => together[i] = Made(i));
        Assert.Equal(alone, together);
    }

    /// <summary>A table of more than 40 columns became text without a word (NUXPDF-315).</summary>
    [Fact]
    public static void ATableOfTooManyColumnsIsTextWithAWarning()
    {
        static string Table(int columns, int dashes) => "|" + string.Concat(Enumerable.Repeat("a|", columns)) + "\n|" + string.Concat(Enumerable.Repeat("-|", dashes)) + "\n|" + string.Concat(Enumerable.Repeat("b|", columns)) + "\n\n";
        static List<string> Warned(string text, int tables)
        {
            var doc = new Document { PageSetup = new PageSetup { Size = new PageSize(2000, 800) } };
            var section = doc.AddSection();
            section.AddMarkdown(text);
            Equal(tables, section.Blocks.OfType<Table>().Count(), "tables");
            doc.ToArray();
            return [.. doc.Warnings.Where(warning => warning.Kind == LayoutWarningKind.MarkdownLeftOut).Select(warning => warning.Message)];
        }
        Assert.Empty(Warned(Table(40, 40), 1));
        // Not a table by the rules, however wide: the two rows differ.
        Assert.Empty(Warned(Table(41, 42), 0));
        Equal("A table in a Markdown text has more than 40 columns and is there as text, with the marks between the cells. Divide such a table into several, or make it with AddTable.", Assert.Single(Warned(Table(41, 41), 0)));
        Assert.StartsWith("2 tables in a Markdown text have more than 40 columns and are there as text", Assert.Single(Warned(Table(41, 41) + Table(3, 3) + Table(70, 70), 1)));
    }
}
