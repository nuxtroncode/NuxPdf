using System.Diagnostics;
using System.Text;
using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>
/// Page content refuses a number beyond what a reader reads, and one that is not a number (NUXPDF-88). Sizes of
/// nothing, or of almost nothing, must never lead the layout to such a number: what laid out before, lays out. Nor
/// may they lead it to more work than memory holds: a loop whose count is a length divided by such a size, as the
/// dots of a leader are, is bounded by a width the developer does not choose (NUXPDF-91). Nor may many leaders, or
/// spans of any number: a leader is one item whatever its dots, and a span is refused or costs what a small one does
/// (NUXPDF-92).
/// </summary>
public static class TinySizeTests
{
    /// <summary>A size that is nothing, almost nothing, small, or an ordinary one.</summary>
    private static double Tiny(Random r, double ordinary) => r.Next(6) switch
    {
        0 => 0,
        1 => 1e-9,
        2 => 0.001,
        3 => 0.3,
        4 => 0.01,
        _ => ordinary,
    };

    /// <summary>The same for a size of text or a height of lines, which cannot be nothing: the least there is stands for it.</summary>
    private static double Least(Random r, double ordinary) => Math.Max(double.Epsilon, Tiny(r, ordinary));

    private static string Words(Random r)
    {
        var sb = new StringBuilder();
        for (int i = 1 + r.Next(14); i > 0; i--) sb.Append(r.Next(8) == 0 ? "\t" : "word" + r.Next(100)).Append(r.Next(10) == 0 ? "­" : " ");
        return sb.ToString();
    }

    private static void Paragraph(BlockContainer c, Random r)
    {
        var p = r.Next(8) == 0 ? c.AddHeading(Words(r), 1 + r.Next(3)) : c.AddParagraph();
        for (int k = 1 + r.Next(3); k > 0; k--)
            p.AddText(Words(r), new TextStyle { FontSize = r.Next(3) == 0 ? null : Least(r, 11), Bold = r.Next(3) == 0, Superscript = r.Next(8) == 0 ? true : null });
        p.Alignment = r.Next(2) == 0 ? TextAlignment.Justify : (TextAlignment)r.Next(4);
        p.LineSpacing = Tiny(r, 1.2);
        if (r.Next(3) == 0) p.LineHeight = Least(r, 14);
        p.LeftIndent = Tiny(r, 10);
        p.FirstLineIndent = Tiny(r, 10);
        p.SpaceBefore = Tiny(r, 4);
        p.SpaceAfter = Tiny(r, 4);
        if (r.Next(4) == 0)
        {
            // Leaders too: in text of almost no size they would be more dots than memory holds.
            p.TabStops.Add(new TabStop(Tiny(r, 100), (TabAlignment)r.Next(3), (TabLeader)r.Next(2)));
            if (r.Next(2) == 0) p.TabStops.Add(TabStop.RightEdge(TabLeader.Dots));
            p.AddTab().AddText("x", new TextStyle { FontSize = Least(r, 11) }).AddTab().AddPageNumber();
        }
        if (r.Next(5) == 0) p.ListMarker = "•";
        // A kept paragraph of more lines than one is divided between pages as a paragraph with borders is (NUXPDF-70).
        if (r.Next(3) == 0) { p.KeepWithNext = true; p.AddLineBreak().AddText(Words(r)); }
        if (r.Next(4) == 0) p.Borders = Borders.All(new PdfPen(PdfColor.Black, Tiny(r, 1)));
    }

