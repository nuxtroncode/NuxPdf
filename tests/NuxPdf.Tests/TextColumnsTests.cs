using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>
/// Text in columns (NUXPDF-243). A page of these documents has room for 20 lines of 12 points, and is 300 points wide between its margins. Every line is a
/// label such as "K007", and a test says how many lines of each label are in each column of each page.
/// </summary>
public static class TextColumnsTests
{
    private const double LineHeight = 12, Left = 20, Width = 300, Top = 20, Bottom = Top + 20 * LineHeight;

    private static string Lines(string label, int count) => string.Join("\n", Enumerable.Range(1, count).Select(i => $"{label}{i:000}"));

    private static Document Doc(out Section section)
    {
        var doc = new Document { PageSetup = new PageSetup { Size = new PageSize(Width + 2 * Left, Bottom + 20), Margins = new Margins(20) } };
        (doc.Styles.Normal.LineHeight, doc.Styles.Normal.SpaceAfter) = (LineHeight, 0);
        for (int level = 1; level <= 6; level++) (doc.Styles.Heading(level).SpaceBefore, doc.Styles.Heading(level).SpaceAfter, doc.Styles.Heading(level).FontSize) = (0, 0, 11);
        section = doc.AddSection();
        return doc;
    }

    private static TextColumns Columns(Section to, int count)
    {
        var columns = to.AddColumns(count);
        columns.Gap = 0;
        return columns;
    }

    private static Paragraph Text(BlockContainer to, string label, int lines) => to.AddParagraph(Lines(label, lines));

    private static Table Rows(BlockContainer to, string label, int rows, int headers = 0)
    {
        var table = to.AddTable();
        (table.CellPadding, table.Border, table.SpaceBefore, table.SpaceAfter) = (0, null, 0, 0);
        table.AddColumn();
        for (int i = 1; i <= headers; i++) table.AddHeaderRow($"H{i:000}");
        for (int i = 1; i <= rows; i++) table.AddRow($"{label}{i:000}");
        return table;
    }

    /// <summary>How many lines of each label are in each column, as "A2; B9 / B9 | C1": columns are parted by a slash, pages by a bar.</summary>
    private static string Where(Document doc, int count) => Where(PageContent.OfAll(TestOutput.Record(doc.ToArray())), count);

    private static string Where(List<PageContent> pages, int count) => string.Join(" | ", pages.Select(page =>
    {
        var labels = page.Texts.Where(t => t.Shown.Length == 4 && char.IsLetter(t.Shown[0]) && char.IsDigit(t.Shown[1])).ToList();
        return string.Join(" / ", Enumerable.Range(0, count).Select(c => string.Join(" ", labels.Where(t => (int)((t.X - Left + 0.5) / (Width / count)) == c)
            .OrderBy(t => t.Y).GroupBy(t => t.Shown[0]).Select(g => $"{g.Key}{g.Count()}")))).TrimEnd(' ', '/');
    }));

    private static byte[] Bytes(Document doc)
    {
        var pdf = doc.Render();
        pdf.Reproducible = true;
        return pdf.ToArray();
    }

    // ---- filling the columns ----------------------------------------------------------------------------------

    [Theory]
    [InlineData(2, 10, "K5 / K5")]
    [InlineData(2, 40, "K20 / K20")]
    [InlineData(3, 9, "K3 / K3 / K3")]
    [InlineData(3, 60, "K20 / K20 / K20")]
    [InlineData(3, 66, "K20 / K20 / K20 | K2 / K2 / K2")]
    [InlineData(3, 7, "K3 / K3 / K1")]
    [InlineData(1, 25, "K20 | K5")]
    public static void TheColumnsAreFilledAndEndEquallyHigh(int count, int lines, string expected)
    {
        var doc = Doc(out var s);
        var columns = Columns(s, count);
        for (int i = 1; i <= lines; i++) columns.AddParagraph($"K{i:000}");
        Equal(expected, Where(doc, count));
        Empty(doc);
    }

    private static void Empty(Document doc) => Equal("", string.Join("; ", doc.Warnings.Select(warning => warning.Message)));

    [Fact]
    public static void TheTextAfterTheColumnsHasTheFullWidthBeneathThem()
    {
        var doc = Doc(out var s);
        s.AddParagraph("A001");
        for (int i = 0; i < 2; i++) for (int k = 1; k <= 1; k++) Text(Columns(s, 2), "K", 7).WidowControl = false;
        s.AddParagraph("B001");
        var lines = PageContent.OfAll(doc.ToArray())[0].Texts;
        double YOf(string label) => lines.Where(t => t.Shown == label).Max(t => t.Y);
        // One line, four, four, and the last.
        Equal("K8 / K6", Where(doc, 2).Replace("A1 ", "").Replace(" B1", ""));
        Near(9 * LineHeight, YOf("B001") - YOf("A001"));
    }

    [Fact]
    public static void TheTextOfAColumnIsAsWideAsTheColumn()
    {
        var doc = Doc(out var s);
        var columns = s.AddColumns(3);
        columns.Gap = 30;
        columns.Line = new PdfPen(PdfColor.Black, 0.75);
        for (int i = 0; i < 3; i++) columns.AddParagraph("wide").Alignment = TextAlignment.Right;
        var page = PageContent.OfAll(doc.ToArray())[0];
        Assert.Equal([100.0, 210, 320], page.Texts.Select(t => Math.Round(t.ShownRight, 2)));
        // The lines are in the middle of the gaps, as high as the text.
        var lines = page.Lines.Where(l => l.IsVertical).ToList();
        Assert.Equal([115.0, 225], lines.Select(l => Math.Round(l.X1, 2)));
        True(lines.TrueForAll(l => Math.Abs(l.Y1 - Top) < 0.01 && Math.Abs(l.Y2 - Top - LineHeight) < 0.01 && l.Width == 0.75), "the lines");
        Equal(18.0, new Document().AddSection().AddColumns(2).Gap);
    }

