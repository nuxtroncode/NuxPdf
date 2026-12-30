using System.Text;
using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// Words that are divided at the end of a line by the patterns a program gives (NUXPDF-244). The words and the patterns are made up here, for a language
/// that is none: "qaa" is a code for private use. The published patterns are tested in LanguagePatternsTests.
/// </summary>
public static class HyphenationTests
{
    private const double Left = 50;
    private const string Syllables = "1ta 1lo 1mi 1ke 1ru 1sa 1ne";
    private static HyphenationPatterns Patterns(string text = Syllables) => new("qaa", text);

    /// <summary>A document with one text of the given width.</summary>
    private static (Document Doc, Paragraph Text) Made(string text, double room, string? patterns = Syllables, TextAlignment align = TextAlignment.Left)
    {
        var doc = new Document { Language = "qaa" };
        if (patterns != null) doc.Hyphenation.Add(Patterns(patterns));
        var section = doc.AddSection();
        section.PageSetup = new PageSetup { Size = new PageSize(room + 2 * Left, 2000), Margins = new Margins(Left) };
        var p = section.AddParagraph(text);
        p.Alignment = align;
        return (doc, p);
    }

    /// <summary>The same with just enough room for a line with <paramref name="fits"/>.</summary>
    private static (Document Doc, Paragraph Text) Made(string text, string fits, string? patterns = Syllables, TextAlignment align = TextAlignment.Left) =>
        Made(text, new PdfFont(PdfFontFamily.Arimo.Regular, 11).MeasureWidth(fits) + 0.5, patterns, align);

    private static List<string> Lines(Document doc, bool told = false, int page = 0) => PageContent.Of(RoundTrip(doc.Render()).Pages[page]).Texts.GroupBy(run => Math.Round(run.Y, 1)).OrderBy(line => line.Key)
        .Select(line => string.Concat(line.Select(run => told ? run.ActualText ?? run.Value : run.Value)).TrimEnd()).ToList();
    private static string Seen(Document doc) => string.Join(" | ", Lines(doc));

    /// <summary>A word with "-" where the patterns divide it.</summary>
    private static string Divided(HyphenationPatterns patterns, string word)
    {
        var places = new List<int>();
        patterns.Find(word, places);
        var sb = new StringBuilder(word);
        for (int i = places.Count - 1; i >= 0; i--) sb.Insert(places[i], '|');
        return sb.ToString();
    }

    private static IReadOnlyList<LayoutWarning> Warned(Document doc) { doc.Render(); return doc.Warnings; }

    private static byte[] Bytes(Document doc) { var pdf = doc.Render(); pdf.Reproducible = true; return pdf.ToArray(); }

    // ---- the patterns ----

    [Theory]
    [InlineData("1lo", "talomi", "ta|lomi")]
    [InlineData("1lo a2lo", "talomi", "talomi")]            // the highest digit wins, and an even one forbids
    [InlineData("1lo a2lo ta3lomi", "talomi", "ta|lomi")]   // and an odd one that is higher allows it again
    [InlineData("a1lo l2o", "talomi", "ta|lomi")]           // each digit counts at its own place
    [InlineData(".ta1", "talotalo", "ta|lotalo")]           // the start of a word
    [InlineData("1talo.", "talotalo", "talo|talo")]         // and its end
    [InlineData("talo1", "talomi", "talomi")]               // two letters are too few after the hyphen
    [InlineData("1o", "talomi", "tal|omi")]
    [InlineData("1Lo", "Talomi", "Ta|lomi")]                // capitals make no difference in a pattern
    [InlineData("1l\u00F6 1\u00E4", "tal\u00F6\u00E4mi", "ta|l\u00F6|\u00E4mi")]
    [InlineData("a1lo", "tamita", "tamita")]                // no pattern is in it
    public static void AWordIsDividedWhereTheHighestDigitIsOdd(string patterns, string word, string expected) => Equal(expected, Divided(Patterns(patterns), word), patterns);

    [Theory]
    [InlineData("talomiker7", "a digit")]
    [InlineData("7-talomikeru", "a digit in another part")]
    [InlineData("TALOMIKERU", "capitals")]
    [InlineData("TaloMikeru", "a capital inside")]
    [InlineData("talomi@kerusa.ne", "a mailbox")]
    [InlineData("www.talomikeru.ne/salomi", "a page")]
    [InlineData("https://talomikeru/salomi", "an address")]
    [InlineData("talomikeru.sane/salomi", "a page without a www")]
    [InlineData("talo/mikeru/salomi", "a path")]
    [InlineData("talo\\mikeru", "a path of Windows")]
    [InlineData("talomikeru.pdf", "a file")]
    [InlineData("talo_mikeru", "a name in a program")]
    [InlineData("#talomikeru", "a tag")]
    [InlineData("talomi\u2060keru", "a word joiner")]
    [InlineData("talo\u00ADmikeru", "a soft hyphen")]
    [InlineData("talo\u200Bmikeru", "a zero-width space")]
    [InlineData("sa'ne", "too few letters on each side of an apostrophe")]
    [InlineData("", "nothing")]
    public static void ItIsNotDividedAtAllWith(string word, string what) => Equal(word, Divided(Patterns(), word), what);

    [Theory]
    [InlineData("\u201ETalomikeru\u201C,", "\u201ETa|lo|mi|keru\u201C,")]
    [InlineData("(talomi).", "(ta|lomi).")]
    [InlineData("Talomi-Kerusa", "Ta|lomi-Ke|rusa")]
    [InlineData("TALO-Kerusa", "TALO-Ke|rusa")]
    [InlineData("talomi/kerusa", "ta|lomi/ke|rusa")]
    [InlineData("s'Talomi", "s'Ta|lomi")]
    [InlineData("s\u2019talomi", "s\u2019ta|lomi")]
    [InlineData("talomi\u00A0kerusa", "ta|lomi\u00A0ke|rusa")]
    public static void WhatStandsAroundAWordIsNoPartOfIt(string word, string expected) => Equal(expected, Divided(Patterns(), word));