    /// <summary>
    /// A cell of a span of any number. One below 1 or beyond the 1,000 columns of a table is refused, and a cell of
    /// one column and row is made in its place; the cells of a row cover 1,000 columns at most together.
    /// </summary>
    private static TableCell Cell(TableRow row, Random r, ref int room)
    {
        int columns = r.Next(6) switch { 0 => MostColumns, 1 => 1_000_000, 2 => int.MaxValue, 3 => r.Next(2) - 1, _ => 1 + r.Next(2) };
        int rows = r.Next(5) switch { 0 => int.MaxValue, 1 => 1_000_000, 2 => -r.Next(2), _ => 1 + r.Next(3) };
        if (columns is > 1 and <= MostColumns) room -= (columns = Math.Min(columns, room + 1)) - 1;
        try { return row.AddCell("", columns, rows); }
        catch (ArgumentOutOfRangeException) when (columns is < 1 or > MostColumns || rows < 1) { return row.AddCell(); }
    }

    /// <summary>The most columns a table has.</summary>
    private const int MostColumns = 1000;

    private static void Block(BlockContainer c, Random r, PdfImage image, int depth)
    {
        switch (r.Next(depth == 0 ? 9 : 5))
        {
            case 0: case 1: Paragraph(c, r); break;
            case 2: c.AddImage(image, r.Next(4) == 0 ? null : Tiny(r, 50)); break;
            case 3: c.AddSpacer(Tiny(r, 10)); break;
            case 4: c.AddHorizontalLine(); break;
            case 5:
                var t = c.AddTable();
                t.CellPadding = Tiny(r, 3);
                t.AllowRowsToSplit = r.Next(2) != 0;
                t.HeaderRowCount = r.Next(3) == 0 ? 1 : 0;
                int cols = 1 + r.Next(4);
                for (int k = 0; k < cols; k++) t.AddColumn(r.Next(3) == 0 ? null : Tiny(r, 60));
                for (int rows = 1 + r.Next(4); rows > 0; rows--)
                {
                    var row = t.AddRow();
                    row.MinHeight = Tiny(r, 0);
                    if (r.Next(4) == 0) row.Height = Tiny(r, 20);
                    int room = MostColumns - cols;
                    for (int k = 0; k < cols; k++) Block(Cell(row, r, ref room), r, image, depth + 1);
                }
                break;
            case 6:
                // Its entries have dot leaders, in the size of the headings.
                c.AddTableOfContents();
                break;
            case 8:
                // Many leaders, in text so small that each has as many dots as a leader can have.
                for (int k = 50 + r.Next(150); k > 0; k--)
                {
                    var p = c.AddParagraph();
                    p.TextStyle = new TextStyle { FontSize = r.Next(3) switch { 0 => 0.18, 1 => 0.3, _ => Least(r, 11) } };
                    p.TabStops.Add(TabStop.RightEdge(TabLeader.Dots));
                    p.AddText("x").AddTab().AddText("y");
                }
                break;
            default:
                var frame = c.AddTextFrame(Tiny(r, 50), Tiny(r, 50), r.Next(3) == 0 ? null : Tiny(r, 120));
                frame.Padding = Tiny(r, 4);
                if (r.Next(2) == 0) frame.Height = Tiny(r, 80);
                if (r.Next(2) == 0) frame.Border = new PdfPen(PdfColor.Black, Tiny(r, 1));
                Block(frame.Content, r, image, depth + 1);
                break;
        }
    }

    private static Document Create(Random r, PdfImage image)
    {
        var doc = new Document { FontSize = Least(r, 11), Tagged = r.Next(2) == 0 };
        var section = doc.AddSection();
        section.PageSetup = new PageSetup
        {
            // Now and then a page far wider than a real one, whose leaders would be as many dots as at almost no size.
            // A page of no size at all is refused, so almost none is the least here.
            Size = new PageSize(r.Next(10) == 0 ? 1e6 : r.Next(5) == 0 ? Math.Max(1e-9, Tiny(r, 300)) : 300, r.Next(5) == 0 ? Math.Max(1e-9, Tiny(r, 400)) : 400),
            Margins = new Margins(Tiny(r, 20)), HeaderDistance = Tiny(r, 10), FooterDistance = Tiny(r, 10),
        };
        if (r.Next(2) == 0) section.Header.AddParagraph(Words(r));
        for (int b = 1 + r.Next(8); b > 0; b--) Block(section, r, image, 0);
        return RandomDocuments.LeaveOutCellsWithoutAColumn(doc);
    }