    [Fact]
    public static void NoLineStandsBesideAnEmptyColumn()
    {
        var doc = Doc(out var s);
        var columns = Columns(s, 3);
        columns.Line = PdfPen.Black(1);
        Text(columns, "K", 1);
        Equal(0, PageContent.OfAll(doc.ToArray())[0].Lines.Count);
    }

    // ---- breaks -----------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("K3 c L2", "K3 / L2")]
    [InlineData("c K3", " / K3")]                      // at the start: the first column stays empty
    [InlineData("K3 c", "K2 / K1")]                    // at the end it does nothing
    [InlineData("K3 c c L2", "K3 | L1 / L1")]          // two after one another leave a column empty
    [InlineData("K3 c L2 c M4", "K3 / L2 | M2 / M2")]       // after the last column the next page
    [InlineData("K25 c L2", "K20 / K5 | L1 / L1")]
    [InlineData("K4 p L4", "K2 / K2 | L2 / L2")]       // a page break: the columns before it are equally high
    [InlineData("K4 c p L4", "K2 / K2 | L2 / L2")]
    [InlineData("c", "")]
    [InlineData("", "")]
    public static void ABreakStartsTheNextColumn(string content, string expected)
    {
        var doc = Doc(out var s);
        var columns = Columns(s, 2);
        foreach (string word in content.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (word == "c") columns.AddColumnBreak();
            else if (word == "p") columns.AddPageBreak();
            else for (int i = 1; i <= int.Parse(word[1..]); i++) columns.AddParagraph($"{word[0]}{i:000}");
        }
        string where = Where(doc, 2);
        Equal(expected.Trim(), where.Trim());
        if (expected.StartsWith(' ')) True(where.StartsWith(' '), "the first column is empty");
    }

    [Fact]
    public static void WhatFollowsABreakAtTheEndStandsRightBeneath()
    {
        var doc = Doc(out var s);
        var columns = Columns(s, 2);
        Text(columns, "K", 3).WidowControl = false;
        columns.AddColumnBreak();
        s.AddParagraph("B001");
        Equal("K2 B1 / K1", Where(doc, 2));
    }

    [Fact]
    public static void APageBreakThatDependsOnTheRoomDoesNothingInColumns()
    {
        var doc = Doc(out var s);
        var columns = Columns(s, 2);
        Text(columns, "K", 2);
        columns.AddPageBreak(unlessRoomFor: 500);
        Text(columns, "L", 2);
        Equal("K2 / L2", Where(doc, 2));
    }

    // ---- what is not divided ----------------------------------------------------------------------------------

    [Fact]
    public static void AHeadingStaysWithItsTextFromColumnToColumn()
    {
        var doc = Doc(out var s);
        var columns = Columns(s, 2);
        for (int i = 1; i <= 19; i++) columns.AddParagraph($"K{i:000}");
        columns.AddHeading("H001");
        for (int i = 1; i <= 19; i++) columns.AddParagraph($"L{i:000}");
        Equal("K19 / H1 L19", Where(doc, 2));
    }

    [Fact]
    public static void BlocksThatStayTogetherAreInOneColumn()
    {
        var doc = Doc(out var s);
        var columns = Columns(s, 2);
        for (int i = 1; i <= 15; i++) columns.AddParagraph($"K{i:000}");
        var kept = columns.AddKeepTogether();
        for (int i = 1; i <= 8; i++) kept.AddParagraph($"L{i:000}");
        for (int i = 1; i <= 12; i++) columns.AddParagraph($"M{i:000}");
        Equal("K15 / L8 M12", Where(doc, 2));
        Empty(doc);
    }

    [Fact]
    public static void ATableGoesOnInTheNextColumnBeneathItsHeaderRow()
    {
        var doc = Doc(out var s);
        Rows(Columns(s, 2), "K", 50, headers: 1);
        Equal("H1 K19 / H1 K19 | H1 K6 / H1 K6", Where(doc, 2));
        // A header row is read once.
        (doc.Tagged, doc.Title) = (true, "Table");
        Equal(1, PageContent.OfAll(doc.ToArray()).Sum(page => page.Texts.Count(t => t.Shown == "H001" && t.Artifact is null)));
    }

    [Fact]
    public static void APictureIsMadeAsNarrowAsItsColumn()
    {
        var doc = Doc(out var s);
        var columns = Columns(s, 3);
        columns.AddImage(PdfImage.FromFile(Asset("logo.png")), 250);
        var image = Assert.Single(PageContent.OfAll(doc.ToArray())[0].Pictures);
        Near(100, image.Area.Width);
    }

    // ---- notes, headers, numbers ------------------------------------------------------------------------------

