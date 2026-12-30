using NuxPdf;
using NuxPdf.Layout;
using Xunit;

/// <summary>
/// Lines that break where readers expect it: Chinese and Japanese (NUXPDF-274), French marks after a space, and Polish and
/// Czech words of one letter (NUXPDF-277).
/// </summary>
public static class ReaderLineBreakTests
{
    /// <summary>The text with "|" at each place where a line may break.</summary>
    private static string Places(string text)
    {
        var places = new List<int>();
        LineBreaks.Find(text, places);
        for (int i = places.Count - 1; i >= 0; i--) text = text.Insert(places[i], "|");
        return text;
    }

    private static List<LineFragment> Laid(Paragraph p, double width, Document? doc = null, bool inCell = false) =>
        LayoutEngine.LayoutParagraph(p, width, new LayoutContext { Document = doc, InCell = inCell }, new ResolvedStyle(PdfFontFamily.Arimo, 10, PdfColor.Black, false, false, false)).OfType<LineFragment>().ToList();

    private static string Lines(Paragraph p, double width, Document? doc = null) =>
        string.Join("|", Laid(p, width, doc).Select(line => string.Concat(line.Pieces.Select(piece => piece.Text)).Replace('\u00AD', '~')));

    /// <summary>The lines in just enough room for a line with <paramref name="fits"/>.</summary>
    private static string Lines(string text, string fits, Document? doc = null) => Lines(new Paragraph(text), Wide(fits), doc);
    private static double Wide(string text) => new PdfFont(PdfFontFamily.Arimo.Regular, 10).MeasureWidth(text) + 0.2;

    [Theory]
    // Between any two signs; not before a closing mark, nor after an opening one.
    [InlineData("金額は、税込です。", "金|額|は、|税|込|で|す。")]
    [InlineData("（税込）「山田」様", "（税|込）|「山|田」|様")]
    [InlineData("何！本当？はい", "何！|本|当？|は|い")]
    // Small kana, the long vowel, the repeating sign and the middle dot do not start a line.
    [InlineData("チェック", "チェッ|ク")]
    [InlineData("データ・カード", "デー|タ・|カー|ド")]
    [InlineData("佐々木", "佐々|木")]
    // Dashes and dots in pairs stay together, and dots stay with the sign before them.
    [InlineData("规定——除非……谢谢", "规|定|——|除|非……|谢|谢")]
    // Chinese quotation marks are the same characters as English ones.
    [InlineData("称“甲方”与“乙方”。", "称|“甲|方”|与|“乙|方”。")]
    [InlineData("他说“Yes”吗", "他|说“Yes”吗")]
    // Latin words, numbers and prices stay whole, and the text goes on beside them.
    [InlineData("编号INV-42的付款", "编|号|INV-42|的|付|款")]
    [InlineData("金額12,000円（15%）", "金|額|12,000|円|（15%）")]
    [InlineData("￥3,500元，$20和20％", "￥3,500|元，|$20|和|20％")]
    [InlineData("１２，３４５円", "１２，３４５|円")]
    [InlineData("合計-5度", "合|計-5|度")]
    [InlineData("中文state-of-the-art中文", "中|文|state-|of-|the-|art|中|文")]
    // Characters that hold their neighbours together, or part them.
    [InlineData("中\u00A0文\u2060字\u200B母\u00AD子", "中\u00A0文\u2060字\u200B|母\u00AD|子")]
    // A mark after a soft hyphen does not take the place away, whatever else is in the word.
    [InlineData("INV-42\u00AD\u0301x\uFF03", "INV-42\u00AD|\u0301x|\uFF03")]
    [InlineData("INV-42\u200B\u0301\U0001F600", "INV-42\u200B|\u0301\U0001F600")]
    [InlineData("か\u3099き\u3099", "か\u3099|き\u3099")]
    [InlineData("\u3000\u3000中文", "\u3000\u3000中|文")]
    [InlineData("𠮷野家。", "𠮷|野|家。")]
    // Korean breaks at its spaces.
    [InlineData("한국어입니다.", "한국어입니다.")]
    [InlineData("서울(서울특별시)에서", "서울(서울특별시)에서")]
    // No text in other letters gets a place.
    [InlineData("INV-42(b)/[c]:50%;€12", "INV-42(b)/[c]:50%;€12")]
    [InlineData("Привет,мир!“да”", "Привет,мир!“да”")]
    public static void PlacesAreWhereReadersExpectThem(string text, string expected) => Assert.Equal(expected, Places(text));

