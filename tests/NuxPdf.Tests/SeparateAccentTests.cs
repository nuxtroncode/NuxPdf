using System.Text;
using NuxPdf;
using NuxPdf.Fonts;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// A letter whose accent is a character of its own (NUXPDF-130): "e" and U+0301, as the names of files on macOS have it.
/// It is measured and drawn as the one character that is both, wherever the font has that; a mark that is drawn beside
/// its letter is warned about. The separate forms are written with <see cref="Apart"/> or as escapes.
/// </summary>
public static class SeparateAccentTests
{
    private const string Sample = "R\u00E9sum\u00E9 M\u00FCller \u00C5ngstr\u00F6m \u017Dofie na\u00EFve fa\u00E7ade \u00E9 \u00C9 \u00FC \u00DC, AV\u00C0V";
    private const string Beyond = " Ti\u1EBFng Vi\u1EC7t \u0419 \u0439 \u03AC";   // not in the standard fonts

    /// <summary>
    /// The text with each accent apart, by the table that is tested, which <see cref="TheTableIsWhatUnicodeSays"/> holds
    /// to .NET: so the tests are the same on a machine without ICU.
    /// </summary>
    private static string Apart(string text) => string.Concat(text.Select(c => Parts.TryGetValue(c, out string? parts) ? parts : c.ToString()));

    private static readonly Dictionary<char, string> Parts = MakeParts();

    private static Dictionary<char, string> MakeParts()
    {
        const System.Reflection.BindingFlags hidden = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
        var marks = (string)typeof(JoinedCharacters).GetField("Marks", hidden)!.GetValue(null)!;
        var pairs = (string[])typeof(JoinedCharacters).GetField("Pairs", hidden)!.GetValue(null)!;
        var two = new Dictionary<char, string>();
        for (int m = 0; m < marks.Length; m++) for (int i = 0; i < pairs[m].Length; i += 2) two.Add(pairs[m][i + 1], $"{pairs[m][i]}{marks[m]}");
        string All(string text) => two.TryGetValue(text[0], out string? parts) ? All(parts) + text[1..] : text;
        return two.ToDictionary(pair => pair.Key, pair => All(pair.Value));
    }

    private static readonly PdfFontFace Arimo = PdfFontFamily.Arimo.Regular;
    private static readonly PdfFontFace DejaVu = PdfFontFace.FromFile(Asset("DejaVuSans.ttf"));
    private static readonly PdfFontFace Cff = PdfFontFace.FromFile(Asset("lmroman10-regular.otf"));

    public static TheoryData<string> Faces() => new(Families.Keys);

    private static readonly Dictionary<string, PdfFontFamily> Families = new()
    {
        ["Arimo"] = PdfFontFamily.Arimo, ["Tinos"] = PdfFontFamily.Tinos, ["Cousine"] = PdfFontFamily.Cousine,
        ["Helvetica"] = PdfFontFamily.Helvetica, ["Times"] = PdfFontFamily.Times, ["Courier"] = PdfFontFamily.Courier,
        ["DejaVu Sans"] = new PdfFontFamily(DejaVu), ["Latin Modern"] = new PdfFontFamily(Cff),
    };

    private static IEnumerable<PdfFontFace> Styles(PdfFontFamily family) => new[] { family.Regular, family.Bold, family.Italic, family.BoldItalic }.OfType<PdfFontFace>();

    private static (PdfDocument Doc, PdfPage Page) Drawn(PdfFontFace face, params string[] texts)
    {
        var doc = new PdfDocument { Reproducible = true };
        var page = doc.AddPage(PageSize.Letter);
        using (var g = page.CreateGraphics())
            foreach (string text in texts) g.DrawString(text, new PdfFont(face, 12), PdfColor.Black, 72, 72);
        return (doc, page);
    }

    private static List<string> Warnings(PdfFontFace face, params string[] texts)
    {
        var doc = Drawn(face, texts).Doc;
        Assert.All(doc.Warnings, warning => Equal(PdfWarningKind.MissingCharacter, warning.Kind, "the kind:"));
        return doc.Warnings.Select(warning => warning.Message).ToList();
    }

    private static string Codes(string text) => string.Join(' ', text.Select(c => ((int)c).ToString("X4")));

    // ---- the same page, whichever form the text has -----------------------------------------