    [Fact]
    public static void TheLeastLettersOnEachSideCanBeSet()
    {
        var patterns = Patterns();
        Equal((2, 3), (patterns.LettersBefore, patterns.LettersAfter));
        Equal("ta|lo|mi|keru", Divided(patterns, "talomikeru"));
        (patterns.LettersBefore, patterns.LettersAfter) = (4, 2);
        Equal("talo|mi|ke|ru", Divided(patterns, "talomikeru"));
        patterns.LettersAfter = 7;
        Equal("talomikeru", Divided(patterns, "talomikeru"));
        Assert.Contains("At least one letter", Assert.Throws<ArgumentOutOfRangeException>(() => patterns.LettersBefore = 0).Message);
        Assert.Throws<ArgumentOutOfRangeException>(() => patterns.LettersAfter = -1);
    }

    [Fact]
    public static void AFileForTeXIsReadWithItsExceptions()
    {
        var patterns = Patterns("% 1mi is only a comment\n\\message{made up}\n\\patterns{ % more\n1ta 1lo\n.sa1\n}\n\\hyphenation{\nsa-lotaru % so\nkerulomi\n}\n\\patterns{1ke}");
        Equal("qaa", patterns.Language);
        Equal("sa|lotaru", Divided(patterns, "salotaru"), "only where it is given with a hyphen");
        Equal("kerulomi", Divided(patterns, "kerulomi"), "a word given without a hyphen is never divided");
        Equal("sa|mi|ke|loru", Divided(patterns, "samikeloru"), "other words by the patterns");
        Equal("ru|kemi", Divided(patterns, "rukemi"), "a second group of patterns");
    }

    [Fact]
    public static void NoLineStartsWithAMarkOfTheLetterBefore() => Equal("ta\u0301|lomi", Divided(Patterns("a1 1lo"), "ta\u0301lomi"));

    [Fact]
    public static void AWordOfMoreThanAHundredLettersIsNone()
    {
        Assert.Contains("|", Divided(Patterns(), string.Concat(Enumerable.Repeat("ta", 50))));
        Assert.DoesNotContain("|", Divided(Patterns(), string.Concat(Enumerable.Repeat("ta", 50)) + "l"));
        Assert.DoesNotContain("|", Divided(Patterns(), string.Concat(Enumerable.Repeat("ta", 1_000_000))));
    }

    [Fact]
    public static void ATextThatIsTooLargeForPatternsIsRefused()
    {
        string Says(string text) => Assert.Throws<ArgumentException>(() => Patterns(text)).Message;
        Assert.Contains("The text given for \"qaa\" has 2,000,001 characters. Hyphenation patterns have 2,000,000 at most", Says("1ta" + new string(' ', 1_999_998)));
        Assert.Contains("it has more than 64 letters", Says("1" + new string('a', 65)));
        Equal("sa|" + new string('a', 64), Divided(Patterns("1" + new string('a', 64)), "sa" + new string('a', 64))[..67]);
        string Letters(int count) => string.Join(' ', Enumerable.Range(0, count).Select(n => "1" + (char)(0x4E00 + n)));
        Assert.Contains("more than 2,000 different letters", Says(Letters(2001)));
        Patterns(Letters(2000));
    }

    [Theory]
    [InlineData("", "There are no hyphenation patterns in the text given for \"qaa\"")]
    [InlineData("  \n% nothing", "There are no hyphenation patterns")]
    [InlineData("hyphen.tex", "\"hyphen.tex\" is no hyphenation pattern")]
    [InlineData("hyph-qaa-1996", "is no hyphenation pattern")]
    [InlineData("/usr/share/hyph-qaa.tex", "Give the text of a pattern file.")]
    [InlineData("talo mikeru", "Give the text of the pattern file, not its path.")]
    [InlineData("\\patterns{", "There are no hyphenation patterns")]
    [InlineData("1ta <html>", "\"<html>\" is no hyphenation pattern")]
    public static void TextThatHoldsNoPatternsIsRefused(string text, string says)
    {
        var refused = Assert.Throws<ArgumentException>(() => Patterns(text));
        Assert.Contains(says, refused.Message);
        Equal("patterns", refused.ParamName);
    }

    [Theory]
    [InlineData("")]
    [InlineData("de_DE")]
    [InlineData("de-")]
    [InlineData("german language")]
    public static void WhatIsNoNameOfALanguageIsRefused(string name)
    {
        Assert.Contains("is no name of a language", Assert.Throws<ArgumentException>(() => new HyphenationPatterns(name, Syllables)).Message);
        Assert.Contains("is no name of a language", Assert.Throws<ArgumentException>(() => new Paragraph("a") { Language = name }).Message);
        Assert.Throws<ArgumentException>(() => new Document().Styles.Normal.Language = name);
        Assert.Throws<ArgumentNullException>(() => new HyphenationPatterns(null!, Syllables));
        Assert.Throws<ArgumentNullException>(() => new HyphenationPatterns("de", null!));
    }

    // ---- which patterns ----

    [Fact]
    public static void TheLongestNameThatTheLanguageStartsWithIsTaken()
    {
        var doc = new Document { Language = "en-US" };
        HyphenationPatterns general = new("en", Syllables), british = new("en-GB", Syllables), other = new("de", Syllables);
        doc.Hyphenation.Add(general);
        doc.Hyphenation.Add(british);
        doc.Hyphenation.Add(other);
        True(doc.PatternsFor(null) == general, "that of the document");
        True(doc.PatternsFor("EN-gb-oxendict") == british && doc.PatternsFor("en-GB") == british, "the longer name");
        True(doc.PatternsFor("de-AT") == other, "another language");
        True(doc.PatternsFor("den") is null && doc.PatternsFor("fr") is null, "none");
        doc.Hyphenation.Remove(general);
        True(doc.PatternsFor("en-US") is null, "British patterns are not taken for American text");
        doc.Language = null;
        True(doc.PatternsFor(null) is null, "no language");
    }

