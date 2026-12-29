using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>
/// Random documents with blocks that stay together (NUXPDF-239), beside the same documents without: text with footnotes and borders, headings, tables with
/// joined, repeated, kept and divided rows, tables in cells, boxes side by side, frames, spaces and page breaks. Every line of text is a label of its own.
/// </summary>
public static class KeepTogetherRandomTests
{
    private static readonly PdfImage Logo = PdfImage.FromFile(Asset("logo.png"));

    /// <summary>Blocks that were to stay together: what was returned for them, and the labels in them. InCell: whether they are in a cell or a box.</summary>
    private sealed record Kept(BlockContainer Content, List<string> Labels, bool InCell, bool Asked, bool BeneathHeading);

    /// <summary>The document of a number. Asked says for each group of blocks, by its number, whether it is to stay together; it ends after a block of the section that has the group "last" in it.</summary>
    private sealed class Made
    {
        public readonly Document Doc = new();
        public readonly List<Kept> Groups = [];
        public readonly List<string> Labels = [];
        private readonly Random _r;
        private readonly Func<int, bool> _asked;
        private readonly bool _notes, _boxes;
        public readonly double Bottom;

        public Made(int number, Func<int, bool> asked, int last = int.MaxValue, bool boxes = false)
        {
            (_r, _asked, _boxes) = (new Random(number), asked, boxes);
            double height = 100 + _r.Next(400);
            Doc.PageSetup = new PageSetup { Size = new PageSize((boxes ? 1000 : 500) + _r.Next(100), height + 60), Margins = new Margins(30) };
            Bottom = height + 30;
            (Doc.FontSize, Doc.Styles.Normal.SpaceAfter, _notes) = (9, _r.Next(3) * 3, _r.Next(2) == 0);
            var section = Doc.AddSection();
            for (int b = 4 + _r.Next(14); b > 0 && Groups.Count <= last; b--)
            {
                Block(section, 0, false);
                if (_r.Next(8) == 0) Sums(section);
            }
            if (Labels.Count == 0) Text(section, 1);
        }

        private string Label(string kind = "w")
        {
            // Short, so that none is cut in two in a narrow cell.
            string label = kind + (char)('a' + Labels.Count / 676) + (char)('a' + Labels.Count / 26 % 26) + (char)('a' + Labels.Count % 26);
            Labels.Add(label);
            return label;
        }

        private void Text(BlockContainer to, int lines)
        {
            var p = to.AddParagraph(string.Join("\n", Enumerable.Range(0, lines).Select(_ => Label())));
            (p.SpaceBefore, p.KeepWithNext, p.WidowControl) = (_r.Next(4) == 0 ? _r.Next(15) : 0, _r.Next(9) == 0, _r.Next(4) > 0);
            if (_r.Next(4) == 0) (p.Borders, p.Padding) = (Borders.All(PdfPen.Black(0.5)), 2);
            if (_r.Next(30) == 0) p.PageBreakBefore = true;
            if (_notes && _r.Next(3) == 0) p.AddFootnote(string.Join("\n", Enumerable.Range(0, 1 + _r.Next(4)).Select(_ => Label("n"))));
        }

        private void Block(BlockContainer to, int depth, bool inCell)
        {
            switch (_r.Next(depth > 2 ? 8 : 20))
            {
                case < 6: Text(to, _r.Next(12) == 0 ? 1 + _r.Next(60) : 1 + _r.Next(6)); break;
                case 6: to.AddHeading(Label("h"), 1 + _r.Next(3)); break;
                case 7:
                    if (_r.Next(3) == 0) to.AddSpacer(_r.Next(60));
                    else if (_r.Next(2) == 0) to.AddHorizontalLine();
                    else to.AddTextFrame(_r.Next(200), 0, 60).AddParagraph("frame");
                    break;
                case 8: to.AddBullet(Label()); break;
                case 9 or 11 when _boxes: Boxes(to, depth); break;
                case 9: to.AddImage(Logo, width: 10 + _r.Next(60)); break;
                case 10:
                    if (_r.Next(4) == 0) to.AddPageBreak(); else to.AddPageBreak(unlessRoomFor: _r.Next(300));
                    break;
                case < 14: Rows(to, depth); break;
                default:
                    int number = Groups.Count, from = Labels.Count;
                    bool beneath = to.Blocks.LastOrDefault(block => block is Paragraph or Table) is Paragraph { KeepWithNext: true };
                    var content = _asked(number) ? to.AddKeepTogether() : to;
                    Groups.Add(null!);
                    for (int b = 1 + _r.Next(5); b > 0; b--) Block(content, depth + 1, inCell);
                    Groups[number] = new Kept(content, Labels.GetRange(from, Labels.Count - from), inCell, _asked(number), beneath);
                    break;
            }
        }