    [Fact]
    public static void AFootnoteStandsAtTheFootOfThePageOverTheFullWidth()
    {
        var doc = Doc(out var s);
        var columns = Columns(s, 2);
        for (int i = 1; i <= 38; i++)
        {
            var p = columns.AddParagraph($"K{i:000}");
            if (i == 30) p.AddFootnote("A note that is much too long for a column of this page, and has room in the full width of it.");
        }
        var pages = PageContent.OfAll(doc.ToArray());
        // The text makes room for the note.
        var note = pages[0].Texts.First(t => t.Value.Contains("A note"));
        True(note.X < Left + 20 && pages[0].Texts.Where(t => t.Shown.StartsWith('K')).All(t => t.Y < note.Y), "beneath all columns");
        True(pages[0].Texts.Where(t => t.Y >= note.Y - 0.1).Max(t => t.Right) > Left + Width / 2 + 20, "over the full width");
        Equal(2, pages.Count);
        Equal(38, pages.Sum(page => page.Texts.Count(t => t.Shown.StartsWith('K') && t.Shown.Length == 4)));
    }

    /// <summary>
    /// The page has room for so many lines and starts with some of the full width. In the columns are, by their first letter: p text, k text that is kept with the next
    /// and l the same in a border, h a heading, s space, c a column break, t three rows that are not divided. Then the number of lines, and those of its footnote.
    /// </summary>
    private static Document WithNotes(int room, int above, int count, string content)
    {
        var doc = Doc(out var s);
        doc.PageSetup = new PageSetup { Size = new PageSize(Width + 2 * Left, room * LineHeight + 40), Margins = new Margins(20) };
        if (above > 0) Text(s, "A", above).WidowControl = false;
        var columns = Columns(s, count);
        foreach (string word in content.Split(' '))
        {
            var (lines, note) = (word[1] - '0', word.Length > 3 ? word[3] - '0' : 0);
            Paragraph? p = null;
            if (word[0] == 'h') columns.AddHeading("H001", 2);
            else if (word[0] == 's') columns.AddSpacer(7 * lines);
            else if (word[0] == 'c') columns.AddColumnBreak();
            else if (word[0] == 't')
            {
                var table = Rows(columns, "T", 0);
                table.AllowRowsToSplit = false;
                for (int row = 0; row < 3; row++) table.AddRow(Lines("T", lines));
            }
            else p = Text(columns, "K", lines);
            if (p is null) continue;
            p.KeepWithNext = word[0] is 'k' or 'l';
            if (word[0] == 'l') (p.Borders, p.Padding) = (Borders.All(PdfPen.Black(0.5)), 2);
            if (note > 0) p.AddFootnote(Lines("N", note));
        }
        return doc;
    }

    [Theory]
    [InlineData(14, 8, 2, "s1 k5n1", "A8 | K5 N1")]              // space at the start: on the next page, as at full width
    [InlineData(14, 0, 2, "k3 k5n1 t5", "K8 T4 N1 / T11")]       // kept together and with its note higher than the page: divided, as at full width
    [InlineData(14, 0, 2, "h1 k1n9 k6 t5", "H1 K4 N9 | K3 T5 / T10")]                  // and the heading stays with its text
    [InlineData(10, 0, 2, "h1 k1n9 k3 t5", "H1 K4 T3 N1 / T7 | N8 | T3 / T2")]
    public static void AFootnoteStartsOnThePageOfItsMark(int room, int above, int count, string content, string expected)
    {
        var doc = WithNotes(room, above, count, content);
        Equal(expected, Where(doc, 2));
        Empty(doc);
    }

    [Fact]
    public static void AFootnoteInColumnsWithAnyContentStartsOnThePageOfItsMark()
    {
        for (int number = 0; number < 3000; number++)
        {
            var r = new Random(number);
            string content = string.Join(' ', Enumerable.Range(0, 3 + r.Next(18)).Select(_ => $"{"pppkklhsct"[r.Next(10)]}{1 + r.Next(5)}" + (r.Next(3) == 0 ? $"n{1 + r.Next(4)}" : "")));
            var (room, above, count) = (14 + r.Next(14), r.Next(4) == 0 ? r.Next(12) : 0, 2 + r.Next(2));
            var doc = WithNotes(room, above, count, content);
            doc.Render();
            var late = doc.Warnings.FirstOrDefault(warning => warning.Kind == LayoutWarningKind.FootnoteOnLaterPage);
            True(late is null, $"{number}: {room} lines, {above} above {count} columns, {content}: {late?.Message}");
        }
    }

    /// <summary>Without columns a page that the margins leave no height has one line, and with columns it has one in each.</summary>
    [Theory]
    [InlineData(100, 2, false)]
    [InlineData(100, 3, true)]
    [InlineData(100, 1, false)]
    [InlineData(80, 2, false)]     // less than nothing
    public static void WhereTheMarginsLeaveNoHeightThePagesGoOn(double height, int count, bool footnotes)
    {
        var doc = new Document { PageSetup = new PageSetup { Size = new PageSize(300, height), Margins = new Margins(50) } };
        var section = doc.AddSection();
        var c = section.AddColumns(count);
        for (int i = 0; i < 12; i++)
        {
            var p = c.AddParagraph($"A{i:00}q lorem ipsum dolor sit amet elit");
            if (footnotes && i % 5 == 0) p.AddFootnote($"N{i:00}");
        }
        Rows(c, "R", 5, headers: 1);
        c.AddColumnBreak();
        c.AddHeading("Z001");
        var pages = PageContent.OfAll(doc.ToArray());
        var texts = pages.SelectMany(page => page.Texts).ToList();
        foreach (string label in Enumerable.Range(0, 12).Select(i => $"A{i:00}q").Concat(Enumerable.Range(1, 5).Select(i => $"R{i:000}")).Append("H001").Append("Z001"))
            Equal(1, texts.Count(t => t.Value.Contains(label)), label);
        foreach (var page in pages) True(page.Texts.TrueForAll(t => t.Y < height), "the text is on the paper");
        Assert.InRange(pages.Count, 18 / count, 90);
    }

