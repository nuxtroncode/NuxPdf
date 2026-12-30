using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>
/// A call that changes a PdfDocument while a call of another thread does is refused with a message that says so, where it once threw
/// something at random, lost text or never returned (NUXPDF-149). What threads may do goes on working: see also
/// <see cref="ConcurrencyTests"/>.
/// </summary>
public static class OneThreadAtATimeTests
{
    private static readonly PdfFont Font = new(PdfFontFace.Helvetica, 10);

    /// <summary>What a call throws on a thread of its own, or null. The caller waits for it.</summary>
    private static Exception? OnAnotherThread(Action call)
    {
        Exception? thrown = null;
        var thread = new Thread(() => thrown = Record.Exception(call)) { IsBackground = true };
        thread.Start();
        True(thread.Join(TimeSpan.FromSeconds(60)), "the call returns");
        return thrown;
    }

    /// <summary>What a call throws on another thread while this one is in the middle of drawing into the document.</summary>
    private static Exception? WhileInUse(PdfDocument doc, Action call)
    {
        Exception? thrown = null;
        doc.Pages[0].Graphics.DrawPath(PdfPen.Black(), null, path =>
        {
            thrown = OnAnotherThread(call);
            path.MoveTo(1, 1).LineTo(2, 2);
        });
        return thrown;
    }

    private static void IsTheRefusal(Exception? thrown, string what)
    {
        True(thrown is InvalidOperationException && thrown.Message.StartsWith("Another thread is using this PdfDocument at this moment", StringComparison.Ordinal), $"{what} is refused: {thrown?.ToString() ?? "it was not"}");
    }

    private static readonly Dictionary<string, Action<PdfDocument>> Calls = new()
    {
        ["AddPage"] = doc => doc.AddPage(),
        ["InsertPage"] = doc => doc.InsertPage(0, PageSize.A4),
        ["RemovePage"] = doc => doc.RemovePage(1),
        ["MovePage"] = doc => doc.MovePage(1, 0),
        ["ImportPages"] = doc => doc.ImportPages(TwoPages()),
        ["ImportPages, source"] = doc => new PdfDocument().ImportPages(doc),
        ["Merge"] = doc => PdfDocument.Merge(doc),
        ["ToArray"] = doc => doc.ToArray(),
        ["Save"] = doc => doc.Save(new MemoryStream()),
        ["SaveAsync"] = doc => doc.SaveAsync(new MemoryStream(), TestContext.Current.CancellationToken).GetAwaiter().GetResult(),
        ["Outline"] = doc => doc.Outline.Add("a", doc.Pages[1]),
        ["Structure"] = doc => doc.Structure.Root.AddChild("P").Attach(),
        ["Form"] = doc => _ = doc.Form,
        ["Catalog"] = doc => _ = doc.Catalog,
        ["Trailer"] = doc => _ = doc.Trailer,
        ["Language"] = doc => doc.Language = "en",
        ["Title"] = doc => doc.Info.Title = "a",
        ["Page.Dictionary"] = doc => _ = doc.Pages[1].Dictionary,
        ["Page.Size"] = doc => doc.Pages[1].Size = PageSize.A5,
        ["Page.Rotation"] = doc => doc.Pages[1].Rotation = 90,
        ["Page.Graphics"] = doc => _ = doc.Pages[1].Graphics,
        ["Page.CreateGraphics"] = doc => doc.Pages[1].CreateGraphics(),
        ["AddLink"] = doc => doc.Pages[1].AddLink(new PdfRect(1, 1, 9, 9), "https://example.com"),
        ["AddLink to a page"] = doc => doc.Pages[1].AddLink(new PdfRect(1, 1, 9, 9), doc.Pages[0]),
        ["DrawPage, source"] = doc => new PdfDocument().AddPage().Graphics.DrawPage(doc.Pages[1], 0, 0, 100),
        ["DrawPage, source and size"] = doc => new PdfDocument().AddPage().Graphics.DrawPage(doc.Pages[1], 0, 0, 100, 100),
    };

