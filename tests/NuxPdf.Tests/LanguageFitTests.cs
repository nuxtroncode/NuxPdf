using System.Diagnostics;
using System.Globalization;
using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>
/// A notice where the language of a document is not that of its letters, and where a chart cannot write numbers the way of that language (NUXPDF-284): and none for names,
/// quotations, a second language or numbers of articles.
/// </summary>
public static class LanguageFitTests
{
    // 120 letters, and some more.
    private const string Russian = "Настоящий договор заключён между продавцом и покупателем о поставке товара в сроки и на условиях, указанных ниже, и вступает в силу со дня подписания обеими сторонами.",
        English = "This contract between the seller and the buyer is about the delivery of goods at the dates and on the terms below, and it is in force from the day on which both have signed it.",
        Greek = "Η παρούσα σύμβαση μεταξύ του πωλητή και του αγοραστή αφορά την παράδοση των αγαθών στις ημερομηνίες και με τους όρους που αναφέρονται παρακάτω και ισχύει από την υπογραφή.",
        Japanese = "本契約は売主と買主との間で、下記の期日および条件による商品の引き渡しについて締結され、両当事者が署名した日から効力を生じるものとする。支払いは納品から三十日以内に行うものとし、遅れた場合は売主に通知しなければならない。以上のとおり合意する。";

    private static List<LayoutWarning> Told(string? language, Action<Section> fill)
    {
        var doc = new Document { Font = PdfFontFamily.Arimo };
        if (language != "") doc.Language = language;
        fill(doc.AddSection());
        doc.Render();
        return [.. doc.Warnings.Where(warning => warning.Kind == LayoutWarningKind.LanguageMismatch)];
    }

    [Theory]
    [InlineData("", Russian, "Cyrillic letters", "ru")]
    [InlineData("en-US", Russian, "Cyrillic letters", "ru")]
    [InlineData("de_DE.UTF-8", Greek, "Greek letters", "el")]
    [InlineData("fr", Japanese, "Chinese or Japanese characters", "zh")]
    [InlineData("ru-RU", English, "Latin letters", "en")]
    [InlineData("ja", Russian, "Cyrillic letters", "ru")]
    [InlineData("zh-Hant-TW", English, "Latin letters", "en")]
    public static void ATextInTheLettersOfAnotherAlphabetIsTold(string language, string text, string letters, string example)
    {
        var told = Assert.Single(Told(language, section => section.AddParagraph(text)));
        Equal((1, null), (told.PageNumber, told.Source));
        Assert.Contains($"Most of the text is in {letters}, but the language of the document is \"{(language.Length == 0 ? "en-US" : language)}\".", told.Message);
        Assert.Contains($"such as \"{example}\"", told.Message);
    }

    [Theory]
    [InlineData("ru", Russian)]
    [InlineData("ja-JP", Japanese)]
    [InlineData("zh-Hans", Japanese)]
    [InlineData("ko", Japanese)]                 // Chinese characters are Korean too
    [InlineData("vi", "Tiếng Việt có nhiều dấu, và mỗi chữ cái đều thuộc bảng chữ cái La-tinh, nên không có thông báo nào được đưa ra cho một văn bản như thế này, dù nó dài đến đâu.")]
    [InlineData("sr", Russian)]                  // written in both alphabets
    [InlineData("sr", English)]
    [InlineData("ru-Latn", English)]             // the script is said on purpose
    [InlineData("sr-Latn", Russian)]
    [InlineData("kk-KZ", English)]
    [InlineData("xx", Russian)]                  // not known
    [InlineData(null, Russian)]                  // none is said
    [InlineData("de", English)]                  // the same alphabet: not found out
    public static void ALanguageThatFitsOrCannotBeJudgedIsNoReason(string? language, string text) => Assert.Empty(Told(language, section => section.AddParagraph(text)));

