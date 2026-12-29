using System.Collections;
using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// A long text that is one piece, in a table cell or as a heading, costs what a plain paragraph of the same text costs,
/// and a link over many lines does not write its address for each (NUXPDF-171).
/// </summary>
public static class LongTextCostTests
{
    private static long Allocated(Document doc)
    {
        long before = GC.GetAllocatedBytesForCurrentThread();
        doc.Render();
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    [Theory]
    [InlineData("heading")]
    [InlineData("cell")]
    [InlineData("heading in a cell")]
    [InlineData("cell of a table in a cell")]
    [InlineData("cell over two rows")]
    [InlineData("cell beneath a header row")]
    public static void TheLinesLeftAreNotCopiedForEveryPage(string where)
    {
        Document Of(int lines)
        {
            string text = string.Concat(Enumerable.Repeat("a\n", lines));
            var doc = new Document { Font = PdfFontFamily.Helvetica, FontSize = 10 };
            var section = doc.AddSection();
            if (where == "heading") { section.AddHeading(text); return doc; }
            var table = section.AddTable();
            if (where == "cell beneath a header row") table.AddHeaderRow("h");
            var row = table.AddRow();
            switch (where)
            {
                case "heading in a cell": row.AddCell().AddHeading(text); break;
                case "cell of a table in a cell": row.AddCell().AddTable().AddRow(text); break;
                case "cell over two rows": row.AddCell(text, 1, 2); row.AddCell("b"); table.AddRow().AddCell("c"); break;
                default: row.AddCell(text); break;
            }
            return doc;
        }
        Of(100).Render();
        // Four times the lines took nine to thirteen times the memory.
        long few = Allocated(Of(30_000)), many = Allocated(Of(120_000));
        True(many <= 5 * few, $"{where}: 120,000 lines allocated {many:N0} bytes and 30,000 allocated {few:N0}");
    }

    /// <summary>Page references behind a tab whose stop they end at cost what they cost behind another one: each word beside them was looked for among all of the paragraph (NUXPDF-268).</summary>
    [Fact]
    public static void ReferencesAtTheirStopsAreNotLookedForAmongAll()
    {
        Document Of(TabAlignment alignment)
        {
            var doc = new Document { Font = PdfFontFamily.Helvetica, FontSize = 10 };
            var p = doc.AddSection().AddParagraph();
            p.TabStops.Add(new TabStop(300, alignment));
            p.Bookmark = "here";
            for (int i = 0; i < 16_000; i++) p.AddText("a\ton page ").AddPageReference("here").AddText("\n");
            return doc;
        }
        Document right = Of(TabAlignment.Right), left = Of(TabAlignment.Left);
        double ratio = ThreadCpu.Ratio(() => right.Render(), () => left.Render(), pairs: 5);
        InTime(ratio < 2, $"references that end at a tab stop take {ratio:0.0} times what others take");
    }

    private sealed class Block : Fragment
    {
        public override void Draw(PdfGraphics g, double x, double y, RenderContext? rc) { }
    }

    /// <summary>
    /// What is far down in a long cell or paragraph is not looked at for each page: once the first page is divided, the
    /// heights there are spoiled, and every page up to them comes out as it should.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void WhatIsLeftIsNotAddedUpForEveryPage(bool paragraph)
    {
        const int count = 20_000, far = 15_000, onAPage = 20;
        Fragment whole, last;
        if (paragraph)
        {
            var lines = Enumerable.Range(0, count).Select(_ => new LineFragment { Height = 10 }).ToList();
            last = lines[far];
            whole = new BorderedParagraphFragment { Lines = lines }.Measure();
        }
        else
        {
            var content = Enumerable.Range(0, count).Select(_ => (Fragment)new Block { Height = 10 }).ToList();
            last = content[far];
            var row = new RowFragment { Cells = { new RowFragment.CellBox { Content = content } } };
            row.Finish(0);
            whole = row;
        }
        var left = whole;
        for (int page = 1; page <= 500; page++)
        {
            var (head, tail) = left.Split(onAPage * 10)!.Value;
            Equal(onAPage * 10.0, head.Height, $"the part on page {page}");
            True(Math.Abs((count - onAPage * page) * 10.0 - tail!.Height) < 0.01, $"what is left after page {page} is {tail.Height} points high");
            if (page == 1) last.Height = double.NaN;
            left = tail;
        }
    }

    // Headings in a cell are kept each with the next, and what they need to start is asked for on each page.
    [Fact]
    public static void ALongRunOfKeptPiecesIsNotGoneThroughForEveryPage()
    {
        const int count = 20_000, onAPage = 20;
        var content = Enumerable.Range(0, count).Select(i => (Fragment)new Block { Height = 9, TopSpace = 1, KeepWithNext = i != 18_000 }).ToList();
        var row = new RowFragment { SplitEagerly = true, Cells = { new RowFragment.CellBox { Content = content } } };
        row.Finish(0);
        Fragment left = row;
        for (int placed = onAPage; placed <= 17_900; placed += onAPage)
        {
            left = left.Split(onAPage * 10)!.Value.Tail!;
            if (placed == onAPage) content[17_000].Height = double.NaN;
            int run = 18_000 - placed + 1; // with the piece that ends it
            if (run > Remainder<Fragment>.Long + 1) True(Math.Abs(run * 10 - 1 - left.MinimumHeight) < 0.01, $"after {placed} pieces the rest needs {left.MinimumHeight}");
            if (placed == 16_980) content[17_000].Height = 9;
        }
        Equal(101 * 10 - 1.0, left.MinimumHeight, "what the last 101 pieces of the run need");
    }

    // The end of a long text is added up line by line, as a short text is, so that the place of what follows it is the same to the last bit.
    [Fact]
    public static void TheEndOfALongTextHasTheHeightOfItsLines()
    {
        var heights = new Random(1);
        var lines = Enumerable.Range(0, 5000).Select(_ => new LineFragment { Height = 9 + heights.NextDouble() }).ToList();
        Fragment? left = new BorderedParagraphFragment { Lines = lines, BottomInset = 1.1, SpaceAfter = 2.3 }.Measure();
        int from = 0, exact = 0;
        while (left.Split(700) is { Tail: { } tail } parts)
        {
            from += ((BorderedParagraphFragment)parts.Head).Lines.Count;
            var rest = (BorderedParagraphFragment)tail;
            Equal(lines.Count - from, rest.Lines.Count, "lines left");
            True(ReferenceEquals(lines[from], rest.Lines[0]) && ReferenceEquals(lines[^1], rest.Lines[^1]), "the lines left are the last");
            double sum = 1.1;
            for (int i = from; i < lines.Count; i++) sum += lines[i].Height;
            Near(sum + 2.3, rest.Height, $"height from line {from}");
            if (rest.Lines.Count <= Remainder<LineFragment>.Long)
            {
                exact++;
                Equal(sum + 2.3, rest.Height, $"height from line {from}, to the last bit");
            }
            left = tail;
        }
        True(exact > 5, $"{exact} parts compared to the last bit");
    }

    // Where nothing more of a cell has room beside the cells of its row, what is left of a divided piece is still that.
    [Fact]
    public static void WhatIsLeftOfWhatIsLeft()
    {
        var pieces = Enumerable.Range(0, 4).Select(_ => (Fragment)new Block { Height = 10 }).ToList();
        Fragment rest = new Block { Height = 4 }, less = new Block { Height = 1 };
        var left = Remainder<Fragment>.After(pieces, 2, rest);
        Assert.Equal([rest, pieces[2], pieces[3]], left);
        Assert.Equal([rest, pieces[2], pieces[3]], Remainder<Fragment>.After(left, 0));
        Assert.Equal([less, pieces[2], pieces[3]], Remainder<Fragment>.After(left, 1, less));
        Assert.Equal([pieces[2], pieces[3]], Remainder<Fragment>.After(left, 1));
        Assert.Equal([less, pieces[3]], Remainder<Fragment>.After(left, 2, less));
        Assert.Empty(Remainder<Fragment>.After(left, 3));
    }

    /// <summary>A list that counts how often one of its pieces is asked for.</summary>
    private sealed class Counted(List<Fragment> pieces) : IReadOnlyList<Fragment>
    {
        public int Asked;
        public int Count => pieces.Count;
        public Fragment this[int index] { get { Asked++; return pieces[index]; } }
        public IEnumerator<Fragment> GetEnumerator() => pieces.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    // On a page with room for less than a line, that is asked for every line of a table in a cell.
    [Fact]
    public static void WhetherARowPassesThePageIsFoundWithoutGoingThroughAllOfIt()
    {
        var content = new Counted(Enumerable.Range(0, 5000).Select(_ => (Fragment)new LineFragment { Height = 10 }).ToList());
        var row = new RowFragment { Cells = { new RowFragment.CellBox { Content = content } } };
        True(RowFragment.LastShown(row, 45) > 45, "a line is beneath the limit");
        True(content.Asked < 20, $"{content.Asked} pieces were looked at");
        Near(49_990, RowFragment.LastShown(row, 1e9), "where the last line starts");
    }

    private static List<PdfDictionary> Links(PdfDocument pdf) =>
        pdf.Pages.SelectMany(page => page.Dictionary.GetArray("Annots")?.Items ?? []).Select(item => (PdfDictionary)item.Resolve()).ToList();

    [Fact]
    public static void ALongAddressIsNotWrittenForEveryLineOfItsLink()
    {
        const int lines = 3000;
        string address = "https://example.com/" + new string('a', 20_000);
        var doc = new Document { Font = PdfFontFamily.Helvetica, Tagged = true, Title = "t", Language = "en" };
        doc.AddSection().AddParagraph().AddLink(string.Concat(Enumerable.Repeat("a\n", lines)), address);
        long before = GC.GetAllocatedBytesForCurrentThread();
        var rendered = doc.Render();
        byte[] bytes = TestOutput.Record(rendered.ToArray());
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        // It was 410 MB: 3,000 addresses of 20,000 characters, each held more than once on its way to the file.
        True(allocated < 100L << 20, $"{allocated:N0} bytes were allocated");

        var back = PdfDocument.Open(bytes);
        var links = Links(back);
        Equal(lines, links.Count, "areas, one for each line:");
        var actions = links.Select(link => link.GetDict("A")!).Distinct(ReferenceEqualityComparer.Instance).Cast<PdfDictionary>().ToList();
        True(actions.Count <= 5, $"{actions.Count} actions hold the address");
        Assert.All(actions, action => { Equal("URI", action.GetName("S")); Equal(address, action.GetText("URI")); });

        // The action that links share stays with those that stay, and goes with those that are copied.
        var copy = new PdfDocument();
        copy.ImportPages(back, 2, 3);
        back.RemovePage(0);
        foreach (var part in new[] { RoundTrip(back), RoundTrip(copy) })
        {
            True(Links(part).Count > 100, "links are left");
            Assert.All(Links(part), link => Equal(address, link.GetDict("A")!.GetText("URI")));
        }
    }

    [Fact]
    public static void AnOrdinaryLinkHasAnActionOfItsOwn()
    {
        // Two lines of a link with a long address, and many with a short one.
        foreach (var (length, count) in new[] { (2000, 2), (256, 1000) })
        {
            string address = "https://example.com/".PadRight(length, 'a');
            var pdf = new PdfDocument();
            var page = pdf.AddPage();
            for (int i = 0; i < count; i++) page.AddLink(new PdfRect(10, 10, 20, 20), address);
            var links = Links(pdf);
            Equal(count, links.Count);
            Assert.All(links, link => { True(link["A"] is PdfDictionary, "the action is in the link"); Equal(address, link.GetDict("A")!.GetText("URI")); });
        }
    }
}
