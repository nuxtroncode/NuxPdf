using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>Words of a paragraph that are in another language than the rest of it (NUXPDF-278).</summary>
public static class LanguageOfWordsTests
{
    private const double Left = 50;
    private static TextStyle In(string language) => new() { Language = language };

    private static Document Made(Paragraph p, double room = 400, string language = "en-GB")
    {
        var doc = new Document { Title = "Words", Language = language };
        var section = doc.AddSection();
        section.PageSetup = new PageSetup { Size = new PageSize(room + 2 * Left, 1000), Margins = new Margins(Left) };
        section.Blocks.Add(p);
        return doc;
    }

    /// <summary>The elements beneath one, each with its language where it has one: P(Span:de).</summary>
    private static string Tags(PdfStructureElement e) => string.Join(" ", e.Kids.OfType<PdfStructureElement>()
        .Select(kid => kid.Type + (kid.Language is { } its ? ":" + its : "") + (kid.Kids.OfType<PdfStructureElement>().Any() ? $"({Tags(kid)})" : "")));
    private static string Tags(Document doc) => Tags(doc.Render().Structure.Root);

    private static List<PageContent.Text> Texts(Document doc) => PageContent.Of(RoundTrip(doc.Render()).Pages[0]).Texts;
    private static string Lines(Document doc) => string.Join("|", Texts(doc).GroupBy(run => Math.Round(run.Y, 1)).OrderBy(line => line.Key).Select(line => string.Concat(line.Select(run => run.Value)).TrimEnd()));
    private static double Wide(string text) => new PdfFont(PdfFontFamily.Arimo.Regular, 11).MeasureWidth(text) + 0.5;
    private static byte[] Bytes(Document doc) { var pdf = doc.Render(); pdf.Reproducible = true; return pdf.ToArray(); }

    [Fact]
    public static void TheWordsHaveATagWithTheirLanguage()
    {
        var doc = Made(new Paragraph("The contract calls this ").AddText("Treu und Glauben", In("de")).AddText(", and in France ").AddText("bonne foi", In("fr")).AddText("."));
        Assert.Equal("P(Span:de Span:fr)", Tags(doc));
        Assert.Equal("The contract calls this /P|Treu und Glauben/Span|, and in France /P|bonne foi/Span|./P", string.Join("|", Texts(doc).Select(run => run.Value + "/" + run.Tag)));
        // Nothing of the look has changed.
        Assert.Equal(Texts(Made(new Paragraph("The contract calls this ").AddText("Treu und Glauben", new TextStyle { Color = PdfColor.Blue }))).Sum(run => run.Width),
            Texts(Made(new Paragraph("The contract calls this ").AddText("Treu und Glauben", In("de")))).Sum(run => run.Width), 2);
    }

    [Fact]
    public static void WordsInOneLanguageHaveOneTagOverFormattingsAndLines()
    {
        Assert.Equal("P(Span:de)", Tags(Made(new Paragraph("This ").AddText("Treu ", In("de")).AddText("und", new TextStyle { Language = "de", Bold = true }).AddText(" Glauben", In("de")))));
        var over = Made(new Paragraph("This ").AddText("Treu und Glauben, Wandelung und Minderung", In("de")), Wide("Treu und Glauben"));
        Assert.True(Texts(over).Select(run => run.Y).Distinct().Count() > 2);
        Assert.Equal("P(Span:de)", Tags(over));
        // Two that stand apart are two.
        Assert.Equal("P(Span:de Span:de)", Tags(Made(new Paragraph("").AddText("Kauf", In("de")).AddText(" or ").AddText("Tausch", In("de")))));
    }

    [Fact]
    public static void ALinkInAnotherLanguageHasTheWordsInItsTag()
    {
        var doc = Made(new Paragraph("See ").AddLink("Treu und Glauben", "https://example.com", In("de")).AddText("."));
        Assert.Equal("P(Link(Span:de))", Tags(doc));
        doc.PdfUA = PdfUALevel.UA1;
        Assert.NotEmpty(doc.Render().ToArray());
    }

    [Theory]
    [InlineData("en-GB")]
    [InlineData("EN-gb")]
    [InlineData(null)]
    public static void ALanguageThatTheTextHasAnywayChangesNothing(string? language)
    {
        byte[] plain = Bytes(Made(new Paragraph("One ").AddText("two", new TextStyle()).AddText(" three")));
        Assert.Equal(plain, Bytes(Made(new Paragraph("One ").AddText("two", new TextStyle { Language = language }).AddText(" three"))));
    }