    [Theory]
    [MemberData(nameof(Faces))]
    public static void DrawStringMakesTheSameFileOfBothForms(string name)
    {
        foreach (var face in Styles(Families[name]))
        {
            string text = Sample + (face is StandardFontFace || face == Cff ? "" : Beyond);
            True(Apart(text).Length > text.Length + 10, "the accents are apart");
            var (joined, _) = Drawn(face, text);
            var (apart, _) = Drawn(face, Apart(text));
            Assert.Equal(TestOutput.Record(joined.ToArray()), apart.ToArray());
            Equal(0, apart.Warnings.Count, $"{face.Name}, warnings:");
            Equal(new PdfFont(face, 12).MeasureWidth(text), new PdfFont(face, 12).MeasureWidth(Apart(text)), $"{face.Name}, the width:");
            True(face.CanDisplay(Apart(text)), $"{face.Name} can display it");
        }
    }

    [Theory]
    [MemberData(nameof(Faces))]
    public static void ADocumentIsTheSameFileInBothForms(string name)
    {
        var family = Families[name];
        byte[] Made(Func<string, string> form)
        {
            var doc = new Document { Font = family };
            var section = doc.AddSection();
            section.PageSetup = new PageSetup { Size = new PageSize(300, 700), Margins = new Margins(40) };
            string text = form(Sample);
            section.Header.AddParagraph(text);
            section.Footer.AddParagraph(text + " ").AddPageNumber();
            foreach (var align in new[] { TextAlignment.Left, TextAlignment.Justify, TextAlignment.Center, TextAlignment.Right })
                section.AddParagraph(string.Join(" ", Enumerable.Repeat(text, 3))).Alignment = align;
            var tabs = section.AddParagraph(form(Sample[..8])).AddTab().AddText(form("\u00E9t\u00E9"));
            tabs.TabStops.Add(new TabStop(200, TabAlignment.Right, TabLeader.Dots));
            // Cut where it is wider than the line, broken at soft hyphens, and underlined in a run of its own.
            section.AddParagraph(form(string.Concat(Enumerable.Repeat("\u00E9\u00FC\u00C5", 40))));
            section.AddParagraph(form(string.Concat(Enumerable.Repeat("cr\u00E9\u00AD\u00E9\u00AD", 40))));
            section.AddParagraph("one ").AddText(form("\u00E9l\u00E8ve"), new TextStyle { Underline = true, Bold = true }).AddText(form("\u00E9 end"));
            section.AddBullet(text);
            section.AddParagraph("item").ListMarker = form("\u00E9)");
            section.AddTable().AddRow(text, form("\u00FC"));
            section.AddTextFrame(20, 20, 100).AddParagraph(text);
            var pdf = doc.Render();
            Equal(0, doc.Warnings.Count, "warnings:");
            pdf.Reproducible = true;
            return pdf.ToArray();
        }
        Assert.Equal(TestOutput.Record(Made(text => text)), Made(Apart));
    }

    [Fact]
    public static void TheOtherWaysToDrawAndMeasureTakeTheJoinedCharacterToo()
    {
        string Content(Func<string, string> form)
        {
            var doc = new PdfDocument();
            var page = doc.AddPage(PageSize.Letter);
            using (var g = page.CreateGraphics())
            {
                var font = new PdfFont(Arimo, 11);
                string text = form(Sample + Beyond);
                double height = g.DrawText(string.Join(" ", Enumerable.Repeat(text, 4)), font, PdfColor.Black, new PdfRect(72, 72, 200, 400), TextAlignment.Justify);
                g.DrawString(FormattableString.Invariant($"{height} {g.MeasureString(text, font)}"), font, PdfColor.Black, 72, 500);
                g.DrawString(text, new PdfFont(Arimo.WithKerning(false), 11) { SyntheticBold = true, SyntheticItalic = true }, PdfColor.Black, 72, 520);
            }
            Equal(0, doc.Warnings.Count, "warnings:");
            return ContentOf(page);
        }
        Equal(Content(text => text), Content(Apart), "the content:");
    }

    /// <summary>What a program gave as a title stays as it gave it; the page has the joined character, and so has the text a reader finds.</summary>
    [Fact]
    public static void TitlesKeepTheTextAndAReaderFindsTheJoinedCharacter()
    {
        string title = Apart("R\u00E9sum\u00E9");
        var doc = new Document();
        doc.AddSection().AddHeading(title);
        var pdf = doc.Render();
        pdf.Info.Title = title;
        var again = RoundTrip(pdf);
        Equal(Codes(title), Codes(again.Outline.Items[0].Title), "the bookmark:");
        Equal(Codes(title), Codes(again.Info.Title!), "the title:");
        Assert.Contains("R\u00E9sum\u00E9", IndependentReader.TextOf(pdf.ToArray()));
    }

