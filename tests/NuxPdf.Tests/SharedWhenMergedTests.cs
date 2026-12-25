using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>NUXPDF-176. Merged documents that were just made share their fonts and their logo in the file.</summary>
public static class SharedWhenMergedTests
{
    private static readonly PdfImage Logo = PdfImage.FromFile(Asset("logo.png"));
    private static PdfFont Font(double size = 12) => new(PdfFontFamily.Arimo.Regular, size);

    private static PdfDocument Letter(string text, PdfImage? logo = null)
    {
        var doc = new PdfDocument();
        var g = doc.AddPage().Graphics;
        g.DrawImage(logo ?? Logo, 40, 40, 100);
        g.DrawString(text, Font(), PdfColor.Black, 40, 200);
        return doc;
    }

    private static PdfObject Held(PdfPage page, string kind) => page.Dictionary.GetDict("Resources")!.GetDict(kind)!.Entries.Single().Value;

    private static string TextMapOf(PdfPage page) =>
        System.Text.Encoding.ASCII.GetString(((PdfStream)((PdfDictionary)Held(page, "Font").Resolve()).Get("ToUnicode")!).Decode());

    [Fact]
    public static void ManyLettersAreAboutAsSmallAsOneDocument()
    {
        string[] names = ["Zoë Müller", "Łukasz Wójcik", "José O'Brien", "Νίκος Παπαδόπουλος", "Дмитрий Иванов"];
        Document Of(IEnumerable<int> letters)
        {
            var doc = new Document();
            foreach (int i in letters)
            {
                var section = doc.AddSection();
                section.AddImage(Logo, 150);
                section.AddParagraph("Letter to " + names[i % names.Length]);
            }
            return doc;
        }
        byte[] merged = RoundTripBytes(PdfDocument.Merge([.. Enumerable.Range(0, 60).Select(i => Of([i]).Render())]));
        byte[] one = Of(Enumerable.Range(0, 60)).ToArray();
        True(merged.Length < one.Length * 1.1 + 5000, $"60 letters merged are {merged.Length:N0} bytes, and one document {one.Length:N0}");
        Equal(FontPrograms(one).Count, FontPrograms(merged).Count, "fonts in the file:");
    }

    private static byte[] RoundTripBytes(PdfDocument doc)
    {
        RoundTrip(doc);
        return doc.ToArray();
    }

    [Fact]
    public static void EveryPageFindsItsLettersAndPictureInTheSharedObjects()
    {
        var all = PdfDocument.Merge(Letter("abc"), Letter("xyz"), Letter("ĄŻ€"));
        var saved = RoundTrip(all);
        foreach (string kind in new[] { "Font", "XObject" })
            Equal(1, saved.Pages.Select(page => Held(page, kind)).Distinct(ReferenceEqualityComparer.Instance).Count(), kind);
        if (IndependentReader.Name is null) return;
        string text = IndependentReader.TextOf(all.ToArray());
        foreach (string word in new[] { "abc", "xyz", "ĄŻ€" }) Assert.Contains(word, text);
    }

    /// <summary>What is drawn on the source later comes with the next import, and the pages that are there find it as well.</summary>
    [Fact]
    public static void AFontThatGrewIsSharedOnly()
    {
        var source = Letter("abc");
        var target = PdfDocument.Merge(Letter("first"));
        target.ImportPages(source);
        target.ToArray();
        source.Pages[0].Graphics.DrawString("WQ", Font(), PdfColor.Black, 40, 300);
        var before = TextMapOf(RoundTrip(target).Pages[1]);
        True(!before.Contains("> <0057>"), "what was drawn since is not in the copy");
        target.ImportPages(source);
        var saved = RoundTrip(target);
        True(TextMapOf(saved.Pages[2]).Contains("> <0057>"), "the later copy has the new letters");
        Equal(1, FontPrograms(target.ToArray()).Count, "fonts in the file:");
        if (IndependentReader.Name is not null) Assert.Contains("WQ", IndependentReader.TextOf(target.ToArray()));
    }