    [Fact]
    public static void ChineseGoesOnAfterALatinWord() => Assert.Equal("编号 INV-42 已经|开具。", Lines("编号 INV-42 已经开具。", "编号 INV-42 已经"));

    [Theory]
    [InlineData("Où est-il ? Ici.", "Où est-il", "Où est-|il ? Ici.")]
    [InlineData("Le prix : dix", "Le prix", "Le|prix :|dix")]
    [InlineData("Il dit « oui » ici", "Il dit « oui", "Il dit|« oui » ici")]
    [InlineData("Il dit « oui » ici", "Il dit « ", "Il dit «|oui »|ici")]
    [InlineData("Et il a dit « oui » ici", "Et il a dit «", "Et il a dit|« oui » ici")]
    // What more text follows is a word of its own, and no other mark is held.
    [InlineData("beaucoup ?page=2", "beaucoup ?", "beaucoup|?page=2")]
    [InlineData("taux 100 % net", "taux 100", "taux 100|% net")]
    [InlineData("prix 12 € net", "prix 12", "prix 12|€ net")]
    // A soft hyphen before the space is no place to part them.
    [InlineData("aa bbbb\u00AD ? c", "aa bbbb-", "aa|bbbb~ ? c")]
    // Where the word and its mark have no room on a line of their own, they part as before.
    [InlineData("a remboursement ?", "remboursement", "a|remboursement|?")]
    [InlineData("dit « remboursement", "remboursement", "dit «|remboursement")]
    [InlineData("合計金額 。です", "合計金額", "合計金|額 。で|す")]
    [InlineData("金額（ 税込）です", "金額（", "金額|（ 税|込）で|す")]
    [InlineData("My Total 。Net", "My Total", "My|Total 。|Net")]
    public static void MarksAfterASpaceStayOnTheLine(string text, string fits, string expected) => Assert.Equal(expected, Lines(text, fits));

    [Fact]
    public static void MarksInCodeStayAsTheyWere()
    {
        var doc = new Document();
        doc.AddSection().AddMarkdown("`bb aaa ? b`");
        var p = doc.Sections[0].Blocks.OfType<Paragraph>().Single();
        double wide = Laid(new Paragraph { Inlines = { p.Inlines[0] with { Text = "bb aaa" } } }, 500, doc)[0].Pieces.Sum(piece => piece.Width);
        Assert.Equal("bb aaa|? b", Lines(p, wide + 0.5, doc));
    }

    [Fact]
    public static void AWordOfOneLetterGoesWithTheNextWhereTheProgramAsksForIt()
    {
        const string text = "Praca w domu i z psem";
        Document In(string language, bool on = true) => new() { Language = language, KeepOneLetterWordsWithNext = on };
        Assert.Equal("Praca w|domu i|z psem", Lines(text, "Praca w", In("pl", on: false)));
        Assert.Equal("Praca w|domu i|z psem", Lines(text, "Praca w", In("en-US")));
        foreach (string language in new[] { "pl", "PL", "cs-CZ", "sk" })
            Assert.Equal("Praca|w domu|i z|psem", Lines(text, "Praca w", In(language)));
        // The language of a paragraph counts before that of the document.
        Assert.Equal("Praca|w domu|i z|psem", Lines(new Paragraph(text) { Language = "cs" }, Wide("Praca w"), In("en")));
        // A row of them that is wider than the line parts where the line is full.
        Assert.Equal("Praca w i z|a o u|domu", Lines("Praca w i z a o u domu", "Praca w i z", In("pl")));
        Assert.Equal("Praca|w i z a|o u|domu", Lines("Praca w i z a o u domu", "w i z a", In("pl")));
        Assert.Equal("Ala|(w domu)", Lines("Ala (w domu)", "Ala (w do", In("pl")));
    }

    [Theory]
    [InlineData("Donaudampfschiff😀")]
    [InlineData("Donaudampfschiff😀金額")]
    public static void APictureIsNotCutInTwo(string text)
    {
        var german = new Document { Language = "de" };
        german.Hyphenation.Add(LanguagePatterns.For("de"));
        for (double width = 1; width < 110; width += 0.5)
            foreach (var doc in new[] { null, german })
                foreach (bool cell in new[] { false, true })
                    foreach (var line in Laid(new Paragraph(text), width, doc, cell))
                        foreach (var piece in line.Pieces)
                            Assert.False(char.IsLowSurrogate(piece.Text[0]) || char.IsHighSurrogate(piece.Text[^1]), $"{width}, {doc?.Language}: {string.Join("|", line.Pieces.Select(p => p.Text.Length))}");
    }