    [Fact]
    public static void ACommentIsNotUsedWhileAnotherThreadUsesItsDocument()
    {
        var doc = TwoPages();
        var comment = doc.Pages[1].AddComment(new PdfRect(1, 1, 9, 9), new PdfComment(PdfCommentKind.Note, "a"));
        var calls = new Dictionary<string, Action>
        {
            ["AddComment"] = () => doc.Pages[1].AddComment(new PdfRect(1, 1, 9, 9), new PdfComment(PdfCommentKind.Note, "b")), ["Comments"] = () => _ = doc.Pages[1].Comments,
            ["Areas"] = () => _ = comment.Areas, ["Reply"] = () => comment.Reply("b"), ["Remove"] = comment.Remove,
        };
        foreach (var (what, call) in calls) IsTheRefusal(WhileInUse(doc, call), what);
        Assert.Single(comment.Areas);
    }

    private static readonly Dictionary<string, Action<PdfGraphics>> Drawing = new()
    {
        ["DrawString"] = g => g.DrawString("a", Font, PdfColor.Black, 9, 9),
        ["DrawText"] = g => g.DrawText("a", Font, PdfColor.Black, new PdfRect(1, 1, 99, 99)),
        ["DrawLine"] = g => g.DrawLine(PdfPen.Black(), 1, 1, 2, 2),
        ["DrawRectangle"] = g => g.DrawRectangle(PdfPen.Black(), null, 1, 1, 2, 2),
        ["DrawRoundedRectangle"] = g => g.DrawRoundedRectangle(PdfPen.Black(), null, 1, 1, 9, 9, 1),
        ["DrawEllipse"] = g => g.DrawEllipse(PdfPen.Black(), null, 1, 1, 9, 9),
        ["DrawPolygon"] = g => g.DrawPolygon(PdfPen.Black(), null, (1, 1), (2, 2), (1, 2)),
        ["DrawPath"] = g => g.DrawPath(PdfPen.Black(), null, path => path.MoveTo(1, 1).LineTo(2, 2)),
        ["DrawImage"] = g => g.DrawImage(PdfImage.FromFile(Asset("logo.png")), 1, 1, 9, 9),
        ["DrawImage by width"] = g => g.DrawImage(PdfImage.FromFile(Asset("logo.png")), 1, 1, 9),
        ["DrawPage"] = g => g.DrawPage(TwoPages().Pages[0], 1, 1, 9),
        ["Save"] = g => g.Save(),
        ["Restore"] = g => g.Restore(),
        ["Transform"] = g => g.Transform(1, 0, 0, 1, 0, 0),
        ["Rotate"] = g => g.Rotate(9, 1, 1),
        ["SetOpacity"] = g => g.SetOpacity(0.5),
        ["ClipRectangle"] = g => g.ClipRectangle(1, 1, 9, 9),
        ["BeginArtifact"] = g => g.BeginArtifact(),
        ["EndMarkedContent"] = g => g.EndMarkedContent(),
        ["Dispose"] = g => g.Dispose(),
    };

    public static TheoryData<string> CallNames() => new(Calls.Keys);
    public static TheoryData<string> DrawingNames() => new(Drawing.Keys);

    private static PdfDocument TwoPages()
    {
        var doc = new PdfDocument();
        for (int i = 0; i < 2; i++) doc.AddPage().Graphics.DrawString("page " + i, Font, PdfColor.Black, 9, 9);
        return PdfDocument.Open(doc.ToArray());
    }

    [Theory]
    [MemberData(nameof(CallNames))]
    public static void ACallIsRefusedWhileAnotherThreadUsesTheDocumentAndWorksAfterIt(string name)
    {
        var doc = TwoPages();
        IsTheRefusal(WhileInUse(doc, () => Calls[name](doc)), name);
        Equal(2, doc.Pages.Count, "pages after the refusal:");
        // One after the other: any thread may.
        Assert.Null(OnAnotherThread(() => Calls[name](doc)));
        Equal(1, RoundTrip(doc).Pages.Count(page => ContentOf(page).Contains(" l S\n")), "the page this thread drew on:");
    }

    [Theory]
    [MemberData(nameof(DrawingNames))]
    public static void DrawingOnAnotherPageIsRefusedMeanwhileAndWorksAfterIt(string name)
    {
        var doc = TwoPages();
        var g = doc.Pages[1].Graphics;
        string before = g.ContentSoFar;
        IsTheRefusal(WhileInUse(doc, () => Drawing[name](g)), name);
        Equal(before, g.ContentSoFar, "drawn after the refusal:");
        Assert.Null(OnAnotherThread(() => Drawing[name](g)));
        doc.ToArray();
    }