    [Fact]
    public static void TheColumnsTakeTheRoomThatHeadersOfTheirOwnLeave()
    {
        var doc = Doc(out var s);
        s.PageSetup.HeaderDistance = 20;
        for (int i = 0; i < 5; i++) s.FirstPageHeader.AddParagraph("top");
        s.Header.AddParagraph("top");
        var columns = Columns(s, 2);
        for (int i = 1; i <= 80; i++) columns.AddParagraph($"K{i:000}");
        var counts = PageContent.OfAll(doc.ToArray()).Select(page => page.Texts.Count(t => t.Shown.StartsWith('K'))).ToList();
        True(counts[0] < counts[1] && counts.Sum() == 80, string.Join(", ", counts));
    }

    [Fact]
    public static void APictureInColumnsHasRoomOnALaterPageWithATallerHeader()
    {
        var doc = Doc(out var s);
        s.PageSetup.HeaderDistance = 20;
        s.FirstPageHeader.AddParagraph();
        for (int i = 0; i < 9; i++) s.Header.AddParagraph("top");
        var columns = Columns(s, 2);
        for (int i = 1; i <= 60; i++) columns.AddParagraph($"K{i:000}");
        columns.AddQrCode("text", 145);
        var code = Assert.Single(doc.GetLayout().Boxes, box => box.Kind == "QrCodeBlock");
        True(code.PageNumber > 1 && code.Bounds.Bottom <= Bottom + 0.01, $"page {code.PageNumber}, down to {code.Bounds.Bottom}");
    }