    [Fact]
    public static void OnTheStyleOfAWholeTextItIsTheLanguageOfTheParagraph()
    {
        var p = new Paragraph("Treu und ").AddText("good faith", In("en-GB"));
        p.TextStyle.Language = "de";
        Assert.Equal("P:de(Span:en-GB)", Tags(Made(p)));

        var doc = new Document { Language = "en-GB" };
        var row = doc.AddSection().AddTable().AddRow();
        row.TextStyle.Language = "de";
        row.AddCell("Kauf");
        row.AddCell("").AddParagraph("achat").Language = "fr";
        row.AddCell("goods").TextStyle.Language = "en-US";
        string tags = Tags(doc);
        Assert.Equal("Table(TR(TD:de TD:fr TD:en-US))", tags);
    }

    [Fact]
    public static void AFootnoteAndAContentsEntryHaveTheLanguageOfTheTextTheyBelongTo()
    {
        var p = new Paragraph("Kauf");
        p.TextStyle.Language = "de";
        p.AddFootnote("Siehe oben");
        Assert.Contains("Note:de", Tags(Made(p)));

        var doc = new Document { Language = "en-GB" };
        var section = doc.AddSection();
        section.AddTableOfContents();
        section.AddHeading("Treu und Glauben").TextStyle.Language = "de";
        Assert.Contains("TOCI(P:de(", Tags(doc));
    }

    [Theory]
    [InlineData("")]
    [InlineData("German language")]
    public static void WhatIsNoLanguageIsRefused(string language) => Assert.Throws<ArgumentException>(() => new TextStyle { Language = language });

    [Fact]
    public static void AHeaderHasNoTagForThem()
    {
        var doc = Made(new Paragraph("Text"));
        doc.Sections[0].Header.AddParagraph("Firm ").AddText("Treu und Glauben", In("de"));
        Assert.Equal("P", Tags(doc));
    }

    // ---- where lines break ----

    // "qaa" and "qab" are codes for private use, and the patterns are made up.
    private static Document Divided(Paragraph p, string fits, params (string Language, string Patterns)[] patterns)
    {
        var doc = Made(p, Wide(fits), "qaa");
        foreach (var (language, text) in patterns) doc.Hyphenation.Add(new HyphenationPatterns(language, text));
        return doc;
    }

    [Fact]
    public static void TheWordsAreDividedByThePatternsOfTheirLanguage()
    {
        (string, string) first = ("qaa", "1lo"), second = ("qab", "1mi");
        Paragraph Text(string? language) => new Paragraph("so ").AddText("talomitalomi", new TextStyle { Language = language }).AddText(" so so");
        Assert.Equal("so talomita-|lomi so so", Lines(Divided(Text(null), "so talomitalo", first, second)));
        Assert.Equal("so talo-|mitalomi so|so", Lines(Divided(Text("qab"), "so talomitalo", first, second)));
        // Words in a language without patterns stay whole, and those around them do not.
        Assert.Equal("so|talomitalomi|so so", Lines(Divided(Text("qac"), "so talomitalo", first, second)));
        // The hyphen is read with the word, in its language.
        var doc = Divided(Text("qab"), "so talomitalo", first, second);
        Assert.Equal("P(Span:qab)", Tags(doc));
        Assert.Equal("Span", Texts(doc).Single(run => run.Value == "-").Tag);
    }

    [Fact]
    public static void PatternsForTheWordsAloneAreFound()
    {
        // The text itself has none: the words are divided all the same, and nothing warns that no text was in the language.
        var doc = Divided(new Paragraph("so ").AddText("talomitalomi", In("qab")).AddText(" so so"), "so talomitalo", ("qab", "1mi"));
        Assert.Equal("so talo-|mitalomi so|so", Lines(doc));
        doc.Render();
        Assert.DoesNotContain(doc.Warnings, warning => warning.Kind == LayoutWarningKind.NoHyphenation);
        // Hyphenate = false holds for them too.
        var whole = new Paragraph("so ").AddText("talomitalomi", In("qab")).AddText(" so so");
        whole.Hyphenate = false;
        Assert.Equal("so|talomitalomi|so so", Lines(Divided(whole, "so talomitalo", ("qab", "1mi"))));
    }

    [Fact]
    public static void AWordInTwoLanguagesIsDividedByThatOfMostOfItsLetters()
    {
        Paragraph Text(string start, string rest) => new Paragraph("so ").AddText(start, In("qab")).AddText(rest);
        Assert.Equal("so talomita-|lomi", Lines(Divided(Text("ta", "lomitalomi"), "so talomitalo", ("qaa", "1lo"), ("qab", "1mi"))));
        Assert.Equal("so talo-|mitalomi", Lines(Divided(Text("talomitalo", "mi"), "so talomitalo", ("qaa", "1lo"), ("qab", "1mi"))));
    }