    /// <summary>The languages that the tags of a document name, in order.</summary>
    private static string Languages(Document doc)
    {
        var found = new List<string>();
        void Look(PdfObject? of)
        {
            if (of?.Resolve() is PdfArray list) foreach (var item in list.Items) Look(item);
            if (of?.Resolve() is not PdfDictionary element) return;
            if (element.Get("Lang")?.Resolve() is PdfString language) found.Add(element.GetName("S") + " " + Encoding.ASCII.GetString(language.Bytes));
            Look(element.Get("K"));
        }
        Look(RoundTrip(doc.Render()).Catalog.GetDict("StructTreeRoot"));
        return string.Join(", ", found);
    }

    [Fact]
    public static void AParagraphInAnotherLanguageIsDividedByItsOwnPatternsAndTaggedWithIt()
    {
        var (doc, p) = Made("sa talomikeru", "talomikeru");
        Equal("sa talomi- | keru", Seen(doc));
        Equal("", Languages(doc));
        p.Language = "fr";
        Equal("sa | talomikeru", Seen(doc), "no patterns for French, and room on the next line");
        Equal("P fr", Languages(doc));
        doc.Hyphenation.Add(new HyphenationPatterns("fr", "1mi"));
        Equal("sa talo- | mikeru", Seen(doc));
        p.Language = null;
        doc.Styles.Normal.Language = "fr";
        Equal("fr", p.Language);
        Equal("sa talo- | mikeru", Seen(doc), "from the base style");
        Equal("P fr", Languages(doc));
    }

    [Fact]
    public static void AFootnoteIsInTheLanguageOfTheParagraphWithItsMark()
    {
        var (doc, p) = Made("sa", "sa sa sa talomi-");
        doc.Hyphenation.Add(new HyphenationPatterns("fr", "1mi"));
        p.Language = "fr";
        var note = new Paragraph("ne ne ne talomikerusa sa");
        p.AddFootnote(note);
        Assert.Contains("talo- | mikerusa", Seen(doc));
        note.Language = "qaa";
        Assert.Contains("talomi- | kerusa", Seen(doc));
        note.Language = null;
        p.Hyphenate = false;
        Assert.DoesNotContain("-", Seen(doc));
        // A style of the note itself says more than the paragraph does.
        doc.Styles.Add("Note").Language = "qaa";
        doc.Styles["Note"].Hyphenate = true;
        doc.Styles["Note"].FontSize = 8;
        note.Style = "Note";
        Assert.Contains("talomike- | rusa", Seen(doc));
        Assert.Contains("\\lang", doc.ToRtf());
    }

    [Fact]
    public static void AnEntryOfTheContentsIsInTheLanguageOfItsHeadingAndIsNotDividedUnlessItWouldBeCut()
    {
        var (doc, _) = Made("sa", 80);
        doc.Sections[0].AddTableOfContents();
        doc.Sections[0].AddHeading("sa sa talomikeru", 3).Language = "qaa-x-old";
        Assert.Contains("talomi- | keru", Seen(doc)); // it would be cut otherwise
        Equal("P qaa-x-old, H3 qaa-x-old", Languages(doc));
        for (int room = 150; room < 250; room += 10)
        {
            (doc, _) = Made("sa", room);
            doc.Sections[0].AddTableOfContents();
            doc.Sections[0].AddHeading("sa talomikeru sa talomikeru sa sa talomikeru sa sa talomikeru sa");
            Assert.DoesNotContain("-", Seen(doc));
        }
    }

    // ---- where a line is divided ----

    [Fact]
    public static void ALineThatWouldStayEmptyIsFilledWithAPartOfTheNextWord()
    {
        Equal("sa ne talomi- | kerusa sa", Seen(Made("sa ne talomikerusa sa", "sa ne talomi-").Doc));
        Equal("sa ne | talomikerusa | sa", Seen(Made("sa ne talomikerusa sa", "sa ne talomi-", patterns: null).Doc));
        // Where little room is left, the word goes to the next line whole.
        const string Long = "sa ne sa ne sa ne sa ne sa ne sa ne";
        Equal($"{Long} | talomikerusa sa ne", Seen(Made($"{Long} talomikerusa sa ne", $"{Long} ta-").Doc));
        Equal($"{Long} talo- | mikerusa sa ne", Seen(Made($"{Long} talomikerusa sa ne", $"{Long} talo-").Doc));
        // Narrower than the word: with patterns no letter is cut off anywhere.
        Equal("talo- | mike- | rusa", Seen(Made("talomikerusa", "mike-").Doc));
        Equal("talom | ikeru | sa", Seen(Made("talomikerusa", "mike-", patterns: null).Doc));
    }

    [Fact]
    public static void AWordWithASoftHyphenIsDividedOnlyThere()
    {
        Equal("sa ne talo- | mikerusa sa", Seen(Made("sa ne talo\u00ADmikerusa sa", "sa ne talomi-").Doc).Replace("\u00AD", ""));
        Equal("sa ne | talomikerusa | sa", Seen(Made("sa ne talomike\u00ADrusa sa", "sa ne talomi-").Doc).Replace("\u00AD", ""), "the soft hyphen is too far, and the patterns are not asked;");
    }

    [Theory]
    [InlineData(TextAlignment.Left)]
    [InlineData(TextAlignment.Justify)]
    [InlineData(TextAlignment.Right)]
    [InlineData(TextAlignment.Center)]
    public static void NoMoreThanTwoLinesInARowEndWithAHyphenUnlessTheThirdWouldBeTornApart(TextAlignment align)
    {
        var random = new Random(5);
        int hyphens = 0, three = 0;
        for (int n = 0; n < 40; n++)
        {
            string text = string.Join(' ', Enumerable.Range(0, 60).Select(_ => Word(random)));
            var (doc, _) = Made(text, 200 + n * 3, align: align);
            var lines = Lines(doc);
            Equal(text, string.Concat(lines.Select(line => line.EndsWith('-') ? line[..^1] : line + " ")).TrimEnd(), "every word is there once");
            for (int i = 0; i < lines.Count; i++)
            {
                if (lines[i].EndsWith('-')) hyphens++;
                if (i > 1 && lines[i].EndsWith('-') && lines[i - 1].EndsWith('-') && lines[i - 2].EndsWith('-')) three++;
            }
            True(!lines[^2].EndsWith('-') || lines[^2].Contains(' '), "a line has more than a part of a word");
        }
        True(hyphens > 60, $"{hyphens} lines end with a hyphen");
        // Three are there only where the line would have a gap of more than a third of its width, which a long word makes.
        True(three * 20 < hyphens, $"{three} times three in a row, of {hyphens} lines with a hyphen");
    }

