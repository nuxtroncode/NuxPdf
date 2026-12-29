namespace NuxPdf.Layout;

/// <summary>
/// Refuses content that is inside itself, and content nested so deep that laying it out could use up the stack,
/// which ends the process and cannot be caught. The lists of blocks, rows and cells can be changed by anyone
/// at any time, so this is looked at when the document is laid out and not when something is added.
/// </summary>
internal static class ContentNesting
{
    /// <summary>
    /// How many tables and text frames may be in one another. On a thread with 1 MB of stack, laying out ends the
    /// process at about 300 tables, and at about 200 with a debug build (measured for NUXPDF-117).
    /// </summary>
    internal const int MaxDepth = 100;

    /// <summary>What a message calls the two rows that can show a carried value, and have no footnotes.</summary>
    private const string Forward = "a carried forward row", Brought = "a brought forward row";

    /// <returns>Whether the text has footnotes.</returns>
    /// <exception cref="InvalidOperationException">Something holds itself, or is nested too deep, or something in a list is null, or a footnote, a carried value or a carried forward row is where none can be.</exception>
    public static bool Check(Document document)
    {
        bool notes = false;
        for (int i = 0; i < document.SectionList.Count; i++)
        {
            if (document.SectionList[i] is not { } section) throw Missing("Section", i, $"the document");
            if (TooDeep(section.Header.BlockList, 0, "a header", ref notes)) throw Refusal(section.Header, "header", i + 1);
            foreach (var own in section.OwnHeaders) if (TooDeep(own.BlockList, 0, "a header", ref notes)) throw Refusal(own, "header", i + 1);
            if (TooDeep(section.BlockList, 0, null, ref notes)) throw Refusal(section, "text", i + 1);
            if (TooDeep(section.Footer.BlockList, 0, "a footer", ref notes)) throw Refusal(section.Footer, "footer", i + 1);
            foreach (var own in section.OwnFooters) if (TooDeep(own.BlockList, 0, "a footer", ref notes)) throw Refusal(own, "footer", i + 1);
        }
        return notes;
    }

    // What holds itself is without end, so it is always too deep. In: what the blocks are in, where that can have no footnotes.
    private static bool TooDeep(List<Block> blocks, int depth, string? noNotesIn, ref bool notes, string inside = "a cell of another table")
    {
        for (int i = 0; i < blocks.Count; i++)
        {
            var block = blocks[i] ?? throw Missing("Block", i, $"a section, a cell, a text frame, a header or a footer");
            if (block is Table table)
            {
                if (depth == MaxDepth) return true;
                for (int c = 0; c < table.ColumnList.Count; c++)
                    if (table.ColumnList[c] is null) throw Missing("Column", c, $"a table");
                for (int r = 0; r < table.RowList.Count; r++)
                {
                    var cells = (table.RowList[r] ?? throw Missing("Row", r, $"a table")).CellList;
                    for (int c = 0; c < cells.Count; c++)
                        if (TooDeep((cells[c] ?? throw Missing("Cell", c, $"row {r + 1} of a table")).BlockList, depth + 1, noNotesIn, ref notes)) return true;
                }
                if (table.CarriedForwardRow is null && table.BroughtForwardRow is null) continue;
                if (depth > 0 || noNotesIn != null) throw NotDivided(table, noNotesIn ?? inside);
                foreach (var (row, name) in new[] { (table.CarriedForwardRow, Forward), (table.BroughtForwardRow, Brought) })
                    for (int c = 0; c < (row?.CellList.Count ?? 0); c++)
                    {
                        var cell = row!.CellList[c] ?? throw Missing("Cell", c, $"{name}");
                        if (cell.RowSpan > 1) throw new InvalidOperationException(FormattableString.Invariant($"Cell {c + 1} of {name} spans {cell.RowSpan} rows. That row stands alone at the end or the start of a page, so its cells can span columns only."));
                        if (TooDeep(cell.BlockList, depth + 1, name, ref notes)) return true;
                    }
            }
            else if (block is SideBySide side)
            {
                if (depth == MaxDepth) return true;
                if (side.BoxList.Exists(static box => box is { Background: null, BackgroundEnd: not null })) throw NoStart("box");
                for (int b = 0; b < side.BoxList.Count; b++)
                    if (TooDeep((side.BoxList[b] ?? throw Missing("Box", b, $"a row of boxes")).BlockList, depth + 1, noNotesIn, ref notes, LayoutEngine.InBox)) return true;
            }
            else if (block is Paragraph paragraph)
            {
                CheckTabStops(paragraph);
                if (paragraph.HasCarriedValue && noNotesIn is not (Forward or Brought)) throw NotCarried(paragraph);
                if (!paragraph.HasFootnote) continue;
                if (noNotesIn != null) throw Misplaced(paragraph, noNotesIn);
                notes = true;
                foreach (var inline in paragraph.Inlines)
                {
                    if (inline.Target is not Footnote note) continue;
                    CheckTabStops(note.Text);
                    if (note.Text.HasCarriedValue) throw NotCarried(note.Text);
                    if (note.Text.HasFootnote) throw Misplaced(note.Text, "another footnote");
                }
            }
            else if (block is KeptBlocks kept)
            {
                if (kept.Content.BlockList.Find(static one => one is Table { CarriedForwardRow: not null } or Table { BroughtForwardRow: not null }) is Table carries)
                    throw NotDivided(carries, "blocks that are kept together");
                if (depth == MaxDepth || TooDeep(kept.Content.BlockList, depth + 1, noNotesIn, ref notes, inside)) return true;
            }
            else if (block is ColumnsBlock columns)
            {
                if (depth > 0 || noNotesIn != null)
                    throw new InvalidOperationException($"Text in columns was put into something else than the text of a section. Make it with {nameof(Section)}.{nameof(Section.AddColumns)}, and not in a table, a box, a frame, a header, blocks that are kept together or other columns.");
                if (TooDeep(columns.Content.BlockList, depth + 1, noNotesIn, ref notes, LayoutEngine.InColumns)) return true;
            }
            else if (block is TextFrame { Background: null, BackgroundEnd: not null }) throw NoStart("text frame");
            else if (block is TextFrame frame && (depth == MaxDepth || TooDeep(frame.Content.BlockList, depth + 1, noNotesIn ?? "a text frame", ref notes))) return true;
        }
        return false;
    }