    // ---- which characters are joined --------------------------------------------------------

    private sealed class Every(Func<int, bool> has) : PdfFontFace
    {
        public override string Name => "Every";
        public override double Ascent => 1;
        public override double Descent => 0;
        public override double LineHeightFactor => 1;
        public override double GetAdvance(int codePoint) => 1;
        internal override bool Has(int codePoint) => has(codePoint);
        internal override FontBinding Bind(PdfDocument doc) => throw new NotSupportedException();
    }

    private static readonly bool Icu = "e\u0301".Normalize() == "\u00E9";

    /// <summary>Against .NET, where it has the data: each pair, and 100,000 random letters with up to six marks.</summary>
    [Fact]
    public static void TheTableIsWhatUnicodeSays()
    {
        Equal(902, Parts.Count, "characters with a letter and marks in one:");
        var all = new Every(_ => true);
        foreach (var (one, parts) in Parts) Equal(Codes(one.ToString()), Codes(all.Joined(parts)), $"{Codes(parts)}:");
        Assert.SkipUnless(Icu, "This machine has no ICU: string.Normalize() returns the text as it is.");
        foreach (var (one, parts) in Parts) Equal(Codes(one.ToString()), Codes(parts.Normalize()), $"{Codes(parts)}, .NET:");
        var random = new Random(130);
        string letters = "aeiouAEOUsdhlrty\u00EA\u00E2\u01A1\u01D5\u1E69\u03B1\u03C9\u0391\u0438\u1F00", marks = "\u0300\u0301\u0302\u0303\u0304\u0306\u0307\u0308\u0309\u030A\u030C\u0313\u031B\u0323\u0324\u0327\u0328\u0330\u0331\u0338\u0345\u0316\u035C\u0361\u034F\u05B0\u20DD";
        for (int i = 0; i < 100_000; i++)
        {
            string text = letters[random.Next(letters.Length)] + string.Concat(Enumerable.Range(0, random.Next(1, 7)).Select(_ => marks[random.Next(marks.Length)]));
            string ours = all.Joined(text);
            // The marks that are left may stand in another order, which means the same.
            Equal(Codes(text.Normalize()), Codes(ours.Normalize()), $"{Codes(text)}: the same text");
            // U+05B0 has a class of its own in Unicode, which is not listed here: nothing is joined past it.
            if (text.Contains('\u05B0')) { True(ours.Length <= text.Length, $"{Codes(text)}: no longer"); Assert.Same(ours, all.Joined(ours)); continue; }
            // Taking a letter apart for a mark in another place can leave more marks than were given: then the text stays.
            Equal(Math.Min(text.Length, text.Normalize().Length), ours.Length, $"{Codes(text)}: as few characters:");
            Assert.Same(ours, all.Joined(ours));
        }
    }

    [Theory]
    [InlineData("\u0061\u0302\u0301", "\u1EA5")]        // two marks above, in their order
    [InlineData("\u0061\u0301\u0302", "\u00E1\u0302")]  // the other order is another character
    [InlineData("\u0065\u0302\u0323", "\u1EC7")]        // above and below, in either order
    [InlineData("\u0065\u0323\u0302", "\u1EC7")]
    [InlineData("\u00EA\u0323", "\u1EC7")]              // half joined already
    [InlineData("\u1EB9\u0302", "\u1EC7")]
    [InlineData("\u0065\u0329\u0301", "\u00E9\u0329")]  // a mark below that is not joined does not hold up one above
    [InlineData("\u0078\u0301e\u0301", "x\u0301\u00E9")]
    [InlineData("e\u034F\u0323\u0301", "e\u034F\u0323\u0301")] // nothing is joined past a mark of class 0
    public static void SeveralMarksAreJoinedAsFarAsTheyGo(string text, string joined) => Equal(Codes(joined), Codes(Arimo.Joined(text)), Codes(text) + ":");

