using System.Text;
using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>
/// Text in columns (NUXPDF-243) with all that the other tickets of the preview added: Markdown (NUXPDF-247), words divided by patterns (NUXPDF-244), round boxes with
/// gradients (NUXPDF-241), photos made smaller (NUXPDF-246) and SVG pictures (NUXPDF-245). Each does in a column what it does at full width.
/// </summary>
public static partial class TextColumnsWithAllOfItTests
{
    private const double Margin = 30;
    private static readonly string[] Syllables = ["ta", "lo", "mi", "ke", "ru", "sa", "ne"];
    private static readonly PdfColor Blue = PdfColor.FromRgb(0, 0, 200), Yellow = PdfColor.FromRgb(250, 230, 0);

    private static readonly Lazy<byte[]> Photo = new(() => new TestJpeg
    {
        Width = 360, Height = 270, Step = 1, Of = (component, x, y) => 60 + component * 40 + x / 6 + MaxImageResolutionTests.Noise(component, (int)x, (int)y),
    }.ToFile());

    private const string Svg = "<svg xmlns='http://www.w3.org/2000/svg' width='360' height='270'><rect width='360' height='270' fill='#0000c8'/><circle cx='180' cy='135' r='60' fill='#fae600'/></svg>";
    private static PdfImage Drawing() => PdfImage.FromBytes(Encoding.UTF8.GetBytes(Svg));

    private static HyphenationPatterns Patterns(string language = "qaa", int before = 2) => new(language, "1ta 1lo 1mi 1ke 1ru 1sa 1ne") { LettersBefore = before, LettersAfter = 2 };

    private static byte[] Saved(Document doc)
    {
        var pdf = doc.Render();
        pdf.Reproducible = true;
        return pdf.ToArray();
    }

    private static Document Doc(out Section section, double width = 340, double height = 300, string language = "qaa", bool patterns = true)
    {
        var doc = new Document { Title = "In columns", Language = language };
        if (patterns) doc.Hyphenation.Add(Patterns(language));
        section = doc.AddSection();
        section.PageSetup = new PageSetup { Size = new PageSize(width, height), Margins = new Margins(20) };
        return doc;
    }

    private static string Says(Document doc) => string.Join(" / ", doc.Warnings.Select(warning => warning.Kind.ToString()));

    // ---- pairs --------------------------------------------------------------------------------