    private static InvalidOperationException NoStart(string what) =>
        new($"A {what} has a {nameof(Box.BackgroundEnd)} and no {nameof(Box.Background)}. Set {nameof(Box.Background)} to the color at the left edge.");

    private static void CheckTabStops(Paragraph paragraph)
    {
        for (int t = 0; t < paragraph.TabStopList.Count; t++)
            if (paragraph.TabStopList[t] is null) throw Missing("Tab stop", t, $"a paragraph");
    }

    private static InvalidOperationException Misplaced(Paragraph paragraph, string place) =>
        new(PdfWarningLog.Say($"The paragraph{(paragraph.PlainText is { Length: > 0 } text ? $" that begins \"{PdfForm.Cut(text)}\"" : "")} has a footnote and is in {place}. Footnotes can be in the text of a section and in the cells of its tables. Put the text of the note in the paragraph, or the paragraph in the text."));

    private static InvalidOperationException NotCarried(Paragraph paragraph) =>
        new(PdfWarningLog.Say($"The paragraph{(paragraph.PlainText is { Length: > 0 } text ? $" that begins \"{PdfForm.Cut(text)}\"" : "")} has a carried value and is in neither of the two rows that can show one. Call {nameof(Paragraph.AddCarriedValue)} on a paragraph in a cell of the row that {nameof(Table.AddCarriedForwardRow)} or {nameof(Table.AddBroughtForwardRow)} returned."));

    private static InvalidOperationException NotDivided(Table table, string place) =>
        new(PdfWarningLog.Say($"The table{(table.FirstText() is { Length: > 0 } text ? $" that begins \"{text}\"" : "")} has a carried forward or a brought forward row and is in {place}. Only a table in the text of a section can have these rows. Add the table to the section, or leave the two rows out."));

    private static InvalidOperationException Missing(string what, int index, FormattableString where) =>
        new(FormattableString.Invariant($"{what} {index + 1} of {FormattableString.Invariant(where)} is null, so the document cannot be laid out. Take it out of the list, or put something in its place."));

    private static InvalidOperationException Refusal(BlockContainer root, string part, int section)
    {
        if (HoldsItself.Find(root, Held) is not var (_, ring))
            return new InvalidOperationException(PdfWarningLog.Say(
                $"The {part} of section {section} has tables, text frames, boxes or groups of blocks that are kept together nested more than {MaxDepth} deep, which no sound document has. Laying them out could end the program, so it is refused. Put the inner ones after one another instead."));
        // Every ring has a block in it: a cell can hold itself only through one.
        int first = ring.FindIndex(one => one.What is Block);
        var table = ring[first].What as Table;
        string kind = ring[first].What switch { Table => "table", TextFrame => "text frame", SideBySide => "row of boxes", _ => "group of blocks that are kept together" }, text = table?.FirstText() ?? "";
        var way = Enumerable.Range(1, ring.Count - 1).Select(k => ring[(first + k) % ring.Count].Step).Append($"the {kind} again");
        return new InvalidOperationException(PdfWarningLog.Say(
            $"A {kind}{(text.Length > 0 ? $" that begins \"{text}\"" : "")} in the {part} of section {section} holds itself: {HoldsItself.Way(way, " > ")}. That has no end, so it cannot be laid out. Take it out of there, or make a new {kind} for that place."));
    }

    private static IEnumerable<(object Held, string Step)> Held(object what)
    {
        if (what is Table table)
        {
            for (int r = 0; r < table.RowList.Count; r++)
                for (int c = 0; c < (table.RowList[r]?.CellList.Count ?? 0); c++)
                    if (table.RowList[r].CellList[c] is { } cell) yield return (cell, PdfWarningLog.Say($"row {r + 1}, cell {c + 1}"));
            foreach (var (row, name) in new[] { (table.CarriedForwardRow, Forward), (table.BroughtForwardRow, Brought) })
                for (int c = 0; c < (row?.CellList.Count ?? 0); c++)
                    if (row!.CellList[c] is { } cell) yield return (cell, PdfWarningLog.Say($"{name}, cell {c + 1}"));
        }
        else if (what is TextFrame frame) yield return (frame.Content, "");
        else if (what is SideBySide side) for (int b = 0; b < side.BoxList.Count; b++) yield return (side.BoxList[b], PdfWarningLog.Say($"box {b + 1}"));
        else if (what is KeptBlocks kept) yield return (kept.Content, "");
        else if (what is ColumnsBlock columns) yield return (columns.Content, "");
        else foreach (var block in ((BlockContainer)what).BlockList)
            if (block is Table or TextFrame or SideBySide or KeptBlocks or ColumnsBlock)
                yield return (block, block switch { Table => "a table", TextFrame => "a text frame", SideBySide => "a row of boxes", ColumnsBlock => "text in columns", _ => "blocks kept together" });
    }
}