    [Fact]
    public static void AGapOfJustifiedTextIsFilledSoonerThanARaggedEdge()
    {
        // The line would be empty for the width of three letters: too little to see at a ragged edge.
        string In(TextAlignment align) => Seen(Made("sa ne sa ne sa ne sa ne sa ne sa talomi sa ne", "sa ne sa ne sa ne sa ne sa ne sa ta-", align: align).Doc);
        Equal("sa ne sa ne sa ne sa ne sa ne sa | talomi sa ne", In(TextAlignment.Left));
        Equal("sa ne sa ne sa ne sa ne sa ne sa ta- | lomi sa ne", In(TextAlignment.Justify));
    }

    [Fact]
    public static void WhatIsLeftOfACutWordIsDividedByThePatternsStill()
    {
        // No place in the first ten letters, which have no room: they are cut. The place after them is one all the same, with its hyphen.
        Equal("talomi | keru- | sata", Seen(Made("talomikerusata", "talomi", "1sa").Doc));
    }

    [Fact]
    public static void OfTwoForTheSameLanguageTheFirstIsTaken()
    {
        var (doc, _) = Made("sa ne talomikerusa sa", "sa ne talomi-");
        doc.Hyphenation.Add(Patterns("1mi"));
        Equal("sa ne talomi- | kerusa sa", Seen(doc));
        doc.Hyphenation.RemoveAt(0);
        Equal("sa ne talo- | mikerusa sa", Seen(doc));
    }

    [Fact]
    public static void TheThirdLineInARowEndsWithAWholeWord()
    {
        const string Next = " sa ne sa ne sa talomikeru";
        Equal("sa ne sa ne sa ne sa talomi- | keru sa ne sa ne sa talomi- | keru sa ne sa ne sa | talomikeru sa",
            Seen(Made("sa ne sa ne sa ne sa talomikeru" + Next + Next + " sa", "sa ne sa ne sa ne sa talomi-").Doc));
    }

    /// <summary>A made-up word of one to six syllables that <see cref="Syllables"/> divides.</summary>
    private static string Word(Random random) => string.Concat(Enumerable.Range(0, 1 + random.Next(random.Next(1, 7))).Select(_ => Syllables.Split(' ')[random.Next(7)][1..]));

    [Fact]
    public static void JustifiedTextLosesItsGaps()
    {
        var random = new Random(3);
        string text = string.Join(' ', Enumerable.Range(0, 400).Select(_ => Word(random)));
        double Widest(string? patterns)
        {
            var page = PageContent.Of(RoundTrip(Made(text, 180, patterns, TextAlignment.Justify).Doc.Render()).Pages[0]);
            // The gap is what a line has more than its words, for each of its spaces.
            var font = new PdfFont(PdfFontFamily.Arimo.Regular, 11);
            return page.Texts.GroupBy(run => Math.Round(run.Y, 1)).SkipLast(1).Select(line => string.Concat(line.Select(run => run.Value)).TrimEnd())
                .Average(line => line.Contains(' ') ? (180 - font.MeasureWidth(line.Replace(" ", ""))) / line.Count(c => c == ' ') : 180);
        }
        double without = Widest(null), with = Widest(Syllables);
        True(with < without * 0.8, $"the average gap is {with:0.0} points with patterns and {without:0.0} without");
    }

    [Fact]
    public static void TheLastWordOfAParagraphGoesToTheNextLineWhole()
    {
        const string Room = "sa ne sa ne sa ne sa talomi-";
        Equal("sa ne sa ne sa ne sa | talomikeru", Seen(Made("sa ne sa ne sa ne sa talomikeru", Room).Doc));
        Equal("sa ne sa ne sa ne sa talomi- | keru sa", Seen(Made("sa ne sa ne sa ne sa talomikeru sa", Room).Doc), "it is not the last");
        Equal("sa ne sa ne sa ne sa | talomikeru | sa", Seen(Made("sa ne sa ne sa ne sa talomikeru\nsa", Room).Doc), "before a line break too");
        // Not where that leaves more than a third of the line empty.
        Equal("sa ne talomi- | keru", Seen(Made("sa ne talomikeru", "sa ne talomi-").Doc));
    }

    [Fact]
    public static void HeadingsAreNotDividedUnlessTheirStyleSaysSo()
    {
        var (doc, p) = Made("sa ne talomikerusa sa", "sa ne talomi-");
        foreach (int level in new[] { 1, 6 })
        {
            var heading = doc.Sections[0].AddHeading("sa", level);
            True(!heading.Hyphenate && doc.Styles["Heading" + level].Hyphenate == false, "a heading");
        }
        True(p.Hyphenate && doc.Styles.Normal.Hyphenate is null, "and other text");
        doc.Sections[0].Blocks.Clear();
        var title = doc.Sections[0].AddHeading("sa ne talomikerusa sa", 3);
        title.TextStyle.FontSize = 11;
        title.TextStyle.Bold = false;
        Equal("sa ne | talomikerusa | sa", Seen(doc));
        doc.Styles.Heading3.Hyphenate = true;
        Equal("sa ne talomi- | kerusa sa", Seen(doc));
        // A paragraph that was made a heading by its level is one too.
        doc.Sections[0].Blocks.Clear();
        p.OutlineLevel = 2;
        doc.Sections[0].Add(p);
        True(!p.Hyphenate, "by its level");
        Equal("sa ne | talomikerusa | sa", Seen(doc));
        p.Hyphenate = true;
        Equal("sa ne talomi- | kerusa sa", Seen(doc));
    }

    // ---- what is not divided ----

