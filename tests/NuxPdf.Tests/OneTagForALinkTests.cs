using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// NUXPDF-75. A link has one element in the tags, whatever divides it on the page: the ends of lines, a page break, another
/// formatting, a hyphen where a line is broken. The element holds the text of the link in the order it is read, and the
/// area of each line (ISO 14289-1, 7.18.5). Lines that follow each other on a page are one content of it, as they are of a
/// paragraph. Without tags nothing changes.
/// </summary>
public static class OneTagForALinkTests
{
    private const string Address = "https://example.org/terms";

    /// <summary>Cousine at 10 points, 6 points for each character, in lines of <paramref name="characters"/>.</summary>
    private static Document Listing(int characters, bool tagged = true, double height = 400)
    {
        var doc = new Document { Font = PdfFontFamily.Cousine, FontSize = 10, Tagged = tagged };
        doc.AddSection().PageSetup = new PageSetup { Size = new PageSize(characters * 6 + 40.5, height), Margins = new Margins(20) };
        return doc;
    }

    private static PdfDocument Saved(Document doc) => PdfDocument.Open(TestOutput.Record(doc.Render().ToArray()));

    [Fact]
    public static void ALinkOverSeveralLinesIsOneLinkWithTheAreaOfEachLine()
    {
        var doc = Listing(22);
        doc.Sections[0].AddParagraph("See ").AddLink("the terms of the contract between the parties", Address).AddText(" now.");
        var pdf = Saved(doc);

        Equal("Document[P[\"See \" Link[\"the terms of the contract between the parties\" @1 @1 @1] \" now.\"]]", TagTree.Of(pdf));
        var tags = TagTree.TagsOfAnnotations(pdf, 0);
        Equal(3, tags.Count, "areas of the link:");
        True(tags.All(tag => tag != null && ReferenceEquals(tag, tags[0]) && tag.GetName("S") == "Link"), "every area leads back to the one element");
        // Each area says the words of its own line.
        Equal("the terms of the|contract between the|parties", string.Join("|", pdf.Pages[0].Dictionary.GetArray("Annots")!.Items.Select(item => ((PdfDictionary)item.Resolve()).GetText("Contents"))));
    }

    [Fact]
    public static void ALinkThatGoesOnOnTheNextPageIsOneLink()
    {
        // Five lines to a page.
        var doc = Listing(22, height: 40 + 5 * 12.5);
        var section = doc.Sections[0];
        section.AddParagraph("One.");
        section.AddParagraph("See ").AddLink("the terms of the contract between the parties, which are long enough for more than a page", Address).AddText(" now.");
        var pdf = Saved(doc);

        Equal(2, pdf.Pages.Count, "pages:");
        string tree = TagTree.Of(pdf);
        Equal(1, Regex.Matches(tree, @"Link\[").Count, "elements of the link in " + tree);
        Assert.Matches(@"Link\[""[^""]+"" (@1 )+""[^""]+"" (@2 ?)+\] "" now\.""\]\]$", tree);
        Equal("the terms of the contract between the parties, which are long enough for more than a page",
            string.Concat(Regex.Matches(Regex.Match(tree, @"Link\[(.*?)\]").Groups[1].Value, @"""([^""]*)""").Select(match => match.Groups[1].Value)));
        var tags = TagTree.TagsOfAnnotations(pdf, 0).Concat(TagTree.TagsOfAnnotations(pdf, 1)).ToList();
        True(tags.Count > 3 && tags.All(tag => tag != null && ReferenceEquals(tag, tags[0])), "the areas of both pages lead back to the one element");
    }