    [Fact]
    public static void AFootnoteMarkStaysWithTheSignBeforeIt()
    {
        var doc = new Document { Font = PdfFontFamily.Arimo, FontSize = 10 };
        var section = doc.AddSection();
        section.PageSetup = new PageSetup { Size = new PageSize(Wide("合計金") + 40, 500), Margins = new Margins(20) };
        section.AddParagraph("合計金").AddFootnote("x").AddText("額");
        var texts = PageContent.Of(TestSupport.RoundTrip(doc.Render()).Pages[0]).Texts;
        // The third sign has room on the first line, but its mark has not: both are on the second.
        Assert.Equal(2, texts.TakeWhile(run => run.Value != "1").Select(run => Math.Round(run.Y)).Distinct().Count());
    }

    [Fact]
    public static void ALinkGoesOverTwoLines()
    {
        var doc = new Document { Font = PdfFontFamily.Arimo, FontSize = 10 };
        var section = doc.AddSection();
        section.PageSetup = new PageSetup { Size = new PageSize(Wide("合計金") + 40, 500), Margins = new Margins(20) };
        section.AddParagraph("合").AddLink("計金額計", "https://example.org/");
        var links = TestSupport.RoundTrip(doc.Render()).Pages[0].Dictionary.GetArray("Annots")!;
        Assert.Equal(2, links.Count);
    }

    /// <summary>The parts of a text that is wrapped without a paragraph, "|" between them.</summary>
    private static string Parted(string text) => string.Join("|", LineBreaks.Parts(text));

    [Fact]
    public static void TextOfAChartIsPartedByTheSameRules()
    {
        Assert.Equal("Net| sales| in| state-of-the-art| shops", Parted(" Net sales  in state-of-the-art\nshops "));
        Assert.Equal("销|售| INV-42| 总|额|（万|元） 。|年", Parted("销售 INV-42 总额（万元） 。年"));
        Assert.Equal("Le| prix :| « dix »| net| ?page", Parted("Le prix : « dix » net ?page"));
        Assert.Equal("", Parted(" "));
        // Korean and pictures do not make other words part.
        Assert.Equal("서울-부산| 매출", Parted("서울-부산 매출"));
        Assert.Equal("North-South😀| sales", Parted("North-South😀 sales"));
        Assert.Equal("서울-부산|金|額", Parted("서울-부산金額"));
    }

    /// <summary>What a chart of 200 points writes at its top, a line in each entry.</summary>
    private static List<string> TitleOf(string title)
    {
        var doc = new Document { Font = PdfFontFamily.Arimo };
        var section = doc.AddSection();
        section.PageSetup = new PageSetup { Size = new PageSize(240, 400), Margins = new Margins(20) };
        section.AddBarChart(title, new[] { ("a", 1.0), ("b", 2.0) }, item => item.Item1, item => item.Item2);
        return PageContent.Of(TestSupport.RoundTrip(doc.Render()).Pages[0]).Texts.GroupBy(run => Math.Round(run.Y)).OrderBy(line => line.Key).Select(line => string.Concat(line.Select(run => run.Value))).ToList();
    }

    [Fact]
    public static void AChineseTitleOfAChartGoesOverMoreLines()
    {
        string title = string.Concat(Enumerable.Repeat("销售总额", 8));
        var lines = TitleOf(title);
        // The font has none of these characters, so only their number is known.
        Assert.Equal(title.Length, lines[0].Length + lines[1].Length);
        Assert.True(lines[1].Length > 0 && lines[1].Length < title.Length);
        Assert.DoesNotContain(lines, line => line.Contains('\u2026'));
    }

    [Fact]
    public static void AWordInATitleOfAChartIsNotCutForTheMarkAfterItsSpace()
    {
        // At one of these lengths the word has room on a line and its mark has none: the mark goes to the next line.
        Assert.Contains(Enumerable.Range(10, 50), n => TitleOf(new string('n', n) + " 。")[0] == new string('n', n));
    }

    [Fact]
    public static void AMarkInATitleOfAChartGoesWithItsWord()
    {
        const string word = "Remboursement";
        double wide = new PdfFont(PdfFontFamily.Arimo.Bold, 10).MeasureWidth(word);
        Assert.True(wide < 200);
        // Whatever the size of the title, one of these lengths has room for the word and none for its mark.
        for (int n = 1; n < 40; n++)
            Assert.DoesNotContain(TitleOf(new string('i', n) + " " + string.Concat(Enumerable.Repeat("in ", 5)) + word + " ? " + word + " ?"), line => line.StartsWith('?'));
    }