    [Fact]
    public static void OnlyWhatTheFontHasIsJoined()
    {
        PdfFontFace Has(string characters) => new Every(c => c < 0x80 || characters.Contains((char)c));
        Equal("0065 0302 0323", Codes(Has("").Joined("e\u0302\u0323")), "nothing:");
        Equal("00EA 0323", Codes(Has("\u00EA").Joined("e\u0302\u0323")), "the one with the circumflex:");
        Equal("1EB9 0302", Codes(Has("\u1EB9").Joined("e\u0302\u0323")), "the one with the dot:");
        Equal("1EC7", Codes(Has("\u1EC7").Joined("e\u0302\u0323")), "both marks, without a step on the way:");
        // What is given joined is not exchanged for something no better.
        Equal("00EA 0323", Codes(Has("\u1EB9").Joined("\u00EA\u0323")), "one mark left either way:");
        Assert.Contains("(caf\\351 x?) Tj", ContentOf(Drawn(PdfFontFace.Helvetica, "cafe\u0301 x\u0301").Page));
    }

    /// <summary>Characters that string.Normalize() would change though no mark is there to join, and marks that have no letter.</summary>
    [Theory]
    [InlineData("\u212B \u2126 \u2000 \uF900 \u0958 \u1F71")]
    [InlineData("\u0301")]
    [InlineData("\u0301\u0302abc")]
    [InlineData(" \u0301a")]
    [InlineData("\n\u0301")]
    [InlineData("a\u00AD\u0301")]
    [InlineData("a\u2060\u0301")]
    [InlineData("\uD83D\uDE00\u0301")]
    [InlineData("1\u0302")]
    public static void EverythingElseStaysAsItIs(string text)
    {
        foreach (var face in new[] { Arimo, PdfFontFace.Helvetica, new Every(_ => true) }) Assert.Same(text, face.Joined(text));
        Drawn(Arimo, text).Doc.ToArray();
    }

    [Fact]
    public static void HalvesOfSurrogatePairsDoNotStopTheJoining()
    {
        foreach (char half in new[] { (char)0xD800, (char)0xDC00 })
        {
            Equal(Codes($"{half}\u00E9{half}"), Codes(Arimo.Joined($"{half}e\u0301{half}")), "beside the letter:");
            string between = $"e{half}\u0301";
            Assert.Same(between, Arimo.Joined(between));
            Drawn(Arimo, $"{half}e\u0301{half}\u0301", $"\u0301{half}").Doc.ToArray();
        }
    }

    /// <summary>Text without marks is not copied.</summary>
    [Fact]
    public static void TextWithoutMarksIsTheSameObject()
    {
        foreach (string text in new[] { "", "Plain", Sample + Beyond, "\u65E5\u672C\u8A9E \u2019 \uD83D\uDE00" })
        {
            Assert.Same(text, Arimo.Joined(text));
            // Code the runtime has not optimized yet allocates by itself: it is given time to.
            long bytes = 1;
            for (int attempt = 0; attempt < 100 && bytes > 0; attempt++)
            {
                if (attempt > 0) Thread.Sleep(50);
                bytes = Allocated(() => { for (int i = 0; i < 100; i++) Arimo.Joined(text); });
            }
            Equal(0L, bytes, "bytes for " + text);
        }
        static long Allocated(Action work) { work(); long before = GC.GetAllocatedBytesForCurrentThread(); work(); return GC.GetAllocatedBytesForCurrentThread() - before; }
    }

    [Fact]
    public static void ManyMarksInARowTakeTimeByTheirNumber()
    {
        foreach (string unit in new[] { "\u0301", "\u0323\u0302", "\u0302\u0323", "x\u0301", "e\u0302\u0323" })
        {
            string Text(int n) => "e" + string.Concat(Enumerable.Repeat(unit, n));
            string small = Text(10_000), large = Text(80_000);
            Arimo.Joined(small);
            double ratio = ThreadCpu.Ratio(() => Arimo.Joined(large), () => Arimo.Joined(small), pairs: 9, most: 24);
            True(ratio < 24, $"{Codes(unit)}: eight times the marks took {ratio:F1} times as long");
        }
        // A letter with more marks than any writing has is left as it is, and laid out all the same.
        string most = "e" + new string('\u0301', JoinedCharacters.MostMarks), over = most + '\u0301';
        Equal(most.Length - 1, Arimo.Joined(most).Length, "at the limit:");
        Assert.Same(over, Arimo.Joined(over));
        var doc = new Document();
        doc.AddSection().AddParagraph("e" + new string('\u0301', 10_000) + " end");
        doc.Render();
        Equal(1, doc.Warnings.Count, "warnings:");
        // Each mark in an inline of its own.
        var runs = new Document();
        var paragraph = runs.AddSection().AddParagraph("e");
        for (int i = 0; i < 10_000; i++) paragraph.AddText("\u0301");
        runs.Render();
        Equal(1, runs.Warnings.Count, "warnings of the runs:");
    }