    [Fact]
    public static void TextsWithOneTargetThatFollowEachOtherAreOneLinkAndOthersAreNot()
    {
        var bold = new TextStyle { Bold = true };
        var doc = Listing(60);
        var section = doc.Sections[0];
        // Two formattings in one link.
        section.AddParagraph().AddLink("Terms", Address, bold).AddLink(" of use", Address).AddText(".");
        // Something between them, another address, or another kind of target: two links. Also when both are the same in every way.
        section.AddParagraph().AddLink("here", Address, bold).AddText(" ").AddLink("here", Address, bold);
        section.AddParagraph().AddLink("here", Address).AddLink("there", Address + "/2");
        section.AddParagraph().AddInternalLink("above", "top").AddLink("there", Address).Bookmark = "top";
        section.AddParagraph().AddInternalLink("above", "top").AddInternalLink(" and above", "top").AddText(" ").AddInternalLink("above", "top");

        Equal("Document[" +
            "P[Link[\"Terms of use\" @1 @1] \".\"] " +
            "P[Link[\"here\" @1] \" \" Link[\"here\" @1]] " +
            "P[Link[\"here\" @1] Link[\"there\" @1]] " +
            "P[Link[\"above\" @1] Link[\"there\" @1]] " +
            "P[Link[\"above and above\" @1] \" \" Link[\"above\" @1]]]", TagTree.Of(Saved(doc)));
    }

    /// <summary>
    /// One rule for the tags and for the page: texts with one target that are shown one after the other are one link. A text
    /// that shows nothing stands between nothing, whatever it is; a tab or a line break that the program adds does.
    /// </summary>
    [Fact]
    public static void ATextThatShowsNothingStandsBetweenNothing()
    {
        var bold = new TextStyle { Bold = true };
        Document Make(bool tagged)
        {
            var doc = Listing(60, tagged);
            var section = doc.Sections[0];
            section.AddParagraph().AddLink("aa", Address).AddText("").AddLink("bb", Address);
            section.AddParagraph().AddLink("aa", Address).AddText("").AddLink("bb", Address, bold);
            section.AddParagraph().AddLink("aa", Address).AddLink("", Address + "/2").AddLink("bb", Address);
            section.AddParagraph().AddLink("aa", Address).AddLink("", Address + "/2", bold).AddLink("bb", Address, bold);
            section.AddParagraph().AddLink("aa", Address).AddTab().AddLink("bb", Address);
            section.AddParagraph().AddLink("aa", Address).AddLineBreak().AddLink("bb", Address);
            section.AddParagraph().AddInternalLink("Page", "top").AddPageReference("top").Bookmark = "top";
            return doc;
        }

        var pdf = Saved(Make(true));
        Equal("Document[" +
            "P[Link[\"aabb\" @1]] P[Link[\"aabb\" @1 @1]] P[Link[\"aabb\" @1]] P[Link[\"aabb\" @1 @1]] " +
            "P[Link[\"aa \" @1] Link[\"bb\" @1]] P[Link[\"aa \" @1] Link[\"bb\" @1]] P[Link[\"Page1\" @1 @1]]]", TagTree.Of(pdf));
        // The areas are those of the page without tags: one for each run of one formatting on a line.
        Equal(Seen(Make(false)), Seen(Make(true)), "what is seen, without tags and with them:");
        Equal("aabb|aa|bb|aabb|aa|bb|aa|bb|aa|bb|Page|1", string.Join("|", pdf.Pages[0].Dictionary.GetArray("Annots")!.Items.Select(item => ((PdfDictionary)item.Resolve()).GetText("Contents"))));
    }

    /// <summary>One paragraph in two cells of a row that goes on on the next page: each cell has its link, one for both pages.</summary>
    [Fact]
    public static void AParagraphInTwoCellsOfARowOverTwoPagesHasOneLinkInEachCell()
    {
        var doc = new Document { Font = PdfFontFamily.Cousine, FontSize = 10 };
        var section = doc.AddSection();
        section.PageSetup = new PageSetup { Size = new PageSize(220, 90), Margins = new Margins(20) };
        var table = section.AddTable();
        table.AllowRowsToSplit = true;
        table.AddColumn();
        table.AddColumn();
        var row = table.AddRow("", "");
        var paragraph = new Paragraph().AddLink("the terms of the contract between the parties, which are long", Address);
        row.Cells[0].Blocks.Clear();
        row.Cells[1].Blocks.Clear();
        row.Cells[0].Add(paragraph);
        row.Cells[1].Add(paragraph);
        var pdf = Saved(doc);

        True(pdf.Pages.Count >= 2, "the row is on more than one page");
        string tree = TagTree.Of(pdf);
        Assert.Matches(@"^Document\[Table\[TR\[TD\[Link\[[^\[\]]*@1 [^\[\]]*@2[^\[\]]*\]\] TD\[Link\[[^\[\]]*@1 [^\[\]]*@2[^\[\]]*\]\]\]\]\]$", tree);
    }