    /// <summary>The target is imported somewhere else, with everything it took.</summary>
    [Fact]
    public static void AMergedDocumentIsMergedAgain()
    {
        var half = PdfDocument.Merge(Letter("abc"), Letter("def"));
        var all = PdfDocument.Merge(half, PdfDocument.Merge(Letter("ghi"), half), Letter("jkl"));
        var saved = RoundTrip(all);
        Equal(6, saved.Pages.Count, "pages:");
        byte[] bytes = all.ToArray();
        Equal(1, FontPrograms(bytes).Count, "fonts in the file:");
        Equal(1, saved.Pages.Select(page => Held(page, "XObject")).Distinct(ReferenceEqualityComparer.Instance).Count(), "pictures:");
        if (IndependentReader.Name is not null) foreach (string word in new[] { "abc", "def", "ghi", "jkl" }) Assert.Contains(word, IndependentReader.TextOf(bytes));
    }

    /// <summary>A picture whose object the program changed is another picture, in the source and in the target.</summary>
    [Theory, InlineData(0), InlineData(1)]
    public static void APictureThatWasChangedIsNotShared(int changed)
    {
        PdfDocument[] letters = [Letter("abc"), Letter("def")];
        ((PdfStream)Held(letters[changed].Pages[0], "XObject").Resolve()).Dictionary["Interpolate"] = PdfBool.True;
        var saved = RoundTrip(PdfDocument.Merge(letters));
        for (int i = 0; i < 2; i++)
            True((i == changed) == ((PdfStream)Held(saved.Pages[i], "XObject").Resolve()).Dictionary.ContainsKey("Interpolate"), $"page {i}");
    }

    [Fact]
    public static void WhatChangesInTheTargetDoesNotReachTheSource()
    {
        var source = Letter("abc");
        var target = PdfDocument.Merge(source, Letter("xyz"));
        ((PdfStream)Held(target.Pages[0], "XObject").Resolve()).Dictionary["Interpolate"] = PdfBool.True;
        target.ToArray();
        var saved = RoundTrip(source);
        True(!((PdfStream)Held(saved.Pages[0], "XObject").Resolve()).Dictionary.ContainsKey("Interpolate"), "the picture of the source is as it was");
        True(!TextMapOf(saved.Pages[0]).Contains("> <0078>"), "the font of the source has no letters of the other document");
    }

    /// <summary>In Cousine the space and the no-break space are one glyph. Each document says which it drew, and copied text has to be that.</summary>
    [Fact]
    public static void AGlyphThatStandsForSomethingElseIsNotShared()
    {
        const string space = "a b", noBreak = "a\u00A0b";
        PdfDocument Page(string text) => Another(new PdfDocument(), text);
        PdfDocument Another(PdfDocument doc, string text)
        {
            doc.AddPage().Graphics.DrawString(text, new PdfFont(PdfFontFamily.Cousine.Regular, 12), PdfColor.Black, 40, 40);
            return doc;
        }
        var target = PdfDocument.Merge(Page(space), Page(noBreak), Page(space), Page(noBreak));
        // Drawn by the target itself, and by a source after it was imported.
        Another(target, noBreak);
        foreach (string text in new[] { space, noBreak })
        {
            var source = Page("ab");
            target.ImportPages(source);
            target.ImportPages(Another(source, text), 1);
        }
        var saved = RoundTrip(target);
        string?[] says = [space, noBreak, space, noBreak, noBreak, null, space, null, noBreak];
        Equal(says.Length, saved.Pages.Count, "pages:");
        for (int i = 0; i < says.Length; i++)
            if (says[i] is { } text) True(TextMapOf(saved.Pages[i]).Contains($"> <{(int)text[1]:X4}>"), $"page {i} says {(int)text[1]:X4}");
        Equal(2, FontPrograms(target.ToArray()).Count, "one for each of the two meanings:");
    }