    [Fact]
    public static void LinksAndCodeAndNumbersStayWhole()
    {
        var (doc, p) = Made("", "sa ne talomi-");
        string With(Action<Paragraph> add)
        {
            doc.Sections[0].Blocks.Clear();
            p = doc.Sections[0].AddParagraph("sa ne ");
            add(p);
            p.AddText(" sa");
            return Seen(doc);
        }
        Equal("sa ne talomi- | kerusa sa", With(at => at.AddText("talomikerusa")), "text");
        Equal("sa ne | talomikerusa | sa", With(at => at.AddLink("talomikerusa", "https://example.com")), "a link");
        Equal("sa ne | talomikeru sa", With(at => at.AddText("talomikeru", new TextStyle { Font = PdfFontFamily.Cousine, FontSize = 8 })), "code");
        Equal("sa ne | talomikeru sa", With(at => at.AddText("talomikeru", new TextStyle { Font = PdfFontFamily.Courier, FontSize = 8 })), "code in a standard font");
        // Two kinds of formatting in one word are no hindrance.
        Equal("sa ne talomi- | kerusa sa", With(at => { at.AddText("tal", new TextStyle { Underline = true }); at.AddText("omikerusa"); }), "two kinds");
        // Nor is the mark of a footnote, though it is a number and a link.
        Assert.StartsWith("sa ne talomi- | 1 | kerusa sa", With(at => { at.AddText("talomikerusa"); at.AddFootnote("ne"); }));
    }

    [Fact]
    public static void CodeIsDividedWhereTheProgramAsksForIt()
    {
        var (doc, p) = Made("", "sa ne talomi-");
        p.TextStyle.Font = PdfFontFamily.Cousine;
        p.TextStyle.FontSize = 8;
        p.AddText("sa ne talomikerusa");
        p.AddText(" sa");
        Equal("sa ne | talomikerusa | sa", Seen(doc));
        p.Hyphenate = true;
        Equal("sa ne talomi- | kerusa sa", Seen(doc), "asked for on the paragraph");
        doc.Styles.Add("Typed").Hyphenate = true;
        p = doc.Sections[0].AddParagraph("sa ne talomikerusa sa", "Typed");
        doc.Sections[0].Blocks.RemoveAt(0);
        p.TextStyle.Font = PdfFontFamily.Cousine;
        p.TextStyle.FontSize = 8;
        Equal("sa ne talomi- | kerusa sa", Seen(doc), "asked for in its style");
        doc.Styles["Typed"].Hyphenate = null;
        Equal("sa ne | talomikerusa | sa", Seen(doc), "asked for nowhere");
        // A font that has neither of the letters that are compared is not one for code.
        var face = PdfFontFace.FromBytes(TestFonts.WithCharacters(File.ReadAllBytes(Asset("DejaVuSans.ttf")), "No I", " -aeklmnorstu"));
        (doc, p) = Made("sa ne talokerusa sa", 90);
        doc.Styles.Normal.Font = new PdfFontFamily(face);
        Assert.Contains("- | ", Seen(doc));
    }

    /// <summary>Code of a Markdown text is known to be code, whatever its font: no hyphen is put into it, also where the program asks for words to be divided.</summary>
    [Fact]
    public static void CodeOfAMarkdownTextIsNeverDivided()
    {
        string With(string text, string fits = "sa ne talomi-")
        {
            var (doc, _) = Made("", fits);
            doc.Styles.Add("Code").Font = PdfFontFamily.Arimo;
            doc.Sections[0].Blocks.Clear();
            foreach (var block in doc.Sections[0].AddMarkdown(text))
            {
                if (block is Paragraph p) p.Hyphenate = true;
                else if (block is SideBySide code) (code.Boxes[0].Padding, ((Paragraph)code.Boxes[0].Blocks[0]).Hyphenate) = (0, true);
            }
            return Seen(doc);
        }
        Equal("sa ne talomi- | kerusa sa", With("sa ne talomikerusa sa"), "text");
        Equal("sa ne | talomikerusa | sa", With("sa ne `talomikerusa` sa"), "code within a line");
        Equal("sa ne | (talomikeru) | sa", With("sa ne (`talomi`keru) sa"), "a word that is code in a part");
        Equal("sa ne | talomikerusa | sa", With("```\nsa ne talomikerusa sa\n```"), "a block of code");
        // The word after it is divided again. One that has no room at all is cut, and shows no hyphen that is not in the code.
        Equal("talomikerusa ne talomi- | kerusa sa", With("`talomikerusa` ne talomikerusa sa", "talomikerusa ne talomi-"), "text after code");
        True(With("`talomikerusa`", "talomi-") is var cut && cut.Contains(" | ") && !cut.Contains('-') && cut.Replace(" | ", "") == "talomikerusa", cut);
    }

    [Fact]
    public static void AWordThatWouldBeCutIsDividedWhereverItIs()
    {
        string With(Action<Section> add, string fits = "talomi-")
        {
            var (doc, _) = Made("", fits);
            doc.Sections[0].Blocks.Clear();
            doc.Styles.Heading1.FontSize = 11;
            doc.Styles.Heading1.Bold = false;
            add(doc.Sections[0]);
            return Seen(doc);
        }
        Equal("sa ne | talomi- | kerusa", With(section => section.AddHeading("sa ne talomikerusa")), "a heading");
        Equal("sa | talomi- | kerusa", With(section => section.AddParagraph("sa talomikerusa").Hyphenate = false), "a paragraph that is not to be divided");
        Equal("sa | talomi- | kerusa", With(section => section.AddParagraph("sa ").AddLink("talomikerusa", "https://example.com")), "a link");
        // The first part of the word has its place already, at the end of a hyphen that is written.
        Equal("sami- | talomi- | kerusa", With(section => section.AddHeading("sami-talomikerusa")), "a word with a hyphen");
        Equal("talomi- | talomi- | kerusa", With(section => section.AddHeading("talomi-talomikerusa")), "one whose first part could be divided too");
        // Cut as ever, without a hyphen that would belong to the address or the code.
        Assert.DoesNotContain("- |", With(section => section.AddParagraph().AddLink("https://example.com/talomikerusa", "https://example.com")));
        Assert.DoesNotContain("- |", With(section => section.AddParagraph().AddText("talomikerusa", new TextStyle { Font = PdfFontFamily.Cousine })));
        Assert.DoesNotContain("- |", With(section => section.AddParagraph("TALOMIKERUSA")));
    }