    [Fact]
    public static void AWordOfOneLetterIsKeptByTheLanguageOfTheWords()
    {
        Paragraph Text(string? words) => new Paragraph("Praca ").AddText("w domu", new TextStyle { Language = words });
        Document On(Paragraph p, string language) { var doc = Made(p, Wide("Praca w"), language); doc.KeepOneLetterWordsWithNext = true; return doc; }
        Assert.Equal("Praca w|domu", Lines(On(Text(null), "en-GB")));
        Assert.Equal("Praca|w domu", Lines(On(Text("pl"), "en-GB")));
        Assert.Equal("Praca|w domu", Lines(On(Text(null), "pl")));
        Assert.Equal("Praca w|domu", Lines(On(Text("en-GB"), "pl")));

        Assert.Contains("w\\u160?domu", On(Text("pl"), "en-GB").ToRtf());
        Assert.Contains("w domu", On(Text("en-GB"), "pl").ToRtf());
        Assert.Contains("w domu", On(Text(null), "en-GB").ToRtf());
    }

    // ---- RTF and Markdown ----

    [Fact]
    public static void AnRtfFileNamesTheLanguageOfTheWords()
    {
        Assert.Contains("\\lang1031 Treu", Made(new Paragraph("This ").AddText("Treu", In("de-DE"))).ToRtf());
        Assert.DoesNotContain("\\lang", Made(new Paragraph("This ").AddText("Treu")).ToRtf());
        // RTF has no number for it.
        Assert.DoesNotContain("\\lang", Made(new Paragraph("This ").AddText("Treu", In("qaa"))).ToRtf());
    }

    private static Document OfMarkdown(string text)
    {
        var doc = new Document { Language = "en-GB" };
        doc.AddSection().AddMarkdown(text);
        return doc;
    }

    [Theory]
    [InlineData("This is <span lang=\"de\">Treu und **Glauben**</span>.", "P(Span:de)")]
    [InlineData("This is <SPAN class=x lang='de'>Treu</SPAN>.", "P(Span:de)")]
    [InlineData("This is <span lang=de>Treu <span lang=\"fr\">foi</span> Treu</span> good.", "P(Span:de Span:fr Span:de)")]
    [InlineData("<span lang=\"de\">[Treu](https://example.com)</span> good", "P(Link(Span:de))")]
    [InlineData("**This is <span lang=\"de\">Treu</span>** good", "P(Span:de)")]
    public static void MarkdownSaysItWithASpan(string text, string tags)
    {
        var doc = OfMarkdown(text);
        Assert.Equal(tags, Tags(doc));
        Assert.Empty(doc.Warnings);
        Assert.DoesNotContain(Texts(doc), run => run.Value.Contains('<'));
    }

    [Theory]
    [InlineData("a <span>b</span> c", 2)]
    [InlineData("a <span lang=\"no language\">b</span> c", 2)]
    [InlineData("a <span lang>b</span> c", 2)]
    [InlineData("a <span title=\"lang=de\">b</span> c", 2)]
    [InlineData("a <b lang=\"de\">b</b> c", 2)]
    [InlineData("a b</span> c", 1)]
    [InlineData("a <span lang=\"de\"><span class=\"x\">b</span></span> c", 2)]
    public static void OtherTagsAreLeftOutAsBefore(string text, int leftOut)
    {
        var doc = OfMarkdown(text);
        string tags = Tags(doc);
        Assert.Equal(text.Contains("lang=\"de\"><span") ? "P(Span:de)" : "P", tags);
        var warning = Assert.Single(doc.Warnings);
        Assert.Equal(LayoutWarningKind.MarkdownLeftOut, warning.Kind);
        if (leftOut > 1) Assert.Contains($"{leftOut}", warning.Message);
    }

    [Fact]
    public static void ASpanEndsWithItsParagraph() => Assert.Equal("P(Span:de) P", Tags(OfMarkdown("a <span lang=\"de\">b\n\nc")));

    [Fact]
    public static void RandomTextsKeepAllTheirWordsAndTheirLanguages()
    {
        var random = new Random(278);
        string?[] languages = [null, "qaa", "qab", "pl", "en-GB"];
        string[] parts = ["talomi", "talomitalomi", "w", " ", " ", " ", "?", "-", "\u00AD", "a", "12"];
        for (int n = 0; n < 1500; n++)
        {
            var p = new Paragraph("");
            string all = "";
            for (int k = random.Next(1, 8); k > 0; k--)
            {
                string text = string.Concat(Enumerable.Range(0, random.Next(1, 6)).Select(_ => parts[random.Next(parts.Length)]));
                all += text;
                p.AddText(text, new TextStyle { Language = languages[random.Next(languages.Length)], Bold = random.Next(4) == 0 ? true : null });
            }
            var doc = Made(p, random.Next(20, 200), "qaa");
            doc.KeepOneLetterWordsWithNext = true;
            doc.Hyphenation.Add(new HyphenationPatterns("qaa", "1lo"));
            doc.Hyphenation.Add(new HyphenationPatterns("qab", "1mi"));
            static string Bare(string s) => s.Replace(" ", "").Replace("\u00AD", "").Replace("-", "");
            Assert.Equal(Bare(all), Bare(string.Concat(Texts(doc).Select(run => run.ActualText ?? run.Value))));
        }
    }
}