    [Fact]
    public static void AColumnIsNotTooNarrowWherePatternsDivideTheWord()
    {
        static Document Made(bool patterns, bool code = false)
        {
            var doc = Doc(out var section, width: 220, patterns: patterns);
            var columns = section.AddColumns(3);
            columns.Gap = 9;
            columns.AddMarkdown("sa " + string.Concat(Enumerable.Repeat("talomikerusane", 2)) + " sa" + (code ? "\n\n`talomikerusanetalomi`" : ""));
            return doc;
        }
        var with = Made(true);
        string read = string.Concat(PageContent.OfAll(TestOutput.Record(with.ToArray()))[0].Texts.Select(text => text.Read));
        Equal("", Says(with));
        Assert.Contains("\u00AD", read);
        Assert.Contains("sa talomikerusanetalomikerusane sa", read.Replace("\u00AD", ""));
        foreach (var cut in new[] { Made(false), Made(true, code: true) })
        {
            _ = cut.ToArray();
            Equal("ColumnTooNarrow", Says(cut));
            True(cut.Warnings[0].Source is TextColumns, "it is about the columns");
        }
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public static void NoColumnEndsInsideAWord(bool bordered, bool widows)
    {
        int ends = 0, divided = 0;
        for (int n = 0; n < 30; n++)
        {
            var r = new Random(n);
            var doc = Doc(out var section, width: 340 + r.Next(100), height: 200 + r.Next(100));
            var columns = section.AddColumns(2 + n % 2);
            for (int k = 0; k < 5; k++)
            {
                var p = columns.AddParagraph(string.Join(' ', Enumerable.Range(0, 50).Select(_ => string.Concat(Enumerable.Range(0, 1 + r.Next(6)).Select(_ => Syllables[r.Next(7)])))));
                (p.Alignment, p.WidowControl) = (TextAlignment.Justify, widows);
                if (bordered) p.Borders = Borders.All(PdfPen.Black(0.5));
                if (n % 5 == 0) p.AddFootnote("ne sa");
            }
            double step = (section.PageSetup.Size.Width - 40 + columns.Gap) / (2 + n % 2);
            var ending = PageContent.OfAll(doc.ToArray()).SelectMany(page => page.Texts.Where(text => text.Size > 9).GroupBy(text => (int)((text.X - 19.5) / step)))
                .Select(column => column.GroupBy(text => Math.Round(text.Y, 1)).OrderBy(line => line.Key).Select(line => string.Concat(line.Select(run => run.Value)).TrimEnd().EndsWith('-')).ToList()).ToList();
            ends += ending.Count;
            divided += ending.Sum(lines => lines.Count(hyphen => hyphen));
            True(ending.TrueForAll(lines => !lines[^1] || lines.TakeLast(4).Count(hyphen => hyphen) == 4), $"document {n}");
        }
        True(ends > 100 && divided > 200, $"{ends} columns and {divided} divided words");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void AColumnHasAsManyLinesOfAParagraphAsAPageHas(bool bordered)
    {
        for (int above = 0; above < 12; above++)
        {
            string Parts(int count)
            {
                var doc = Doc(out var section, height: 200, patterns: false);
                var columns = section.AddColumns(2);
                var to = count == 1 ? (BlockContainer)section : columns;
                for (int i = 0; i < above; i++) to.AddParagraph("ta").SpaceAfter = 0;
                var p = to.AddParagraph("sa\nsa\nsa\nsa\nsa");
                if (bordered) p.Borders = Borders.All(PdfPen.Black(0.5));
                for (int i = 0; i < 12; i++) to.AddParagraph("ne").SpaceAfter = 0;
                return string.Join(" ", doc.GetLayout().Boxes.Where(box => box.Source == p).Select(box => Math.Round(box.Bounds.Height)));
            }
            Equal(Parts(1), Parts(2), $"beneath {above} lines");
        }
    }

    [Fact]
    public static void ARoundBoxWithAGradientGoesOnInTheNextColumnAsItDoesOnTheNextPage()
    {
        static List<PageContent> Made(bool inColumns, double radius = 14)
        {
            // Two columns of 140 points, or two pages with text that wide.
            var doc = Doc(out var section, width: inColumns ? 340 : 180, height: 160);
            BlockContainer to = section;
            if (inColumns)
            {
                var columns = section.AddColumns(2);
                columns.Gap = 20;
                to = columns;
            }
            var side = to.AddSideBySide();
            side.SpaceBefore = side.SpaceAfter = 0;
            var box = side.AddBox();
            (box.CornerRadius, box.Background, box.BackgroundEnd, box.Border, box.Padding) = (radius, Yellow, PdfColor.White, new PdfPen(Blue, 1), 6);
            for (int i = 0; i < 6; i++) box.AddParagraph("sa ne talomikerusa ne talosamineru").SpaceAfter = 4;
            return PdfDocument.Open(TestOutput.Record(Saved(doc))).Pages.Select(PageContent.WithoutCircles).ToList();
        }
        static string Texts(IEnumerable<PageContent.Text> texts, double left) => string.Join("\n", texts.Select(text => FormattableString.Invariant($"{text.X - left:0.#} {text.Y:0.#} {text.Read}")));
        var pages = Made(false);
        var page = Assert.Single(Made(true));
        Equal((2, 2), (pages.Count, page.Gradients.Count), "parts");
        // The text of the first column at the place it has on the first page. The columns end equally high, so the second is compared by its words.
        Equal(string.Concat(pages.SelectMany(one => one.Texts).Select(text => text.Read)), string.Concat(page.Texts.Select(text => text.Read)));
        Equal("20 180", string.Join(" ", page.Gradients.Select(gradient => Math.Round(gradient.Area.X)).Order()), "where the gradients start");
        True(page.Gradients.TrueForAll(gradient => gradient.Round && Math.Abs(gradient.Area.Width - 140) < 1.5), "round, and as wide as the column");
        True(page.Texts.TrueForAll(text => !text.Round), "no text is cut off");
        Equal(Texts(Made(true, radius: 0)[0].Texts, 0), Texts(page.Texts, 0));
    }

    [Theory]
    [InlineData(1, 300)]
    [InlineData(2, 140)]
    [InlineData(3, 86.67)]
    public static void APhotoIsMadeSmallerForTheWidthOfItsColumnAndADrawingFillsIt(int count, double width)
    {
        var doc = Doc(out var section);
        doc.MaxImageResolution = 50;
        var columns = section.AddColumns(count);
        columns.Gap = 20;
        (columns.AddImage(PdfImage.FromBytes(Photo.Value), 300, "The wall").SpaceBefore, var drawn) = (0, columns.AddImage(Drawing(), 300, "A drawing"));
        var pdf = PdfDocument.Open(TestOutput.Record(Saved(doc)));
        Equal("", Says(doc));
        var stored = pdf.Pages.SelectMany(page => page.Dictionary.GetDict("Resources")!.GetDict("XObject")!.Entries.Values).Select(value => (NuxPdf.Objects.PdfStream)value.Resolve()).ToList();
        Equal(Math.Round(width * 50 / 72), stored.Single(picture => picture.Dictionary.GetName("Subtype") == "Image").Dictionary.GetNumber("Width")!.Value, "pixels across");
        var boxes = doc.GetLayout().Boxes.Where(box => box.Kind == "ImageBlock").ToList();
        Equal(2, boxes.Count);
        foreach (var box in boxes) True(Math.Abs(box.Bounds.Width - width) < 0.01 && Math.Abs(box.Bounds.Height - width * 0.75) < 0.01, box.Bounds.ToString()!);
        True(ReferenceEquals(drawn, boxes[1].Source), "the block");
    }

    private const string Text = "## Sane\n\nsa ne **talomikerusa** ne [talosamineru](https://example.org/)\n\n- kerutalomine talomikerusa\n  1. sa talosamineru kerutalomine\n- [x] ne\n\n> sa kerutalomine talomikerusa\n>\n> - ne talosamineru\n\n"
        + "| Sane | Loke |\n|---|--:|\n| talomikerusa | 12 |\n| talosamineru | 7 |\n\n![A drawing](drawing)\n\n```\nsa ne\n```\n\nkerutalomine";

    private static Document MadeOfMarkdown(bool inColumns, string language = "qaa")
    {
        var doc = Doc(out var section, language: language, height: 220);
        section.AddHeading("Loke");
        BlockContainer to = inColumns ? section.AddColumns(2) : section;
        to.AddMarkdown(Text, 2, name => name == "drawing" ? Drawing() : null);
        return doc;
    }

    [Fact]
    public static void AMarkdownTextInColumnsHasAllOfItsPartsInTheReportInTheFileAndInRtf()
    {
        static string Kinds(LayoutReport report) => string.Join(" ", report.Boxes.Where(box => box.Kind != "TextColumns").GroupBy(box => box.Source!).Select(box => box.First().Kind));
        var doc = MadeOfMarkdown(true);
        (doc.PdfA, doc.PdfUA) = (PdfALevel.A2u, PdfUALevel.UA1);
        TestOutput.Record(doc.ToArray());
        Equal("", Says(doc));
        Equal(Kinds(MadeOfMarkdown(false).GetLayout()), Kinds(doc.GetLayout()));
        Equal(MadeOfMarkdown(false, "de-DE").ToRtf(), MadeOfMarkdown(true, "de-DE").ToRtf());
        byte[] expected = Saved(MadeOfMarkdown(true));
        var shared = MadeOfMarkdown(true);
        Parallel.For(0, 8, new ParallelOptions { MaxDegreeOfParallelism = 2 }, i => True(expected.AsSpan().SequenceEqual(Saved(shared)), $"file {i}"));
    }

    [Fact]
    public static void WhatAMarkdownTextLeavesOutIsToldOnceWithThePageOfItsColumn()
    {
        var doc = Doc(out var section, height: 160);
        var columns = section.AddColumns(2);
        columns.AddParagraph("sa");
        columns.AddPageBreak();
        columns.AddParagraph("sa");
        columns.AddColumnBreak();
        columns.AddMarkdown("sa ![The wall](wall) ne");
        _ = doc.ToArray();
        Equal((LayoutWarningKind.MarkdownLeftOut, 2), (Assert.Single(doc.Warnings).Kind, doc.Warnings[0].PageNumber));
    }

    // ---- with rare layouts (NUXPDF-268) ----------------------------------------------------------

    /// <summary>
    /// A paragraph that is laid out for page A-9 and starts on page A-10, with words that the patterns divide: the number is right and makes room for itself, and no word loses its
    /// hyphen or a part.
    /// </summary>
    [Theory]
    [InlineData(TextAlignment.Left)]
    [InlineData(TextAlignment.Justify)]
    public static void ALongerNumberMakesRoomForItselfBesideDividedWords(TextAlignment alignment)
    {
        int longer = 0, divided = 0;
        for (int more = 0; more < 60; more++)
        {
            var doc = Doc(out var s, width: 250 + more % 10 * 6, height: 300);
            (s.PageNumberFormat, s.FirstPageNumber) = ("A-1", 8);
            s.AddParagraph("sa").AddFootnote(string.Join("\n", Enumerable.Repeat("ne", 20 + more)));
            var p = s.AddParagraph("ta talomikerusa ne lo:");
            (p.PageBreakBefore, p.Alignment) = (true, alignment);
            p.AddPageNumber(new TextStyle { Bold = true }).AddText(" kerutalomine talomikerusane sa kerutalomine talosamineru talomikerusane sa ne talomikerusa kerutalomine");
            var pages = PageContent.OfAll(TestOutput.Record(doc.ToArray()));
            int page = pages.FindIndex(one => one.Texts.Exists(text => text.Value.Contains("lo:", StringComparison.Ordinal)));
            string read = string.Concat(pages.Skip(page).SelectMany(one => one.Texts).Where(text => text.Size > 10).Select(text => text.Read)).Replace("\u00AD", "");
            Assert.StartsWith($"ta talomikerusa ne lo:A-{8 + page} kerutalomine talomikerusane sa kerutalomine talosamineru talomikerusane sa ne talomikerusa kerutalomine", read);
            if (page == 2) longer++;
            foreach (var line in pages[page].Texts.Where(text => text.Size > 10 && text.Value.Trim().Length > 0).GroupBy(text => Math.Round(text.Y, 1)).Select(line => line.OrderBy(text => text.X).ToList()))
            {
                for (int i = 1; i < line.Count; i++) True(line[i].X >= line[i - 1].ShownRight - 0.3, $"{more}: \"{line[i].Value}\" is over \"{line[i - 1].Value}\"");
                if (line[^1].Value.EndsWith('-')) divided++;
            }
        }
        True(longer > 10 && divided > 20, $"{longer} longer numbers and {divided} divided words");
    }

    /// <summary>A long note of text in columns goes on over pages with headers of their own, and its last lines are above the footer of the last page, which is higher than the others.</summary>
    [Fact]
    public static void ALongNoteOfTextInColumnsEndsAboveTheFooterOfTheLastPage()
    {
        for (int lines = 10; lines < 70; lines++)
        {
            var doc = Doc(out var section, height: 260);
            section.PageSetup.HeaderDistance = section.PageSetup.FooterDistance = 10;
            section.EvenPageHeader.AddParagraph("7\n7\n7\n7");
            section.FirstPageHeader.AddParagraph("7");
            section.LastPageFooter.AddParagraph("9\n9\n9\n9\n9\n9");
            var columns = section.AddColumns(2);
            columns.AddParagraph(Words(12)).AddFootnote(string.Join("\n", Enumerable.Range(100, lines)));
            columns.AddParagraph(Words(12));
            var pages = PageContent.OfAll(TestOutput.Record(doc.ToArray()));
            var notes = pages.SelectMany(page => page.Texts).Where(text => text.Value.Trim().Length == 3 && text.Value.Trim().All(char.IsAsciiDigit)).Select(text => text.Value.Trim());
            Equal(string.Join(" ", Enumerable.Range(100, lines)), string.Join(" ", notes), "the lines of the note");
            for (int p = 0; p < pages.Count; p++)
            {
                var texts = pages[p].Texts.Where(text => text.Value.Trim().Length > 0).ToList();
                double foot = texts.Where(text => text.Value.Trim() == "9").Select(text => text.Y - text.Ascent).DefaultIfEmpty(240).Min(), head = texts.Where(text => text.Value.Trim() == "7").Select(text => text.Y).DefaultIfEmpty(0).Max();
                foreach (var text in texts.Where(text => text.Artifact is null && text.Value.Trim() is not ("7" or "9"))) True(text.Y < foot + 0.1 && text.Y > head, $"{lines} lines: \"{text.Value}\" on page {p + 1} is in the header or the footer");
            }
        }

        static string Words(int count) => string.Join(' ', Enumerable.Repeat("talomikerusa ne", count));
    }

    /// <summary>
    /// References in columns to what stands behind them. viii is wider than ix, so that a reference can bring its own target to another page, where it is shorter again: such
    /// a document never settles, and its columns are made equally high in each pass. It ends all the same.
    /// </summary>
    [Fact]
    public static async Task NumbersThatNeverSettleInColumnsEnd()
    {
        int wrong = 0, right = 0;
        for (int more = 0; more < 60; more++)
        {
            var doc = Doc(out var section, height: 160);
            (section.PageNumberFormat, section.FirstPageNumber) = ("i", 7);
            section.LastPageFooter.AddParagraph("ne\nne");
            section.AddTableOfContents();
            var columns = section.AddColumns(2);
            for (int i = 0; i < 5 + more / 6; i++) columns.AddParagraph("sa talomikerusa " + new string('i', more % 6)).AddPageReference("to").AddText(" kerutalomine ").AddPageReference("to").AddText(" ne");
            columns.AddHeading("Loke", 1).Bookmark = "to";
            columns.AddParagraph("ta").AddFootnote("ne\nne");
            byte[] file = await Task.Run(doc.ToArray, TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);
            var pages = PageContent.OfAll(TestOutput.Record(file));
            string on = new[] { "vii", "viii", "ix", "x", "xi" }[pages.FindIndex(page => page.Texts.Exists(text => text.Font.Contains("Bold", StringComparison.Ordinal) && text.Value.Contains("Loke", StringComparison.Ordinal)))];
            foreach (Match match in Regex.Matches(string.Concat(pages.SelectMany(page => page.Texts).Select(text => text.Read)).Replace("\u00AD", ""), "kerutalomine ([ivx]+) ?ne")) if (match.Groups[1].Value == on) right++; else wrong++;
        }
        True(right > 300 && wrong <= right / 20, $"{right} references are right and {wrong} are not");
    }

    // ---- all of it, at random -----------------------------------------------------------------

    /// <summary>
    /// The document of a number. Each word is another one: a capital, and eight letters at least before it can be divided, by which it is known where it starts.
    /// "Xtalomike=3;" is a reference to the page of a word, "Ztalomike=3;" the number of the page that a paragraph of the full width starts on, by its first word, and
    /// "Ytalomike=3;" that of the page it stands on itself, as in columns, boxes, cells and notes.
    /// </summary>
    private sealed class Made
    {
        public sealed record Run(int Count, double Width, double Gap, List<string> Words);

        public readonly Document Doc;
        /// <summary>The words of paragraphs, lists, headings and quotations, which follow one another down the columns.</summary>
        public readonly List<Run> Runs = [];
        public readonly List<string> Words = [], Repeated = [], Headings = [];
        public readonly List<(Paragraph In, int Number)> Refer = [];
        public int Contents, Pictures, FirstNumber = 1, OwnNumbers;
        public readonly double Bottom;
        private readonly Random _r;
        private readonly PdfImage _photo = PdfImage.FromBytes(Photo.Value), _drawing;
        private readonly bool _notes;
        private Run _run = null!;
        private bool _inColumns;

        public Made(int number, bool vector, string language = "qaa")
        {
            _r = new Random(number);
            // A drawing, or the photo in its place: nothing else is another one then.
            _drawing = vector ? Drawing() : _photo;
            double width = 480 + _r.Next(120), height = 200 + _r.Next(400);
            Bottom = height + Margin;
            Doc = new Document { Title = "All of it", Language = language, FontSize = 7, PageSetup = new PageSetup { Size = new PageSize(width + 2 * Margin, height + 2 * Margin), Margins = new Margins(Margin) } };
            Doc.Hyphenation.Add(Patterns(language, before: 8));
            Doc.Tagged = true;
            if (_r.Next(3) > 0) Doc.MaxImageResolution = 50 + _r.Next(100);
            foreach (var style in new[] { Doc.Styles.Heading1, Doc.Styles.Heading2, Doc.Styles.Heading3, Doc.Styles.Heading4, Doc.Styles.Heading5, Doc.Styles.Heading6 }) style.FontSize = 8;
            _notes = _r.Next(3) == 0;
            for (int s = 1 + _r.Next(2); s > 0; s--)
            {
                var section = Doc.AddSection();
                if (Doc.Sections.Count == 1 && _r.Next(2) == 0) section.FirstPageNumber = FirstNumber = new[] { 8, 97, 998 }[_r.Next(3)];
                section.AddHeading("sa");
                section.Header.AddParagraph("7 7 7");
                if (_r.Next(3) == 0) section.Footer.AddParagraph("9 9 9 ").AddPageNumber();
                // Of other heights than those of the other pages.
                if (_r.Next(4) == 0) for (int k = _r.Next(5); k >= 0; k--) section.FirstPageHeader.AddParagraph("7 7 7");
                if (_r.Next(4) == 0) for (int k = _r.Next(5); k >= 0; k--) section.EvenPageHeader.AddParagraph("7 7 7");
                if (_r.Next(3) == 0) for (int k = _r.Next(7); k >= 0; k--) section.LastPageFooter.AddParagraph("9 9 9");
                for (int part = 1 + _r.Next(3); part > 0; part--)
                {
                    Runs.Add(_run = new(1, width, 0, []));
                    _inColumns = false;
                    if (_r.Next(5) == 0) { section.AddTableOfContents(); Contents++; }
                    for (int b = _r.Next(4); b > 0 && Words.Count < 1500; b--) Block(section, 0);
                    int count = 1 + _r.Next(3);
                    _inColumns = true;
                    var columns = section.AddColumns(count);
                    columns.Gap = 10 + _r.Next(15);
                    if (_r.Next(3) == 0) columns.Line = PdfPen.Black(0.5);
                    Runs.Add(_run = new(count, (width - (count - 1) * columns.Gap) / count, columns.Gap, []));
                    for (int b = 1 + _r.Next(14); b > 0 && Words.Count < 1500; b--) // there are 2,401 starts of words
                        if (_r.Next(14) == 0) columns.AddColumnBreak();
                        else if (_r.Next(30) == 0) columns.AddPageBreak();
                        else Block(columns, 0);
                }
            }
            foreach (var (paragraph, from) in Refer)
            {
                string to = Headings.Count > 0 ? Headings[from % Headings.Count] : "";
                if (to.Length > 0) paragraph.AddText(" X" + to[..8].ToLowerInvariant() + "=").AddPageReference(to).AddText(";");
            }
        }

        private string Word(bool ordered = true)
        {
            int n = Words.Count;
            var word = new StringBuilder();
            foreach (int by in new[] { 343, 49, 7, 1 }) word.Append(Syllables[n / by % 7]);
            for (int more = _r.Next(3) == 0 ? _r.Next(9) : _r.Next(3); more > 0; more--) word.Append(Syllables[_r.Next(7)]);
            word[0] = char.ToUpperInvariant(word[0]);
            Words.Add(word.ToString());
            if (ordered) _run.Words.Add(Words[^1]);
            return Words[^1];
        }

        private string Several(int most, bool ordered = true) => string.Join(' ', Enumerable.Range(0, 1 + _r.Next(most)).Select(_ => Word(ordered)));

        private void Text(BlockContainer to, int most, bool ordered)
        {
            int before = Words.Count;
            var p = to.AddParagraph(Several(most, ordered));
            string first = Words[before];
            (p.Alignment, p.WidowControl, p.KeepWithNext) = (_r.Next(2) == 0 ? TextAlignment.Justify : TextAlignment.Left, _r.Next(4) > 0, _r.Next(12) == 0);
            if (_r.Next(8) == 0) (p.Borders, p.Padding) = (Borders.All(PdfPen.Black(0.5)), 2);
            if (_r.Next(4) == 0) OwnNumber(p, ordered && !_inColumns ? 'Z' : 'Y', first);
            if (_notes && _r.Next(4) == 0)
            {
                // One in ten goes on over pages.
                var note = new Paragraph(Several(_r.Next(10) == 0 ? 150 : 12, ordered: false));
                if (_r.Next(3) == 0) OwnNumber(note, 'Y', Words[^1]);
                p.AddFootnote(note);
            }
            if (_r.Next(6) == 0) Refer.Add((p, _r.Next(1000)));
        }

        private void OwnNumber(Paragraph to, char kind, string word)
        {
            OwnNumbers++;
            to.AddText($" {kind}{word[..8].ToLowerInvariant()}=").AddPageNumber().AddText("; ne sa");
        }

        private void Picture(BlockContainer to)
        {
            to.AddImage(_r.Next(2) == 0 ? _photo : _drawing, 40 + _r.Next(300), "A picture");
            Pictures++;
        }

        private void Block(BlockContainer to, int depth)
        {
            switch (_r.Next(12))
            {
                case < 4: Text(to, 60, depth == 0); break;
                case 4:
                    var heading = to.AddHeading(Word(depth == 0), 1 + _r.Next(2));
                    Headings.Add(heading.Bookmark = Words[^1]);
                    break;
                case 5: Picture(to); break;
                case 6 or 7 when depth == 0: Markdown(to); break;
                case 8 when depth == 0:
                    var kept = to.AddKeepTogether();
                    for (int k = 1 + _r.Next(3); k > 0; k--) Text(kept, 12, ordered: true);
                    if (_r.Next(3) == 0) Headings.Add(kept.AddHeading(Word(), 2).Bookmark = Words[^1]);
                    break;
                case 9 or 10 when depth == 0:
                    var side = to.AddSideBySide();
                    side.Gap = 6;
                    for (int k = 1 + _r.Next(2); k > 0; k--)
                    {
                        var box = side.AddBox();
                        (box.CornerRadius, box.Background, box.Padding) = (_r.Next(25), Yellow, 3);
                        if (_r.Next(2) == 0) box.BackgroundEnd = PdfColor.White;
                        if (_r.Next(2) == 0) box.Border = PdfPen.Black(0.5);
                        for (int b = 1 + _r.Next(4); b > 0; b--) Block(box, 1);
                    }
                    break;
                case 11 when depth == 0:
                    var table = to.AddTable();
                    table.CellPadding = 2;
                    table.AddColumn();
                    table.AddColumn();
                    if (_r.Next(2) == 0)
                    {
                        table.AddHeaderRow(Word(false), Word(false));
                        Repeated.AddRange(Words.TakeLast(2));
                    }
                    for (int k = 1 + _r.Next(25), joined = 0; k > 0; k--)
                    {
                        var row = table.AddRow();
                        if (joined > 0) joined--;
                        else
                        {
                            Text(row.AddCell(), 3, ordered: false);
                            if (k > 3 && _r.Next(6) == 0) row.Cells[0].RowSpan = 1 + (joined = 1 + _r.Next(2));
                        }
                        var cell = row.AddCell();
                        if (_r.Next(10) == 0) cell.AddSpacer(_r.Next(60));
                        switch (_r.Next(8))
                        {
                            case 0:
                                var box = cell.AddSideBySide().AddBox();
                                (box.CornerRadius, box.Background, box.BackgroundEnd, box.Padding) = (_r.Next(15), Yellow, PdfColor.White, 2);
                                Text(box, 5, ordered: false);
                                break;
                            case 1: cell.AddMarkdown($"**{Word(false)}** {Several(4, false)}\n\n- {Several(3, false)}"); break;
                            default: Text(cell, 3, ordered: false); break;
                        }
                    }
                    break;
                default: Text(to, 8, depth == 0); break;
            }
        }

        private void Markdown(BlockContainer to)
        {
            var text = new StringBuilder();
            for (int k = 1 + _r.Next(6); k > 0; k--)
            {
                if (text.Length > 0) text.Append("\n\n");
                switch (_r.Next(9))
                {
                    case 0:
                        text.Append(new string('#', 1 + _r.Next(2))).Append(' ').Append(Word());
                        _markdownHeadings.Add(Words[^1]);
                        break;
                    case 1: text.Append("- ").Append(Several(9)).Append("\n  - ").Append(Several(9)).Append("\n    1. ").Append(Several(9)).Append("\n- [x] ").Append(Several(9)); break;
                    case 2: text.Append("> ").Append(Several(20)).Append("\n>\n> - ").Append(Several(9)); break;
                    case 3:
                        text.Append("| ").Append(Word(false)).Append(" | ").Append(Word(false)).Append(" |\n|---|--:|");
                        Repeated.AddRange(Words.TakeLast(2));
                        for (int row = 1 + _r.Next(6); row > 0; row--) text.Append("\n| ").Append(Several(3, false)).Append(" | ").Append(Several(2, false)).Append(" |");
                        break;
                    case 4: text.Append("![A picture](").Append(_r.Next(2) == 0 ? "photo" : "drawing").Append(')'); Pictures++; break;
                    case 5: text.Append("```\n").Append(string.Join('\n', Enumerable.Range(0, 1 + _r.Next(5)).Select(_ => Word(false)[..8]))).Append("\n```"); break;
                    case 6: text.Append("---"); break;
                    default: text.Append("**").Append(Word()).Append("** ").Append(Several(30)); break;
                }
            }
            foreach (var block in to.AddMarkdown(text.ToString(), 1, name => name == "photo" ? _photo : _drawing))
                if (block is ImageBlock image) image.Width = 100;
                // Columns of equal width, so that the start of each word has room.
                else if (block is Table table) foreach (var column in table.Columns) column.Weight = 1;
        }
        private readonly List<string> _markdownHeadings = [];
        public int InContents(string word) => Headings.Contains(word) || _markdownHeadings.Contains(word) ? Contents : 0;
    }

    [GeneratedRegex("[A-Z][a-z]{7,}")]
    private static partial Regex WholeWord();
    [GeneratedRegex("(?<!X)[TLMKRSN][a-z]{7}")]
    private static partial Regex StartOfWord();
    [GeneratedRegex(@"([XYZ])([a-z]{8})=(\d+);")]
    private static partial Regex Reference();
    [GeneratedRegex(@"([TLMKRSN][a-z]{7})[a-z]*[ .]*\.[ .]*(\d+)$")]
    private static partial Regex Entry();

    private static string? FaultOf(int number, int[] counts)
    {
        var made = new Made(number, vector: false);
        if (number % 3 == 0) (made.Doc.PdfA, made.Doc.PdfUA) = (PdfALevel.A2u, PdfUALevel.UA1);
        byte[] file = TestOutput.Record(made.Doc.ToArray());
        // The start of a word has room in each column. On a low page a picture in a box can leave the note of the text beside or above it no room.
        foreach (var warning in made.Doc.Warnings)
            if (warning.Kind != LayoutWarningKind.KeepTogetherDivided && !(warning.Kind == LayoutWarningKind.FootnoteOnLaterPage && made.Bottom - Margin < 320)) return $"{warning.Kind}: {warning.Message}";

        // The tags have each word once and whole, and those of a heading once more for each table of contents.
        var pdf = PdfDocument.Open(file);
        var told = WholeWord().Matches(TagTree.Of(pdf).Replace("\u00AD", "").Replace("\" \"", "")).GroupBy(match => match.Value).ToDictionary(group => group.Key, group => group.Count());
        foreach (string word in made.Words)
        {
            // A line of code has the start of its word.
            int times = told.GetValueOrDefault(word) + (word.Length > 8 ? told.GetValueOrDefault(word[..8]) : 0);
            if (times != 1 + made.InContents(word)) return $"{word} is in the tags {times} times, not {1 + made.InContents(word)}";
        }

        // Where each word starts on the pages, and how often.
        var pages = pdf.Pages.Select(PageContent.WithoutCircles).ToList();
        var starts = new Dictionary<string, List<(int Page, double X, double Y, bool Artifact)>>();
        var references = new List<(string Word, int Page)>();
        int own = 0;
        for (int p = 0; p < pages.Count; p++)
        {
            foreach (var line in pages[p].Texts.GroupBy(text => Math.Round(text.Y * 4)))
            {
                var (all, places) = (new StringBuilder(), new List<(int, double, double, bool)>());
                foreach (var run in line.OrderBy(run => run.X))
                {
                    if (run.Y > made.Bottom + 0.01 && run.Artifact is null) return $"\"{run.Value}\" on page {p + 1} is beneath the foot of the page";
                    for (int k = 0; k < run.Value.Length; k++) places.Add((p, run.Starts[k], run.Y, run.Artifact != null));
                    all.Append(run.Value);
                }
                string shown = all.ToString();
                if (Entry().Match(shown) is { Success: true } entry)
                {
                    references.Add((entry.Groups[1].Value, int.Parse(entry.Groups[2].Value) - made.FirstNumber + 1));
                    counts[1]++;
                    continue;
                }
                foreach (Match match in Reference().Matches(shown))
                {
                    int says = int.Parse(match.Groups[3].Value) - made.FirstNumber + 1;
                    if (match.Groups[1].Value != "X") own++;
                    if (match.Groups[1].Value != "Y") references.Add((char.ToUpperInvariant(match.Groups[2].Value[0]) + match.Groups[2].Value[1..], says));
                    else if (says != p + 1) return $"{match.Value} is on page {p + 1}, the first being {made.FirstNumber}";
                    counts[0]++;
                }
                foreach (Match match in StartOfWord().Matches(shown))
                {
                    if (!starts.TryGetValue(match.Value, out var seen)) starts[match.Value] = seen = [];
                    seen.Add(places[match.Index]);
                }
            }
            // Nothing of the text or the notes is behind the header or the footer.
            var body = pages[p].Texts.Where(text => StartOfWord().IsMatch(text.Value)).ToList();
            foreach (var text in pages[p].Texts)
                if (text.Value.StartsWith("7 7", StringComparison.Ordinal) && body.Exists(run => run.Y < text.Y + 1) || text.Value.StartsWith("9 9", StringComparison.Ordinal) && body.Exists(run => run.Y > text.Y - 1)) return $"the text of page {p + 1} is in its header or footer";
            foreach (var picture in pages[p].Pictures) if (picture.Area.Bottom > made.Bottom + 0.01 || picture.Area.X < Margin - 0.01) return $"a picture on page {p + 1} is not in its place: {picture.Area}";
        }
        if (own != made.OwnNumbers) return $"{own} page numbers of {made.OwnNumbers} are there whole";
        foreach (string word in made.Words)
        {
            int times = starts.GetValueOrDefault(word[..8])?.Count ?? 0;
            if (made.Repeated.Contains(word) ? times < 1 : times != 1) return $"{word} is on the pages {times} times";
        }
        foreach (var (word, page) in references) if (starts[word][0].Page + 1 != page) return $"{word} is on page {starts[word][0].Page + 1}, and a reference says {page}";
        if (pages.Sum(page => page.Pictures.Count) != made.Pictures) return $"{pages.Sum(page => page.Pictures.Count)} pictures of {made.Pictures}";

        // Down each column and on in the next one.
        (int, double) before = default;
        foreach (var run in made.Runs.Where(run => run.Words.Count > 0))
        {
            (int Page, int Column, double Y, double X) last = default;
            double lowest = 0;
            foreach (string word in run.Words)
            {
                var at = starts[word[..8]][0];
                int column = (int)((at.X - Margin + 0.5) / (run.Width + run.Gap));
                var now = (at.Page, column, Math.Round(at.Y, 2), at.X);
                if (now.CompareTo(last) <= 0) return $"{word} at {now} does not follow the text before it at {last}";
                if (column >= run.Count) return $"{word} is beside the columns";
                if ((at.Page, at.Y + 0.5).CompareTo(before) < 0) return $"{word} is not beneath what is above its columns";
                if (column > 0) counts[2]++;
                lowest = at.Page > last.Page ? at.Y : Math.Max(lowest, at.Y);
                last = now;
            }
            before = (last.Page, lowest);
        }
        foreach (var page in pages) counts[3] += page.Texts.Count(text => text.ActualText == "\u00AD");
        counts[4] += made.Pictures;
        counts[5] += made.Doc.Warnings.Count;

        // With drawings in place of the photo everything stands where it did.
        var drawn = new Made(number, vector: true);
        var (one, other) = (drawn.Doc.GetLayout().Boxes, new Made(number, vector: false).Doc.GetLayout().Boxes);
        if (one.Count != other.Count) return "another layout with drawings";
        foreach (var (a, b) in one.Zip(other))
            if ((a.Kind, a.Text, a.PageNumber) != (b.Kind, b.Text, b.PageNumber) || Math.Abs(a.Bounds.X - b.Bounds.X) + Math.Abs(a.Bounds.Y - b.Bounds.Y) + Math.Abs(a.Bounds.Width - b.Bounds.Width) + Math.Abs(a.Bounds.Height - b.Bounds.Height) > 0.01)
                return $"with drawings {a} and not {b}";
        _ = drawn.Doc.ToArray();
        string rtf = new Made(number, vector: number % 2 == 0, "de-DE").Doc.ToRtf();
        foreach (string word in made.Words) if (!rtf.Contains(word[..8], StringComparison.Ordinal)) return $"{word} is not in the RTF";
        return null;
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public static async Task NothingIsLostOrDoubledOrOutOfOrderWithAllOfItInColumns(int part)
    {
        // NUXPDF_ALL_OF_IT: another number of documents, for a long search.
        int cases = LongRun.Cases(int.TryParse(Environment.GetEnvironmentVariable("NUXPDF_ALL_OF_IT"), out int asked) ? asked : 40);
        var counts = new int[6];
        var faults = new List<string>();
        for (int number = part * 1_000_000; number < part * 1_000_000 + cases; number++)
        {
            string? fault;
            try
            {
                int one = number;
                fault = await Task.Run(() => FaultOf(one, counts), TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(120), TestContext.Current.CancellationToken);
            }
            catch (Exception e) when (e is not (OutOfMemoryException or OperationCanceledException)) { fault = e.GetType().Name + ": " + e.Message + e.StackTrace?.Split('\n')[0]; }
            if (fault != null) faults.Add($"document {number}: {fault}");
        }
        True(faults.Count == 0, $"{faults.Count} of {cases}\n" + string.Join("\n", faults.Take(25)));
        True(counts[0] > cases / 4 && counts[1] > cases / 4 && counts[2] > 10 * cases && counts[3] > cases && counts[4] > cases, "too few to say anything: " + string.Join(", ", counts));
    }
}
