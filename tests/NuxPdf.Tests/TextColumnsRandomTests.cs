using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>
/// Random documents with text in columns (NUXPDF-243), read from the saved file and not from the layout: nothing is lost or doubled, the text runs down one column and on
/// in the next, no heading is alone at the foot of a column, and each page number, page reference and contents entry names the page that it is about.
/// </summary>
public static partial class TextColumnsRandomTests
{
    private static readonly PdfImage Logo = PdfImage.FromFile(Asset("logo.png"));
    private const double Margin = 30;

    /// <summary>
    /// The document of a number. Every line of text is a word of its own such as "#wab;", with a page number "#wab@12;", or with a reference to the page of another word
    /// "#wab>wcd=12;". The first letter says what it is: w text, h heading, t header row, c cell, n footnote.
    /// </summary>
    private sealed class Made
    {
        /// <summary>A piece of a section: text of the full width (Count 1, Width null), or one between two column breaks or page breaks. Its words that follow one another in the text.</summary>
        public sealed record Run(int Section, int Count, double Width, double Gap, List<string> Words);

        public readonly Document Doc = new();
        public readonly List<Run> Runs = [];
        public readonly List<string> Words = [], Marked = [];
        /// <summary>Headings, each with the word of the text right beneath it that it has to stay with.</summary>
        public readonly List<(string Heading, string Text)> Beneath = [];
        /// <summary>The run of each picture, in their order.</summary>
        public readonly List<Run> Pictures = [];
        /// <summary>The first word of the header row of each table that has one, with the words of the rows.</summary>
        public readonly List<(Run In, string Header, List<string> Cells)> Tables = [];
        public readonly List<int?> StartsAt = [];
        public readonly HashSet<string> ElsewhereNumbered = [];
        public readonly List<string> Prefixes = [];
        public readonly double Bottom;
        private readonly Random _r;
        private readonly bool _notes, _numbers;
        private readonly List<(Paragraph In, string Word)> _refer = [];
        private int _columns;
        private Run _run = null!;
        private string? _heading;

        public Made(int number)
        {
            _r = new Random(number);
            double height = 120 + _r.Next(450);
            Bottom = height + Margin;
            Doc.PageSetup = new PageSetup { Size = new PageSize(600 + _r.Next(200), height + 2 * Margin), Margins = new Margins(Margin) };
            (Doc.FontSize, Doc.Styles.Normal.SpaceAfter, Doc.Tagged) = (7, _r.Next(3) * 3, _r.Next(2) == 0);
            (_notes, _numbers) = (_r.Next(3) == 0, _r.Next(4) > 0);
            int sections = 1 + _r.Next(3);
            for (int s = 0; s < sections; s++)
            {
                var section = Doc.AddSection();
                if (_r.Next(3) == 0) section.PageNumberFormat = "S" + s + "-1";
                if (_r.Next(3) == 0) section.FirstPageNumber = new[] { 1, 8, 97, 998 }[_r.Next(4)];
                Prefixes.Add(section.PageNumberFormat is null ? s == 0 ? "" : Prefixes[^1] : "S" + s + "-");
                StartsAt.Add(section.FirstPageNumber ?? (section.PageNumberFormat != null ? 1 : null));
                if (section.FirstPageNumber != null && section.PageNumberFormat is null) Prefixes[^1] = "";
                section.Header.AddParagraph("&" + s + ";").SpaceAfter = 0;
                if (_r.Next(4) == 0) section.Footer.AddParagraph("of ").AddPageCount();
                if (_r.Next(4) == 0) for (int k = 0; k < 4; k++) section.FirstPageHeader.AddParagraph("&" + s + ";");
                if (_r.Next(5) == 0) section.LastPageFooter.AddParagraph("end\nend\nend\nend");
                if (_r.Next(5) == 0) for (int k = 0; k < 3; k++) section.EvenPageHeader.AddParagraph("&" + s + ";");
                Section(section, s);
            }
            // References lead on and back, over sections and from column to column.
            foreach (var (paragraph, word) in _refer) paragraph.AddText("\n#r" + word[1..] + ">" + (Marked[_r.Next(Marked.Count)] is var to ? to : "") + "=").AddPageReference(to).AddText(";");
        }