    [Fact]
    public static void NamesQuotationsAndASecondLanguageAreNoReason()
    {
        // Few letters say nothing: a list of names, an address.
        Assert.Empty(Told("", section => section.AddParagraph("Иван Петрович Соколов, улица Ленина, 24, Екатеринбург")));
        Assert.Empty(Told("", section => { for (int i = 0; i < 9; i++) section.AddParagraph("No. 12: 田中太郎 様"); }));
        // A quotation, and the same text in two languages, also where the Russian one is longer.
        Assert.Empty(Told("", section => { section.AddParagraph(English); section.AddParagraph(Russian); }));
        Assert.Empty(Told("", section => { section.AddParagraph(English); section.AddParagraph(Russian); section.AddParagraph(Russian); }));
        // Russian text with English names in it and long numbers of articles.
        Assert.Empty(Told("ru", section => { section.AddParagraph("Счёт на оплату"); for (int i = 0; i < 20; i++) section.AddParagraph("ABC-1234-XYZ-LONG"); }));
        // Text that says itself what it is.
        Assert.Empty(Told("", section => section.AddParagraph(Russian).Language = "ru"));
        var its = new TextStyle { Language = "ru" };
        Assert.Empty(Told("", section => section.AddParagraph(English[..20]).AddText(Russian, its)));
        Assert.Empty(Told("", section => section.AddParagraph(Russian).TextStyle.Language = "ru"));
        Assert.Empty(Told("", section => section.AddTable().AddRow(Russian).TextStyle = its));
        Assert.Empty(Told("", section => { var table = section.AddTable(); table.TextStyle = its; table.AddRow(Russian); }));
        Assert.Empty(Told("", section => section.AddTable().AddRow(Russian).Cells[0].TextStyle = its));
        Assert.Empty(Told("", section => { var frame = section.AddTextFrame(72, 72, 300); frame.TextStyle = its; frame.Content.AddParagraph(Russian); }));
        // Some words with a language say nothing of the rest.
        Equal(1, Told("", section => section.AddParagraph(Russian).AddText("Treu", new TextStyle { Language = "de" })).Count);
        var doc = new Document();
        doc.Styles.Normal.Language = "ru";
        doc.AddSection().AddParagraph(Russian);
        doc.Render();
        Assert.Empty(doc.Warnings);
        // Code is in no language.
        Assert.Empty(Told("ru", section => section.AddMarkdown("Это\n\n```\n" + English + "\n```")));
    }

    /// <summary>
    /// Data in another alphabet than the text: companies and their addresses in a Russian report, parts in a Japanese list, descriptions in Japanese in an English
    /// invoice. That is no text in another language, in a table or beneath one another, however much of it there is.
    /// </summary>
    [Fact]
    public static void NamesAddressesAndPartsAreNoReasonHoweverMany()
    {
        Assert.Empty(Told("ru", section =>
        {
            section.AddHeading("Список клиентов");
            var table = section.AddTable();
            table.AddHeaderRow("Имя", "Адрес");
            for (int i = 0; i < 150; i++) table.AddRow($"Customer Company {i} Ltd.", $"contact{i}@example.com");
        }));
        Assert.Empty(Told("ja", section => { for (int i = 0; i < 60; i++) section.AddTable().AddRow("Hex bolt, stainless. With nut.", $"HXB-{i}"); }));
        Assert.Empty(Told("", section => { section.AddParagraph("Invoice"); for (int i = 0; i < 9; i++) section.AddTable().AddRow($"{i}", Japanese); }));
        // Beneath one another as paragraphs: names have capitals, parts are no sentences, and an address of the web ends none.
        Assert.Empty(Told("ru", section => { for (int i = 0; i < 50; i++) section.AddParagraph($"Harbour Trading Company Ltd. Mr. Peter Miller, {i} Long Street, Springfield."); }));
        Assert.Empty(Told("ja", section => { for (int i = 0; i < 50; i++) section.AddParagraph($"hex bolt of stainless steel with nut and washer, https://parts.example.com/list.html?n={i}"); }));
        // A letter with such a table still is a letter, and the letters of the language in a table count for it.
        Equal(1, Told("", section => { section.AddParagraph(Russian); section.AddTable().AddRow("Hex bolt", "M8"); }).Count);
        Assert.Empty(Told("", section => { section.AddParagraph(Russian); section.AddTable().AddRow(English); }));
    }

    /// <summary>A whole letter: its greeting and its lines are short, its sentences tell.</summary>
    [Theory]
    [InlineData("", "Уважаемая госпожа Соколова!", "Благодарим вас за заказ от третьего мая. Мы отправим товар в понедельник, и вы получите его до конца недели. Счёт приложен к этому письму.", "С уважением,")]
    [InlineData("ru", "Dear Ms Winter,", "Thank you for your order of the third of May. We will send the goods on Monday, and you will have them before the end of the week. The invoice is enclosed with this letter.", "Yours sincerely,")]
    public static void AWholeLetterTells(string language, string greeting, string body, string end) =>
        Equal(1, Told(language, section => { section.AddParagraph(greeting); section.AddParagraph(body); section.AddParagraph(end); }).Count);

    [Fact]
    public static void ThaiHasNoMarkAtTheEndOfASentence() =>
        Equal(1, Told("", section => section.AddParagraph(string.Concat(Enumerable.Repeat("สัญญานี้ทำขึ้นระหว่างผู้ขายและผู้ซื้อเกี่ยวกับการส่งมอบสินค้า", 3)))).Count);