    [Fact]
    public static void AFontWithoutAHyphenDividesNothing()
    {
        // A line that ends in the middle of a word with nothing to show it would be read as two words.
        var face = PdfFontFace.FromBytes(TestFonts.WithCharacters(File.ReadAllBytes(Asset("DejaVuSans.ttf")), "No Hyphen", " aeiklmnorstu"));
        string In(string? patterns)
        {
            var (doc, _) = Made("sa ne talomikerusa sa", 90, patterns);
            doc.Styles.Normal.Font = new PdfFontFamily(face);
            return Seen(doc);
        }
        Equal(In(null), In(Syllables));
    }

    // ---- pages ----

    [Theory]
    [InlineData(false, true)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public static void NoPageEndsInsideAWord(bool bordered, bool widows)
    {
        var random = new Random(11);
        int ends = 0, divided = 0, stopped = 0;
        for (int n = 0; n < 30; n++)
        {
            Document Build(bool patterns)
            {
                var words = new Random(n);
                var (doc, first) = Made("sa", 150 + n * 4, patterns ? Syllables : null, TextAlignment.Justify);
                doc.PageSetup = new PageSetup();
                var section = doc.Sections[0];
                section.PageSetup = new PageSetup { Size = new PageSize(250 + n * 4, 300), Margins = new Margins(Left) };
                for (int k = 0; k < 6; k++)
                {
                    var p = section.AddParagraph(string.Join(' ', Enumerable.Range(0, 70).Select(_ => Word(words))));
                    p.Alignment = TextAlignment.Justify;
                    p.WidowControl = widows;
                    if (bordered) p.Borders = Borders.All(new PdfPen(PdfColor.Red, 1));
                    if (n % 5 == 0) p.AddFootnote("ne sa");
                }
                return doc;
            }
            var pdf = RoundTrip(Build(true).Render());
            for (int page = 0; page < pdf.Pages.Count; page++)
            {
                var lines = PageContent.Of(pdf.Pages[page]).Texts.Where(run => run.Size > 9).GroupBy(run => Math.Round(run.Y, 1)).OrderBy(line => line.Key).Select(line => string.Concat(line.Select(run => run.Value)).TrimEnd()).ToList();
                divided += lines.Count(line => line.EndsWith('-'));
                if (page < pdf.Pages.Count - 1) ends++;
// More than three lines in a row with a hyphen are divided anywhere: the page would end far too early.
                if (page < pdf.Pages.Count - 1 && lines[^1].EndsWith('-') && !lines.TakeLast(4).All(line => line.EndsWith('-'))) stopped++;
            }
        }
        True(ends > 60 && divided > 200, $"{ends} ends of pages and {divided} divided words");
        Equal(0, stopped, "pages that end inside a word:");
    }

    [Fact]
    public static void NoPageEndsInsideAWordOfALongParagraphWithBorders()
    {
        // The third page and those after it are parts of a part.
        int divided = 0;
        for (int n = 0; n < 20; n++)
        {
            var random = new Random(n);
            var (doc, p) = Made(string.Join(' ', Enumerable.Range(0, 500).Select(_ => Word(random))), 200, align: TextAlignment.Justify);
            doc.Sections[0].PageSetup = new PageSetup { Size = new PageSize(300, 260), Margins = new Margins(Left) };
            p.Borders = Borders.All(new PdfPen(PdfColor.Red, 1));
            int pages = doc.Render().Pages.Count;
            for (int page = 0; page < pages - 1; page++)
            {
                var lines = Lines(doc, page: page);
                divided += lines.Count(line => line.EndsWith('-'));
                True(!lines[^1].EndsWith('-') || lines.TakeLast(4).All(line => line.EndsWith('-')), $"document {n}, page {page + 1} of {pages} ends with \"{lines[^1]}\"");
            }
            True(pages > 4, $"{pages} pages");
        }
        True(divided > 200, $"{divided} lines end with a hyphen");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void AColumnWithAHyphenInEveryLineFillsItsPages(bool bordered)
    {
        // Words of seven lines, on a page with room for eleven: only three lines in a row go to the next page for the sake of a word.
        string word = string.Concat(Enumerable.Repeat("talomi", 7));
        var (doc, p) = Made($"{word} {word} {word}", "talomi-");
        double line = doc.GetLayout().Boxes[0].Bounds.Height / 21;
        doc.Sections[0].PageSetup.Size = new PageSize(doc.Sections[0].PageSetup.Size.Width, 2 * Left + 11.5 * line);
        // One without lines to see: a paragraph that is kept with the next is laid out as those with borders are.
        if (bordered) { p.KeepWithNext = true; doc.Sections[0].AddParagraph("sa"); }
        var lines = Lines(doc);
        Equal(11, lines.Count);
        Equal("talomi-", lines[^1]);
    }

    [Theory]
    [InlineData("lines")]
    [InlineData("borders")]
    [InlineData("kept with the next")]
    [InlineData("no widow control")]
    // Not on a page so low that it has no room for the lines that would have to stay together and for their footnotes: the guide says so.
    public static void NoPageEndsInsideAWordAboveAFootnoteInTheMiddleOfAParagraph(string kind)
    {
        var inside = new List<string>();
        int ends = 0;
        for (int n = 0; n < 300; n++)
        {
            var random = new Random(n);
            string Words(int count) => string.Join(' ', Enumerable.Range(0, count).Select(_ => Word(random)));
            var (doc, p) = Made(Words(10 + random.Next(60)), 160 + random.Next(80), align: TextAlignment.Justify);
            doc.FontSize = 10;
            doc.Sections[0].PageSetup = new PageSetup { Size = new PageSize(200 + random.Next(80), 129 + random.Next(60)), Margins = new Margins(20) };
            p.AddFootnote(Words(1 + random.Next(12)));
            p.AddText(" " + Words(20 + random.Next(40)));
            if (n % 2 == 0) p.AddFootnote(Words(1 + random.Next(12)));
            p.AddText(" " + Words(20));
            if (kind == "borders") p.Borders = Borders.All(new PdfPen(PdfColor.Red, 1));
            p.KeepWithNext = kind == "kept with the next";
            p.WidowControl = kind != "no widow control";
            var pdf = RoundTrip(doc.Render());
            for (int page = 0; page < pdf.Pages.Count - 1; page++)
            {
                var lines = PageContent.Of(pdf.Pages[page]).Texts.Where(run => run.Size == 10).GroupBy(run => Math.Round(run.Y, 1)).OrderBy(line => line.Key).Select(line => string.Concat(line.Select(run => run.Value)).TrimEnd()).ToList();
                if (lines.Count == 0) continue;
                ends++;
                if (lines[^1].EndsWith('-') && !lines.TakeLast(4).All(line => line.EndsWith('-'))) inside.Add($"{n}, page {page + 1} of {pdf.Pages.Count}: " + string.Join(" | ", lines));
            }
        }
        True(ends > 350, $"{ends} ends of pages");
        Equal("", string.Join("\n", inside.Take(5)), $"{inside.Count} of {ends} pages end inside a word:");
    }

    // ---- what a reader of the file gets ----

    [Fact]
    public static void AReaderOfTheFileGetsTheWholeWord()
    {
        var (doc, _) = Made("sa ne talomikerusa sa", "sa ne talomi-");
        // The hyphen says that it stands for a soft hyphen (ISO 32000-1, 14.8.2.2.3), and no space ends the line.
        Equal("sa ne talomi\u00AD | kerusa sa", string.Join(" | ", Lines(doc, told: true)));
        Equal("Document[P[\"sa ne talomi\" \"\u00AD\" \"kerusa sa\"]]", TagTree.Of(RoundTrip(doc.Render())).Replace("\"sa ne talomi\u00ADkerusa sa\"", "\"sa ne talomi\" \"\u00AD\" \"kerusa sa\""));
        Assert.DoesNotContain("-", IndependentReader.TextOf(doc.Render().ToArray()).Replace("\u00AD", ""));
        // What names a place has the word as it was given.
        var heading = doc.Sections[0].AddHeading("sa ne talomikerusa sa");
        heading.Hyphenate = true;
        Equal("sa ne talomikerusa sa", RoundTrip(doc.Render()).Outline.Items[0].Title);
        Assert.Contains("talomikerusa", doc.GetLayout().ToString());
        Assert.DoesNotContain("talomi-", doc.GetLayout().ToString());
    }

    [Fact]
    public static void TheLayoutReportHasTheWholeWord()
    {
        string Text(Func<Section, Block?> add)
        {
            var (doc, _) = Made("", "sa ne talomi-");
            doc.Sections[0].Blocks.Clear();
            add(doc.Sections[0]);
            Assert.Contains("- | ", Seen(doc));
            return doc.GetLayout().Boxes[^1].Text;
        }
        const string Words = "sa ne talomikerusa ne sa";
        Equal(Words, Text(section => section.AddParagraph(Words)));
        Equal(Words, Text(section => { var p = section.AddParagraph(Words); p.Borders = Borders.All(new PdfPen(PdfColor.Red, 1)); p.RightIndent = -10; return p; }), "with borders");
        Equal("1. sa talomikerusa ne sa", Text(section => { var p = section.AddParagraph("sa talomikerusa ne sa"); (p.ListMarker, p.LeftIndent) = ("1.", 12); return p; }), "a list item");
        Assert.Contains("sa ne ne talomikerusa sa", Text(section => { section.AddParagraph("sa").AddFootnote("sa ne ne talomikerusa sa"); return null; }));
        Equal("sa talomikerusa sa", Text(section => { var table = section.AddTable(); table.AddColumn(); table.AddRow("sa talomikerusa sa"); return table; }), "a cell");
    }

    [Fact]
    public static void AShortenedTextDoesNotEndWithAPartOfAWord()
    {
        var (doc, p) = Made("sa ne talomikerusa sa ne sa ne sa", "sa ne talomi\u2026"); // the part has room with the "…" too
        True(Seen(doc).StartsWith("sa ne talomi- | kerusa sa ne", StringComparison.Ordinal), Seen(doc));
        p.MaxLines = 1;
        Equal("sa ne\u2026", Seen(doc));
        Equal("sa ne talomikerusa sa ne sa ne sa", string.Concat(Lines(doc, told: true)).Replace("  ", " "), "all of it is still in the file");
    }

    [Fact]
    public static void AWordInANarrowCellIsDividedInPlaceOfCut()
    {
        Document Table(string? patterns)
        {
            var (doc, _) = Made("sa", 200, patterns);
            var table = doc.Sections[0].AddTable();
            table.AddColumn(48);
            table.AddColumn(100);
            table.AddRow("talomikerusa", "ne");
            return doc;
        }
        Assert.Contains(Warned(Table(null)), warning => warning.Kind == LayoutWarningKind.ColumnTooNarrow);
        var doc = Table(Syllables);
        Assert.Empty(Warned(doc));
        Equal("sa | talomi-ne | kerusa", Seen(doc), "the two cells side by side;");
    }

    // ---- warnings, RTF, and documents without patterns ----

    [Fact]
    public static void PatternsForNoTextOfTheDocumentGiveOneWarning()
    {
        var (doc, p) = Made("sa ne talomikerusa sa", "sa ne talomi-");
        Assert.Empty(Warned(doc));
        doc.Language = "en-US";
        doc.Sections[0].AddParagraph("sa");
        var warning = Assert.Single(Warned(doc));
        Equal(LayoutWarningKind.NoHyphenation, warning.Kind);
        Equal(1, warning.PageNumber);
        Equal("No text is in a language that Hyphenation has patterns for, so no word was divided: the patterns are for \"qaa\", and the document has the language \"en-US\". Set Language, or add the patterns of that language: the package NuxPdf.Hyphenation has those of some.", warning.Message);
        doc.Language = null;
        Assert.Contains("the document has no language", Assert.Single(Warned(doc)).Message);
        // One paragraph in it is enough, also one that is not to be divided.
        (p.Language, p.Hyphenate) = ("qaa", false);
        Assert.Empty(Warned(doc));
        // A document without text has nothing to divide.
        var empty = new Document();
        empty.Hyphenation.Add(Patterns());
        empty.AddSection().AddSpacer(10);
        Assert.Empty(Warned(empty));
    }

    [Fact]
    public static void AWordProcessorIsAskedToDivideTheWordsItself()
    {
        var (doc, p) = Made("sa ne talomikerusa sa", "sa ne talomi-");
        doc.Hyphenation.Add(new HyphenationPatterns("de", Syllables));
        doc.Language = "de-DE";
        doc.Sections[0].AddHeading("ne");
        doc.Sections[0].AddParagraph("lo").Language = "en-GB";
        string rtf = doc.ToRtf();
        doc.Sections[0].AddMarkdown("```\ntalomikerusa\nsa\n```");
        Equal(3, doc.ToRtf().Split("\\hyphpar0").Length - 1, "a block of code is not divided either;");
        doc.Sections[0].Blocks.RemoveAt(doc.Sections[0].Blocks.Count - 1);
        Assert.Contains("\\deflang1031\n", rtf);
        Assert.Contains("\\hyphauto1", rtf);
        Assert.Contains("talomikerusa", rtf);
        Equal(2, rtf.Split("\\hyphpar0").Length - 1, "paragraphs that are not divided: the heading, and the English one, which has no patterns;");
        Equal(1, rtf.Split("\\lang2057").Length - 1, "the English paragraph;");
        // One in a language that RTF has no number for would be divided by the rules of another.
        doc.Sections[0].AddParagraph("lo").Language = "qaa";
        Equal(3, doc.ToRtf().Split("\\hyphpar0").Length - 1);
        // So is it for all languages in a program without cultures (InvariantGlobalization).
        doc.Hyphenation.RemoveAt(1);
        Assert.DoesNotContain("\\hyph", doc.ToRtf());
    }

    [Fact]
    public static void WithoutPatternsNothingChanges()
    {
        var random = new Random(1);
        string text = string.Join(' ', Enumerable.Range(0, 300).Select(_ => Word(random)));
        var plain = Made(text, 180, patterns: null, TextAlignment.Justify).Doc;
        var (asked, p) = Made(text, 180, patterns: null, TextAlignment.Justify);
        Equal(0, asked.Hyphenation.Count);
        p.Hyphenate = true;
        Assert.Equal(Bytes(plain), Bytes(asked));
        Equal(plain.ToRtf(), asked.ToRtf());
        // Nor do patterns change a document in which they divide nothing.
        asked.Hyphenation.Add(Patterns());
        p.Hyphenate = false;
        Assert.Equal(Bytes(plain), Bytes(asked));
    }

    [Fact]
    public static void OneObjectServesDocumentsOnManyThreads()
    {
        var patterns = Patterns();
        byte[] Built(int n)
        {
            var random = new Random(n);
            var (doc, _) = Made(string.Join(' ', Enumerable.Range(0, 200).Select(_ => Word(random))), 150 + n, patterns: null, TextAlignment.Justify);
            doc.Hyphenation.Add(patterns);
            return Bytes(doc);
        }
        var alone = Enumerable.Range(0, 24).Select(Built).ToArray();
        var together = new byte[24][];
        Parallel.For(0, 24, new ParallelOptions { MaxDegreeOfParallelism = 4 }, n => together[n] = Built(n));
        for (int n = 0; n < 24; n++) Assert.Equal(alone[n], together[n]);
    }

    [Fact]
    public static void RandomTextLosesNothing()
    {
        // Words, numbers, tabs, breaks, links, fonts and page numbers in places of every width.
        for (int n = 0; n < 150; n++)
        {
            var random = new Random(n);
            var (doc, _) = Made("sa", 30 + random.Next(300), align: (TextAlignment)random.Next(4));
            if (n % 2 == 0) (doc.PdfUA, doc.Title) = (PdfUALevel.UA1, "Made up");
            var section = doc.Sections[0];
            section.PageSetup.Size = new PageSize(section.PageSetup.Size.Width, 200 + random.Next(300));
            var table = section.AddTable();
            table.AddColumn(20 + random.Next(80));
            table.AddColumn();
            var row = table.AddRow("", "");
            var expected = new StringBuilder();
            foreach (var place in new BlockContainer[] { section, row[0], row[1], section, section.AddTextFrame(10, 10, 60).Content })
            {
                var p = place.AddParagraph();
                (p.Alignment, p.KeepWithNext, p.WidowControl) = ((TextAlignment)random.Next(4), random.Next(4) == 0, random.Next(3) > 0);
                if (random.Next(4) == 0) p.Borders = Borders.All(new PdfPen(PdfColor.Red, 1));
                if (random.Next(4) == 0) p.ListMarker = "7.";
                for (int k = random.Next(1, 60); k > 0; k--)
                {
                    string word = Word(random);
                    switch (random.Next(12))
                    {
                        case 0: p.AddLink(word, "https://example.com"); break;
                        case 1: p.AddTab(); break;
                        case 2: p.AddLineBreak(); break;
                        case 3: p.AddPageNumber(); break;
                        case 4: p.AddPageCount(); break;
                        case 5: p.AddText(word[..1], new TextStyle { Bold = true, FontSize = 7 + random.Next(10) }).AddText(word[1..]); break;
                        case 6 when place == section: p.AddText(word).AddFootnote(word); expected.Append(word); break;
                        default: p.AddText(word + " "); break;
                    }
                }
                foreach (char c in p.PlainText) if (c is >= 'a' and <= 'z') expected.Append(c);
            }
            var pdf = RoundTrip(doc.Render());
            var shown = pdf.Pages.SelectMany(page => PageContent.Of(page).Texts).SelectMany(run => run.Value).Where(c => c is >= 'a' and <= 'z').Order();
            Equal(string.Concat(("sa" + expected).Order()), string.Concat(shown), $"the letters of document {n}");
        }
    }
}