    [Fact]
    public static void TheHyphenOfALineBrokenInsideALinkIsReadInItsPlace()
    {
        var doc = Listing(10);
        doc.Sections[0].AddParagraph("a ").AddLink("disagree\u00ADments end", Address).AddText(".");
        var pdf = Saved(doc);

        Equal("Document[P[\"a \" Link[\"disagree\" @1 \"\u00AD\" \"ments end\" @1] \".\"]]", TagTree.Of(pdf));
        // The hyphen is content of its own, with no marked content inside other marked content: not every reader looks into that.
        string content = ContentOf(pdf.Pages[0]);
        Assert.Matches(@"/Link <</MCID \d+ /ActualText <FEFF00AD>>> BDC\s[^\n]*Tj ET\sEMC", content);
        True(!Regex.IsMatch(content, @"BDC(?:(?!EMC).)*BDC", RegexOptions.Singleline), "no marked content inside other marked content");
        Equal(2, pdf.Pages[0].Dictionary.GetArray("Annots")!.Count, "areas, none for the hyphen:");
    }

    [Fact]
    public static void AWordOfALinkThatIsCutIsInTheOneLink()
    {
        var doc = Listing(10);
        doc.Sections[0].AddParagraph().AddLink("see 0123456789abcd", Address);
        var pdf = Saved(doc);

        Equal("Document[P[Link[\"see 0123456789abcd\" @1 @1 @1]]]", TagTree.Of(pdf));
        Equal("see|0123456789|abcd", string.Join("|", pdf.Pages[0].Dictionary.GetArray("Annots")!.Items.Select(item => ((PdfDictionary)item.Resolve()).GetText("Contents"))));
    }

    /// <summary>A paragraph that a program adds in two places is two paragraphs to a reader, and its link two links.</summary>
    [Fact]
    public static void TheLinkOfAParagraphThatIsAddedTwiceIsALinkInEach()
    {
        var doc = Listing(22);
        var paragraph = new Paragraph("See ").AddLink("the terms of the contract", Address);
        doc.Sections[0].Add(paragraph);
        doc.Sections[0].AddParagraph("Between.");
        doc.Sections[0].Add(paragraph);

        const string Twice = "P[\"See \" Link[\"the terms of the contract\" @1 @1]]";
        Equal($"Document[{Twice} P[\"Between.\"] {Twice}]", TagTree.Of(Saved(doc)));
    }

    [Fact]
    public static void WhatIsBlankInsideALinkIsReadInItsPlace()
    {
        var doc = Listing(22);
        // The space has a formatting of its own, so it is drawn by itself. It has no area, and is content of the link all the same.
        // One that the link starts with is not: nothing of the link is there yet.
        doc.Sections[0].AddParagraph("See").AddLink(" ", Address).AddLink("one", Address, new TextStyle { Bold = true }).AddLink(" ", Address).AddLink("two", Address, new TextStyle { Bold = true }).AddText(" end");

        Equal("Document[P[\"See \" Link[\"one two\" @1 @1] \" end\"]]", TagTree.Of(Saved(doc)));
    }

    [Fact]
    public static void ALinkInAHeaderRowThatIsRepeatedIsOneLinkWithAnAreaOnEachPage()
    {
        var doc = Listing(22, height: 40 + 5 * 12.5 + 12);
        var table = doc.Sections[0].AddTable();
        table.CellPadding = 0;
        table.AddColumn();
        table.AddHeaderRow("").Cells[0].AddParagraph().AddLink("Help", Address);
        for (int i = 0; i < 8; i++) table.AddRow("row " + i);
        var pdf = Saved(doc);

        True(pdf.Pages.Count >= 2, "the table is on more than one page");
        string tree = TagTree.Of(pdf);
        string areas = string.Join(" ", Enumerable.Range(1, pdf.Pages.Count).Select(page => "@" + page));
        True(tree.StartsWith($"Document[Table[TR[TH[Link[\"Help\" {areas}]]] TR[TD[\"row 0\"]]", StringComparison.Ordinal), tree);
        Equal(1, Regex.Matches(tree, "Link").Count, "elements of the link:");
    }