    /// <summary>Every place of a document that has running text is counted, once each.</summary>
    [Fact]
    public static void TheTextOfEveryPartCounts()
    {
        string half = Russian[..(Russian.Length / 2)] + ".";
        (string Name, Action<Section> Put)[] places =
        [
            ("header and footer", section => { section.Header.AddParagraph(half); section.Footer.AddParagraph(half); }),
            ("frame", section => { var frame = section.AddTextFrame(72, 72, 300); frame.Content.AddParagraph(half); frame.Content.AddParagraph(half); }),
            ("boxes", section => { var side = section.AddSideBySide(); side.AddBox().AddParagraph(half); side.AddBox().AddParagraph(half); }),
            ("footnote", section => section.AddParagraph("1").AddFootnote(Russian)),
            ("kept together", section => { var kept = section.AddKeepTogether(); kept.AddParagraph(half); kept.AddParagraph(half); }),
            ("columns", section => { var columns = section.AddColumns(2); columns.AddParagraph(half); columns.AddParagraph(half); }),
        ];
        foreach (var (name, put) in places) Equal(1, Told("", put).Count, name + ":");
        Equal(0, Told("", section => section.AddParagraph(half)).Count, "half of it alone:");
    }

    [Fact]
    public static void HalfOfASurrogatePairAndCharactersBeyondTheFirstPlaneAreCountedOrPassedOver()
    {
        var letters = new long[24];
        LanguageFit.Count("a\uD800b\uDC00 \U00020000\U00030000\uD840", letters);
        Equal("2 0 0 2", string.Join(' ', letters.Take(4)));
    }

    // ---- charts without the data of languages ----

    private const string InChild = "NUXPDF_TEST_WITHOUT_CULTURES";

    private static Document WithCharts(string language)
    {
        var doc = new Document { Language = language };
        var section = doc.AddSection();
        section.AddBarChart(null, new[] { ("a", 1), ("b", 3) }, d => d.Item1, d => d.Item2);
        section.AddBarChart(null, new[] { ("a", 1234.5), ("b", 3) }, d => d.Item1, d => d.Item2);
        section.AddLineChart(null, new[] { (new DateTime(2027, 1, 1), 1), (new DateTime(2027, 2, 1), 2) }, d => d.Item1, d => d.Item2);
        return doc;
    }

    /// <summary>In a program that runs without the data of languages the first chart that needs them tells; where there is data, none does.</summary>
    [Fact]
    public static async Task AChartThatCannotWriteNumbersTheWayOfTheLanguageTells()
    {
        bool child = Environment.GetEnvironmentVariable(InChild) == "1";
        Equal(child, LanguageFit.NoCultures, "without the data of languages:");
        foreach (var (language, told) in new[] { ("de-DE", child ? 1 : 0), ("en-GB", 0) })
        {
            var doc = WithCharts(language);
            doc.Render();
            Equal(told, doc.Warnings.Count, language + ":");
            if (told == 0) continue;
            Equal(LayoutWarningKind.LanguageMismatch, doc.Warnings[0].Kind);
            True(ReferenceEquals(doc.Sections[0].Blocks[1], doc.Warnings[0].Source), "the first with a number that is written differently");
            Assert.Contains("not in that of the document (\"de-DE\"): this program runs without the data .NET has about languages (InvariantGlobalization)", doc.Warnings[0].Message);
            foreach (var chart in doc.Sections[0].Blocks.OfType<Chart>()) chart.Culture = CultureInfo.InvariantCulture;
            doc.Render();
            Assert.Empty(doc.Warnings);
        }
        if (child) return;

        string assembly = typeof(LanguageFitTests).Assembly.Location, host = Environment.ProcessPath!;
        var start = new ProcessStartInfo(host) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        if (Path.GetFileNameWithoutExtension(host).Equals("dotnet", StringComparison.OrdinalIgnoreCase)) { start.ArgumentList.Add("exec"); start.ArgumentList.Add(assembly); }
        foreach (string argument in new[] { "-method", $"{nameof(LanguageFitTests)}.{nameof(AChartThatCannotWriteNumbersTheWayOfTheLanguageTells)}", "-noLogo", "-noColor" }) start.ArgumentList.Add(argument);
        start.Environment[InChild] = "1";
        start.Environment["DOTNET_SYSTEM_GLOBALIZATION_INVARIANT"] = "1";
        using var other = Process.Start(start)!;
        var output = other.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        var errors = other.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        if (!other.WaitForExit(TimeSpan.FromMinutes(4))) { other.Kill(entireProcessTree: true); throw new TooSlowException("the other process did not end in 4 minutes"); }
        string said = await output + await errors;
        True(other.ExitCode == 0 && said.Contains("Total: 1,", StringComparison.Ordinal) && said.Contains("Failed: 0", StringComparison.Ordinal), "the other process ran the test, and it passed: " + said);
    }
}