        private void Section(Section section, int s)
        {
            double full = section.PageSetup.Effective.Width - 2 * Margin;
            for (int part = 1 + _r.Next(5); part > 0; part--)
            {
                (_columns, _heading) = (0, null);
                Runs.Add(_run = new(s, 1, full, 0, []));
                if (_r.Next(6) == 0) section.AddTableOfContents();
                if (_r.Next(8) == 0) section.AddPageBreak();
                for (int b = _r.Next(4); b > 0; b--) Block(section, 0);
                _heading = null;
                var columns = section.AddColumns(_columns = 1 + _r.Next(4));
                columns.Gap = 8 + _r.Next(20);
                if (_r.Next(3) == 0) columns.Line = PdfPen.Black(0.5);
                double width = (full - (_columns - 1) * columns.Gap) / _columns;
                Runs.Add(_run = new(s, _columns, width, columns.Gap, []));
                for (int b = _r.Next(3) == 0 ? 30 + _r.Next(40) : _r.Next(12); b > 0; b--)
                {
                    if (_r.Next(15) == 0)
                    {
                        columns.AddColumnBreak();
                        _heading = null;
                    }
                    else if (_r.Next(40) == 0)
                    {
                        columns.AddPageBreak();
                        _heading = null;
                        Runs.Add(_run = new(s, _columns, width, columns.Gap, []));
                    }
                    else if (_r.Next(40) == 0)
                    {
                        columns.AddTableOfContents();
                        _heading = null;
                    }
                    else Block(columns, 0);
                }
            }
            if (_r.Next(2) == 0)
            {
                (_columns, _heading) = (0, null);
                Runs.Add(_run = new(s, 1, full, 0, []));
                Text(section, 2, 0);
            }
        }

        private string Word(string kind)
        {
            string word = kind + (char)('a' + Words.Count / 676) + (char)('a' + Words.Count / 26 % 26) + (char)('a' + Words.Count % 26);
            Words.Add(word);
            return word;
        }

        private Paragraph Text(BlockContainer to, int lines, int depth, string kind = "w")
        {
            var p = to.AddParagraph();
            p.TextStyle.FontSize = _r.Next(20) == 0 ? 9 : null;
            string first = "";
            for (int n = 0; n < lines; n++)
            {
                string word = Word(kind);
                if (n == 0) first = word;
                // In text of the full width a number is that of the page its paragraph starts on.
                else if (depth == 0 && _run.Count == 1 && _columns == 0) ElsewhereNumbered.Add(word);
                if (depth == 0) _run.Words.Add(word);
                p.AddText((n > 0 ? "\n#" : "#") + word);
                if (_numbers && _r.Next(4) == 0)
                {
                    p.AddText("@");
                    if (_r.Next(5) > 0) p.AddPageNumber(); else p.AddText("%").AddDocumentPageNumber();
                }
                p.AddText(";");
            }
            if (_r.Next(5) == 0) p.Bookmark = first;
            if (p.Bookmark != null) Marked.Add(first);
            if (Marked.Count > 0 && _numbers && _r.Next(6) == 0) _refer.Add((p, first));
            (p.SpaceBefore, p.KeepWithNext, p.WidowControl) = (_r.Next(4) == 0 ? _r.Next(15) : 0, _r.Next(12) == 0, _r.Next(4) > 0);
            if (_r.Next(8) == 0) (p.Borders, p.Padding) = (Borders.All(PdfPen.Black(0.5)), 2);
            if (_notes && _r.Next(4) == 0)
            {
                var note = new Paragraph();
                for (int n = 0, count = 1 + _r.Next(4); n < count; n++)
                {
                    note.AddText((n > 0 ? "\n#" : "#") + Word("n"));
                    if (_r.Next(3) == 0) note.AddText("@").AddPageNumber();
                    note.AddText(";");
                }
                p.AddFootnote(note);
            }
            if (depth == 0)
            {
                if (_heading != null) Beneath.Add((_heading, first));
                _heading = null;
            }
            return p;
        }