        private void Boxes(BlockContainer to, int depth)
        {
            var side = to.AddSideBySide();
            (side.Gap, side.SpaceAfter) = (_r.Next(12), _r.Next(10));
            for (int n = 1 + _r.Next(depth == 0 ? 3 : 2); n > 0; n--)
            {
                var box = side.AddBox();
                (box.Padding, box.VerticalAlignment) = (_r.Next(5), (VerticalAlignment)_r.Next(3));
                if (_r.Next(3) == 0) box.Border = PdfPen.Black(0.5);
                for (int b = 1 + _r.Next(4); b > 0; b--) Block(box, depth + 1, true);
            }
        }

        /// <summary>A table with sums that go on over its pages, beneath and above blocks that stay together.</summary>
        private void Sums(Section to)
        {
            var table = to.AddTable();
            (table.CellPadding, table.SpaceAfter) = (_r.Next(4), _r.Next(10));
            table.AddColumn();
            table.AddCarriedForwardRow().AddCell().AddParagraph("sum").AddCarriedValue(0);
            table.AddBroughtForwardRow().AddCell().AddParagraph("sum").AddCarriedValue(0);
            for (int n = _r.Next(30) + 1; n > 0; n--) table.AddRow(Label()).CarriedValues.Add("1");
        }

        private void Rows(BlockContainer to, int depth)
        {
            var table = to.AddTable();
            int columns = 1 + _r.Next(depth == 0 ? 3 : 2), headers = _r.Next(3) == 0 ? 1 : 0;
            (table.CellPadding, table.AllowRowsToSplit, table.SpaceAfter) = (_r.Next(4), _r.Next(2) == 0, _r.Next(10));
            for (int c = 0; c < columns; c++) table.AddColumn();
            if (headers > 0) table.AddHeaderRow(Enumerable.Range(0, columns).Select(_ => Label("t")).ToArray());
            int joined = 0; // rows that the first cell of a row above still spans
            for (int n = _r.Next(10) == 0 ? 40 : 1 + _r.Next(6); n > 0; n--)
            {
                var row = table.AddRow();
                row.KeepWithNext = _r.Next(8) == 0;
                for (int c = joined > 0 ? 1 : 0; c < columns; c++)
                {
                    var cell = row.AddCell();
                    if (c == 0 && columns > 1 && n > 1 && _r.Next(5) == 0) joined = (cell.RowSpan = 2 + _r.Next(Math.Min(3, n - 1))) + 0;
                    if (depth < 2 && _r.Next(4) == 0) for (int b = 1 + _r.Next(5); b > 0; b--) Block(cell, depth + 1, true);
                    else cell.AddParagraph(string.Join("\n", Enumerable.Range(0, 1 + _r.Next(3)).Select(_ => Label())));
                }
                if (joined > 0) joined--;
            }
        }
    }

    private static List<PageContent> Pages(Made made) => PageContent.OfAll(made.Doc.ToArray());

    private static byte[] Bytes(Made made)
    {
        var pdf = made.Doc.Render();
        pdf.Reproducible = true;
        return pdf.ToArray();
    }

    /// <summary>The pages that each label is on. Text of repeated header rows, which is decoration there, is left out.</summary>
    private static ILookup<string, int> PagesOf(List<PageContent> pages) => pages.SelectMany((page, i) => page.Texts.Where(text => text.Artifact is null)
        .SelectMany(text => text.Shown.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(word => (Word: word, Page: i + 1)))).ToLookup(one => one.Word, one => one.Page);

    private static bool Warned(Made made, Kept kept) => made.Doc.Warnings.Any(warning => warning.Kind == LayoutWarningKind.KeepTogetherDivided && ReferenceEquals(warning.Source, kept.Content));

    private static bool HasNoLabel(BlockContainer content) => content.Blocks.Any(block => block switch
    {
        ImageBlock or HorizontalLine or TextFrame or Spacer or PageBreak => true,
        Table table => table.Rows.Any(row => row.Cells.Any(HasNoLabel)),
        SideBySide side => side.Boxes.Any(HasNoLabel),
        _ => block.GetType().GetProperty("Content")?.GetValue(block) is BlockContainer inside && HasNoLabel(inside),
    });

    private static IEnumerable<string> Shown(Made made) => Pages(made).SelectMany((page, i) => page.Texts.Select(text => $"{i} {text.Value} {text.X:F2} {text.Y:F2}"));

