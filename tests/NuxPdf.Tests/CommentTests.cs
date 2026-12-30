using System.Text;
using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Objects;
using NuxPdf.Signing;
using Xunit;
using static TestSupport;

#pragma warning disable NUXPDF001

/// <summary>NUXPDF-262. Comments on pages: added, read, answered and removed.</summary>
public static class CommentTests
{
    private static readonly DateTimeOffset Day = new(2027, 1, 14, 9, 30, 0, TimeSpan.FromHours(1));
    private static PdfComment Made(PdfCommentKind kind, string text = "Some words", string author = "Eva Lindgren") => new(kind, text) { Author = author, Date = Day };

    private static readonly PdfCommentKind[] AllKinds = [.. Enum.GetValues<PdfCommentKind>().Where(kind => kind != PdfCommentKind.Other)];

    /// <summary>A tagged document with one comment of each kind, the first of them answered and accepted.</summary>
    private static PdfDocument Sample(PdfALevel level = PdfALevel.None, bool accessible = true, string title = "Offer")
    {
        var doc = new Document { Title = title, Language = "en-GB", PdfUA = accessible ? PdfUALevel.UA1 : PdfUALevel.None, PdfA = level };
        var section = doc.AddSection();
        section.AddHeading("Offer for a garden shed");
        section.AddParagraph("A shed of larch, three metres wide and four metres long. The door is one metre wide.");
        var pdf = doc.Render();
        var page = pdf.Pages[0];
        for (int i = 0; i < AllKinds.Length; i++) page.AddComment(new PdfRect(300, 200 + 60 * i, 160, 40), Made(AllKinds[i], "Comment " + (i + 1)));
        page.AddComment([new PdfRect(300, 640, 100, 12), new PdfRect(72, 655, 80, 14)], Made(PdfCommentKind.Highlight, "Over two lines"));
        var first = page.Comments[0];
        first.Reply("An answer", "Jon Birch");
        first.Reply("", "Ada Birch", PdfCommentStatus.Accepted);
        return pdf;
    }

    /// <summary>What a page says of its comments, answers indented by brackets.</summary>
    private static string Said(PdfPage page) => string.Join(' ', page.Comments.Select(Said));
    private static string Said(PdfComment c) => $"{c.Kind}:{c.Text}{(c.Status == PdfCommentStatus.None ? "" : "=" + c.Status)}{(c.Replies.Count == 0 ? "" : $"[{string.Join(' ', c.Replies.Select(Said))}]")}";

    private static string Plain(PdfDocument pdf)
    {
        pdf.CompressObjects = false;
        return Encoding.Latin1.GetString(pdf.ToArray());
    }

    // ---- made and read back ------------------------------------------------------------------------------------

    [Fact]
    public static void EveryKindIsWrittenAndReadBack()
    {
        var pdf = RoundTrip(Sample());
        Equal("Note:Comment 1=Accepted[Note:An answer] Highlight:Comment 2 Underline:Comment 3 StrikeOut:Comment 4 TextBox:Comment 5 Stamp:Comment 6 Rectangle:Comment 7 Highlight:Over two lines", Said(pdf.Pages[0]));
        var all = pdf.Pages[0].Comments;
        True(all.All(c => c.Author == "Eva Lindgren" && c.Date == Day && c.Prints), "author, date and printing");
        Equal("Jon Birch", all[0].Replies[0].Author);
        Equal(2, all[7].Areas.Count);
        // Every one has a drawing of its own, and all but the text box a window.
        var annotations = pdf.Pages[0].Dictionary.GetArray("Annots")!.Items.Select(item => (PdfDictionary)item.Resolve()).ToList();
        True(annotations.All(a => a.GetName("Subtype") == "Popup" || a.GetDict("AP")?.Get("N") is PdfStream), "drawings");
        Equal(7, annotations.Count(a => a.GetName("Subtype") == "Popup"));
        Equal(annotations.Count - 7, annotations.Select(a => a.GetText("NM")).OfType<string>().Distinct().Count(), "names");
        True(annotations.All(a => a.GetName("Subtype") == "Popup" || a.ContainsKey("StructParent")), "tags");
        // The letters beneath a marker stay black.
        var marker = ((PdfStream)annotations.First(a => a.GetName("Subtype") == "Highlight").GetDict("AP")!.Get("N")!).Dictionary.GetDict("Resources")!.GetDict("ExtGState")!;
        Equal("Multiply", string.Join(' ', marker.Entries.Values.Select(state => ((PdfDictionary)state.Resolve()).GetName("BM"))));
        // One that is added to a file has a name that none in the file has.
        pdf.Pages[0].AddComment(new PdfRect(1, 1, 9, 9), Made(PdfCommentKind.Note)).Reply("a");
        var names = RoundTrip(pdf).Pages[0].Dictionary.GetArray("Annots")!.Items.Select(item => ((PdfDictionary)item.Resolve()).GetText("NM")).OfType<string>().ToList();
        Equal(12, names.Distinct().Count(), "names, " + string.Join(' ', names));
    }