        private void Block(BlockContainer to, int depth)
        {
            switch (_r.Next(20))
            {
                case < 9: Text(to, _r.Next(14) == 0 ? 1 + _r.Next(70) : 1 + _r.Next(7), depth); break;
                case < 12:
                    var heading = to.AddHeading("", 1 + _r.Next(3));
                    string word = Word("h");
                    heading.AddText("#" + word + ";");
                    if (depth == 0) (_heading, _) = (word, 0);
                    if (depth == 0) _run.Words.Add(word);
                    break;
                case 12:
                    // Space of more than a quarter of the page parts a heading from its text.
                    double space = _r.Next(6) == 0 ? _r.Next(300) : _r.Next(20);
                    to.AddSpacer(space);
                    if (space > 20) _heading = null;
                    break;
                case 13:
                    if (_r.Next(4) == 0) to.AddQrCode("text", 30 + _r.Next(200)); else to.AddImage(Logo, _r.Next(3) == 0 ? null : 20 + _r.Next(200)).Alignment = (TextAlignment)_r.Next(3);
                    if (to.Blocks[^1] is ImageBlock) Pictures.Add(_run);
                    _heading = null;
                    break;
                case 14 when depth == 0:
                    var kept = to.AddKeepTogether();
                    for (int b = 1 + _r.Next(3); b > 0; b--) Text(kept, 1 + _r.Next(5), depth);
                    _heading = null;
                    break;
                case 15 when _columns < 3:
                    var side = to.AddSideBySide();
                    side.Gap = 4;
                    foreach (var box in new[] { side.AddBox(), side.AddBox() }) for (int b = _r.Next(3); b > 0; b--) Text(box, 1 + _r.Next(3), depth + 1, "c");
                    _heading = null;
                    break;
                default:
                    _heading = null;
                    Rows(to, depth);
                    break;
            }
        }

        private void Rows(BlockContainer to, int depth)
        {
            var table = to.AddTable();
            (table.CellPadding, table.AllowRowsToSplit, table.SpaceAfter) = (_r.Next(4), _r.Next(2) == 0, _r.Next(10));
            table.AddColumn();
            if (_columns < 3) table.AddColumn();
            int columns = table.Columns.Count, joined = 0;
            if (_r.Next(2) == 0)
            {
                var header = table.AddHeaderRow();
                for (int c = 0; c < columns; c++)
                {
                    string word = Word("t");
                    if (c == 0) Tables.Add((_run, word, []));
                    var cell = header.AddCell().AddParagraph("#" + word);
                    if (_numbers && _r.Next(2) == 0) cell.AddText("@").AddPageNumber();
                    cell.AddText(";");
                }
            }
            bool headed = table.HeaderRowCount > 0;
            int from = Words.Count;
            for (int n = _r.Next(5) == 0 ? 1 + _r.Next(90) : 1 + _r.Next(6); n > 0; n--)
            {
                var row = table.AddRow();
                row.KeepWithNext = _r.Next(8) == 0;
                for (int c = joined > 0 ? 1 : 0; c < columns; c++)
                {
                    var cell = row.AddCell();
                    if (c == 0 && columns > 1 && n > 1 && _r.Next(6) == 0) joined = cell.RowSpan = 2 + _r.Next(Math.Min(3, n - 1));
                    for (int b = 1 + _r.Next(3) / 2; b > 0; b--) Text(cell, 1 + _r.Next(3), depth + 1, "c");
                    if (_r.Next(25) != 0) continue;
                    cell.AddImage(Logo, _r.Next(3) == 0 ? null : 20 + _r.Next(200));
                    Pictures.Add(_run);
                }
                if (joined > 0) joined--;
            }
            if (headed) Tables[^1].Cells.AddRange(Words.Skip(from).Where(word => word[0] == 'c'));
        }
    }

    private readonly record struct At(int Page, double X, double Y, bool Repeated);

    /// <summary>What the pages of a file show, line by line: the words with their places, and what stands behind them.</summary>
    private sealed class Seen
    {
        public readonly Dictionary<string, List<At>> Words = [];
        public readonly List<(string Word, string Number, int Page)> Numbers = [], References = [], Contents = [];
        /// <summary>The section each page is of, from its header.</summary>
        public readonly List<int> SectionOf = [];
        public readonly List<(int Page, PdfRect Area)> Pictures = [];
        public readonly int Pages;
        public readonly string? Overlaps;

