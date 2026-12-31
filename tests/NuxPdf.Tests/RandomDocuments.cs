using System.Text;
using NuxPdf;
using NuxPdf.Layout;

/// <summary>
/// Builds random flow documents from a seeded generator: extreme sizes, spans, spacing and nesting.
/// Shared by the test suite and tools/LayoutFuzzer.
/// </summary>
internal static class RandomDocuments
{
    static string RandomText(Random r, int words)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < words; i++)
        {
            switch (r.Next(14))
            {
                case 0: sb.Append(new string('W', 1 + r.Next(80))); break;
                case 1: sb.Append(new string(' ', r.Next(40))); break;
                case 2: sb.Append('\n'); break;
                case 3: sb.Append('\t'); break;
                default: sb.Append("word" + r.Next(1000)); break;
            }
            sb.Append(' ');
        }
        return sb.ToString();
    }

    static void RandomBlock(BlockContainer c, Random r, int depth, PdfImage image)
    {
        switch (r.Next(depth == 0 ? 11 : 9))
        {
            case 0: case 1: case 2:
                var p = c.AddParagraph();
                for (int k = 1 + r.Next(3); k > 0; k--)
                    p.AddText(RandomText(r, r.Next(25)), new TextStyle { FontSize = r.Next(5) == 0 ? 4 + r.Next(60) : null, Bold = r.Next(2) == 0, Underline = r.Next(4) == 0, Superscript = r.Next(8) == 0 ? true : null, Subscript = r.Next(8) == 0 ? true : null });
                p.Alignment = (TextAlignment)r.Next(4);
                p.LeftIndent = r.Next(4) == 0 ? r.Next(700) : 0;
                p.RightIndent = r.Next(6) == 0 ? r.Next(400) : 0;
                p.FirstLineIndent = r.Next(5) == 0 ? r.Next(-100, 300) : 0;
                p.SpaceBefore = r.Next(5) == 0 ? r.Next(900) : r.Next(12);
                p.SpaceAfter = r.Next(5) == 0 ? r.Next(900) : r.Next(12);
                p.LineSpacing = 0.5 + r.NextDouble() * 2.5;
                if (r.Next(6) == 0) p.LineHeight = (r.Next(4) == 0 ? r.Next(-5, 400) : 1 + r.Next(30)) is > 0 and var fixedHeight ? fixedHeight : null;
                p.KeepWithNext = r.Next(3) == 0;
                p.WidowControl = r.Next(2) == 0;
                p.PageBreakBefore = depth == 0 && r.Next(12) == 0;
                if (r.Next(5) == 0) p.ListMarker = "•";
                if (r.Next(4) == 0) { p.TabStops.Add(new TabStop(r.Next(500), (TabAlignment)r.Next(3), (TabLeader)r.Next(2))); p.TabStops.Add(TabStop.RightEdge(TabLeader.Dots)); p.AddTab().AddText("x").AddTab().AddPageNumber(); }
                if (r.Next(8) == 0) p.AddText(" ").AddPageCount();
                break;
            case 3: c.AddHeading(RandomText(r, 1 + r.Next(6)), 1 + r.Next(4)); break;
            case 4: c.AddSpacer(r.Next(3) == 0 ? r.Next(2000) : r.Next(40)); break;
            case 5: c.AddImage(image, r.Next(3) == 0 ? 5 + r.Next(1500) : null, r.Next(2) == 0 ? "alt" : null).Alignment = (TextAlignment)r.Next(3); break;
            case 6:
                if (depth >= 2 || r.Next(2) == 0) { c.AddHorizontalLine(); break; }
                var frame = c.AddTextFrame(r.Next(-200, 700), r.Next(-200, 900), r.Next(3) == 0 ? null : r.Next(0, 600));
                frame.HorizontalReference = (FrameReference)r.Next(2); frame.VerticalReference = (FrameReference)r.Next(2);
                frame.Padding = r.Next(4) == 0 ? Math.Max(0, r.Next(-5, 400)) : r.Next(6);
                if (r.Next(2) == 0) frame.Background = PdfColor.FromGray(0.9);
                if (r.Next(2) == 0) frame.Border = new PdfPen(PdfColor.Black, 0.5);
                if (r.Next(3) == 0) frame.Height = r.Next(500);
                for (int k = r.Next(4); k > 0; k--) RandomBlock(frame.Content, r, depth + 1, image);
                break;
            case 7: case 8:
                if (depth >= 2) { c.AddParagraph("deep"); break; }
                var t = c.AddTable();
                t.AllowRowsToSplit = r.Next(2) != 0;
                t.CellPadding = r.Next(4) == 0 ? r.Next(40) : 3;
                if (r.Next(4) == 0) t.Border = null;
                int cols = 1 + r.Next(6);
                for (int k = 0; k < cols; k++) t.AddColumn(r.Next(3) == 0 ? 2 + r.Next(300) : null);
                if (r.Next(2) == 0) t.AddHeaderRow(Enumerable.Range(0, cols).Select(k => "H" + k).ToArray());
                if (r.Next(6) == 0) t.HeaderRowCount = r.Next(4);
                for (int rows = r.Next(30); rows > 0; rows--)
                {
                    var row = t.AddRow();
                    row.MinHeight = r.Next(8) == 0 ? r.Next(1200) : 0;
                    for (int k = r.Next(cols + 2); k > 0; k--)
                    {
                        var cell = row.AddCell("", 1 + (r.Next(4) == 0 ? r.Next(4) : 0), 1 + (r.Next(5) == 0 ? r.Next(5) : 0));
                        cell.VerticalAlignment = (VerticalAlignment)r.Next(3);
                        if (r.Next(6) == 0) cell.Borders = new Borders { Bottom = PdfPen.Black(), Left = r.Next(2) == 0 ? PdfPen.Black() : null };
                        for (int b = r.Next(4); b > 0; b--) RandomBlock(cell, r, depth + 1, image);
                    }
                }
                break;
            case 9: c.AddPageBreak(); break;
            case 10: c.AddTableOfContents(); break;
        }
    }

    /// <param name="r">Where the numbers come from. The same numbers are drawn whatever the last argument is.</param>
    /// <param name="image">The picture in the documents.</param>
    /// <param name="withoutRoom">Keeps headers and footers that leave no room for the text: see <see cref="LeaveOutFurnitureWithoutRoom"/>.</param>
    public static Document Create(Random r, PdfImage image, bool withoutRoom = false)
    {
        var doc = new Document { Tagged = r.Next(2) == 0, FontSize = 5 + r.Next(16) };
        for (int s = 1 + r.Next(2); s > 0; s--)
        {
            var section = doc.AddSection();
            section.PageSetup = new PageSetup
            {
                Size = new PageSize(60 + r.Next(700), 60 + r.Next(900)),
                Margins = new Margins(r.Next(6) == 0 ? r.Next(500) : r.Next(90)),
                Landscape = r.Next(4) == 0, HeaderDistance = r.Next(80), FooterDistance = r.Next(80),
            };
            if (r.Next(2) == 0) section.Header.AddParagraph(RandomText(r, 1 + r.Next(40)));
            if (r.Next(2) == 0) section.Footer.AddParagraph().AddText("Page ").AddPageNumber().AddText(" of ").AddPageCount();
            if (r.Next(10) == 0) for (int k = 0; k < 6; k++) section.Footer.AddParagraph(RandomText(r, 30));
            for (int b = 2 + r.Next(18); b > 0; b--) RandomBlock(section, r, 0, image);
        }
        LeaveOutCellsWithoutAColumn(doc);
        return withoutRoom ? doc : LeaveOutFurnitureWithoutRoom(doc);
    }

    /// <summary>
    /// Keeps rows of the tables with the next row (<see cref="TableRow.KeepWithNext"/>): in a table none, some, or all. It
    /// takes numbers of its own, so that a document made without it stays the same. Returns how many rows it kept.
    /// </summary>
    public static int KeepRows(Document doc, Random r)
    {
        int kept = 0;
        foreach (var section in doc.Sections) { In(section); In(section.Header); In(section.Footer); }
        return kept;

        void In(BlockContainer container)
        {
            foreach (var block in container.Blocks)
            {
                if (block is TextFrame frame) In(frame.Content);
                if (block is not Table table) continue;
                int often = r.Next(5); // of four rows
                foreach (var row in table.Rows)
                {
                    if (r.Next(4) < often) { row.KeepWithNext = true; kept++; }
                    foreach (var cell in row.Cells) In(cell);
                }
            }
        }
    }

    /// <summary>
    /// Gives about half of the tables a line beneath each row (<see cref="Table.RowBorder"/>), some of them with the grid
    /// and some without. It takes numbers of its own, as <see cref="KeepRows"/> does. Returns how many tables have it.
    /// </summary>
    public static int LinesBeneathRows(Document doc, Random r)
    {
        int tables = 0;
        foreach (var section in doc.Sections) { In(section); In(section.Header); In(section.Footer); }
        return tables;

        void In(BlockContainer container)
        {
            foreach (var block in container.Blocks)
            {
                if (block is TextFrame frame) In(frame.Content);
                if (block is not Table table) continue;
                if (r.Next(2) == 0) { table.RowBorder = new PdfPen(PdfColor.LightGray, 0.25 + r.Next(3)); tables++; }
                if (r.Next(2) == 0) table.Border = null;
                foreach (var row in table.Rows) foreach (var cell in row.Cells) In(cell);
            }
        }
    }

    /// <summary>Adds boxes side by side (<see cref="SideBySide"/>) to each section, with any content. It takes numbers of its own, as <see cref="KeepRows"/> does.</summary>
    public static void AddBoxes(Document doc, Random r, PdfImage image)
    {
        foreach (var section in doc.Sections)
        {
            var side = section.AddSideBySide();
            side.Gap = r.Next(30);
            for (int k = 1 + r.Next(4); k > 0; k--)
            {
                var box = side.AddBox(r.Next(3) == 0 ? 20 + r.Next(200) : null);
                box.Padding = r.Next(3) == 0 ? r.Next(40) : 0;
                if (r.Next(2) == 0) box.Border = new PdfPen(PdfColor.LightGray, 0.5);
                box.VerticalAlignment = (VerticalAlignment)r.Next(3);
                for (int n = r.Next(6); n > 0; n--) RandomBlock(box, r, 1, image);
            }
        }
        LeaveOutCellsWithoutAColumn(doc);
    }

    /// <summary>
    /// Adds blocks that stay together to each section (<see cref="BlockContainer.AddKeepTogether"/>), with any content, boxes side by side and others that stay
    /// together in a box, with marked and shortened text, beneath a page break that looks for room. It takes numbers of its own, as <see cref="KeepRows"/> does.
    /// </summary>
    public static void AddKeptBlocks(Document doc, Random r, PdfImage image)
    {
        foreach (var section in doc.Sections)
        {
            if (r.Next(2) == 0) section.AddPageBreak(unlessRoomFor: r.Next(500));
            var kept = section.AddKeepTogether();
            Fill(kept);
            var side = kept.AddSideBySide();
            for (int k = 1 + r.Next(3); k > 0; k--) Fill(r.Next(2) == 0 ? side.AddBox().AddKeepTogether() : side.AddBox());
            if (r.Next(3) == 0) Fill(kept);
        }

        void Fill(BlockContainer to)
        {
            var text = to.AddParagraph().AddText(RandomText(r, r.Next(30)), new TextStyle
            {
                Strikethrough = r.Next(2) == 0, Highlight = r.Next(2) == 0 ? PdfColor.LightGray : null, LetterSpacing = r.Next(3) == 0 ? r.Next(9) - 2 : null,
            });
            if (r.Next(2) == 0) text.MaxLines = 1 + r.Next(3);
            for (int n = r.Next(4); n > 0; n--) RandomBlock(to, r, 1, image);
            LeaveOutCellsWithoutAColumn(to);
        }
    }

    private static readonly string[] MarkdownParts =
    [
        "# ", "### ", "- ", "* ", "1. ", "7) ", "> ", ">", "    ", "  ", "\t", "\n", "\n", "\n\n", "\n\n", "```\n", "~~~\n", "---\n", "===\n", "**", "*", "_", "__", "`", "``", "[", "](", "](https://example.com/a)", "][a]", "]", ")", "![", "![logo](logo)", "\n\n![A picture](logo)\n\n",
        "[a]: https://example.com 'x'\n", "<https://example.com>", "<b>", "</b>", "<br>", "<div>\n", "<!-- ", "-->", "<a href='", "&amp;", "&#x202E;", "&#0;", "\\", "\\\n", "  \n", "|", "| a | b |\n|---|:-:|\n", "|---|\n", "| c |\n", "\r\n", "\r", "\0", "\u00AD", "\uD83D\uDE00", "\uD83D", "\uDE00", "\u0301", "\u05D0",
        "<p>", "</td><td>", "<name>", "</script>", "<script>", "~~", "- [ ] ", "- [x] ", "[Note]: ", "[a]: <", "|`a|b`|", "(javascript:alert(1))", "](file:///etc/passwd)", "a very long word" , "Wwwwwwwwwwwwwwwwwwwwwwwwwwwwwwwwwwwwwwwwwwwwwwwwwwwwwwwwwwwwwwwwwwwwwwwwwwwwwwwwww", "text ", "text ", "and more words ", "1", "a", " ",
    ];

    /// <summary>A text of signs that mean something in Markdown, in any order: some lines that are sound and many that are not.</summary>
    public static string Markdown(Random r)
    {
        var text = new StringBuilder();
        for (int parts = 1 + r.Next(80); parts > 0; parts--)
        {
            string part = MarkdownParts[r.Next(MarkdownParts.Length)];
            for (int times = r.Next(20) == 0 ? 1 + r.Next(40) : 1; times > 0; times--) text.Append(part);
        }
        return text.ToString();
    }

    /// <summary>The same, where each word is another one: "w0w", "w1w" and so on. A plain text has nothing that takes words out of the document.</summary>
    public static string MarkdownWithNumberedWords(Random r, bool plain, out int words)
    {
        string[] parts = plain ? [.. MarkdownParts.Where(part => !part.Contains("<!--") && !part.Contains("<a ") && !part.Contains("](") && !part.Contains("]:") && !part.Contains("cript"))] : MarkdownParts;
        var text = new StringBuilder();
        words = 0;
        for (int count = 1 + r.Next(80); count > 0; count--)
            if (r.Next(3) == 0) text.Append('w').Append(words++).Append(r.Next(2) == 0 ? "w " : "w"); else text.Append(parts[r.Next(parts.Length)]);
        return text.ToString();
    }

    /// <summary>Adds texts of <see cref="Markdown"/> to each section, wherever blocks can be: in the text, the header, a cell, a box, a frame and blocks that stay together. Returns the texts.</summary>
    public static List<string> AddMarkdown(Document doc, Random r, PdfImage image)
    {
        var texts = new List<string>();
        if (r.Next(3) == 0) doc.Styles.Add("Quote").LeftIndent = r.Next(100);
        if (r.Next(3) == 0) doc.Styles.Add("Code").FontSize = 7;
        foreach (var section in doc.Sections)
            for (int k = 1 + r.Next(4); k > 0; k--)
            {
                BlockContainer to = section;
                switch (r.Next(7))
                {
                    case 0: to = section.Header; break;
                    case 1:
                        var table = section.AddTable();
                        for (int c = 1 + r.Next(4); c > 0; c--) table.AddColumn(r.Next(3) == 0 ? 10 + r.Next(90) : null);
                        to = table.AddRow().AddCell();
                        break;
                    case 2: to = section.AddSideBySide().AddBox(r.Next(2) == 0 ? 60 + r.Next(200) : null); break;
                    case 3: to = section.AddTextFrame(r.Next(300), r.Next(300), r.Next(2) == 0 ? 80 + r.Next(200) : null).Content; break;
                    case 4: to = section.AddKeepTogether(); break;
                }
                texts.Add(Markdown(r));
                to.AddMarkdown(texts[^1], r.Next(8), r.Next(2) == 0 ? name => name == "logo" ? image : null : null);
            }
        return texts;
    }

    /// <summary>
    /// Adds text in columns to each section (<see cref="Section.AddColumns"/>), once or twice, with any content, kept blocks, footnotes, page numbers, and
    /// column breaks and page breaks in any place. It takes numbers of its own, as <see cref="KeepRows"/> does.
    /// </summary>
    public static void AddColumns(Document doc, Random r, PdfImage image)
    {
        foreach (var section in doc.Sections)
            for (int part = 1 + r.Next(2); part > 0; part--)
            {
                var columns = section.AddColumns(1 + r.Next(4));
                columns.Gap = r.Next(12);
                if (r.Next(3) == 0) columns.Line = PdfPen.Black(0.5);
                for (int n = r.Next(12); n > 0; n--)
                {
                    int what = r.Next(12);
                    if (what == 0) columns.AddColumnBreak();
                    else if (what == 1) columns.AddPageBreak();
                    else if (what == 2)
                    {
                        var kept = columns.AddKeepTogether();
                        RandomBlock(kept, r, 1, image);
                        LeaveOutCellsWithoutAColumn(kept);
                    }
                    else if (what == 3) columns.AddParagraph(RandomText(r, 1 + r.Next(40))).AddPageNumber().AddFootnote(RandomText(r, 1 + r.Next(30)));
                    else if (what == 4) columns.AddTableOfContents();
                    else RandomBlock(columns, r, 1, image);
                }
                LeaveOutCellsWithoutAColumn(columns);
                if (r.Next(2) == 0) RandomBlock(section, r, 1, image);
            }
        LeaveOutCellsWithoutAColumn(doc);
    }

    /// <summary>What a row of <see cref="AddObjectTables"/> is made from.</summary>
    internal sealed record Item(string Name, int Count, decimal? Price, DateOnly Date, string? Note);

    /// <summary>
    /// Adds tables made from objects (<see cref="Table{T}"/>) to the text, the header and the cells of a document, with
    /// groups, totals, empty lists and lines beneath rows; or, with <paramref name="byHand"/>, the same tables made cell by
    /// cell without anything of <see cref="Table{T}"/>. It takes numbers of its own, the same ones for both. Returns how
    /// many tables it added.
    /// </summary>
    public static int AddObjectTables(Document doc, Random r, bool byHand)
    {
        var culture = System.Globalization.CultureInfo.GetCultureInfo(new[] { "en-GB", "de-DE", "fr-CH", "ar-EG" }[r.Next(4)]);
        int tables = 0;
        foreach (var section in doc.Sections)
        {
            if (r.Next(3) == 0) ObjectTable(section.Header, 2);
            for (int k = 1 + r.Next(3); k > 0; k--) ObjectTable(section, 40);
            var outer = section.AddTable();
            outer.AddColumn();
            ObjectTable(outer.AddRow()[0], 8);
        }
        return tables;

        void ObjectTable(BlockContainer into, int most)
        {
            tables++;
            Table<Item>? typed = byHand ? null : into.AddTable<Item>(culture);
            Table table = typed ?? into.AddTable();
            var line = r.Next(2) == 0 ? new PdfPen(PdfColor.LightGray, 0.5) : null;
            if (r.Next(3) == 0 || line != null) table.Border = null;
            if (typed != null) typed.RowBorder = line;
            table.CellPadding = r.Next(5);
            double? width = r.Next(2) == 0 ? 40 + r.Next(60) : null;
            string[] headers = ["Name", "Count", "Price", "Date", "Note"];
            string numbers = r.Next(2) == 0 ? "N2" : "0.0";
            if (typed != null)
            {
                typed.AddColumn(headers[0], item => item.Name);
                typed.AddColumn(headers[1], item => item.Count, width: width);
                typed.AddColumn(headers[2], item => item.Price, numbers, width);
                typed.AddColumn(headers[3], item => item.Date, "d MMM yyyy", alignment: TextAlignment.Center);
                typed.AddColumn(headers[4], (cell, item) => { if (item.Note != null) cell.AddParagraph(item.Note); });
            }
            else
            {
                table.AddColumn();
                table.AddColumn(width, TextAlignment.Right);
                table.AddColumn(width, TextAlignment.Right);
                table.AddColumn(null, TextAlignment.Center);
                table.AddColumn();
                table.AddHeaderRow(headers);
            }
            for (int groups = r.Next(4); groups > 0; groups--)
            {
                Lined(typed != null ? typed.AddSpanningRow("Group " + groups) : Across("Group " + groups));
                var items = Enumerable.Range(0, r.Next(3) == 0 ? 0 : r.Next(most)).Select(i => new Item(RandomText(r, 1 + r.Next(5)), r.Next(100000), r.Next(4) == 0 ? null : r.Next(1000000) / 100m, new DateOnly(2027, 1 + r.Next(12), 1 + r.Next(28)), r.Next(2) == 0 ? "note" : null)).ToList();
                decimal sum = items.Sum(item => item.Price ?? 0);
                if (typed != null)
                {
                    typed.AddRows(items, "nothing");
                    typed.AddTotalRow("Total", sum, null, "x");
                    continue;
                }
                foreach (var item in items)
                {
                    var row = table.AddRow(item.Name, item.Count.ToString(culture), item.Price?.ToString(numbers, culture) ?? "", item.Date.ToString("d MMM yyyy", culture));
                    var note = row.AddCell();
                    if (item.Note != null) note.AddParagraph(item.Note);
                    Lined(row);
                }
                if (items.Count == 0) Lined(Across("nothing"));
                table.Rows[^1].KeepWithNext = true;
                var total = table.AddRow();
                total.AddCell("Total", columnSpan: 2).Alignment = TextAlignment.Left;
                total.AddCell(sum.ToString(numbers, culture));
                total.AddCell();
                total.AddCell("x");
                Lined(total);
            }

            TableRow Across(string text)
            {
                var row = table.AddRow();
                row.AddCell(text, columnSpan: 5).Alignment = TextAlignment.Left;
                return row;
            }

            void Lined(TableRow row)
            {
                if (byHand && line != null) foreach (var cell in row.Cells) cell.Borders = new Borders { Bottom = line };
            }
        }
    }

    /// <summary>
    /// Empties the header and the footer of each section where they leave no room for the text. The text then gets
    /// a third of the page (NUXPDF-117), and the large tables of these documents come to 50,000 pages and more, which
    /// take a minute each. LayoutTests keeps the headers in some documents that are shorter.
    /// </summary>
    public static Document LeaveOutFurnitureWithoutRoom(Document doc)
    {
        foreach (var section in doc.Sections)
        {
            var alone = new Document { FontSize = doc.FontSize, PageSetup = section.PageSetup ?? doc.PageSetup };
            var copy = alone.AddSection();
            foreach (var block in section.Header.Blocks) copy.Header.Blocks.Add(block);
            foreach (var block in section.Footer.Blocks) copy.Footer.Blocks.Add(block);
            alone.Render();
            if (alone.Warnings.All(w => w.Kind != LayoutWarningKind.HeaderOrFooterTooTall)) continue;
            section.Header.Blocks.Clear();
            section.Footer.Blocks.Clear();
        }
        return doc;
    }

    /// <summary>
    /// Removes the cells that a cell spanning rows from above leaves no column for. A document is refused with
    /// one that has content (NUXPDF-95); before, such cells were dropped. What they held goes on at the end of the
    /// cell before them, so that a test that changes the blocks of a document at random, in the order they come,
    /// draws for the same blocks as before and makes the documents it made before, with that text shown.
    /// </summary>
    public static Document LeaveOutCellsWithoutAColumn(Document doc)
    {
        foreach (var section in doc.Sections) foreach (var container in new[] { section, section.Header, section.Footer }) LeaveOutCellsWithoutAColumn(container);
        return doc;
    }

    private static void LeaveOutCellsWithoutAColumn(BlockContainer container)
    {
        foreach (var block in container.Blocks)
        {
            if (block is TextFrame frame) LeaveOutCellsWithoutAColumn(frame.Content);
            if (block is SideBySide side) foreach (var box in side.Boxes) LeaveOutCellsWithoutAColumn(box);
            if (block is not Table table) continue;
            LeaveOut(table);
            foreach (var row in table.Rows) foreach (var cell in row.Cells) LeaveOutCellsWithoutAColumn(cell);
        }
    }

    // The cells are placed on the grid as the layout places them: each in the first column that no cell from
    // above covers, as wide as its span or the columns free beside it; rows spanned end with the header rows.
    private static void LeaveOut(Table table)
    {
        int columns = table.Columns.Count;
        foreach (var row in table.Rows) columns = Math.Max(columns, row.Cells.Sum(cell => cell.ColumnSpan));
        int headerRows = Math.Clamp(table.HeaderRowCount, 0, table.Rows.Count);
        var covered = new int[columns];
        TableCell? last = null;
        for (int r = 0; r < table.Rows.Count; r++)
        {
            var coveredNow = (int[])covered.Clone();
            for (int k = 0; k < columns; k++) if (covered[k] > 0) covered[k]--;
            var cells = table.Rows[r].Cells;
            int col = 0;
            for (int c = 0; c < cells.Count; c++)
            {
                while (col < columns && coveredNow[col] > 0) col++;
                if (col >= columns)
                {
                    // Their blocks go on at the end of the cell before them, so that a test that walks the blocks
                    // of the document to change them at random meets the same blocks in the same order as before.
                    if (last != null) foreach (var block in cells.Skip(c).SelectMany(left => left.Blocks).ToList()) last.Add(block);
                    while (cells.Count > c) cells.RemoveAt(c);
                    break;
                }
                last = cells[c];
                int span = 1;
                while (col + span < columns && span < cells[c].ColumnSpan && coveredNow[col + span] == 0) span++;
                int rowSpan = Math.Clamp(cells[c].RowSpan, 1, (r < headerRows ? headerRows : table.Rows.Count) - r);
                if (rowSpan > 1) for (int k = col; k < col + span; k++) covered[k] = rowSpan - 1;
                col += span;
            }
        }
        // The table keeps as many columns as before, which the cells left out may have counted for.
        while (table.Columns.Count < columns) table.AddColumn();
    }
}