    /// <summary>A page of another document that is drawn on many pages of the target, and pages that came: one font for all.</summary>
    [Fact]
    public static void PagesDrawnOnOthersShareToo()
    {
        var target = PdfDocument.Merge(Letter("abc"), Letter("def"));
        foreach (string text in new[] { "ghi", "jkl" }) target.Pages[0].Graphics.DrawPage(Letter(text).Pages[0], 100, 300, 200);
        RoundTrip(target);
        Equal(1, FontPrograms(target.ToArray()).Count, "fonts in the file:");
        if (IndependentReader.Name is not null) Assert.Contains("jkl", IndependentReader.TextOf(target.ToArray()));
    }

    private static int Glyphs(PdfPage page) => System.Text.RegularExpressions.Regex.Matches(TextMapOf(page), "<[0-9A-F]{4}> <").Count;

    /// <summary>What only a removed page had, or one that was refused, is not in the file: neither its glyphs nor what they stand for.</summary>
    [Fact]
    public static void ARemovedPageLeavesNothingInTheSharedFont()
    {
        var target = PdfDocument.Merge(Letter("plain"), Letter("secret Ω"), Letter("plan"));
        target.ToArray();
        target.RemovePage(1);
        var alone = PdfDocument.Merge(Letter("plain"), Letter("plan"));
        Equal(Glyphs(RoundTrip(alone).Pages[0]), Glyphs(RoundTrip(target).Pages[0]), "glyphs:");
        Equal(FontPrograms(alone.ToArray()).Single().RawData.Length, FontPrograms(target.ToArray()).Single().RawData.Length, "size of the font:");

        var refused = Letter("xyz");
        var ring = new PdfDictionary();
        ring["Ring"] = ring;
        refused.Pages[0].Dictionary["Mine"] = ring;
        Assert.Throws<InvalidOperationException>(() => target.ImportPages(refused));
        Equal(Glyphs(RoundTrip(alone).Pages[0]), Glyphs(RoundTrip(target).Pages[0]), "glyphs after an import that was refused:");
    }

    /// <summary>A page that is taken out of a merged document has the glyphs of the document it came from only.</summary>
    [Fact]
    public static void APageTakenOutAgainIsAsSmallAsBefore()
    {
        var all = PdfDocument.Merge(Letter("abc"), Letter("defghijklmnopq"), Letter("rstuvw"));
        all.ToArray();
        for (int i = 0; i < 3; i++)
        {
            var part = new PdfDocument();
            part.ImportPages(all, i, 1);
            Equal(Glyphs(RoundTrip(Letter(new[] { "abc", "defghijklmnopq", "rstuvw" }[i])).Pages[0]), Glyphs(RoundTrip(part).Pages[0]), $"glyphs of page {i}:");
        }
    }

    /// <summary>What a program changes in the font or the picture of one page stays, and stays with that page.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public static void AChangeInTheMergedDocumentIsOfOnePage(bool savedBefore)
    {
        var all = PdfDocument.Merge(Letter("abc"), Letter("abcd"), Letter("abcde"));
        if (savedBefore) all.ToArray();
        ((PdfDictionary)Held(all.Pages[1], "Font").Resolve())["Mine"] = PdfBool.True;
        ((PdfStream)Held(all.Pages[1], "XObject").Resolve()).Dictionary["Interpolate"] = PdfBool.True;
        all.ImportPages(Letter("abcdef"));
        for (int save = 0; save < 2; save++)
        {
            var saved = RoundTrip(all);
            for (int i = 0; i < 4; i++)
            {
                True((i == 1) == ((PdfDictionary)Held(saved.Pages[i], "Font").Resolve()).ContainsKey("Mine"), $"save {save}, font of page {i}");
                True((i == 1) == ((PdfStream)Held(saved.Pages[i], "XObject").Resolve()).Dictionary.ContainsKey("Interpolate"), $"save {save}, picture of page {i}");
            }
            Equal(2, FontPrograms(all.ToArray()).Count, "fonts in the file:");
        }
    }

