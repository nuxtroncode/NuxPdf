using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>
/// Footnotes in random documents (NUXPDF-193). The text of each note has a colour of its own, by which it is found on the pages.
/// </summary>
public static class FootnoteRandomTests
{
    private static readonly PdfImage Logo = PdfImage.FromFile(Asset("logo.png"));

    private static readonly LayoutCost Cost = new();

    private static PdfColor ColorOf(int note) => PdfColor.FromRgb((byte)(note / 200), (byte)(note % 200), 255);
    /// <summary>The number of the note that text of this colour belongs to; -1 for other text.</summary>
    private static int NoteOf(PdfColor color) => color.B > 0.999 && color.R < 0.99 ? (int)Math.Round(color.R * 255) * 200 + (int)Math.Round(color.G * 255) : -1;

    /// <summary>Adds notes to paragraphs of the text and of cells, as a random generator says. Returns their texts, by their number from 0.</summary>
    internal static List<string> AddNotes(Document doc, Random r, int often, int words)
    {
        var texts = new List<string>();
        foreach (var section in doc.Sections) In(section);
        return texts;

        void In(BlockContainer container)
        {
            foreach (var block in container.Blocks)
            {
                // Without tags a repeated header row, and its notes, cannot be told from the first.
                if (block is Table table) foreach (var row in table.Rows.Skip(doc.Tagged ? 0 : table.HeaderRowCount)) foreach (var cell in row.Cells) In(cell);
                if (block is not Paragraph p || r.Next(100) >= often) continue;
                for (int n = r.Next(4) == 0 ? 2 : 1; n > 0; n--)
                {
                    string text = string.Join(" ", Enumerable.Range(0, 1 + r.Next(words)).Select(i => $"n{texts.Count}w{i}"));
                    p.AddFootnote(new Paragraph(text) { TextStyle = { Color = ColorOf(texts.Count) } });
                    if (r.Next(2) == 0) p.AddText(" and it goes on");
                    texts.Add(text);
                }
            }
        }
    }

    /// <summary>
    /// Checks that each note is in the file once and whole, on pages that follow one another, that it starts on the page of its mark or says otherwise, and,
    /// where asked, that nothing else is where a note is. Returns how many start on a later page.
    /// </summary>
    private static async Task<int> Check(Document doc, List<string> texts, bool nothingOver, int document)
    {
        string what = $"document {document}";
        // This fails where the layout does not end, or takes much longer than the size of the file explains.
        var pages = (await Cost.LayOut(doc, document)).Pages.Select(PageContent.Of).ToList();
        var said = new string[texts.Count];
        var on = texts.ConvertAll(_ => new List<int>());
        for (int i = 0; i < pages.Count; i++)
        {
            var runs = pages[i].Texts;
            foreach (var run in runs)
            {
                int note = NoteOf(run.Color);
                if (note < 0 || run.Artifact != null) continue;
                said[note] += run.Value;
                if (!on[note].Contains(i)) on[note].Add(i);
            }
            if (!nothingOver) continue;
            foreach (var run in runs.Where(run => NoteOf(run.Color) >= 0))
            {
                foreach (var other in runs) if (NoteOf(other.Color) != NoteOf(run.Color) && other.Shown.Trim().Length > 0) True(!Meet(run.Box, other.Box), $"{what}, page {i + 1}: \"{other.Value}\" is over the note \"{run.Value}\"");
                foreach (var picture in pages[i].Pictures) True(!Meet(run.Box, picture.Area), $"{what}, page {i + 1}: a picture is over the note \"{run.Value}\"");
                // What is cut off, as in a row with an exact height, is not seen on the note.
                bool Cut(PdfRect? clip) => clip is { } within && !Meet(run.Box, within);
                foreach (var fill in pages[i].Fills) True(Cut(fill.Clip) || !Meet(run.Box, fill.Area), $"{what}, page {i + 1}: an area is over the note \"{run.Value}\"");
                foreach (var line in pages[i].Lines) True(Cut(line.Clip) || !Meet(run.Box, new PdfRect(line.X1, line.Y1, line.X2 - line.X1, line.Y2 - line.Y1)), $"{what}, page {i + 1}: a line is over the note \"{run.Value}\"");
            }
        }
        int late = doc.Warnings.Count(w => w.Kind == LayoutWarningKind.FootnoteOnLaterPage);
        for (int n = 0; n < texts.Count; n++)
        {
            // Where a word is broken there may be no space, and the number stands before the text.
            string expected = texts[n].Replace(" ", ""), actual = (said[n] ?? "").Replace(" ", "");
            True(actual.EndsWith(expected, StringComparison.Ordinal) && int.TryParse(actual[..^expected.Length], out int number) && number == n + 1, $"{what}: note {n} is \"{actual}\"");
            if (nothingOver) Equal(on[n].Count - 1, on[n][^1] - on[n][0], $"{what}: pages that note {n} goes over:");
        }
        return late;

        static bool Meet(PdfRect a, PdfRect b) => a.X < b.Right - 0.01 && b.X < a.Right - 0.01 && a.Y < b.Y + b.Height - 0.01 && b.Y < a.Y + a.Height - 0.01;
    }