    private const int Documents = 300;
    /// <summary>Set in the process that lays the documents out, which this test starts.</summary>
    private const string InChild = "NUXPDF_TINY_SIZES_CHILD";
    /// <summary>The heap the documents are laid out in: what a small service has. More is an OutOfMemoryException.</summary>
    private const long Heap = 768L << 20;
    /// <summary>
    /// What one document may allocate while it is laid out; the largest allocate about 16 MB. With a leader of an
    /// object for each dot, the first of these documents with many leaders allocated 186 MB.
    /// </summary>
    private const long MostPerDocument = 64L << 20;
    /// <summary>How long one document may take; the slowest take about a tenth of a second.</summary>
    private static readonly TimeSpan MostTimePerDocument = TimeSpan.FromSeconds(10);
    /// <summary>How long all of them may take, the start of the process included; they take about a second.</summary>
    private static readonly TimeSpan MostTime = TimeSpan.FromSeconds(120);

    /// <summary>
    /// The documents are laid out in a process of their own, with a heap of <see cref="Heap"/> bytes, which is
    /// stopped when it takes longer than <see cref="MostTime"/>. So a document that would take all the memory there
    /// is, or never end, fails this test and stops, instead of the run of all the tests.
    /// </summary>
    [Fact]
    public static async Task DocumentsWithSizesOfNothingOrAlmostNothingNeverComeToANumberThatIsRefused()
    {
        if (Environment.GetEnvironmentVariable(InChild) == "1")
        {
            RenderAll();
            return;
        }
        string assembly = typeof(TinySizeTests).Assembly.Location, host = Environment.ProcessPath!;
        bool viaDotnet = Path.GetFileNameWithoutExtension(host).Equals("dotnet", StringComparison.OrdinalIgnoreCase);
        var start = new ProcessStartInfo(host) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        if (viaDotnet) { start.ArgumentList.Add("exec"); start.ArgumentList.Add(assembly); }
        foreach (string argument in new[] { "-method", $"{nameof(TinySizeTests)}.{nameof(DocumentsWithSizesOfNothingOrAlmostNothingNeverComeToANumberThatIsRefused)}", "-noLogo", "-noColor" })
            start.ArgumentList.Add(argument);
        start.Environment[InChild] = "1";
        start.Environment["DOTNET_GCHeapHardLimit"] = Heap.ToString("X");
        using var child = Process.Start(start)!;
        var output = child.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        var errors = child.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        bool ended = child.WaitForExit(MostTime);
        if (!ended) child.Kill(entireProcessTree: true);
        await child.WaitForExitAsync(TestContext.Current.CancellationToken);
        string said = await output + await errors;
        True(ended, $"the documents were not laid out in {MostTime.TotalSeconds} seconds, and the process was stopped: {said}");
        Equal(0, child.ExitCode, "the exit code of the process that laid the documents out, which said: " + said);
        True(said.Contains("Total: 1,") && said.Contains("Failed: 0"), "the process ran the test, and it passed: " + said);
    }

    private static void RenderAll()
    {
        var image = PdfImage.FromFile(Asset("logo.png"));
        var rng = new Random(880088);
        // A quick run lays out the first eighth (LongRun); the process has the variable of the run that started it.
        for (int i = 0; i < LongRun.Cases(Documents); i++)
        {
            var doc = Create(rng, image);
            double started = ThreadCpu.Seconds();
            long before = GC.GetAllocatedBytesForCurrentThread();
            try { doc.Render().ToArray(); }
            catch (Exception e) { throw new Exception($"document {i}: {e.GetType().Name}: {e.Message}", e); }
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            True(allocated <= MostPerDocument, $"document {i} allocated {allocated} bytes while it was laid out, more than {MostPerDocument}");
            double cpu = ThreadCpu.Seconds() - started;
            True(cpu <= MostTimePerDocument.TotalSeconds, $"document {i} took {cpu} seconds of processor time to lay out, more than {MostTimePerDocument.TotalSeconds}");
        }
    }