    [Fact]
    public static async Task EverySaveSharesAlike()
    {
        var all = PdfDocument.Merge(Letter("abc"), Letter("xyz"));
        all.Pages[0].Graphics.DrawString("drawn here", Font(), PdfColor.Black, 40, 300);
        all.Pages[0].Graphics.DrawImage(Logo, 200, 40, 50);
        all.Reproducible = true;
        byte[] first = all.ToArray();
        // Somebody looks at the objects in between, and changes nothing.
        foreach (var page in all.Pages) foreach (string kind in new[] { "Font", "XObject" }) foreach (var one in page.Dictionary.GetDict("Resources")!.GetDict(kind)!.Entries.Values) one.Resolve();
        Assert.Equal(first, all.ToArray());
        var stream = new MemoryStream();
        await all.SaveAsync(stream, TestContext.Current.CancellationToken);
        Assert.Equal(first, stream.ToArray());
        Equal(1, FontPrograms(first).Count, "fonts in the file, with that of what was drawn here:");
        all.Reproducible = false;
        all.Security.Encrypt("user", "owner");
        var opened = PdfDocument.Open(all.ToArray(), new PdfOpenOptions { Password = "owner" });
        True(ReferenceEquals(Held(opened.Pages[1], "XObject"), opened.Pages[0].Dictionary.GetDict("Resources")!.GetDict("XObject")!.Entries.Values.First()), "the picture is there once in a protected file");
    }

    /// <summary>What a face lacks is drawn as one glyph for all of it, which stands for nothing in the file.</summary>
    [Fact]
    public static void CharactersTheFontLacksDoNotKeepFontsApart() =>
        Equal(1, FontPrograms(PdfDocument.Merge(Enumerable.Range(0, 20).Select(i => Letter("Dear " + (char)(0x6F22 + i))).ToArray()).ToArray()).Count, "fonts in the file:");

    /// <summary>Two documents that took pages from the same source share nothing that two threads could trip over.</summary>
    [Fact]
    public static void TwoThreadsCanAskForTheFontOfOneSourceAtOnce()
    {
        for (int round = 0; round < 300; round++)
        {
            var source = Letter("abc");
            var targets = new[] { PdfDocument.Merge(source), PdfDocument.Merge(source), PdfDocument.Merge(source) };
            using var start = new Barrier(targets.Length);
            var found = new PdfObject[targets.Length];
            var threads = targets.Select((target, i) => new Thread(() => { var font = Held(target.Pages[0], "Font"); start.SignalAndWait(); found[i] = font.Resolve(); })).ToArray();
            foreach (var thread in threads) thread.Start();
            foreach (var thread in threads) thread.Join();
            foreach (var font in found) True(font is PdfDictionary, $"round {round}: the font is there");
            Equal(found.Length, found.Distinct().Count(), "fonts, as each document has its own:");
        }
    }

    /// <summary>After a page was removed a save walks through the document. It does not make each font for that.</summary>
    [Fact]
    public static void ARemovalDoesNotMakeEveryFont()
    {
        var all = PdfDocument.Merge(Enumerable.Range(0, 5).Select(i => Letter("letter " + i)).ToArray());
        all.RemovePage(1);
        all.ToArray();
        foreach (var page in all.Pages) True(((PdfRef)Held(page, "Font")).AsRead is null, "nobody asked for the font of a single letter");
    }

    /// <summary>A resource may be called Length: only the dictionary of a stream says a length with it.</summary>
    [Fact]
    public static void OnlyTheLengthOfAStreamIsLeftOutOfAComparison()
    {
        var plain = new PdfDictionary { ["A"] = PdfBool.True };
        var named = new PdfDictionary { ["A"] = PdfBool.True, ["Length"] = PdfBool.True };
        True(PdfDocument.PrintOf(plain) != PdfDocument.PrintOf(named), "two lists that differ in an entry called Length");
        True(PdfDocument.PrintOf(new PdfStream(plain, new byte[3])) == PdfDocument.PrintOf(new PdfStream(named, new byte[3])), "a stream before and after it was saved");
    }
}