    [Fact]
    public static void PageNumbersReferencesAndContentsNameThePageOfTheirColumn()
    {
        var doc = Doc(out var s);
        s.AddTableOfContents();
        var columns = Columns(s, 2);
        for (int i = 1; i <= 100; i++)
        {
            if (i is 30 or 60 or 95) columns.AddHeading($"H{i:000}");
            var p = columns.AddParagraph($"K{i:000}@").AddPageNumber();
            if (i == 10) p.AddText(">").AddPageReference("far");
            if (i == 90) p.Bookmark = "far";
        }
        var pages = PageContent.OfAll(doc.ToArray());
        string TextOf(PageContent page) => string.Concat(page.Texts.Select(t => t.Value + " "));
        int PageOf(string label) => pages.FindLastIndex(page => page.Texts.Exists(t => t.Value.StartsWith(label))) + 1;
        True(pages.Count > 2, "more than two pages");
        for (int p = 0; p < pages.Count; p++)
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(TextOf(pages[p]).Replace(" ", ""), @"K\d{3}@(\d)"))
                Equal(p + 1, int.Parse(m.Groups[1].Value), m.Value);
        True(TextOf(pages[0]).Replace(" ", "").Contains(">" + PageOf("K090")), "the reference");
        foreach (string heading in new[] { "H030", "H060", "H095" }) True(System.Text.RegularExpressions.Regex.IsMatch(TextOf(pages[0]).Replace(" ", ""), heading + @"\.+" + PageOf(heading)), heading);
    }

    [Fact]
    public static void AHeaderRowHasRoomForTheWidestOfItsPageNumbers()
    {
        // The row has room for "Page 9 end" on one line, and not for "Page 10 end".
        const double Wide = 59;
        var doc = Doc(out var s);
        s.FirstPageNumber = 9;
        var table = Rows(Columns(s, 2), "K", 50);
        table.Columns[0].Width = Wide;
        var header = table.AddHeaderRow();
        header.AddCell().AddParagraph("Page ").AddPageNumber().AddText(" end");
        var pages = PageContent.OfAll(doc.ToArray());
        Equal(2, pages.Count);
        for (int p = 0; p < 2; p++)
        {
            Equal($"Page {p + 9} end", string.Join(' ', string.Concat(pages[p].Texts.Where(t => !t.Value.StartsWith('K') && t.X < Left + Width / 2).OrderBy(t => t.Y).ThenBy(t => t.X).Select(t => t.Value + " ")).Split(' ', StringSplitOptions.RemoveEmptyEntries)));
            True(pages[p].Texts.TrueForAll(t => t.X >= Left + Width / 2 || t.ShownRight <= Left + Wide + 0.01), "in its column");
        }
    }

    [Fact]
    public static void SpaceAtTheTopOfAColumnDoesNotPartAHeadingFromItsText()
    {
        var doc = Doc(out var s);
        var columns = Columns(s, 2);
        Text(columns, "A", 1);
        columns.AddColumnBreak();
        // Room for the heading alone is left beneath it.
        columns.AddSpacer(11 * 20 + 5);
        columns.AddHeading("H001");
        Text(columns, "B", 2);
        Text(columns, "C", 1);
        Equal("A1 | H1 B2 / C1", Where(doc, 2));
    }

    [Fact]
    public static void AHeadingStaysWithItsTextWhereAFootnoteTakesTheRoom()
    {
        var doc = Doc(out var s);
        doc.PageSetup = new PageSetup { Size = new PageSize(Width + 2 * Left, 130), Margins = new Margins(20) };
        Text(s, "A", 3);
        var columns = Columns(s, 2);
        columns.AddHeading("H001");
        Text(columns, "B", 2).AddFootnote("N001\nN002\nN003\nN004\nN005\nN006");
        Text(columns, "C", 4);
        string where = Where(doc, 2);
        True(where.StartsWith("A3 | H1 B"), where);
    }

    // ---- what a review found nobody noticing -------------------------------------------------------------------

    [Theory]
    [InlineData(2, 1, 1)]
    [InlineData(3, 1, 1)]
    [InlineData(2, 2, 1)]
    [InlineData(3, 2, 1)]
    [InlineData(2, 1, 4)]
    [InlineData(3, 2, 7)]
    public static void EveryColumnWithRowsStartsWithTheHeaderRowsWhateverTheLengthOfTheTable(int count, int headers, int lines)
    {
        var faults = new List<string>();
        for (int rows = 1; rows <= (lines == 1 ? 130 : 40); rows++)
        {
            var doc = Doc(out var s);
            var table = Rows(Columns(s, count), "K", 0, headers);
            for (int i = 1; i <= rows; i++) table.AddRow(string.Join("\n", Enumerable.Range(1, lines).Select(_ => $"K{i:000}")));
            string where = Where(PageContent.OfAll(doc.ToArray()), count);
            foreach (string column in where.Split(['/', '|'], StringSplitOptions.TrimEntries))
                if (column.Length > 0 && !column.StartsWith($"H{headers} K")) faults.Add($"{rows} rows: {where}");
            if (doc.Warnings.Count > 0) faults.Add($"{rows} rows: {doc.Warnings[0].Message}");
        }
        True(faults.Count == 0, string.Join("\n", faults.Take(5)));
    }

    [Fact]
    public static void JoinedRowsThatHaveNoRoomBeneathTheHeaderRowsAreDividedAsAtFullWidth()
    {
        // 19 lines, and 18 have room.
        static string Made(bool inColumns)
        {
            var doc = Doc(out var s);
            var table = Rows(inColumns ? Columns(s, 1) : s, "K", 0, headers: 2);
            table.AddColumn();
            Text(s, "Z", 1);
            var row = table.AddRow();
            var cell = row.AddCell();
            cell.RowSpan = 2;
            Text(cell, "L", 3);
            Text(row.AddCell(), "K", 10);
            Text(table.AddRow().AddCell(), "M", 9);
            string where = Where(doc, 1);
            Empty(doc);
            return where;
        }
        string full = Made(false);
        Equal(2, full.Split('H').Length - 1);
        Equal(full, Made(true));
    }

    [Fact]
    public static void HeaderRowsThatLeaveARowNoRoomAreNotRepeated()
    {
        var doc = Doc(out var s);
        var table = Rows(Columns(s, 2), "K", 0, headers: 12);
        for (int i = 1; i <= 4; i++) table.AddRow($"K{i:000}").Height = 12 * LineHeight;
        Equal("H12 / K1 | K1 / K1 | K1", Where(doc, 2));
    }

    [Theory]
    [InlineData(60, 60, "columns")]     // K20 / K20 | K20: taller than a column
    [InlineData(30, 30, "columns")]     // both parts on one page
    [InlineData(20, 0, "")]
    public static void BlocksThatNoColumnHasRoomForAreDividedWithAWarning(int lines, int left, string between)
    {
        var doc = Doc(out var s);
        s.AddParagraph("A001").KeepWithNext = false;
        s.AddPageBreak();
        var kept = Columns(s, 2).AddKeepTogether();
        for (int i = 1; i <= lines; i++) kept.AddParagraph($"K{i:000}");
        doc.Render();
        if (left == 0) { Empty(doc); return; }
        var warning = Assert.Single(doc.Warnings);
        Equal((LayoutWarningKind.KeepTogetherDivided, 2), (warning.Kind, warning.PageNumber));
        Assert.Same(kept, warning.Source);
        Assert.StartsWith($"The blocks that were to stay together, which begin \"K001\", and start on page 2 were divided between {between}: no column has room for all of them", warning.Message);
    }

    [Fact]
    public static void BlocksBeneathTheColumnsAreDividedBetweenPages()
    {
        var doc = Doc(out var s);
        Text(Columns(s, 2), "K", 4);
        var kept = s.AddKeepTogether();
        for (int i = 1; i <= 30; i++) kept.AddParagraph($"L{i:000}");
        doc.Render();
        Assert.Contains("were divided between pages: no page has room", Assert.Single(doc.Warnings).Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void AWordThatIsWiderThanItsColumnGivesAWarning(bool list)
    {
        var doc = Doc(out var s);
        s.AddParagraph("A001");
        var columns = s.AddColumns(20);
        columns.Gap = 9;
        for (int i = 0; i < 3; i++) if (list) columns.AddBullet("greenhouse"); else columns.AddParagraph("greenhouse");
        doc.Render();
        var warning = Assert.Single(doc.Warnings);
        Equal((LayoutWarningKind.ColumnTooNarrow, 1), (warning.Kind, warning.PageNumber));
        Assert.Same(columns, warning.Source);
        Assert.StartsWith("\"greenhouse\" in text in columns on page 1, the text that begins \"greenhouse\", is wider than its column, so it was cut in two after \"", warning.Message);
        Assert.Contains("The columns are 6.45 points wide; ", warning.Message);
        // The width it names is enough.
        double enough = double.Parse(System.Text.RegularExpressions.Regex.Match(warning.Message, @"wide; ([\d.]+) points").Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        foreach (var (width, warnings) in new[] { (enough, 0), (enough - 0.05, 1) })
        {
            doc = Doc(out s);
            columns = s.AddColumns(2);
            columns.Gap = Width - 2 * width;
            if (list) columns.AddBullet("greenhouse"); else columns.AddParagraph("greenhouse");
            doc.Render();
            Equal(warnings, doc.Warnings.Count);
        }
    }

    [Fact]
    public static void AWordInABorderGivesTheWarningTooAndOneColumnGivesNone()
    {
        foreach (int count in new[] { 1, 2 })
        {
            var doc = Doc(out var s);
            var p = s.AddColumns(count).AddParagraph(new string('m', 50));
            (p.Borders, p.Padding) = (Borders.All(PdfPen.Black(1)), 2);
            doc.Render();
            Equal(count - 1, doc.Warnings.Count(warning => warning.Kind == LayoutWarningKind.ColumnTooNarrow));
        }
    }

    [Fact]
    public static void TheLineBetweenTheColumnsIsDecoration()
    {
        var doc = Doc(out var s);
        (doc.Tagged, doc.Title) = (true, "Line");
        var columns = Columns(s, 2);
        columns.Line = PdfPen.Black(1);
        Text(columns, "K", 6);
        var page = PageContent.OfAll(doc.ToArray())[0];
        Assert.NotNull(Assert.Single(page.Lines).Artifact);
        True(page.Texts.TrueForAll(t => t.Artifact is null), "the text is content");
    }

    [Fact]
    public static void TheSpaceAboveAndBeneathTheColumnsIsThatOfTheirText()
    {
        static List<double> Made(bool inColumns, int before)
        {
            var doc = Doc(out var s);
            for (int i = 0; i < before; i++) s.AddParagraph("A001");
            BlockContainer to = inColumns ? Columns(s, 1) : s;
            (to.AddParagraph("K001").SpaceBefore, to.AddParagraph("L001").SpaceAfter) = (30, 50);
            s.AddParagraph("B001");
            return PageContent.OfAll(doc.ToArray()).SelectMany((page, p) => page.Texts.Select(t => Math.Round(1000 * p + t.Y, 2))).ToList();
        }
        // In the middle of a page, at the top of one, and where the space beneath the text has no room at the foot.
        foreach (int before in new[] { 3, 0, 13, 14, 15, 16, 17, 20 }) Assert.Equal(Made(false, before), Made(true, before));
    }

    [Fact]
    public static void WhatHasRoomOnALaterPageOnlyIsNotDividedOnTheFirst()
    {
        var doc = Doc(out var s);
        s.PageSetup.HeaderDistance = 20;
        for (int i = 0; i < 10; i++) s.FirstPageHeader.AddParagraph("top");
        s.Header.AddParagraph();
        var columns = Columns(s, 2);
        Text(columns, "K", 3);
        Rows(columns, "L", 1).Rows[0].Height = 15 * LineHeight;
        Equal("K3 | L1", Where(doc, 2));
        Empty(doc);
    }

    [Fact]
    public static void ARowThatRunsOverTheFootOfThePageGivesTheWarningItGivesAtFullWidth()
    {
        static List<string> Made(bool inColumns, int kind)
        {
            var doc = Doc(out var s);
            var table = (inColumns ? Columns(s, 1) : (BlockContainer)s).AddTable();
            table.AddColumn();
            table.AddColumn();
            if (kind == 0) table.AddRow("K001", "").Height = 400;
            else if (kind == 1)
            {
                var inner = Rows(table.AddRow().AddCell(), "K", 1);
                inner.Rows[0].Height = 400;
            }
            else
            {
                var row = table.AddRow();
                var cell = row.AddCell();
                cell.RowSpan = 2;
                cell.AddParagraph("L001");
                row.AddCell().AddParagraph("M001");
                row = table.AddRow();
                var text = row.AddCell().AddParagraph("N001");
                if (kind == 2) row.Height = 400; else text.LineHeight = 300;
            }
            doc.Render();
            return doc.Warnings.Select(warning => warning.Kind + warning.Message).ToList();
        }
        for (int kind = 0; kind < 4; kind++)
        {
            var expected = Made(false, kind);
            True(expected.Count > 0, $"no warning for kind {kind}");
            Assert.Equal(expected.Select(message => message.Replace("the text of a section", "text in columns")), Made(true, kind));
        }
    }

    [Fact]
    public static void ATableThatGoesOnInAColumnHasItsTopEdgeThere()
    {
        var doc = Doc(out var s);
        var table = Rows(Columns(s, 2), "K", 30);
        (table.Border, table.RowBorder) = (PdfPen.Black(2), PdfPen.Black(0.5));
        var page = PageContent.OfAll(doc.ToArray())[0];
        int At(double x) => page.Lines.Count(line => line.IsHorizontal && line.Width == 2 && Math.Abs(line.Y1 - Top) < 1.1 && Math.Abs(line.X1 - x) < 1.1);
        True(At(Left) > 0, "the first column");
        Equal(At(Left), At(Left + Width / 2));
    }

    [Fact]
    public static void AFormFieldHasTheSpaceOfTheTextInColumnsAndThatOfACellInATable()
    {
        static double Between(Func<Section, BlockContainer> place)
        {
            var doc = Doc(out var s);
            var to = place(s);
            to.AddCheckBox("a", "K001");
            to.AddParagraph("L001");
            var texts = PageContent.OfAll(doc.ToArray())[0].Texts;
            return Math.Round(texts.First(t => t.Shown.Contains("L001")).Y - texts.First(t => t.Shown.Contains("K001")).Y, 2);
        }
        static BlockContainer Cell(BlockContainer to)
        {
            var table = to.AddTable();
            table.AddColumn();
            return table.AddRow().AddCell();
        }
        Assert.NotEqual(Between(s => s), Between(Cell));
        Equal(Between(s => s), Between(s => Columns(s, 1)));
        Equal(Between(Cell), Between(s => Cell(Columns(s, 1))));
    }

    [Fact]
    public static void TheWarningAboutATextFrameSaysThatItIsInColumns()
    {
        var doc = Doc(out var s);
        var frame = Columns(s, 2).AddTextFrame(100, 10);
        frame.Height = 10;
        Text(frame.Content, "K", 4);
        doc.Render();
        Assert.StartsWith("A text frame in text in columns on page 1, the frame that begins \"K001", Assert.Single(doc.Warnings).Message);
    }

    [Fact]
    public static void BlankContentInColumnsIsWrittenToRtfAsWithoutThem()
    {
        // Whether a page or a section has begun decides what is written for a page break, a table and space that fills the page.
        static string Made(int number, bool inColumns)
        {
            var (doc, r) = (Doc(out var s), new Random(number));
            for (int section = 0; section < 2; section++)
            {
                if (section > 0) s = doc.AddSection();
                for (int part = 0; part < 3; part++)
                {
                    BlockContainer to = part == 1 && inColumns ? Columns(s, 2) : s;
                    for (int b = r.Next(4); b > 0; b--)
                        switch (r.Next(9))
                        {
                            case 0: to.AddParagraph(); break;
                            case 1: to.AddParagraph("K001"); break;
                            case 2: to.AddPageBreak(); break;
                            case 3: to.AddSpacer(5); break;
                            case 4: to.AddSpacer(Bottom); break;
                            case 5: to.AddTable(); break;
                            case 6: Rows(to, "L", 1); break;
                            case 7: to.AddHorizontalLine(); break;
                            case 8: if (to is TextColumns columns) columns.AddColumnBreak(); break;
                        }
                }
            }
            return doc.ToRtf();
        }
        for (int number = 0; number < 1000; number++) True(Made(number, false) == Made(number, true), $"document {number}");
    }

    [Fact]
    public static void SpaceBeneathColumnsIsNotKeptWithAHeadingAboveThemInRtf()
    {
        static string Made(bool inColumns)
        {
            var doc = Doc(out var s);
            s.AddHeading("A001");
            (inColumns ? Columns(s, 2) : (BlockContainer)s).AddParagraph("K001");
            s.AddSpacer(5);
            return doc.ToRtf();
        }
        Equal(Made(false), Made(true));
    }

    [Fact]
    public static void TheLayoutReportNamesARowOffThePaperOnceAndLeavesOutRepeatedHeaderRows()
    {
        var doc = Doc(out var s);
        var table = Rows(Columns(s, 2), "K", 30, headers: 1);
        var report = doc.GetLayout();
        // The rows of the second column begin beneath the header row that stands there once more.
        var boxes = report.Boxes.Where(box => box.Kind == "Table").ToList();
        Equal(2, boxes.Count);
        Near(Top, boxes[0].Bounds.Y);
        Near(Top + LineHeight, boxes[1].Bounds.Y);
        Empty(doc);

        doc = Doc(out s);
        Rows(Columns(s, 2), "K", 1).Rows[0].Height = 400;
        string text = doc.GetLayout().ToString();
        Assert.Equal(2, text.Split("are off the bottom edge of the paper").Length);
        True(text.IndexOf("are off the bottom", StringComparison.Ordinal) > text.IndexOf(" Table", StringComparison.Ordinal), text);
    }

    // ---- what is refused --------------------------------------------------------------------------------------

    private static void Says(string message, Action action)
    {
        var e = Assert.ThrowsAny<Exception>(action);
        Assert.StartsWith(message, e.Message);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(21)]
    public static void TheNumberOfColumnsIsFrom1To20(int count)
    {
        var s = new Document().AddSection();
        Assert.Throws<ArgumentOutOfRangeException>(() => s.AddColumns(count));
        Says("The text of a section can have from 1 to 20 columns.", () => s.AddColumns(count));
        s.AddColumns(20);
    }

    [Fact]
    public static void ColumnsWithoutRoomAreRefused()
    {
        var doc = Doc(out var s);
        var columns = s.AddColumns(4);
        Says("The gap between two columns is -1, and it has to be a number from 0 to 2147483647.", () => columns.Gap = -1);
        columns.Gap = 200;
        columns.AddParagraph("text");
        Says("4 columns with a gap of 200 points have no room beside each other: the text of the section is 300 points wide. Use fewer columns or a smaller Gap.", () => doc.Render());
    }

    [Theory]
    [InlineData("cell")]
    [InlineData("box")]
    [InlineData("frame")]
    [InlineData("header")]
    [InlineData("kept")]
    [InlineData("columns")]
    public static void ColumnsAreInTheTextOfASectionOnly(string place)
    {
        var doc = Doc(out var s);
        Text(s.AddColumns(2), "K", 3);
        var moved = s.Blocks[0];
        s.Blocks.RemoveAt(0);
        BlockContainer to = place switch
        {
            "cell" => s.AddTable().AddRow().AddCell(),
            "box" => s.AddSideBySide().AddBox(),
            "frame" => s.AddTextFrame(100, 100).Content,
            "header" => s.Header,
            "kept" => s.AddKeepTogether(),
            _ => s.AddColumns(2),
        };
        if (place == "cell") s.Blocks.OfType<Table>().First().AddColumn();
        to.Blocks.Add(moved);
        Says("Text in columns was put into something else than the text of a section. Make it with Section.AddColumns, and not in a table", () => doc.Render());
        Says("Text in columns was put into something else than the text of a section.", () => doc.ToRtf());
    }

    [Fact]
    public static void SumsCarriedForwardAreRefusedInColumns()
    {
        var doc = Doc(out var s);
        var table = s.AddColumns(2).AddTable();
        table.AddColumn();
        table.AddColumn();
        table.AddCarriedForwardRow("carried", "");
        table.AddRow("a", "1");
        True(Assert.Throws<InvalidOperationException>(() => doc.Render()).Message.Contains("text in columns"), "says where the table is");
    }

    // ---- the layout report, tags, RTF, threads ----------------------------------------------------------------

    [Fact]
    public static void TheLayoutReportSaysWhatIsInEachColumn()
    {
        var doc = Doc(out var s);
        var columns = Columns(s, 2);
        for (int i = 1; i <= 42; i++) columns.AddParagraph($"K{i:000}");
        string text = doc.GetLayout().ToString();
        Assert.Contains("20 20 300 240 TextColumns, 2 columns of 150, goes on to page 2", text);
        Assert.Contains("  170 20 26 12 Paragraph \"K021\"", text);
        Assert.Contains("20 20 300 12 TextColumns, 2 columns of 150, from page 1", text);
    }

    [Fact]
    public static void TheTagsReadDownOneColumnAndThenTheNext()
    {
        var doc = Doc(out var s);
        (doc.Title, doc.Language, doc.PdfUA) = ("Columns", "en", PdfUALevel.UA1);
        s.AddHeading("A001");
        var columns = s.AddColumns(3);
        for (int i = 1; i <= 100; i++) columns.AddParagraph($"K{i:000}");
        s.AddParagraph("Z001");
        var pages = PageContent.OfAll(doc.ToArray());
        string[] expected = ["A001", .. Enumerable.Range(1, 100).Select(i => $"K{i:000}"), "Z001"];
        Assert.Equal(expected, pages.SelectMany(page => page.Texts.Where(t => t.Mcid != null).OrderBy(t => t.Mcid)).Select(t => t.Shown));
    }

    [Fact]
    public static void RtfHasTheTextInOneColumn()
    {
        Document Made(bool inColumns)
        {
            var doc = Doc(out var s);
            s.AddHeading("A001");
            BlockContainer to = inColumns ? s.AddColumns(3) : s;
            to.AddParagraph("K001").AddFootnote("N001");
            to.AddImage(PdfImage.FromFile(Asset("logo.png")), 40);
            if (to is TextColumns columns) columns.AddColumnBreak();
            Rows(to, "L", 3, headers: 1);
            to.AddPageBreak();
            to.AddBullet("I001");
            s.AddParagraph("Z001");
            return doc;
        }
        string rtf = Made(true).ToRtf();
        Assert.DoesNotContain(@"\cols", rtf);
        Equal(Made(false).ToRtf(), rtf);
    }

    [Fact]
    public static void ManyThreadsGetTheSameFile()
    {
        static byte[] Made()
        {
            var doc = Doc(out var s);
            var columns = s.AddColumns(3);
            for (int i = 1; i <= 150; i++) columns.AddParagraph($"K{i:000} ").AddPageNumber();
            Rows(columns, "L", 80, headers: 1);
            return Bytes(doc);
        }
        byte[] expected = Made();
        Parallel.For(0, 24, new ParallelOptions { MaxDegreeOfParallelism = 3 }, _ => Assert.Equal(expected, Made()));
    }

    [Fact]
    public static void ADocumentIsLaidOutAgainAfterItWasChanged()
    {
        var doc = Doc(out var s);
        var columns = Columns(s, 2);
        for (int i = 1; i <= 10; i++) columns.AddParagraph($"K{i:000}");
        byte[] first = Bytes(doc);
        Assert.Equal(first, Bytes(doc));
        for (int i = 1; i <= 34; i++) columns.AddParagraph($"L{i:000}");
        Equal("K10 L10 / L20 | L2 / L2", Where(doc, 2));
    }

    [Fact]
    public static void RandomContentInColumnsCanBeLaidOut()
    {
        var image = PdfImage.FromFile(Asset("logo.png"));
        for (int i = 0; i < 24; i++)
        {
            var doc = new Document { Tagged = i % 2 == 0 };
            for (int k = 0; k < 3; k++) doc.AddSection();
            RandomDocuments.AddColumns(doc, new Random(i), image);
            byte[] file = doc.ToArray();
            if (i % 5 == 0) TestOutput.Record(file);
            Assert.NotEmpty(doc.ToRtf());
            Assert.NotEmpty(doc.GetLayout().Boxes);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void TheTimeGrowsWithTheLengthOfTheText(bool breakAtTheEnd)
    {
        double Seconds(int paragraphs)
        {
            var doc = new Document { Tagged = false };
            var columns = doc.AddSection().AddColumns(3);
            for (int i = 0; i < paragraphs; i++) columns.AddParagraph("A line of text in a column that is long enough to be two or three lines.");
            if (breakAtTheEnd)
            {
                columns.AddColumnBreak();
                columns.AddParagraph("The end");
            }
            var watch = System.Diagnostics.Stopwatch.StartNew();
            doc.Render();
            return watch.Elapsed.TotalSeconds;
        }
        Seconds(500);
        double few = Seconds(4000), many = Seconds(16_000);
        InTime(many < 9 * few + 0.5, $"16,000 took {many:F2} s and 4,000 {few:F2} s");
    }
}