    private static string Words(Random r, int count) => string.Join(" ", Enumerable.Range(0, count).Select(_ => "word" + r.Next(1000)));

    /// <summary>A document as people make them: text, headings, lists, pictures and tables with rows of a few lines.</summary>
    internal static Document Ordinary(Random r)
    {
        var doc = new Document { Tagged = r.Next(2) == 0 };
        for (int s = 1 + r.Next(2); s > 0; s--)
        {
            var section = doc.AddSection();
            section.PageSetup.Landscape = r.Next(4) == 0;
            if (r.Next(3) == 0) section.FirstPageNumber = 1;
            for (int k = r.Next(3); k > 0; k--) section.Header.AddParagraph("header");
            for (int k = r.Next(4); k > 0; k--) section.Footer.AddParagraph("Page ").AddPageNumber();
            for (int b = 10 + r.Next(20); b > 0; b--)
                switch (r.Next(8))
                {
                    case 0: section.AddHeading(Words(r, 3), 1 + r.Next(3)); break;
                    case 1: section.AddBullet(Words(r, r.Next(1, 30))); break;
                    case 2: section.AddImage(Logo, 40 + r.Next(100)); break;
                    case 3:
                        var table = section.AddTable();
                        for (int c = 0; c < 3; c++) table.AddColumn();
                        table.AllowRowsToSplit = r.Next(2) == 0;
                        if (r.Next(2) == 0) table.AddHeaderRow("One", "Two", "Three");
                        for (int rows = 1 + r.Next(15); rows > 0; rows--)
                        {
                            var row = table.AddRow(Words(r, r.Next(1, 12)), Words(r, r.Next(1, 6)), Words(r, 2));
                            row.KeepWithNext = r.Next(6) == 0;
                        }
                        break;
                    default: section.AddParagraph(Words(r, 5 + r.Next(90))).KeepWithNext = r.Next(8) == 0; break;
                }
        }
        return doc;
    }

    [Fact]
    public static async Task OrdinaryNotesAreOnThePageOfTheirMarkAndNothingIsOverThem()
    {
        int notes = 0, late = 0;
        for (int seed = 0; seed < LongRun.Cases(300); seed++)
        {
            var doc = Ordinary(new Random(seed));
            var texts = AddNotes(doc, new Random(seed), 25, 40);
            notes += texts.Count;
            int one = await Check(doc, texts, nothingOver: true, seed);
            if (one > 0) TestContext.Current.TestOutputHelper?.WriteLine($"document {seed}: " + string.Join("; ", doc.Warnings.Select(w => w.Message)));
            late += one;
        }
        True(notes > 100, $"only {notes} notes");
        Equal(0, late, $"of {notes} notes on a later page than their mark:");
    }

    [Fact]
    public static async Task NoNoteIsLostInDocumentsOfAnyKind()
    {
        for (int seed = 0; seed < LongRun.Cases(100); seed++)
        {
            var doc = RandomDocuments.Create(new Random(seed), Logo);
            // Fewer blocks and rows, and mostly not pages of a few lines: they take thousands of pages otherwise.
            foreach (var section in doc.Sections)
            {
                while (section.Blocks.Count > 5) section.Blocks.RemoveAt(5);
                foreach (var table in section.Blocks.OfType<Table>()) while (table.Rows.Count > 5) table.Rows.RemoveAt(5);
            }
            if (seed % 20 != 9) foreach (var section in doc.Sections)
                {
                    section.PageSetup = new PageSetup { Size = new PageSize(420, 300 + 20 * (seed % 10)), Margins = new Margins(20 + seed % 7) };
                    section.Header.Blocks.Clear();
                    if (seed % 3 > 0) section.Footer.Blocks.Clear();
                }
            if (seed % 2 == 0) RandomDocuments.KeepRows(doc, new Random(seed));
            if (seed % 5 == 0) RandomDocuments.LinesBeneathRows(doc, new Random(seed));
            var texts = AddNotes(doc, new Random(seed), 30, seed % 4 == 1 ? 300 : 30);
            await Check(doc, texts, nothingOver: false, seed);
        }
    }
}