    private static int BeneathThePage(List<PageContent> pages, double bottom) => pages.Sum(page => page.Texts.Count(text => text.Artifact is null && text.Y > bottom + 0.01));
    private static int Empty(List<PageContent> pages) => pages.Count(page => page.Texts.Count == 0 && page.Pictures.Count == 0 && page.Lines.Count == 0);

    private const int Count = 600;

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(3, false)]
    [InlineData(4, true)]
    [InlineData(5, true)]
    public static void NothingIsLostDoubledOrOverTheMarginAndTheBlocksAreOnOnePage(int part, bool boxes)
    {
        int together = 0, divided = 0, inCells = 0;
        for (int number = part * Count / 4; number < (part + 1) * Count / 4; number++)
        {
            string what = $"document {number}: ";
            Made asked = new(number, _ => true, boxes: boxes), plain = new(number, _ => false, boxes: boxes);
            List<PageContent> pages = Pages(asked), without = Pages(plain);
            var on = PagesOf(pages);
            foreach (string label in asked.Labels) Equal(1, on[label].Count(), what + $"{label} is drawn this often");
            True(BeneathThePage(pages, asked.Bottom) <= BeneathThePage(without, plain.Bottom), what + "text is beneath the margin");
            True(Empty(pages) <= Empty(without), what + $"{Empty(pages)} pages show nothing, without it {Empty(without)}");
            bool all = true;
            foreach (var kept in asked.Groups)
            {
                bool warned = Warned(asked, kept);
                all &= warned;
                if (warned) divided++;
                var places = kept.Labels.Where(label => label[0] != 'n').SelectMany(label => on[label]).Distinct().ToList();
                if (places.Count == 0) continue;
                if (places.Count > 1) True(warned, what + $"no warning about {kept.Labels[0]} to {kept.Labels[^1]}, which are on pages {string.Join(", ", places)}");
                if (warned) continue;
                together++;
                if (kept.InCell) inCells++;
            }
            if (all) Assert.True(Shown(plain).SequenceEqual(Shown(asked)), what + "what is divided is not laid out as without it");
        }
        True(together > 300 && divided > 60 && inCells > 60, $"{together} together, {inCells} of them in cells, {divided} divided: too few to say anything");
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(5, true)]
    public static void BlocksThatFitAreLeftWhereTheyAreAndOnlyThoseThatNoPageHoldsAreDivided(int part, bool boxes)
    {
        int same = 0, moved = 0, justified = 0;
        for (int number = part * Count / 4; number < (part + 1) * Count / 4; number++)
        {
            string what = $"document {number}: ";
            int groups = new Made(number, _ => true, boxes: boxes).Groups.Count;
            if (groups == 0) continue;
            int last = new Random(number).Next(groups);
            Made asked = new(number, _ => true, last, boxes), plain = new(number, i => i != last, last, boxes);
            var kept = asked.Groups[last];
            // A picture, a rule, a frame and a space have no label to say where they are, and a page break unless there is room counts only without it.
            if (kept.Labels.Count == 0 || HasNoLabel(kept.Content)) continue;
            var on = PagesOf(Pages(plain));
            bool warned = Bytes(asked) is var bytes && Warned(asked, kept);
            if (kept.Labels.Where(label => label[0] != 'n').SelectMany(label => on[label]).Distinct().Count() == 1 && !kept.Labels.Exists(label => label[0] == 'n'))
            {
                // They are on one page without being asked to.
                // (A cell with one paragraph alone has no tag for it, so the bytes of a cell can differ.)
                if (!warned) True(kept.InCell ? Shown(plain).SequenceEqual(Shown(asked)) : Bytes(plain).AsSpan().SequenceEqual(bytes), what + "blocks that fit were moved, or something about them changed");
                same++;
            }
            else if (!warned) moved++;
            if (warned && !kept.InCell && !kept.BeneathHeading)
            {
                // Alone in a document they have no room on a page either.
                var alone = new Document { PageSetup = asked.Doc.PageSetup };
                (alone.FontSize, alone.Styles.Normal.SpaceAfter) = (9, asked.Doc.Styles.Normal.SpaceAfter);
                var to = alone.AddSection().AddKeepTogether();
                foreach (var block in kept.Content.Blocks) to.Blocks.Add(block);
                alone.Render();
                True(alone.Warnings.Any(warning => warning.Kind == LayoutWarningKind.KeepTogetherDivided && ReferenceEquals(warning.Source, to)), what + "divided, though a page has room for all of it");
                justified++;
            }
        }
        True(same > 20 && moved > 10 && justified > 5, $"{same} left where they are, {moved} moved, {justified} divided: too few to say anything");
    }
}