        public Seen(byte[] file)
        {
            var pages = PageContent.OfAll(file);
            Pages = pages.Count;
            for (int p = 0; p < pages.Count; p++)
            {
                Pictures.AddRange(pages[p].Pictures.Select(picture => (p, picture.Area)));
                // The raised numbers of the footnotes are left out: they stand between two lines.
                foreach (var line in pages[p].Texts.Where(text => text.Size > 6.5 || !text.Value.All(char.IsAsciiDigit)).GroupBy(text => Math.Round(text.Y * 4)))
                {
                    // Runs beside each other, from the left, with a bar at the gap between two columns: a contents entry ends at its column.
                    var (all, places) = (new System.Text.StringBuilder(), new List<At>());
                    double right = double.PositiveInfinity;
                    foreach (var run in line.OrderBy(text => text.X))
                    {
                        // A page number that has less room than it takes is drawn over what follows it.
                        if (run.X < right - 0.1 && !double.IsPositiveInfinity(right)) Overlaps ??= $"\"{run.Value}\" on page {p + 1} is drawn over the text in front of it";
                        string value = run.X > right + 7.5 ? "|" + run.Value : run.Value;
                        for (int k = 0; k < value.Length; k++) places.Add(new(p, run.Starts[Math.Max(0, k - (value.Length - run.Value.Length))], run.Y, run.Artifact != null));
                        all.Append(value);
                        right = run.Right;
                    }
                    if (SectionOf.Count == p && HeaderMark().Match(all.ToString()) is { Success: true } header) SectionOf.Add(int.Parse(header.Groups[1].Value));
                    foreach (Match match in WordMark().Matches(all.ToString()))
                    {
                        string word = match.Groups[1].Value, after = match.Groups[2].Value;
                        if (match.Groups[3].Success) { Contents.Add((word, match.Groups[3].Value, p)); continue; }
                        if (after.StartsWith('>')) { References.Add((after[1..5], after[6..], p)); continue; }
                        if (after.StartsWith('@')) Numbers.Add((word, after[1..], p));
                        if (!Words.TryGetValue(word, out var seen)) Words[word] = seen = [];
                        seen.Add(places[match.Index]);
                    }
                }
                if (SectionOf.Count == p) throw new Exception($"page {p + 1} has no header");
            }
        }
    }

    [GeneratedRegex(@"&(\d);")]
    private static partial Regex HeaderMark();
    [GeneratedRegex(@"#([a-z]{4})(>[a-z]{4}=[^;]*|@[^;]*|);(?:[ ]*\.[. ]*([S\d-]+))?")]
    private static partial Regex WordMark();