    [Theory]
    [InlineData(0.001)]
    [InlineData(0.0001)]
    [InlineData(1e-9)]
    public static void ALeaderInTextOfAlmostNoSizeHasNoDots(double size)
    {
        // A leader of 400 points: in text of 0.001 points, 900,000 dots and a file of 2.5 MB; at 0.0001 more than a
        // heap of 768 MB holds.
        var doc = new Document { Font = PdfFontFamily.Helvetica, FontSize = size };
        var p = doc.AddSection().AddParagraph();
        p.TabStops.Add(new TabStop(400, TabAlignment.Right, TabLeader.Dots));
        p.AddText("a").AddTab().AddText("b");
        long before = GC.GetAllocatedBytesForCurrentThread();
        var page = RoundTrip(doc.Render()).Pages[0];
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        True(allocated < 4 << 20, $"laid out and read back with {allocated} bytes");
        var content = PageContent.Of(page);
        Equal("a b", content.AllText);
        Equal(0, content.Dots.Count, "dots of the leader:");
    }

    [Fact]
    public static void ALeaderHasDotsFromTheNarrowestThatIsDrawn()
    {
        // A dot of Helvetica is 0.278 of the size: at 0.18 points it is 0.05 points wide, and is drawn.
        foreach (var (size, drawn) in new[] { (0.1798, false), (0.1799, true), (11.0, true) })
        {
            var doc = new Document { Font = PdfFontFamily.Helvetica, FontSize = size };
            var p = doc.AddSection().AddParagraph();
            p.TabStops.Add(new TabStop(100, TabAlignment.Right, TabLeader.Dots));
            p.AddText("a").AddTab().AddText("b");
            int dots = PageContent.Of(RoundTrip(doc.Render()).Pages[0]).Dots.Count;
            True(drawn ? dots > 0 : dots == 0, $"text of {size} points has {dots} dots");
        }
    }

    [Fact]
    public static void ALeaderOnAPageFarWiderThanARealOneHasItsLastDots()
    {
        // On a page a million points wide, the leader of a tab at the right edge would be 200,000 dots.
        var doc = new Document { Font = PdfFontFamily.Helvetica };
        var section = doc.AddSection();
        section.PageSetup = new PageSetup { Size = new PageSize(1e6, 400) };
        var p = section.AddParagraph();
        p.TabStops.Add(TabStop.RightEdge(TabLeader.Dots));
        p.AddText("a").AddTab().AddText("b");
        var page = PageContent.Of(RoundTrip(doc.Render()).Pages[0]);
        var dots = page.Dots;
        var b = page.Texts.Single(text => text.Value == "b");
        Equal(2000, dots.Count, "dots of the leader:");
        True(dots.Max(dot => dot.X) < b.X && dots.Max(dot => dot.X) > b.X - 15, $"the last dot is just before the text after the tab, at {b.X}: {dots.Max(dot => dot.X)}");
        True(dots.Min(dot => dot.X) > b.X - 2000 * 0.278 * 11 * 1.6 - 15, "and the first is 2,000 dots before it: " + dots.Min(dot => dot.X));
    }

    [Fact]
    public static void AJustifiedLineOfTextOfNearlyNoSizeIsDrawn()
    {
        // The space a justified line adds is in thousandths of the font size, which is next to nothing here.
        var doc = new Document { Font = PdfFontFamily.Helvetica };
        var p = doc.AddSection().AddParagraph();
        p.Alignment = TextAlignment.Justify;
        p.AddText("a b c ", new TextStyle { FontSize = double.Epsilon });
        p.AddText(string.Join(" ", Enumerable.Repeat("word", 60)));
        var content = ContentOf(RoundTrip(doc.Render()).Pages[0]);
        True(content.Contains("(word") && content.Contains("TJ"), "the paragraph is drawn, justified: " + content);
    }
}