    /// <summary>What a program fetched before leads into the document without asking the document for anything.</summary>
    [Fact]
    public static void WhatWasFetchedBeforeIsHeldToTheSame()
    {
        var doc = TwoPages();
        var items = doc.Outline.Items;
        var first = doc.Outline.Add("first", doc.Pages[0]);
        PdfOutlineItem fresh = new("fresh", doc.Pages[0]), other = new("other", doc.Pages[0]);
        var element = doc.Structure.Root.AddChild("P");
        IsTheRefusal(WhileInUse(doc, () => items.Add(fresh)), "adding a bookmark");
        IsTheRefusal(WhileInUse(doc, () => first.Children.Add(fresh)), "adding a bookmark beneath another");
        IsTheRefusal(WhileInUse(doc, () => items[0] = other), "replacing a bookmark");
        IsTheRefusal(WhileInUse(doc, () => items.RemoveAt(0)), "removing a bookmark");
        IsTheRefusal(WhileInUse(doc, items.Clear), "removing all bookmarks");
        IsTheRefusal(WhileInUse(doc, element.Attach), "adding an element");
        Assert.Same(first, Assert.Single(items));
        Equal(0, first.Children.Count, "beneath it:");
        Equal(0, doc.Structure.Root.Kids.Count(kid => ReferenceEquals(kid, element)), "elements added:");
        Assert.Null(OnAnotherThread(() => { items.Add(fresh); items[0] = other; items.RemoveAt(0); element.Attach(); }));
        Assert.Same(fresh, Assert.Single(items));
        Equal(1, doc.Structure.Root.Kids.Count(kid => ReferenceEquals(kid, element)), "elements added:");
    }

    [Fact]
    public static void AFieldIsNotSetWhileAnotherThreadUsesTheDocument()
    {
        var doc = PdfDocument.Open(Asset("form.pdf"));
        var text = doc.Form!.Fields.First(field => field.Type == PdfFieldType.Text);
        var box = doc.Form.Fields.First(field => field.Type == PdfFieldType.CheckBox);
        string? before = text.Value;
        IsTheRefusal(WhileInUse(doc, () => text.SetValue("new")), "SetValue");
        IsTheRefusal(WhileInUse(doc, () => box.SetChecked(true)), "SetChecked");
        IsTheRefusal(WhileInUse(doc, () => doc.Form.Flatten()), "Flatten");
        Equal(before, text.Value);
        Assert.Null(OnAnotherThread(() => { text.SetValue("new"); box.SetChecked(true); }));
        Equal("new", RoundTrip(doc).Form![text.Name].Value);
    }

    [Fact]
    public static void NothingIsDrawnWhileAnotherThreadSaves()
    {
        var doc = TwoPages();
        Exception? thrown = null;
        doc.Save(new Tells(() => thrown ??= OnAnotherThread(() => doc.Pages[1].Graphics.DrawString("a", Font, PdfColor.Black, 9, 9)) ?? new Exception("not refused")));
        IsTheRefusal(thrown, "drawing during a save");
    }

    /// <summary>A stream that calls back when it is written to.</summary>
    private sealed class Tells(Action written) : MemoryStream
    {
        public override void Write(byte[] buffer, int offset, int count) { written(); base.Write(buffer, offset, count); }
        public override void Write(ReadOnlySpan<byte> buffer) { written(); base.Write(buffer); }
        public override void WriteByte(byte value) { written(); base.WriteByte(value); }
    }

    /// <summary>The mistake of the ticket. Each thread tries again after a refusal, so nothing may be lost and nothing half done.</summary>
    [Fact]
    public static void ARefusedCallLeavesTheDocumentWhole()
    {
        const int pages = 60;
        var began = System.Diagnostics.Stopwatch.StartNew();
        for (int run = 0; run < 20; run++)
        {
            var doc = new PdfDocument();
            for (int i = 0; i < pages; i++) doc.AddPage();
            var font = new PdfFont(PdfFontFamily.Arimo.Regular, 10);
            void Try(Action call)
            {
                while (true)
                {
                    try { call(); return; }
                    catch (InvalidOperationException e) when (e.Message.StartsWith("Another thread is using", StringComparison.Ordinal) && began.Elapsed < TimeSpan.FromMinutes(2)) { Thread.Yield(); }
                }
            }
            Parallel.For(0, pages, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i =>
            {
                PdfGraphics g = null!;
                Try(() => g = doc.Pages[i].CreateGraphics());
                Try(() => g.DrawString($"Page {i} {(char)('A' + i)}", font, PdfColor.Black, 9, 9));
                Try(g.Dispose);
            });
            var back = RoundTrip(doc);
            for (int i = 0; i < pages; i++)
                Equal($"Page {i} {(char)('A' + i)}", PageContent.Of(back.Pages[i]).Texts.Single().Value);
        }
    }