    // ---- runs and lines ----------------------------------------------------------------------

    [Fact]
    public static void AMarkInTheNextTextOfTheSameFormattingIsJoined()
    {
        string Content(Action<Paragraph> fill)
        {
            var doc = new Document();
            var section = doc.AddSection();
            section.PageSetup = new PageSetup { Size = new PageSize(200, 400), Margins = new Margins(30) };
            var paragraph = section.AddParagraph();
            paragraph.Alignment = TextAlignment.Justify;
            fill(paragraph);
            var pdf = doc.Render();
            Equal(0, doc.Warnings.Count, "warnings:");
            return ContentOf(pdf.Pages[0]);
        }
        const string rest = " and more words than one line has room for, so that it is justified";
        string expected = Content(p => p.AddText("caf\u1EC7s" + rest));
        Equal(expected, Content(p => p.AddText("cafe").AddText("\u0302\u0323s" + rest)), "in two texts:");
        Equal(expected, Content(p => p.AddText("cafe").AddText("\u0302").AddText("").AddText("\u0323").AddText("s" + rest)), "in five:");
        Equal(expected, Content(p => p.AddText("cafe").AddText("\u0302\u0323").AddText("s" + rest)), "in three:");
        // After a space the mark has no letter, and none is taken from the text before.
        Equal(Content(p => p.AddText("e \u0301x")), Content(p => p.AddText("e ").AddText("\u0301x")), "after a space:");
    }

    [Fact]
    public static void AMarkWithOtherFormattingThanItsLetterIsWarnedAbout()
    {
        var doc = new Document();
        doc.AddSection().AddParagraph("cafe").AddText("\u0301s", new TextStyle { Bold = true });
        var pdf = doc.Render();
        var warning = Assert.Single(doc.Warnings);
        Equal(LayoutWarningKind.MissingCharacter, warning.Kind, "the kind:");
        Equal("The mark '\u25CC\u0301' (U+0301) has other formatting or another link than the character before it, so the two are not joined into one character, and the font "
            + "Arimo-Bold draws the mark beside the letter and not on it, first on page 1. Give a letter and its marks the same formatting and link.", warning.Message);
        Equal(warning.Message, Assert.Single(pdf.Warnings).Message, "and in the PDF document:");
        // Not after a space or a tab, where it has no letter.
        doc = new Document();
        doc.AddSection().AddParagraph("cafe ").AddText("\u0301s", new TextStyle { Bold = true }).AddTab().AddText("\u0301");
        doc.Render();
        Equal(0, doc.Warnings.Count, "warnings after a space and a tab:");
    }

    /// <summary>What stands before the mark is no letter it could be joined with, or is one in another text: one warning, or none.</summary>
    [Fact]
    public static void AMarkAfterAPageNumberOrALineBreak()
    {
        foreach (bool cell in new[] { false, true })
            foreach (var number in new Action<Paragraph>[] { p => p.AddPageNumber(), p => p.AddPageCount() })
            {
                var doc = new Document();
                var section = doc.AddSection();
                Paragraph paragraph;
                if (cell) { var table = section.AddTable(); table.AddColumn(100); paragraph = table.AddRow("Page ").Cells[0].Blocks.OfType<Paragraph>().Single(); }
                else paragraph = section.AddParagraph("Page ");
                number(paragraph);
                paragraph.AddText("\u0301e").AddText("\u0301");
                var pdf = doc.Render();
                var warning = Assert.Single(doc.Warnings);
                Assert.StartsWith("The font Arimo-Regular has no character that is '1' and the mark '\u25CC\u0301'", warning.Message);
                Equal(warning.Message, Assert.Single(pdf.Warnings).Message);
                Assert.Contains("\u00E9", IndependentReader.TextOf(pdf.ToArray()));
            }
        // A line break in the text, one that was added, and a carriage return that waits for what follows it.
        foreach (var fill in new Action<Paragraph>[]
        {
            p => p.AddText("e\n\u0301x"), p => p.AddText("e\r\n\u0301x"), p => p.AddText("e\r").AddText("\u0301x"), p => p.AddText("e\r").AddText("\n\u0301x"),
            p => p.AddText("e").AddLineBreak().AddText("\u0301x"), p => p.AddText("e\u2028\u0301x"),
        })
        {
            var doc = new Document();
            var paragraph = doc.AddSection().AddParagraph();
            fill(paragraph);
            var pdf = doc.Render();
            Assert.Empty(doc.Warnings);
            var one = new Document();
            one.AddSection().AddParagraph("e").AddLineBreak().AddText("\u0301x");
            Equal(ContentOf(one.Render().Pages[0]), ContentOf(pdf.Pages[0]), "two lines:");
        }
        // On a single line the break is a space.
        Assert.Empty(Warnings(Arimo, "x\n\u0302", "x\r\n\u0302", "x\r\u0302", "x\t\u0302"));
        True(Arimo.CanDisplay("x\r\n\u0302"), "CanDisplay");
    }