    [Theory, InlineData(0), InlineData(90), InlineData(180), InlineData(270)]
    public static void AreasAreThoseOfThePageAsItIsShown(int rotation)
    {
        var pdf = new PdfDocument();
        var page = pdf.AddPage(new PageSize(500, 700));
        page.Dictionary["MediaBox"] = new PdfArray(20, 30, 520, 730);
        page.Rotation = rotation;
        foreach (var kind in AllKinds) page.AddComment(new PdfRect(60, 80, 90, 25), Made(kind));
        var saved = RoundTrip(pdf).Pages[0];
        foreach (var annotation in saved.Dictionary.GetArray("Annots")!.Items.Select(item => (PdfDictionary)item.Resolve()).Where(one => one.GetName("Subtype") is not ("Popup" or "Text")))
        {
            // Turned with the page, so that it stands upright: the way the line of its text runs in the file.
            var matrix = ((PdfStream)annotation.GetDict("AP")!.Get("N")!).Dictionary.GetArray("Matrix");
            var (a, b, c, d) = matrix is null ? (1d, 0d, 0d, 1d) : (matrix.Number(0), matrix.Number(1), matrix.Number(2), matrix.Number(3));
            Equal(rotation switch { 0 => (1d, 0d, 0d, 1d), 90 => (0d, 1d, -1d, 0d), 180 => (-1d, 0d, 0d, -1d), _ => (0d, -1d, 1d, 0d) }, (a, b, c, d), annotation.GetName("Subtype")!);
        }
        foreach (var comment in saved.Comments)
        {
            var area = Assert.Single(comment.Areas);
            // A viewer keeps a note upright, and its corner where it is.
            if (comment.Kind == PdfCommentKind.Note) { Equal("60 80 20 20", string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{area.X:0.##} {area.Y:0.##} {area.Width:0.##} {area.Height:0.##}")); continue; }
            Near(60, area.X, "x"); Near(80, area.Y, "y"); Near(90, area.Width, "width"); Near(25, area.Height, "height");
        }
    }

    [Fact]
    public static void WhatIsNotSaidIsNotWritten()
    {
        var pdf = new PdfDocument { Reproducible = true };
        var page = pdf.AddPage(PageSize.A4);
        page.AddComment(new PdfRect(60, 80, 90, 25), new PdfComment(PdfCommentKind.Rectangle, "") { Prints = false, Color = PdfColor.Blue });
        var read = Assert.Single(RoundTrip(pdf).Pages[0].Comments);
        Equal((null, null, "", false, PdfColor.Blue), (read.Author, read.Date, read.Text, read.Prints, read.Color!.Value));
        Equal(Convert.ToHexString(pdf.ToArray()), Convert.ToHexString(pdf.ToArray()), "the same bytes");
        // Else the time of adding.
        var now = new PdfDocument().AddPage(PageSize.A4).AddComment(new PdfRect(1, 1, 9, 9), new PdfComment(PdfCommentKind.Note, "a")).Date;
        True(now is { } date && (DateTimeOffset.Now - date).Duration() < TimeSpan.FromMinutes(5), $"{now} is now");
    }

    [Fact]
    public static void ReadingChangesNothing()
    {
        byte[] file = Sample(PdfALevel.A2u).ToArray();
        byte[] Saved(bool read)
        {
            var pdf = PdfDocument.Open(file);
            pdf.Reproducible = true;
            if (read) foreach (var c in pdf.Pages[0].Comments) _ = (c.Areas, c.Replies);
            byte[] saved = pdf.ToArray();
            Equal("", string.Join('|', pdf.Warnings.Select(w => w.Kind)), "still PDF/A and PDF/UA");
            return saved;
        }
        True(Saved(read: false).AsSpan().SequenceEqual(Saved(read: true)), "the same file");
        var changed = PdfDocument.Open(file);
        changed.Pages[0].Comments[0].Reply("One more.");
        changed.ToArray();
        True(changed.Warnings.Any(w => w.Kind == PdfWarningKind.ConformanceMarkRemoved), "no longer said");
    }

    [Fact]
    public static void AnswersAndDecisionsBelongToWhatTheyAnswer()
    {
        var pdf = new PdfDocument();
        var page = pdf.AddPage(PageSize.A4);
        var comment = page.AddComment(new PdfRect(60, 80, 90, 25), Made(PdfCommentKind.Note, "Question"));
        comment.Reply("One", "Jon", PdfCommentStatus.Rejected);
        comment.Replies[0].Reply("Two");
        page.Comments[0].Replies[0].Reply("", "Eva", PdfCommentStatus.Completed);
        Equal("Note:Question=Rejected[Note:One=Completed Note:Two]", Said(page));
        Equal("Note:Question=Rejected[Note:One=Completed Note:Two]", Said(RoundTrip(pdf).Pages[0]));
        comment.Reply("", status: PdfCommentStatus.Accepted);
        Equal(PdfCommentStatus.Accepted, comment.Status);
        Equal(PdfCommentStatus.Accepted, RoundTrip(pdf).Pages[0].Comments[0].Status, "the last counts");
        // An answer that is removed takes what answers it, and nothing else.
        page.Comments[0].Replies[0].Remove();
        Equal("Note:Question=Accepted", Said(RoundTrip(pdf).Pages[0]));
    }

    /// <summary>Counted, which no busy machine changes: a source that was changed is read anew in each call, and its pages are not gone through a second time for the comments.</summary>
    [Fact]
    public static void ImportingPageByPageAfterACommentWasRemovedLooksForItOnce()
    {
        const int count = 200;
        // One comment, which all pages list.
        string pages = string.Join(' ', Enumerable.Range(4, count).Select(i => $"{i} 0 R"));
        var source = PdfDocument.Open(RawPdf.Build("/Root 1 0 R", ["<</Type /Catalog /Pages 2 0 R>>", $"<</Type /Pages /Kids [{pages}] /Count {count}>>", "<</Type /Annot /Subtype /Text /Rect [9 9 20 20] /Contents (secret)>>",
            .. Enumerable.Repeat("<</Type /Page /Parent 2 0 R /MediaBox [0 0 90 90] /Annots [3 0 R]>>", count)]));
        source.Pages[7].Comments.Single().Remove();
        var target = new PdfDocument();
        long before = 0;
        for (int i = 0; i < count; i++)
        {
            target.ImportPages(source, i, 1);
            if (i == 0) before = source.PagesAskedByImports;
        }
        long asked = source.PagesAskedByImports - before;
        True(asked < (count + 3) * count, $"{asked} pages asked after the first call");
        Equal(0, RoundTrip(target).Pages.Sum(page => page.Comments.Count), "it is on no page");
        True(!Encoding.Latin1.GetString(target.ToArray()).Contains("secret", StringComparison.Ordinal), "nor in the file");
        // One that leaves later is followed as well.
        var note = source.Pages[3].AddComment(new PdfRect(9, 9, 20, 20), Made(PdfCommentKind.Note, "later"));
        note.Remove();
        target.ImportPages(source, 3, 1);
        Equal(0, target.Pages[^1].Comments.Count, "nor is the later one");
    }

    [Fact]
    public static void WhatReplyReturnsIsAnsweredAndRemoved()
    {
        var pdf = new PdfDocument();
        var page = pdf.AddPage(PageSize.A4);
        var comment = page.AddComment(new PdfRect(60, 80, 90, 25), Made(PdfCommentKind.Note, "Question"));
        var both = comment.Reply("One", "Jon", PdfCommentStatus.Rejected);
        Equal("One Jon", $"{both.Text} {both.Author}");
        True(ReferenceEquals(both, comment.Replies.Single()), "it is in the list");
        both.Reply("Two");
        Equal("Note:Question=Rejected[Note:One Note:Two]", Said(RoundTrip(pdf).Pages[0]));
        both.Remove();
        Equal("Note:Question=Rejected", Said(RoundTrip(pdf).Pages[0]), "the status is an entry of its own");
        // A status alone is no answer in the list, and can be taken back.
        var decision = comment.Reply("", "Eva", PdfCommentStatus.Accepted);
        Equal("Note:Question=Accepted", Said(RoundTrip(pdf).Pages[0]));
        decision.Remove();
        Equal("Note:Question=Rejected", Said(RoundTrip(pdf).Pages[0]), "what was decided before");
    }

    [Fact]
    public static void WhatOtherProgramsWriteIsRead()
    {
        var pdf = PdfDocument.Open(Listed(
            "<</Type /Annot /Subtype /Caret /Rect [10 10 20 20] /Contents (instead) /T (Eva) /CreationDate (D:20270114093000+01'00') /F 4>>",
            "<</Type /Annot /Subtype /StrikeOut /Rect [30 10 60 20] /QuadPoints [30 20 60 20 30 10 60 10] /IRT 4 0 R /RT /Group /F 4 /C [1 0 0]>>",
            // Two decisions of one person: the second answers the first. And a tick in the list, which decides nothing.
            "<</Type /Annot /Subtype /Text /Rect [0 0 0 0] /IRT 4 0 R /StateModel (Review) /State (Rejected)>>",
            "<</Type /Annot /Subtype /Text /Rect [0 0 0 0] /IRT 6 0 R /StateModel (Review) /State (Accepted)>>",
            "<</Type /Annot /Subtype /Text /Rect [0 0 0 0] /IRT 4 0 R /StateModel (Marked) /State (Marked)>>",
            "<</Type /Annot /Subtype /Link /Rect [0 0 9 9]>>", "<</Type /Annot /Subtype /Popup /Rect [0 0 9 9] /Parent 4 0 R>>", "<</Type /Annot /Subtype /Something /Rect [0 0 9 9] /F 6>>"));
        Equal("Other:instead=Accepted StrikeOut: Other:", Said(pdf.Pages[0]));
        var all = pdf.Pages[0].Comments;
        Equal((Day, true, false), (all[0].Date!.Value, all[0].Prints, all[2].Prints));
        // What is grouped is one comment to a viewer.
        all[0].Remove();
        Equal("Other:", Said(pdf.Pages[0]));
    }

    [Fact]
    public static void ALongTextIsMadeSmallerAndThenToldOf()
    {
        var pdf = new PdfDocument();
        var page = pdf.AddPage(PageSize.A4);
        double SizeOf(PdfRect area, PdfCommentKind kind, string text)
        {
            page.AddComment(area, Made(kind, text));
            var drawing = (PdfStream)((PdfDictionary)page.Dictionary.GetArray("Annots")!.Items.Last(item => ((PdfDictionary)item.Resolve()).GetName("Subtype") != "Popup").Resolve()).GetDict("AP")!.Get("N")!;
            var words = Encoding.Latin1.GetString(drawing.Decode()).Split([' ', '\n']);
            return double.Parse(words[Array.IndexOf(words, "Tf") - 1], System.Globalization.CultureInfo.InvariantCulture);
        }
        string sentence = "These words are to be read on the page. ";
        Equal(10.0, SizeOf(new PdfRect(60, 80, 150, 60), PdfCommentKind.TextBox, sentence));
        double smaller = SizeOf(new PdfRect(60, 80, 150, 60), PdfCommentKind.TextBox, sentence + sentence + sentence);
        True(smaller is < 10 and >= 6, $"{smaller} is smaller");
        SizeOf(new PdfRect(60, 80, 150, 40), PdfCommentKind.Stamp, "Approved");
        SizeOf(new PdfRect(60, 80, 80, 40), PdfCommentKind.Stamp, "Approved by the site office in Malmö");
        Equal(0, pdf.Warnings.Count);
        page.AddComment(new PdfRect(60, 80, 90, 30), Made(PdfCommentKind.TextBox, string.Concat(Enumerable.Repeat(sentence, 9))));
        var told = Assert.Single(pdf.Warnings);
        Equal(PdfWarningKind.CommentTextCut, told.Kind);
        True(told.Message.StartsWith("A text box on page 1,") && !told.Message.Contains("These words"), told.Message);
        page.Comments[^1].Remove();
        Equal(0, pdf.Warnings.Count, "gone with the comment, at once");
        var second = pdf.AddPage(PageSize.A4);
        second.AddComment(new PdfRect(60, 80, 20, 8), Made(PdfCommentKind.TextBox, sentence));
        Equal(1, pdf.Warnings.Count);
        pdf.RemovePage(1);
        Equal(0, pdf.Warnings.Count, "gone with the page");
        page.AddComment(new PdfRect(60, 80, 90, 30), Made(PdfCommentKind.TextBox, "\u4e2d"));
        Equal(PdfWarningKind.MissingCharacter, Assert.Single(pdf.Warnings).Kind);
    }

    // ---- what is refused -----------------------------------------------------------------------------------------

    [Fact]
    public static void WhatCannotBeIsRefusedAndChangesNothing()
    {
        var pdf = new PdfDocument();
        var page = pdf.AddPage(PageSize.A4);
        var area = new PdfRect(1, 1, 9, 9);
        Assert.Throws<ArgumentException>(() => new PdfComment(PdfCommentKind.Other, "a"));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfComment((PdfCommentKind)99, "a"));
        Assert.Throws<ArgumentNullException>(() => new PdfComment(PdfCommentKind.Note, null!));
        Assert.Throws<ArgumentException>(() => page.AddComment([], Made(PdfCommentKind.Highlight)));
        Assert.Throws<ArgumentException>(() => page.AddComment([area, area], Made(PdfCommentKind.Stamp)));
        foreach (var bad in new[] { new PdfRect(1, 1, 0, 9), new PdfRect(1, 1, 9, -1), new PdfRect(double.NaN, 1, 9, 9), new PdfRect(1, 1e12, 9, 9), new PdfRect(1, 1, double.PositiveInfinity, 9) })
            Assert.Throws<ArgumentOutOfRangeException>(() => page.AddComment([area, bad], Made(PdfCommentKind.Highlight)));
        Equal("area areas", string.Join(' ', Assert.Throws<ArgumentOutOfRangeException>(() => page.AddComment(new PdfRect(1, 1, 0, 9), Made(PdfCommentKind.Stamp))).ParamName, Assert.Throws<ArgumentException>(() => page.AddComment([], Made(PdfCommentKind.Stamp))).ParamName));
        var alone = Made(PdfCommentKind.Note);
        Assert.Throws<InvalidOperationException>(alone.Remove);
        Assert.Throws<InvalidOperationException>(() => alone.Reply("a"));
        Equal(0, alone.Areas.Count);
        True(!page.Dictionary.ContainsKey("Annots"), "nothing was added");

        var there = page.AddComment(area, alone);
        Assert.Throws<ArgumentException>(() => page.AddComment(area, there));
        Assert.Throws<ArgumentException>(() => there.Reply(""));
        Assert.Throws<ArgumentOutOfRangeException>(() => there.Reply("a", null, (PdfCommentStatus)9));
        page.AddComment(area, alone);
        Equal(2, page.Comments.Count, "one can be added twice");
        there.Remove();
        there.Remove();
        Assert.Throws<InvalidOperationException>(() => there.Reply("a"));
        Equal(1, page.Comments.Count);

        var left = page.Comments[0];
        pdf.AddPage(PageSize.A4);
        pdf.RemovePage(0);
        Assert.Throws<InvalidOperationException>(() => page.AddComment(area, alone));
        Assert.Throws<InvalidOperationException>(() => left.Reply("a"));
    }

    [Fact]
    public static void AnAnswerGoesWithWhatItAnswersAlsoWhereBothAreHeld()
    {
        var page = new PdfDocument().AddPage(PageSize.A4);
        var comment = page.AddComment(new PdfRect(1, 1, 9, 9), Made(PdfCommentKind.Note));
        comment.Reply("Answer");
        var answer = comment.Replies[0];
        comment.Remove();
        Assert.Throws<InvalidOperationException>(() => answer.Reply("a"));
        answer.Remove();
        Equal("0 0", $"{page.Comments.Count} {answer.Areas.Count}");
    }

    [Fact]
    public static void PdfAAndPdfUARefuseWhatTheyDoNotAllow()
    {
        var pdf = Sample(PdfALevel.A2u);
        pdf.ToArray();
        var hidden = pdf.Pages[0].AddComment(new PdfRect(1, 1, 9, 9), new PdfComment(PdfCommentKind.Note, "a") { Prints = false });
        True(Assert.Throws<InvalidOperationException>(() => pdf.ToArray()).Message.Contains("Page 1 has a comment that is not printed"), "PDF/A");
        hidden.Remove();
        var mute = pdf.Pages[0].AddComment(new PdfRect(1, 1, 9, 9), new PdfComment(PdfCommentKind.Highlight, " "));
        True(Assert.Throws<InvalidOperationException>(() => pdf.ToArray()).Message.Contains("Page 1 has a comment without a text"), "PDF/UA");
        mute.Remove();
        pdf.ToArray();
        pdf.Pages[0].AddComment(new PdfRect(1, 1, 90, 30), new PdfComment(PdfCommentKind.TextBox, "\u4e2d"));
        True(Assert.Throws<InvalidOperationException>(() => pdf.ToArray()).Message.Contains("Page 1 has a character that its font lacks"), "a character that is not there");

        var late = new PdfDocument { Language = "en-GB" };
        late.Info.Title = "Title";
        late.AddPage(PageSize.A4).AddComment(new PdfRect(1, 1, 9, 9), Made(PdfCommentKind.Note));
        late.PdfUA = PdfUALevel.UA1;
        _ = late.Structure;
        True(Assert.Throws<InvalidOperationException>(() => late.ToArray()).Message.Contains("Page 1 has a comment without a tag"), "no tag");
    }

    [Fact]
    public static void AProtectedFileWithoutItsOwnerPasswordTakesNoComment()
    {
        var made = Sample();
        made.Security.Encrypt("", "owner", PdfPermissions.All & ~PdfPermissions.Annotate);
        byte[] file = made.ToArray();
        foreach (Action<PdfPage> change in new Action<PdfPage>[] { page => page.AddComment(new PdfRect(1, 1, 9, 9), Made(PdfCommentKind.Note)), page => page.Comments[0].Reply("a"), page => page.Comments[0].Remove() })
        {
            var pdf = PdfDocument.Open(file);
            Equal(8, pdf.Pages[0].Comments.Count, "read");
            change(pdf.Pages[0]);
            Assert.Throws<PdfPasswordException>(() => pdf.ToArray());
            pdf = PdfDocument.Open(file, "owner");
            change(pdf.Pages[0]);
            TestOutput.Record(pdf.ToArray(), "owner");
        }
    }

    [Fact]
    public static void ASignedFileSaysThatItsSignatureIsBroken()
    {
        byte[] signed = new PdfSigner(TestCertificates.Of("Anna Example")).Sign(Sample().ToArray());
        var pdf = PdfDocument.Open(signed);
        Equal(8, pdf.Pages[0].Comments.Count);
        pdf.Pages[0].AddComment(new PdfRect(1, 1, 90, 30), Made(PdfCommentKind.Stamp));
        pdf.ToArray();
        True(pdf.Warnings.Any(w => w.Kind == PdfWarningKind.SignatureBroken), "told");
        Equal(1, pdf.Form.Fields.Count, "the field of the signature is no comment");
        foreach (var comment in pdf.Pages[0].Comments) comment.Remove();
        pdf = RoundTrip(pdf);
        Equal("0 1", $"{pdf.Pages[0].Comments.Count} {pdf.Form.Fields.Count}");
    }

    [Theory, InlineData(1), InlineData(2), InlineData(3)]
    public static void ACertifiedFileIsReadAsItIsAndSaysWhatAChangeDoes(int permits)
    {
        var pdf = PdfDocument.Open(RawPdf.Build("/Root 1 0 R", "<</Type /Catalog /Pages 2 0 R /Perms <</DocMDP 6 0 R>> /AcroForm <</Fields [5 0 R] /SigFlags 3>>>>", "<</Type /Pages /Kids [3 0 R] /Count 1>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 300 300] /Resources <<>> /Annots [4 0 R 5 0 R]>>", "<</Type /Annot /Subtype /Text /Rect [0 0 9 9] /Contents (one) /Popup 5 0 R>>",
            "<</Type /Annot /Subtype /Widget /FT /Sig /T (s) /V 6 0 R /Rect [0 0 0 0] /P 3 0 R>>",
            $"<</Type /Sig /Filter /Adobe.PPKLite /ByteRange [0 1 2 3] /Contents <30> /Reference [<</Type /SigRef /TransformMethod /DocMDP /TransformParams <</Type /TransformParams /P {permits} /V /1.2>>>>]>>"));
        Equal("Note:one", Said(pdf.Pages[0]));
        Equal(0, pdf.Warnings.Count, "reading says nothing");
        pdf.Pages[0].Comments[0].Reply("yes");
        pdf.Pages[0].Comments[0].Remove();
        pdf.Pages[0].AddComment(new PdfRect(1, 1, 9, 9), Made(PdfCommentKind.Note, "two"));
        var saved = PdfDocument.Open(pdf.ToArray());
        True(pdf.Warnings.Any(w => w.Kind == PdfWarningKind.SignatureBroken), "told");
        Equal("Note:two s", Said(saved.Pages[0]) + " " + Assert.Single(saved.Form.Fields).Name);
    }

    // ---- removed --------------------------------------------------------------------------------------------------

    /// <summary>The words of comments and the names of their authors.</summary>
    private static readonly string[] Words = ["Eva Lindgren", "Jon Birch", "Ada Birch", "Comment ", "An answer", "Over two", "/Popup", "/Highlight", "/Annot", "/Annots", "/FreeText"];

    [Theory, InlineData(false, false), InlineData(true, false), InlineData(false, true), InlineData(true, true)]
    public static void RemovedCommentsLeaveNothing(bool tagged, bool opened)
    {
        var pdf = Sample(accessible: tagged);
        if (opened) pdf = PdfDocument.Open(pdf.ToArray());
        True(Words.All(Plain(pdf).Contains), "all there");
        foreach (var comment in pdf.Pages[0].Comments) comment.Remove();
        string left = Plain(pdf);
        Equal("", string.Join('|', Words.Where(left.Contains)), "left");
        Equal(left.Length, Plain(pdf).Length, "saved twice");
        Equal(0, RoundTrip(pdf).Pages[0].Comments.Count);
    }

    /// <summary>A tagged file of another program: the tag of the comment says its words too, beside the text it marks or alone.</summary>
    private static byte[] TaggedByOthers() => RawPdf.Build("/Root 1 0 R",
        "<</Type /Catalog /Pages 2 0 R /MarkInfo <</Marked true>> /StructTreeRoot 6 0 R>>", "<</Type /Pages /Kids [3 0 R] /Count 1>>",
        "<</Type /Page /Parent 2 0 R /MediaBox [0 0 300 300] /Resources <<>> /Annots [4 0 R 5 0 R] /StructParents 0 /Contents 11 0 R>>",
        "<</Type /Annot /Subtype /Highlight /Rect [0 0 9 9] /Contents (secret one) /StructParent 1 /P 3 0 R>>",
        "<</Type /Annot /Subtype /Text /Rect [0 0 9 9] /Contents (public) /StructParent 2 /P 3 0 R>>",
        "<</Type /StructTreeRoot /K [7 0 R] /ParentTree <</Nums [0 [8 0 R] 1 9 0 R 2 10 0 R]>> /ParentTreeNextKey 3>>",
        "<</Type /StructElem /S /Document /P 6 0 R /K [8 0 R 9 0 R 10 0 R]>>", "<</Type /StructElem /S /P /P 7 0 R /Pg 3 0 R /K 0>>",
        "<</Type /StructElem /S /Annot /P 7 0 R /Pg 3 0 R /Alt (secret one, said) /K <</Type /OBJR /Obj 4 0 R>>>>",
        "<</Type /StructElem /S /Annot /P 7 0 R /Pg 3 0 R /Alt (public, said) /K <</Type /OBJR /Obj 5 0 R>>>>",
        RawPdf.Stream("", "/P <</MCID 0>> BDC EMC"u8.ToArray()));

    [Theory, InlineData("saved"), InlineData("imported"), InlineData("imported again"), InlineData("in a page of another")]
    public static void TheTagOfARemovedCommentGoesToo(string how)
    {
        var pdf = PdfDocument.Open(TaggedByOthers());
        PdfDocument result = pdf;
        if (how == "imported again") { result = new PdfDocument(); result.ImportPages(pdf); result.RemovePage(0); }
        if (how == "in a page of another") { result = new PdfDocument(); pdf = result; result.ImportPages(PdfDocument.Open(TaggedByOthers())); }
        pdf.Pages[0].Comments[0].Remove();
        if (how.StartsWith("imported")) { if (how == "imported") result = new PdfDocument(); result.ImportPages(pdf); }
        string file = Plain(result);
        True(!file.Contains("secret") && file.Contains("(public)") && file.Contains("(public, said)"), file);
        var saved = RoundTrip(result);
        Equal(1, saved.Pages[0].Comments.Count);
        True(saved.Catalog.GetDict("StructTreeRoot")!.GetDict("ParentTree")!.GetArray("Nums")!.Items.All(item => item.Resolve() is not PdfNull), "no number leads to nothing");
    }

    [Fact]
    public static void PagesThatShareAListKeepTheOtherComments()
    {
        byte[] file = RawPdf.Build("/Root 1 0 R", "<</Type /Catalog /Pages 2 0 R>>", "<</Type /Pages /Kids [3 0 R 4 0 R] /Count 2>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 300 300] /Resources <<>> /Annots 5 0 R>>", "<</Type /Page /Parent 2 0 R /MediaBox [0 0 300 300] /Resources <<>> /Annots 5 0 R>>",
            "[6 0 R 7 0 R]", "<</Type /Annot /Subtype /Text /Rect [0 0 9 9] /Contents (one)>>", "<</Type /Annot /Subtype /Text /Rect [0 0 9 9] /Contents (two)>>");
        var pdf = PdfDocument.Open(file);
        pdf.Pages[0].Comments[0].Remove();
        pdf.Pages[0].AddComment(new PdfRect(1, 1, 9, 9), Made(PdfCommentKind.Note, "three"));
        var saved = RoundTrip(pdf);
        Equal("Note:two Note:three | Note:two", Said(saved.Pages[0]) + " | " + Said(saved.Pages[1]));
    }

    [Fact]
    public static void ACommentThatTwoPagesListIsTakenOffBoth()
    {
        byte[] file = RawPdf.Build("/Root 1 0 R", "<</Type /Catalog /Pages 2 0 R>>", "<</Type /Pages /Kids [3 0 R 4 0 R] /Count 2>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 300 300] /Resources <<>> /Annots [5 0 R]>>", "<</Type /Page /Parent 2 0 R /MediaBox [0 0 300 300] /Resources <<>> /Annots [5 0 R 6 0 R]>>",
            "<</Type /Annot /Subtype /Text /Rect [0 0 9 9] /Contents (one)>>", "<</Type /Annot /Subtype /Text /Rect [0 0 9 9] /Contents (two)>>");
        foreach (bool imported in new[] { false, true })
        {
            var pdf = PdfDocument.Open(file);
            pdf.Pages[0].Comments[0].Remove();
            if (imported) pdf = PdfDocument.Merge(pdf);
            pdf = RoundTrip(pdf);
            True(!pdf.Pages[0].Dictionary.ContainsKey("Annots"), "none on the first");
            Equal("two", string.Join(' ', pdf.Pages[1].Dictionary.GetArray("Annots")!.Items.Select(item => (item.Resolve() as PdfDictionary)?.GetText("Contents") ?? "nothing")));
        }
    }

    [Theory]
    [InlineData("a window of a comment that no page lists", "Other:SECRET", "[5 0 R]", "<</Type /Annot /Subtype /Text /Rect [0 0 9 9] /Contents (SECRET) /T (SECRET) /Popup 5 0 R>>", "<</Type /Annot /Subtype /Popup /Rect [0 0 9 9] /Parent 4 0 R>>")]
    [InlineData("a window of a link", "Other:SECRET", "[5 0 R 4 0 R]", "<</Type /Annot /Subtype /Link /Rect [0 0 9 9] /Contents (public)>>", "<</Type /Annot /Subtype /Popup /Rect [0 0 9 9] /Contents (SECRET) /T (SECRET) /Parent 4 0 R>>")]
    [InlineData("a window of a field", "Other:SECRET", "[5 0 R 4 0 R]", "<</Type /Annot /Subtype /Widget /FT /Tx /T (name) /V (public) /Rect [0 0 9 9]>>", "<</Type /Annot /Subtype /Popup /Rect [0 0 9 9] /Contents (SECRET) /T (SECRET) /Parent 4 0 R>>")]
    [InlineData("two windows that are each other's", "Other:SECRET Other:SECRET", "[5 0 R 4 0 R]", "<</Type /Annot /Subtype /Popup /Rect [0 0 9 9] /Contents (SECRET) /Parent 5 0 R>>", "<</Type /Annot /Subtype /Popup /Rect [0 0 9 9] /Contents (SECRET) /Parent 4 0 R>>")]
    [InlineData("an unknown subtype and no type", "Other:SECRET", "[4 0 R]", "<</Subtype /Unheard /Rect [0 0 9 9] /Contents (SECRET)>>", "null")]
    [InlineData("an unknown subtype, no type and no place", "Other:SECRET", "[4 0 R]", "<</Subtype /Unheard /Contents (SECRET)>>", "null")]
    [InlineData("an unknown subtype, no type, and a drawing alone", "Other:", "[4 0 R]", "<</Subtype /Unheard /Rect [0 0 9 9] /AP <</N <</Off (SECRET)>>>>>>", "null")]
    [InlineData("an author alone", "Other:", "[4 0 R]", "<</Subtype /Unheard /T (SECRET)>>", "null")]
    [InlineData("a subject and a name", "Other:", "[4 0 R]", "<</Subtype /Unheard /Subj (SECRET) /NM (SECRET)>>", "null")]
    [InlineData("another type and an unknown subtype", "Other:SECRET", "[4 0 R]", "<</Type /annot /Subtype /Foo /Contents (SECRET)>>", "null")]
    [InlineData("nothing known", "Other:", "[4 0 R]", "<</Words (SECRET)>>", "null")]
    [InlineData("a comment that an action hides", "Note:SECRET", "[4 0 R] /AA <</O <</S /Hide /T 4 0 R>>>>", "<</Type /Annot /Subtype /Text /Rect [0 0 9 9] /Contents (SECRET) /Words (SECRET)>>", "null")]
    [InlineData("the place of a field that does not say it is one", "Other:SECRET", "[4 0 R 5 0 R]", "<</Rect [0 0 9 9] /TU (public) /Parent <</FT /Tx /T (name) /Kids [4 0 R]>>>>", "<</Type /Annot /Contents (SECRET)>>")]
    [InlineData("no subtype", "Other:SECRET", "[4 0 R]", "<</Type /Annot /Rect [0 0 9 9] /Contents (SECRET)>>", "null")]
    [InlineData("neither", "Other:SECRET", "[4 0 R]", "<</Rect [0 0 9 9] /Contents (SECRET)>>", "null")]
    [InlineData("no subtype, and what looks like a field and has no kind of one", "Other:SECRET", "[4 0 R]", "<</Type /Annot /Rect [0 0 9 9] /T (a) /V (b) /Parent null /Contents (SECRET)>>", "null")]
    [InlineData("another type", "Note:SECRET", "[4 0 R]", "<</Type /Annotation /Subtype /Text /Rect [0 0 9 9] /Contents (SECRET)>>", "null")]
    public static void NothingIsLeftOfWhatIsHardToKnowForAComment(string what, string read, string listed, string four, string five)
    {
        // A tag leads to both, so that taking them off the page is not enough.
        var pdf = PdfDocument.Open(RawPdf.Build("/Root 1 0 R", "<</Type /Catalog /Pages 2 0 R /StructTreeRoot 6 0 R>>", "<</Type /Pages /Kids [3 0 R] /Count 1>>",
            $"<</Type /Page /Parent 2 0 R /MediaBox [0 0 300 300] /Resources <<>> /Annots {listed}>>", four, five, "<</Type /StructTreeRoot /K 7 0 R>>",
            "<</Type /StructElem /S /Annot /P 6 0 R /Pg 3 0 R /K [<</Type /OBJR /Obj 4 0 R>> <</Type /OBJR /Obj 5 0 R>>]>>"));
        Equal(read, Said(pdf.Pages[0]), what);
        foreach (var comment in pdf.Pages[0].Comments) comment.Remove();
        string left = Plain(pdf);
        True(!left.Contains("SECRET"), what + ": " + left);
        Equal(four.Contains("public"), left.Contains("(public)"), what + ", links and fields stay");
        Equal("", Said(RoundTrip(pdf).Pages[0]), what);
    }

    // ---- merged ---------------------------------------------------------------------------------------------------

    [Fact]
    public static void CommentsComeAlongWithTheirTagsWhenPagesAreImported()
    {
        byte[] file = Sample().ToArray();
        var merged = new PdfDocument { PdfUA = PdfUALevel.UA1, Language = "en-GB" };
        merged.Info.Title = "Both";
        foreach (string title in new[] { "First", "Second" }) merged.ImportPages(Sample(title: title));
        var both = RoundTrip(merged);
        string one = Said(PdfDocument.Open(file).Pages[0]);
        Equal(one + "|" + one, string.Join('|', both.Pages.Select(Said)));
        // Each is held by a tag of its own, and is found from it and leads to it: eight comments, an answer and a decision on each page.
        Equal("10 10", $"{Tagged(both, 0)} {Tagged(both, 1)}");
        // Added to a document whose tags came with its pages, and to a file that has its own.
        merged.Pages[1].AddComment(new PdfRect(1, 1, 90, 30), Made(PdfCommentKind.Stamp));
        Equal("10 11", $"{Tagged(RoundTrip(merged), 0)} {Tagged(RoundTrip(merged), 1)}");
        var opened = PdfDocument.Open(file);
        opened.ImportPages(PdfDocument.Open(file));
        opened.Pages[1].Comments[0].Remove();
        opened.Pages[0].AddComment(new PdfRect(1, 1, 90, 30), Made(PdfCommentKind.Stamp, "New"));
        Equal(one + " Stamp:New|" + one[(one.IndexOf(']') + 2)..], string.Join('|', RoundTrip(opened).Pages.Select(Said)));
    }

    /// <summary>How many annotations of a page have a tag Annot that holds them, and that the numbers of the tree lead to.</summary>
    private static int Tagged(PdfDocument pdf, int page)
    {
        var root = pdf.Catalog.GetDict("StructTreeRoot")!;
        var tags = new Dictionary<int, PdfObject>();
        var open = new Stack<PdfDictionary>([root.GetDict("ParentTree")!]);
        while (open.TryPop(out var node))
        {
            foreach (var kid in node.GetArray("Kids")?.Items ?? []) open.Push((PdfDictionary)kid.Resolve());
            if (node.GetArray("Nums") is { } nums) for (int i = 0; i + 1 < nums.Count; i += 2) tags[(int)nums.Number(i)] = nums[i + 1];
        }
        return pdf.Pages[page].Dictionary.GetArray("Annots")!.Items.Select(item => (PdfDictionary)item.Resolve()).Count(annotation => annotation.Get("StructParent") is PdfNumber number
            && tags[(int)number.Value] is PdfDictionary tag && tag.GetName("S") == "Annot" && ReferenceEquals(((PdfDictionary)tag.GetArray("K")![0].Resolve()).Get("Obj"), annotation));
    }

    // ---- files made to do harm --------------------------------------------------------------------------------------

    /// <summary>A page whose annotations are these, the first with the number 4.</summary>
    private static byte[] Listed(params string[] annotations) => RawPdf.Build("/Root 1 0 R", ["<</Type /Catalog /Pages 2 0 R>>", "<</Type /Pages /Kids [3 0 R] /Count 1>>",
        $"<</Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources <<>> /Annots [{string.Join(' ', Enumerable.Range(4, annotations.Length).Select(n => n + " 0 R"))}]>>", .. annotations]);

    [Fact]
    public static void HostileCommentsAreReadAsPlainTextAndRemovedWhole()
    {
        var pdf = PdfDocument.Open(Listed(
            "<</Type /Annot /Subtype /Text /Rect [0 0 20 20] /Contents (Hello) /RC (<body><script>x</script><p>Other</p></body>) /A <</S /JavaScript /JS (app.alert\\(1\\))>> /AA <</E <</S /Launch /F (calc.exe)>>>>>>",
            "<</Type /Annot /Subtype /Text /Contents (in a circle 1) /Rect [0 0 1 1] /IRT 6 0 R>>", "<</Type /Annot /Subtype /Text /Contents (in a circle 2) /Rect [0 0 1 1] /IRT 5 0 R>>",
            "<</Type /Annot /Subtype /Text /Contents (itself) /IRT 7 0 R>>",
            "<</Subtype /Highlight /QuadPoints [1 2 (x) /Y null 4 5 6 7 8] /Rect [5] /C [9 -9 (x)] /CA 7 /M (never) /T 12 /Contents [1]>>",
            "<</Subtype /Popup /Contents (left over)>>", "17", "<</Subtype 5>>", "<</Subtype /RichMedia /Rect [0 0 9 9] /Contents (film)>>", "<</Type /Annot /Subtype /Ink /StateModel 3 /State (Other) /IRT 4 0 R>>"));
        var all = pdf.Pages[0].Comments;
        Equal("Note:Hello Note:in a circle 1[Note:in a circle 2] Note:itself Highlight: Other:left over Other: Other:film", Said(pdf.Pages[0]));
        foreach (var c in all) { _ = c.Areas; c.Reply("An answer", "Me", PdfCommentStatus.Completed); }
        foreach (var c in all) c.Remove();
        string left = Plain(pdf);
        Equal("", string.Join('|', new[] { "JavaScript", "Launch", "circle", "film", "An answer" }.Where(left.Contains)));
    }

    [Fact]
    public static void WhatIsNoCommentIsNeitherReadNorEmptied()
    {
        // A page lists itself, the catalog and two fonts among its annotations, all but one of the fonts with the subtype of a comment.
        byte[] file = RawPdf.Build("/Root 1 0 R", "<</Subtype /Text /Contents (catalog) /Pages 2 0 R>>", "<</Type /Pages /Kids [3 0 R] /Count 1>>",
            "<</Subtype /Text /Parent 2 0 R /MediaBox [0 0 300 300] /Resources <</Font <</F 4 0 R /G 7 0 R>>>> /Annots [1 0 R 3 0 R 4 0 R 5 0 R 7 0 R] /Contents 6 0 R>>",
            "<</Subtype /Type1 /BaseFont /Helvetica>>", "<</Type /Annot /Subtype /Text /Contents (comment) /Popup 4 0 R /Rect [0 0 9 9]>>", RawPdf.Stream("", "BT /F 12 Tf (x) Tj ET"u8.ToArray()), "<</Type /Font /Subtype /Text /BaseFont /Courier>>");
        var pdf = PdfDocument.Open(file);
        Equal("Note:comment", Said(pdf.Pages[0]));
        pdf.Pages[0].Comments[0].Remove();
        // Not kept for the outside checker: the catalog is faulty on purpose.
        var saved = PdfDocument.Open(pdf.ToArray());
        Equal("Helvetica", saved.Pages[0].Dictionary.GetDict("Resources")!.GetDict("Font")!.GetDict("F")!.GetName("BaseFont")!);
    }

    [Theory, InlineData("/Subtype /Stamp"), InlineData("/Subtype /Stamp /Rect [0 0 9 9]"), InlineData("/Subtype /Stamp /Rect [0 0 9 9] /Contents (SECRET) /RC (SECRET) /DS (SECRET) /AP <</N 14 0 R>>")]
    public static void WhatTheDocumentNeedsStaysWholeWhenAPageListsItAsAComment(string looks)
    {
        // The form, the names, the tree of pages, the tags with a tag and their numbers, a font and a list of resources.
        byte[] file = RawPdf.Build("/Root 1 0 R", $"<</Type /Catalog /Pages 2 0 R /AcroForm 4 0 R /Names 6 0 R /StructTreeRoot 8 0 R /MarkInfo <</Marked true>>>>",
            $"<</Kids [3 0 R] /Count 1 {looks}>>", "<</Type /Page /Parent 2 0 R /MediaBox [0 0 300 300] /Resources 11 0 R /Annots [2 0 R 4 0 R 6 0 R 7 0 R 8 0 R 9 0 R 10 0 R 11 0 R 12 0 R 5 0 R] /StructParents 0 /Contents 13 0 R>>",
            $"<</Fields [5 0 R] /DA (/F 9 Tf) {looks}>>", "<</Type /Annot /Subtype /Widget /FT /Tx /T (name) /V (value) /Rect [0 0 9 9] /P 3 0 R>>", $"<</Dests 7 0 R {looks}>>", $"<</Names [(here) [3 0 R /Fit]] {looks}>>",
            $"<</K 9 0 R /ParentTree 10 0 R {looks}>>", $"<</S /P /P 8 0 R /Pg 3 0 R /K 0 /Alt (said) {looks}>>", $"<</Nums [0 [9 0 R]] {looks}>>", $"<</Font <</F 12 0 R>> {looks}>>", $"<</BaseFont /Helvetica {looks}>>",
            RawPdf.Stream("", "/P <</MCID 0>> BDC BT /F 12 Tf (x) Tj ET EMC"u8.ToArray()), RawPdf.Stream("/Type /XObject /Subtype /Form /BBox [0 0 9 9]", "(SECRET) Tj"u8.ToArray()));
        var pdf = PdfDocument.Open(file);
        foreach (var comment in pdf.Pages[0].Comments) comment.Remove();
        // Not kept for the outside checker: the file is faulty on purpose.
        string left = Plain(pdf);
        True(!left.Contains("SECRET"), left);
        pdf = PdfDocument.Open(Encoding.Latin1.GetBytes(left));
        Equal("name=value", string.Join(' ', pdf.Form.Fields.Select(field => $"{field.Name}={field.Value}")));
        Equal("/F 9 Tf", pdf.Catalog.GetDict("AcroForm")!.GetText("DA"));
        Equal(1, pdf.Pages.Count);
        Equal(0, pdf.Pages[0].Comments.Count);
        Equal("here", Encoding.Latin1.GetString(((PdfString)pdf.Catalog.GetDict("Names")!.GetDict("Dests")!.GetArray("Names")![0].Resolve()).Bytes));
        var tags = pdf.Catalog.GetDict("StructTreeRoot")!;
        Equal("said", tags.GetDict("K")!.GetText("Alt"));
        True(ReferenceEquals(tags.GetDict("K"), ((PdfArray)tags.GetDict("ParentTree")!.GetArray("Nums")![1].Resolve())[0].Resolve()), "the numbers lead to the tag");
        Equal("Helvetica", pdf.Pages[0].Dictionary.GetDict("Resources")!.GetDict("Font")!.GetDict("F")!.GetName("BaseFont"));
    }

    [Fact]
    public static void WhatTheDocumentNeedsStaysWholeAlsoWithNothingButWhatACommentHas()
    {
        // The setting that a page draws with, a layer, and a field that is part of another.
        byte[] file = RawPdf.Build("/Root 1 0 R", "<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [5 0 R]>> /OCProperties <</OCGs [6 0 R] /D <</Order [6 0 R]>>>>>>", "<</Type /Pages /Kids [3 0 R] /Count 1>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 300 300] /Resources <</ExtGState <</G 4 0 R>>>> /Annots [4 0 R 6 0 R 7 0 R] /Contents 8 0 R>>", "<</Type /Annot /Subtype /Stamp /Rect [0 0 1 1] /ca 0 /CA 0>>",
            "<</FT /Tx /T (name) /Kids [7 0 R]>>", "<</Type /Annot /Subtype /Text /Rect [0 0 9 9] /Name (Layer)>>", "<</Type /Annot /Subtype /Text /Parent 5 0 R /Rect [0 0 9 9] /Contents (SECRET)>>", RawPdf.Stream("", "/G gs"u8.ToArray()));
        var pdf = PdfDocument.Open(file);
        foreach (var comment in pdf.Pages[0].Comments) comment.Remove();
        string left = Plain(pdf);
        True(!left.Contains("SECRET"), left);
        pdf = PdfDocument.Open(Encoding.Latin1.GetBytes(left));
        Equal(0, pdf.Pages[0].Comments.Count);
        Equal(0.0, pdf.Pages[0].Dictionary.GetDict("Resources")!.GetDict("ExtGState")!.GetDict("G")!.GetArray("Rect")!.Number(0));
        True(pdf.Pages[0].Dictionary.GetDict("Resources")!.GetDict("ExtGState")!.GetDict("G")!.ContainsKey("CA"), "the setting");
        Equal("Layer", ((PdfDictionary)pdf.Catalog.GetDict("OCProperties")!.GetArray("OCGs")![0].Resolve()).GetText("Name"));
        Equal(4, ((PdfDictionary)((PdfDictionary)pdf.Catalog.GetDict("AcroForm")!.GetArray("Fields")![0].Resolve()).GetArray("Kids")![0].Resolve()).GetArray("Rect")!.Count);
    }

    [Fact]
    public static void WhatAPageThatCameLaterNeedsStaysWholeToo()
    {
        byte[] file = RawPdf.Build("/Root 1 0 R", "<</Type /Catalog /Pages 2 0 R>>", "<</Type /Pages /Kids [3 0 R] /Count 1>>", "<</Type /Page /Parent 2 0 R /MediaBox [0 0 300 300] /Resources <</Font <</F 4 0 R>>>> /Annots [4 0 R]>>",
            "<</BaseFont /Helvetica /Subtype /Stamp /Rect [0 0 9 9] /Contents (SECRET)>>");
        var pdf = new PdfDocument();
        for (int i = 0; i < 2; i++)
        {
            pdf.ImportPages(PdfDocument.Open(file));
            Assert.Single(pdf.Pages[i].Comments).Remove();
            string saved = Plain(pdf);
            Equal($"{i + 1} False", $"{saved.Split("/Helvetica").Length - 1} {saved.Contains("SECRET")}");
        }
    }

    [Fact]
    public static void FilesWithRandomCommentsAreReadAndCleaned()
    {
        // Everything that the reading looks at, with values of every kind, in lists that lead anywhere.
        string[] subtypes = ["/Text", "/Highlight", "/Popup", "/Link", "/Widget", "/FreeText", "/Ink", "/Stamp", "/Nothing", "7", "(Text)", "null"], keys = ["IRT", "RT", "Parent", "Popup", "State", "StateModel", "Contents", "T", "M", "C", "F", "Rect", "QuadPoints", "StructParent", "Type", "P", "AP", "NM"];
        int rounds = LongRun.Cases(1_000);
        for (int seed = 0; seed < rounds; seed++)
        {
            var random = new Random(seed);
            int count = random.Next(1, 12);
            string Value(int depth = 0) => random.Next(depth > 2 ? 9 : 12) switch
            {
                0 => $"{random.Next(-3, 300)}", 1 => $"({(char)random.Next('a', 'z')}\\{random.Next(100, 377)})", 2 => "/Group", 3 => "(Review)", 4 => "(Accepted)", 5 => "null", 6 or 7 or 8 => $"{random.Next(1, count + 6)} 0 R",
                9 => $"[{string.Join(' ', Enumerable.Range(0, random.Next(10)).Select(_ => Value(depth + 1)))}]", 10 => $"<</Subtype /Popup /{keys[random.Next(keys.Length)]} {Value(depth + 1)}>>", _ => "1e30",
            };
            var annotations = Enumerable.Range(0, count).Select(_ => $"<</Subtype {subtypes[random.Next(subtypes.Length)]} {string.Concat(keys.Where(_ => random.Next(3) == 0).Select(key => $"/{key} {Value()} "))}>>").ToArray();
            try
            {
                var pdf = PdfDocument.Open(Listed(annotations));
                foreach (var page in pdf.Pages)
                {
                    var all = page.Comments;
                    foreach (var c in all.Concat(all.SelectMany(c => c.Replies))) _ = (c.Areas.Count, c.Author, c.Date, c.Color, c.Status);
                    if (seed % 3 == 0 && all.Count > 0) all[random.Next(all.Count)].Reply("a", "b", PdfCommentStatus.Accepted);
                    if (seed % 3 == 1) page.AddComment(new PdfRect(1, 1, 9, 9), Made(PdfCommentKind.Note));
                    foreach (var c in page.Comments) c.Remove();
                    Equal(0, page.Comments.Count);
                }
                var merged = new PdfDocument();
                merged.ImportPages(pdf);
                Equal(0, PdfDocument.Open(merged.ToArray()).Pages.Sum(page => page.Comments.Count));
                Equal(0, PdfDocument.Open(pdf.ToArray()).Pages.Sum(page => page.Comments.Count));
            }
            catch (Exception e) when (e is not PdfFormatException) { throw new Exception($"Seed {seed}: {string.Join(' ', annotations)}", e); }
        }
    }

    // ---- what it costs -----------------------------------------------------------------------------------------------

    [Fact]
    public static void ThousandsOfCommentsCostWhatTheirNumberComesTo()
    {
        const int Many = 4_000;
        var seconds = new Dictionary<string, double>();
        void Timed(string what, Action work) => seconds[what] = ThreadCpu.Cost(work).Seconds;
        var pdf = new PdfDocument();
        var page = pdf.AddPage(PageSize.A4);
        Timed("adding", () => { for (int i = 0; i < Many; i++) page.AddComment(new PdfRect(50, 50 + i % 700, 100, 12), Made(PdfCommentKind.Highlight, "c" + i)); });
        byte[] file = [];
        Timed("saving", () => file = pdf.ToArray());
        pdf = PdfDocument.Open(file);
        page = pdf.Pages[0];
        Timed("reading one by one", () => { for (int i = 0; i < page.Comments.Count; i++) _ = page.Comments[i].Areas; });
        Timed("answering", () => { foreach (var comment in page.Comments) comment.Reply("Yes"); });
        Timed("removing", () => { foreach (var comment in page.Comments) comment.Remove(); Equal(0, page.Comments.Count); });
        // Many files are merged, and the comments of each are taken out when it has come.
        file = Sample().ToArray();
        var merged = new PdfDocument();
        Timed("merging and removing", () => { for (int i = 0; i < Many / 2; i++) { merged.ImportPages(PdfDocument.Open(file)); foreach (var comment in merged.Pages[i].Comments) comment.Remove(); Equal(0, merged.Pages[i].Comments.Count); } });
        TestContext.Current.TestOutputHelper?.WriteLine(string.Join(", ", seconds.Select(one => $"{one.Key} {one.Value:0.000} s")));
        foreach (var (what, time) in seconds) InTime(time < 3, $"{what} {Many} comments took {time:0.0} s");
    }

    [Fact]
    public static void ALongChainOfAnswersIsReadAndRemovedInTime()
    {
        const int Many = 50_000;
        byte[] file = Listed([.. Enumerable.Range(0, Many).Select(i => $"<</Subtype /Text /Contents (c{i}) /Rect [0 0 9 9] {(i % 2 == 0 ? "/StateModel (Review) /State (Accepted)" : "")}{(i == Many - 1 ? "" : $" /IRT {i + 5} 0 R")}>>")]);
        var (seconds, _) = ThreadCpu.Cost(() =>
        {
            var pdf = PdfDocument.Open(file);
            var top = Assert.Single(pdf.Pages[0].Comments);
            Equal(Many / 2 - 1, top.Replies.Count);
            top.Remove();
            Equal(0, pdf.Pages[0].Comments.Count);
            True(pdf.ToArray().Length < 2_000, "nothing is left");
        });
        InTime(seconds < 6, $"{seconds:0.0} s");
    }
}