    /// <summary>A header is decoration, and its links have their elements behind the content (NUXPDF-204): one for a link of two lines too.</summary>
    [Fact]
    public static void ALinkOverTwoLinesOfAHeaderIsOneLinkForAllPages()
    {
        var doc = Listing(22);
        var section = doc.Sections[0];
        section.Header.AddParagraph("See ").AddLink("the terms of the contract", Address).AddText(" and ").AddLink("the terms", Address + "/2");
        section.AddParagraph("One.");
        section.AddPageBreak();
        section.AddParagraph("Two.");

        Equal("Document[P[\"One.\"] P[\"Two.\"] P[Link[@1 @1 @2 @2] Link[@1 @2]]]", TagTree.Of(Saved(doc)));
    }

    /// <summary>What is seen of a document and its links.</summary>
    private static string Seen(Document doc)
    {
        var pdf = PdfDocument.Open(doc.Render().ToArray());
        var seen = new System.Text.StringBuilder();
        foreach (var page in pdf.Pages)
        {
            var content = PageContent.Of(page);
            foreach (var t in content.Texts) seen.AppendLine($"{t.Shown} {t.X:F3} {t.Y:F3} {t.ShownRight:F3} {t.Size} {t.Font}");
            foreach (var l in content.Lines) seen.AppendLine($"{l.X1:F3} {l.Y1:F3} {l.X2:F3} {l.Y2:F3} {l.Width}");
            foreach (var link in page.Dictionary.GetArray("Annots")?.Items.Select(item => (PdfDictionary)item.Resolve()) ?? [])
                seen.AppendLine(string.Join(" ", Enumerable.Range(0, 4).Select(i => link.GetArray("Rect")!.Number(i).ToString("F3"))) + " " + link.GetText("Contents"));
        }
        return seen.ToString();
    }

    [Fact]
    public static void ThePageIsTheSameWithTagsAndWithoutThem()
    {
        Document Make(bool tagged)
        {
            var doc = Listing(22, tagged, height: 40 + 5 * 12.5);
            var p = doc.Sections[0].AddParagraph();
            p.AddLink("See the terms of the contract", Address, new TextStyle { Bold = true }).AddLink(" between the parties, which are long enough for more than a page is hyphen\u00ADated", Address).AddText(" now.");
            p.Alignment = TextAlignment.Justify;
            return doc;
        }

        string plain = Seen(Make(false));
        True(plain.Contains("\n- ", StringComparison.Ordinal), "a line is broken at the soft hyphen:\n" + plain);
        Equal(plain, Seen(Make(true)), "what is seen, without tags and with them:");
    }

    /// <summary>The guide says so: a link that a program puts on a page itself is in no element, also in a document with tags.</summary>
    [Fact]
    public static void ALinkMadeOnAPageItselfHasNoTag()
    {
        var pdf = new PdfDocument();
        var page = pdf.AddPage();
        var paragraph = pdf.Structure.Root.AddChild("P");
        page.Graphics.BeginMarkedContent(paragraph);
        page.Graphics.DrawString("Terms", new PdfFont(PdfFontFamily.Cousine.Regular, 10), PdfColor.Black, 20, 30);
        page.Graphics.EndMarkedContent();
        page.AddLink(new PdfRect(20, 20, 30, 12), Address);
        page.AddLink(new PdfRect(20, 40, 30, 12), page);
        var saved = RoundTrip(pdf);

        Equal("Document[P[\"Terms\"]]", TagTree.Of(saved));
        Equal(2, saved.Pages[0].Dictionary.GetArray("Annots")!.Count, "links:");
        True(TagTree.TagsOfAnnotations(saved, 0).All(tag => tag is null), "no link leads to an element");
    }
}