    [Fact]
    public static void AMarkInAListNumberIsJoinedOrWarnedAboutOnce()
    {
        Document List(string marker)
        {
            var doc = new Document();
            var section = doc.AddSection();
            for (int i = 0; i < 3; i++) section.AddParagraph("item").ListMarker = marker;
            return doc;
        }
        Document joined = List("e\u0301)"), whole = List("\u00E9)"), beside = List("x\u0302)");
        Equal(ContentOf(whole.Render().Pages[0]), ContentOf(joined.Render().Pages[0]), "the content:");
        Assert.Empty(joined.Warnings);
        beside.Render();
        Equal(LayoutWarningKind.MissingCharacter, Assert.Single(beside.Warnings).Kind);
    }

    /// <summary>One warning for one cause: marks on letters written from right to left are covered by the one about the direction.</summary>
    [Fact]
    public static void MarksInTextFromRightToLeft()
    {
        var kinds = (string text) => Drawn(Arimo, text, text).Doc.Warnings.Select(w => w.Kind).ToList();
        Equal(PdfWarningKind.ScriptNotSupported, Assert.Single(kinds("\u05D0\u05D1 e\u0301")), "a joined mark:");
        Equal(PdfWarningKind.ScriptNotSupported, Assert.Single(kinds("\u05E9\u05C1\u05B8\u05DC\u05D5\u05B9\u05DD")), "points:");
        True(Arimo.CanDisplay("\u05E9\u05C1\u05B8\u05DC"), "CanDisplay");
        // A mark beside a Latin letter of the same text is a fault of its own.
        Assert.Equal([PdfWarningKind.MissingCharacter, PdfWarningKind.ScriptNotSupported], kinds("\u05D0\u05B8\u05D1 x\u0302"));
        // Points of another colour are in a text of their own.
        var doc = new Document();
        doc.AddSection().AddParagraph("\u05D0\u05D1").AddText("\u05B8", new TextStyle { Color = PdfColor.FromRgb(255, 0, 0) });
        doc.Render();
        Equal(LayoutWarningKind.ScriptNotSupported, Assert.Single(doc.Warnings).Kind);
    }

    // ---- marks that are not joined -----------------------------------------------------------

    [Fact]
    public static void AMarkBesideItsLetterIsListedOnceForEachFontAndMark()
    {
        var messages = Warnings(Arimo, "x\u0302 y\u0329", "q\u0302", "M\u0302");
        Equal(2, messages.Count, "warnings:");
        Equal("The font Arimo-Regular has no character that is 'x' and the mark '\u25CC\u0302' (U+0302) in one, and draws the mark beside the letter and not on it, "
            + "first on page 1. Use a font that has the character, or one that places its marks on the letter before them; "
            + "PdfFontFace.CanDisplay tells beforehand whether a font has every character of a text.", messages[0]);
        Assert.Contains("(U+0329)", messages[1]);
        // The glyphs are those of before: the letter and the mark.
        Assert.Contains($"<{((TrueTypeFontFace)Arimo).GlyphFor('x'):X4}{((TrueTypeFontFace)Arimo).GlyphFor(0x302):X4}> Tj", ContentOf(Drawn(Arimo, "x\u0302").Page));
        True(!Arimo.CanDisplay("x\u0302") && !Arimo.CanDisplay("ab\u0329"), "CanDisplay");
        // A character the font lacks does not take the place of the letter before.
        Assert.Contains("'\u65E5' and the mark", Warnings(Arimo, "x\u65E5\u0302")[1]);
    }