    private static string Rtf(Paragraph p, string language = "pl", bool on = true)
    {
        var doc = new Document { Language = language, KeepOneLetterWordsWithNext = on };
        doc.AddSection().Blocks.Add(p);
        return doc.ToRtf();
    }

    [Fact]
    public static void AnRtfFileHoldsWordsOfOneLetterWithNoBreakSpaces()
    {
        Assert.Contains("Praca w\\u160?domu i\\u160?z\\u160?psem", Rtf(new Paragraph("Praca w domu i z psem")));
        Assert.Contains("Praca w domu i z psem", Rtf(new Paragraph("Praca w domu i z psem"), on: false));
        Assert.Contains("Praca w domu i z psem", Rtf(new Paragraph("Praca w domu i z psem"), "en"));
        Assert.Contains("Praca w\\u160?domu", Rtf(new Paragraph("Praca w domu") { Language = "cs" }, "en"));
        // The word, the space and the next word in formatting of their own, and a line end after the space.
        string parts = Rtf(new Paragraph("Praca ").AddText("w", new TextStyle { Bold = true }).AddText(" ").AddText("domu z").AddText(" \nx"));
        Assert.Contains("\\u160?}", parts);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(parts, "u160"));
        // The end of a longer word in formatting of its own is no word, and a number is none either.
        Assert.DoesNotContain("u160", Rtf(new Paragraph("Kra").AddText("k", new TextStyle { Bold = true }).AddText(" jest 5 lat ")));
    }

    [Fact]
    public static void AColumnOfOneSignEnds()
    {
        Assert.Equal("（|税|込|）|で|す|。", Lines(new Paragraph("（税込）です。"), 1));
        Assert.Equal("O|u|i|?|«|a|»", Lines(new Paragraph("Oui ? « a »"), 1));
    }

    [Fact]
    public static void MaxLinesEndsAfterAPartOfTheText()
    {
        string lines = Lines(new Paragraph("編号の付款方式如下銀行転帳信用").WithMost(2), Wide("編号の付款"));
        Assert.EndsWith("\u2026", lines.TrimEnd());
        Assert.Equal(2, lines.Split('|').Length);
    }

    private static Paragraph WithMost(this Paragraph p, int most) { p.MaxLines = most; return p; }

    [Fact]
    public static void NothingIsLostAndNoLineIsTooWide()
    {
        var random = new Random(274);
        string[] parts = ["中", "文", "。", "（", "）", "「", "」", "ー", "ッ", "“", "”", "—", "…", "INV-42", "a", "w", "z", " ", " ", " ", "?", "!", "»", "«", ":", ";", "\u00AD", "\u200B", "\u2060", "\u00A0", "\u3000", "-", "/", "12", "%", "€", "한", "é", "\u0301", "word", "Donaudampfschiff"];
        for (int n = 0; n < 4000; n++)
        {
            string text = string.Concat(Enumerable.Range(0, random.Next(1, 40)).Select(_ => parts[random.Next(parts.Length)]));
            var doc = new Document { Language = "pl", KeepOneLetterWordsWithNext = n % 2 == 0 };
            double width = random.Next(1, 120);
            var lines = Laid(new Paragraph(text), width, doc, inCell: n % 3 == 0);
            static string Bare(string s) => s.Replace(" ", "");
            string laid = string.Concat(lines.SelectMany(line => line.Pieces).Where(piece => !piece.IsHyphen).Select(piece => piece.Text));
            Assert.Equal(Bare(text).Normalize(), Bare(laid).Normalize());
            foreach (var line in lines)
                if (line.Pieces.Count(piece => !piece.IsSpace) > 1)
                    Assert.True(line.Pieces[^1].X + line.Pieces[^1].Width - line.Pieces.AsEnumerable().Reverse().TakeWhile(piece => piece.IsSpace).Sum(piece => piece.Width) <= width + 0.02, $"{width}: {text}");
        }
    }

    [Fact]
    public static void MarksInARowCostNoMoreThanTheirLength()
    {
        var time = System.Diagnostics.Stopwatch.StartNew();
        foreach (string text in new[] { "? ", "« ", "w ", "。 ", "中（ " })
            Assert.NotEmpty(Laid(new Paragraph(string.Concat(Enumerable.Repeat(text, 20_000))), 30, new Document { Language = "pl", KeepOneLetterWordsWithNext = true }));
        TestSupport.InTime(time.Elapsed.TotalSeconds < 10, $"Five texts of 40,000 to 60,000 characters took {time.Elapsed.TotalSeconds:F1} s");
    }
}