    /// <summary>What is wrong with the document of a number, or null.</summary>
    private static string? FaultOf(int number, int[] counts)
    {
        var made = new Made(number);
        byte[] file = made.Doc.ToArray();
        var seen = new Seen(file);
        // The number that each page shows, counted here from the sections of the pages.
        var shown = new List<string>();
        for (int p = 0, last = 0; p < seen.Pages; p++)
        {
            int section = seen.SectionOf[p];
            last = (p == 0 || seen.SectionOf[p - 1] != section) && made.StartsAt[section] is { } start ? start : last + 1;
            shown.Add(made.Prefixes[section] + last);
        }

        if (seen.Overlaps != null) return seen.Overlaps;
        foreach (string word in made.Words)
        {
            var places = seen.Words.GetValueOrDefault(word) ?? [];
            if (word[0] == 't' ? places.Count == 0 : places.Count != 1) return $"{word} is there {places.Count} times";
            if (made.Doc.Tagged && places.Count(at => !at.Repeated) != 1) return $"{word} is content {places.Count(at => !at.Repeated)} times";
        }
        foreach (var (word, number1, page) in seen.Numbers)
        {
            if (made.ElsewhereNumbered.Contains(word)) continue;
            counts[0]++;
            string expected = number1.StartsWith('%') ? "%" + (page + 1) : shown[page];
            if (number1 != expected) return $"{word} says it is on page {number1}, and it is on page {expected}";
        }
        foreach (var (word, number1, page) in seen.References)
        {
            counts[1]++;
            if (number1 != shown[seen.Words[word][0].Page]) return $"a reference on page {shown[page]} says that {word} is on page {number1}, and it is on page {shown[seen.Words[word][0].Page]}";
        }
        foreach (var (word, number1, page) in seen.Contents)
        {
            counts[2]++;
            if (number1 != shown[seen.Words[word][0].Page]) return $"the contents on page {shown[page]} say that {word} is on page {number1}, and it is on page {shown[seen.Words[word][0].Page]}";
        }

        // The text goes down each column and on in the next one, and what follows it at full width is beneath it.
        (int Page, double Lowest, int Section) before = (0, 0, 0);
        foreach (var run in made.Runs.Where(run => run.Words.Count > 0))
        {
            int ColumnOf(At at) => (int)((at.X - Margin + 0.5) / (run.Width + run.Gap));
            (int Page, int Column, double Y) last = default;
            double lowest = 0;
            foreach (string word in run.Words)
            {
                var at = seen.Words[word][0];
                var now = (at.Page, ColumnOf(at), at.Y);
                if (now.CompareTo(last) <= 0) return $"{word} at page {now.Page + 1}, column {now.Item2 + 1} is not beneath the text before it";
                if (at.Page < before.Page || at.Page == before.Page && at.Y < before.Lowest - 0.5) return $"{word} is not beneath what comes before its columns";
                if (now.Item2 >= run.Count) return $"{word} is beside the columns";
                lowest = at.Page > last.Page ? at.Y : Math.Max(lowest, at.Y);
                last = now;
                if (run.Count > 1 && now.Item2 > 0) counts[3]++;
            }
            before = (last.Page, lowest, run.Section);
        }
        var firstNote = seen.Words.Where(one => one.Key[0] == 'n').SelectMany(one => one.Value).ToLookup(at => at.Page, at => at.Y);
        foreach (var (word, places) in seen.Words)
            foreach (var at in places)
                if (word[0] != 'n' && firstNote.Contains(at.Page) && at.Y > firstNote[at.Page].Min()) return $"{word} on page {at.Page + 1} is beneath a footnote";
                else if (at.Y > made.Bottom + 0.01) return $"{word} on page {at.Page + 1} is beneath the foot of the page";
        // A picture is in a column, and not over its edge. They are drawn in the order of the text.
        if (seen.Pictures.Count != made.Pictures.Count) return $"{seen.Pictures.Count} pictures of {made.Pictures.Count} are there";
        foreach (var ((page, area), run) in seen.Pictures.Zip(made.Pictures))
        {
            double inColumn = (area.X - Margin + 0.01) % (run.Width + run.Gap);
            if (area.X < Margin - 0.01 || inColumn + area.Width > run.Width + 0.03 || area.X > Margin + run.Count * (run.Width + run.Gap)) return $"a picture on page {page + 1} from {area.X:0.##} to {area.Right:0.##} is not in one of {run.Count} columns of {run.Width:0.##}";
            if (area.Bottom > made.Bottom + 0.01) return $"a picture on page {page + 1} ends at {area.Bottom:0.##}, beneath the foot of the page";
            if (run.Count > 1) counts[5]++;
        }
        // The header row is above the rows in every column that has any. On a low page a picture in a row can leave it no room, as at full width.
        foreach (var (run, header, cells) in made.Bottom < 200 + Margin ? [] : made.Tables)
        {
            (int, int) ColumnOf(At at) => (at.Page, (int)((at.X - Margin + 0.5) / (run.Width + run.Gap)));
            var headed = seen.Words[header].Select(ColumnOf).ToHashSet();
            foreach (string cell in cells)
            {
                if (!headed.Contains(ColumnOf(seen.Words[cell][0]))) return $"{cell} at page {ColumnOf(seen.Words[cell][0]).Item1 + 1}, column {ColumnOf(seen.Words[cell][0]).Item2 + 1} has no header row {header} above it";
                counts[6]++;
            }
        }
        // On a page too low for two headings with their text the first of them is let go, on ordinary pages too.
        foreach (var (heading, text) in made.Bottom < 200 + Margin ? [] : made.Beneath)
        {
            counts[4]++;
            At a = seen.Words[heading][0], b = seen.Words[text][0];
            if (a.Page != b.Page || b.Y < a.Y) return $"the heading {heading} is on page {a.Page + 1} at {a.Y:0}, and its text {text} on page {b.Page + 1} at {b.Y:0}";
        }
        return null;
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public static void TextInColumnsIsAllThereInItsOrderAndEveryPageNumberIsRight(int part)
    {
        // NUXPDF_COLUMNS: another number of documents, for a long search.
        int cases = LongRun.Cases(int.TryParse(Environment.GetEnvironmentVariable("NUXPDF_COLUMNS"), out int asked) ? asked : 80);
        var counts = new int[7];
        var faults = new List<string>();
        for (int number = part * 1_000_000; number < part * 1_000_000 + cases; number++)
        {
            string? fault;
            try { fault = FaultOf(number, counts); }
            catch (Exception e) when (e is not OutOfMemoryException) { fault = e.GetType().Name + ": " + e.Message + e.StackTrace?.Split('\n')[0]; }
            if (fault != null) faults.Add($"document {number}: {fault}");
        }
        True(faults.Count == 0, $"{faults.Count} of {cases}\n" + string.Join("\n", faults.Take(25)));
        True(counts[0] > 5 * cases && counts[1] > cases && counts[2] > cases && counts[3] > 10 * cases && counts[4] > cases && counts[5] > cases / 4 && counts[6] > cases, "too few to say anything: " + string.Join(", ", counts));
    }
}