    /// <summary>A font whose marks reach back over the letter by their own place draws them right, and a mark alone is where it should be.</summary>
    [Fact]
    public static void AMarkThatIsWhereItShouldBeIsNotWarnedAbout()
    {
        Assert.Empty(Warnings(DejaVu, "x\u0302 q\u0301 e\u0329 m\u0303 M\u0302 b\u0332"));
        Assert.Empty(Warnings(Cff, "x\u0302 q\u0301 m\u0303"));
        foreach (string text in new[] { "\u0302", " \u0302", "a \u0302", "a\u00A0\u0302", "a\u2003\u0302", "a\u0361b", "x\u031B", "x\u034F", "x\uFE0F" })
        {
            Assert.Empty(Warnings(Arimo, text));
            True(Arimo.CanDisplay(text), Codes(text));
        }
        // Asked character by character, as a program may, the text has no mark beside a letter.
        True("x\u0302".All(c => Arimo.CanDisplay(c.ToString())), "one by one");
    }

    // ---- form fields -------------------------------------------------------------------------

    private static string Appearance(PdfDocument doc, string field) =>
        doc.Form![field].Widgets().First().GetDict("AP")?.Get("N") is PdfStream stream ? Encoding.Latin1.GetString(stream.Decode()) : "none";

    [Fact]
    public static void AFieldIsDrawnWithTheJoinedCharacterAndKeepsItsValue()
    {
        foreach (int flags in new[] { 0, 1 << 12 })
        {
            string[] drawn = new[] { "caf\u00E9 M\u00FCller", Apart("caf\u00E9 M\u00FCller") }.Select(value =>
            {
                var doc = FlattenForms.Form(("name", "Ff", new PdfNumber(flags)));
                doc.Form!["name"].SetValue(value);
                Equal(Codes(value), Codes(doc.Form["name"].Value!), "the value:");
                return Appearance(doc, "name");
            }).ToArray();
            Assert.Contains(" Tj", drawn[0]);
            Equal(drawn[0], drawn[1], "the appearance:");
        }
    }

    [Fact]
    public static void FlattenDrawsAJoinedValueInTheFieldsFontAndInABuiltInOne()
    {
        // The second word is not in Windows-1252, so that a built-in font draws the field.
        foreach (string value in new[] { "caf\u00E9", "Vi\u1EC7t \u0419" })
            foreach (string field in new[] { "name", "size" })
            {
                byte[] Flat(string text) => FlattenForms.Flattened(Set(text));
                PdfDocument Set(string text)
                {
                    var doc = FlattenForms.Form(("size", "Opt", FlattenForms.Options("Small", text)));
                    doc.Form![field].SetValue(text);
                    return doc;
                }
                static string WithoutId(byte[] pdf) => System.Text.RegularExpressions.Regex.Replace(Encoding.Latin1.GetString(pdf), @"/ID ?\[.*?\]", "");
                byte[] flat = TestOutput.Record(Flat(value));
                // The identifier of the file is made of the form it was, with the value as it was given.
                Equal(WithoutId(flat), WithoutId(Flat(Apart(value))), $"{field}, the file:");
                Assert.Contains(value.Replace(" ", ""), FlattenForms.Unspaced(flat));
            }
    }

    /// <summary>Two rows of a list are two texts: a mark that starts the second is not one of the first.</summary>
    [Fact]
    public static void AMarkAtTheStartOfARowOfAListIsRefusedAndNotJoinedWithTheRowBefore()
    {
        var doc = FlattenForms.Form(("size", "Opt", FlattenForms.Options("cafe", "\u0301x")));
        doc.Form!["size"].SetValue("cafe");
        Assert.Contains("U+0301", Assert.Throws<PdfNotSupportedException>(() => doc.Form.Flatten()).Message);
    }

    /// <summary>Whether a letter and its accent take one box of a comb or two is said nowhere, so it is still refused.</summary>
    [Fact]
    public static void ACombWithASeparateAccentIsRefused()
    {
        var doc = FlattenForms.Form(("name", "Ff", new PdfNumber(1 << 24)), ("name", "MaxLen", new PdfNumber(5)));
        doc.Form!["name"].SetValue("cafe\u0301");
        Assert.Contains("a mark that is placed on the character before it (U+0301)", Assert.Throws<PdfNotSupportedException>(() => doc.Form.Flatten()).Message);
    }
}