    // ---- what is never refused -----------------------------------------------------------------------

    [Fact]
    public static Task AsyncCodeThatGoesOnOnAnotherThreadIsNotRefused() => StepsOnManyThreads(TestContext.Current.CancellationToken);

    private static async Task StepsOnManyThreads(CancellationToken stop)
    {
        var doc = new PdfDocument();
        var threads = new HashSet<int>();
        PdfGraphics? open = null;
        for (int i = 0; i < 200; i++)
        {
            // The surface of one step is ended in the next, on whatever thread that is.
            open?.Dispose();
            open = doc.AddPage().CreateGraphics();
            open.DrawString("step " + i, Font, PdfColor.Black, 9, 9);
            threads.Add(Environment.CurrentManagedThreadId);
            if (i % 50 == 0) await doc.SaveAsync(new MemoryStream(), stop).ConfigureAwait(false);
            await Task.Factory.StartNew(() => threads.Add(Environment.CurrentManagedThreadId), stop, TaskCreationOptions.LongRunning | TaskCreationOptions.RunContinuationsAsynchronously, TaskScheduler.Default).ConfigureAwait(false);
            await Task.Run(() => doc.Pages[^1].AddLink(new PdfRect(1, 1, 9, 9), "https://example.com"), stop).ConfigureAwait(false);
        }
        True(threads.Count > 1, "more than one thread took part");
        Equal(200, RoundTrip(doc).Pages.Count);
    }

    [Fact]
    public static void ACallThatThrowsDoesNotKeepTheDocument()
    {
        var doc = TwoPages();
        var g = doc.Pages[0].Graphics;
        var closed = doc.Pages[1].CreateGraphics();
        closed.Dispose();
        Assert.Throws<ObjectDisposedException>(() => closed.DrawLine(PdfPen.Black(), 1, 1, 2, 2));
        Assert.Throws<ArgumentOutOfRangeException>(() => g.DrawLine(PdfPen.Black(), double.NaN, 1, 2, 2));
        Assert.Throws<ArgumentNullException>(() => g.DrawString(null!, Font, PdfColor.Black, 1, 1));
        Assert.Throws<NotFiniteNumberException>(() => g.DrawPath(null, null, _ => throw new NotFiniteNumberException()));
        Assert.Throws<ArgumentOutOfRangeException>(() => doc.RemovePage(9));
        Assert.Throws<IOException>(() => doc.Save(new Tells(() => throw new IOException())));
        Assert.Null(OnAnotherThread(() => { doc.Pages[0].Graphics.DrawLine(PdfPen.Black(), 1, 1, 2, 2); doc.ToArray(); }));
    }

    [Fact]
    public static void OtherDocumentsAreNotHeldUp()
    {
        var source = TwoPages();
        var target = PdfDocument.Merge(source);
        target.AddPage().Graphics.DrawPage(source.Pages[1], 0, 0, 100);
        var closed = source.Pages[1].CreateGraphics();
        closed.Dispose();
        // What was imported is the target's, and a surface that is closed has nothing to do any more.
        Assert.Null(WhileInUse(source, () => { Equal(3, RoundTrip(target).Pages.Count); closed.Dispose(); }));
    }

    [Fact]
    public static void ACallInsideACallIsNotRefused()
    {
        var doc = TwoPages();
        doc.Pages[0].Graphics.DrawPath(PdfPen.Black(), null, path =>
        {
            doc.Pages[1].Graphics.DrawString("inside", Font, PdfColor.Black, 9, 9);
            doc.AddPage();
            path.MoveTo(1, 1).LineTo(2, 2);
            // The inner calls have not given the document away.
            IsTheRefusal(OnAnotherThread(() => doc.AddPage()), "a page from another thread");
        });
        Equal(3, RoundTrip(doc).Pages.Count);
    }
}
