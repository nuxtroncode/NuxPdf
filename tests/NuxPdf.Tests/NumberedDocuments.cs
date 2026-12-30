using NuxPdf;
using NuxPdf.Layout;

/// <summary>
/// Random documents in which page numbers stand wherever they can, each behind a label of its own on the same line: "N12:3;" is number 12 and says
/// that it is on page 3. Their blocks are the ones that move a paragraph to another page than the one before it ends on: footnotes of all
/// lengths, blocks that stay together, text kept with the next, page breaks, text frames, tables, and a footer of the last page.
/// </summary>
internal static class NumberedDocuments
{
    private static string Lines(string word, int count) => string.Join("\n", Enumerable.Repeat(word, count));

    public static Document Create(Random r)
    {
        var doc = new Document { PageSetup = new PageSetup { Size = new PageSize(r.Next(220, 420), r.Next(200, 520)), Margins = new Margins(20) } };
        int id = 0;
        for (int sections = 1 + r.Next(2); sections > 0; sections--)
        {
            var section = doc.AddSection();
            if (r.Next(3) == 0) section.Footer.AddParagraph("foot");
            if (r.Next(4) == 0) section.LastPageFooter.AddParagraph(Lines("last", 1 + r.Next(6)));
            if (r.Next(5) == 0) section.FirstPageHeader.AddParagraph("first\nfirst");
            for (int blocks = 3 + r.Next(22); blocks > 0; blocks--) Add(section, 0);
        }
        return doc;

        void Add(BlockContainer to, int depth)
        {
            switch (r.Next(12))
            {
                case <= 3: Format(to.AddParagraph(Lines("text", 1 + r.Next(15)))); break;
                case <= 6: Format(Numbered(to.AddParagraph()).AddText(Lines("\nmore", r.Next(5)))); break;
                case 7: to.AddHeading("Heading", 1 + r.Next(3)); break;
                case 8 when depth < 2:
                    var kept = to.AddKeepTogether();
                    for (int blocks = 1 + r.Next(5); blocks > 0; blocks--) Add(kept, depth + 1);
                    break;
                case 9:
                    if (r.Next(2) == 0 && to is Section) to.AddPageBreak();
                    else to.AddSpacer(r.Next(60));
                    break;
                case 10 when to is Section:
                    Numbered(to.AddTextFrame(r.Next(150), r.Next(150), 100).Content.AddParagraph());
                    break;
                case 11 when depth == 0:
                    var table = to.AddTable();
                    table.AddColumn();
                    table.AddColumn();
                    if (r.Next(3) == 0) Numbered(table.AddHeaderRow("head", "").Cells[1].AddParagraph());
                    for (int rows = 1 + r.Next(8); rows > 0; rows--)
                    {
                        var row = table.AddRow(Lines("cell", 1 + r.Next(4)), "");
                        if (r.Next(2) == 0) Numbered(row.Cells[1].AddParagraph()).AddText(Lines("\nmore", r.Next(3)));
                    }
                    break;
                default: to.AddParagraph("line"); break;
            }
        }

        Paragraph Numbered(Paragraph p)
        {
            p.AddText($"N{++id}:");
            if (r.Next(2) == 0) p.AddPageNumber(); else p.AddDocumentPageNumber();
            return p.AddText(";");
        }

        void Format(Paragraph p)
        {
            if (r.Next(3) == 0) p.AddFootnote(Lines("note", 1 + r.Next(r.Next(4) == 0 ? 60 : 8)));
            if (r.Next(5) == 0) p.KeepWithNext = true;
            if (r.Next(12) == 0) p.PageBreakBefore = true;
        }
    }

    /// <summary>The labels of a page whose number is not that of the page, as "N12 says 3 on page 4".</summary>
    public static IEnumerable<string> Wrong(string textOfPage, int page) =>
        System.Text.RegularExpressions.Regex.Matches(textOfPage, @"N(\d+):(\d+);").Where(m => m.Groups[2].Value != page.ToString()).Select(m => $"N{m.Groups[1].Value} says {m.Groups[2].Value} on page {page}");
}
