using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>NUXPDF-260. Text with Hebrew that NuxPdf wrote comes back in the order in which it is read, from a file with tags and from one without.</summary>
public static class ReadRightToLeftTests
{
    private static PdfPageText Back(string text, string language, bool tagged, Action<Document>? change = null)
    {
        var doc = new Document { Title = "Test", Language = language, Tagged = tagged };
        change?.Invoke(doc);
        doc.AddSection().AddParagraph(text);
        return PdfDocument.Open(doc.Render().ToArray()).Pages[0].ReadText();
    }

    [Theory]
    [InlineData("Order הזמנה 55 (דחוף) ready")]
    [InlineData("המחיר הוא 1,250.50 ₪ בלבד.")]
    [InlineData("טלפון: 03-1234567, נא להתקשר")]
    [InlineData("20% הנחה (עד 31/12)")]
    [InlineData("-5% או +3 ₪?")]
    [InlineData("שלום \"עולם\" [א] <ב> {ג} «ד»")]
    [InlineData("רחוב הרצל 12/3, תל אביב 61000")]
    [InlineData("מס' 7: a.b@c.com")]
    [InlineData("חברת ABC Ltd. בע\"מ, 2026")]
    [InlineData("The word שלום means peace.")]
    [InlineData("בְּרֵאשִׁית בָּרָא אֱלֹהִים")]
    [InlineData("שָׁלוֹם, 5 (חֲמִשָּׁה) ok")]
    public static void WhatNuxPdfWroteIsReadInItsOrder(string text)
    {
        foreach (string language in new[] { "he-IL", "en-GB" })
            foreach (bool tagged in new[] { true, false })
            {
                var read = Back(text, language, tagged);
                // The letters with their points as Unicode puts them together.
                string expected = text.Normalize();
                True(read.Lines.Count == 1 && read.Text == expected, $"{language}, tagged {tagged}: '{read.Text}' and not '{expected}'");
                Equal(1, read.Find(text).Count);
                // Each word stands where it is seen, and the first word of a text from the right begins at the right.
                True(read.Lines[0].Words.All(word => word.Area.Width > 1 && word.Area.X >= 70 && word.Area.Right <= 525), "Places");
            }
    }

    /// <summary>The words between Latin words and numbers have no line of their own: the tags have a piece for each.</summary>
    [Fact]
    public static void AMixedLineOfATaggedFileIsOneLine()
    {
        foreach (string text in new[] { "הזמנה 123 abc מאושרת", "1,250.50 20% Order (Ltd.) צ'ק \"7%\"!", "5 03-1234567 C# (שלום) 7%" })
            foreach (string language in new[] { "he-IL", "en-GB" }) Equal(text, Back(text, language, true).Text);
    }

    /// <summary>Without tags the page looks the same for "123 abc" and "abc 123" in Hebrew. All words are there, on one line, and Find has each.</summary>
    [Fact]
    public static void WhatLooksTheSameComesInOneOfItsOrders()
    {
        var read = Back("הזמנה 123 abc מאושרת", "he-IL", false);
        Assert.Contains(read.Text, new[] { "הזמנה 123 abc מאושרת", "הזמנה abc 123 מאושרת" });
    }

    [Fact]
    public static void ThePlaceOfAFoundWordIsWhereItStands()
    {
        var read = Back("הזמנה 55 (דחוף)", "he-IL", false);
        PdfRect order = read.Find("הזמנה").Single().Areas.Single(), number = read.Find("55").Single().Areas.Single(), urgent = read.Find("(דחוף)").Single().Areas.Single(), bracket = read.Find("(").Single().Areas.Single();
        True(order.X > number.Right && number.X > urgent.Right, "From right to left");
        // The bracket that opens is the one at the right.
        Near(urgent.Right, bracket.Right, "The bracket:");
        True(bracket.Width < 6, "One letter");
    }

    [Fact]
    public static void ATableOfNumbersInHebrewIsReadFromTheRight()
    {
        foreach (bool tagged in new[] { true, false })
        {
            var doc = new Document { Title = "Test", Language = "he-IL", Tagged = tagged };
            var table = doc.AddSection().AddTable();
            for (int i = 0; i < 3; i++) table.AddColumn();
            table.AddHeaderRow("שם", "מחיר", "כמות");
            table.AddRow("10", "20", "30");
            // Which way Latin words alone run, only the tags know.
            if (tagged) table.AddRow("Bell", "₪7", "Red one");
            Equal("שם מחיר כמות\n10 20 30" + (tagged ? "\nBell ₪7 Red one" : ""), PdfDocument.Open(doc.Render().ToArray()).Pages[0].ReadText().Text);
        }
    }

    /// <summary>Numbers with a space between them can be one number, so only the cells of a table are taken from the right, and what the file marks as written so.</summary>
    [Fact]
    public static void ALineOfNumbersIsTurnedOnlyWhereSomethingSaysSo()
    {
        foreach (bool tagged in new[] { true, false })
            foreach (string text in new[] { "12 34 56", "03 123 4567", "(5) 10%" }) Equal(text, Back(text, "he-IL", tagged).Text);
        PdfPageText Other(string content) => PdfDocument.Open(ReadTextOfOtherFilesTests.File($"BT /F 12 Tf 72 700 Td {content} ET", catalog: "/Lang (he)")).Pages[0].ReadText();
        Equal("12 34 56", Other("(12 34 56) Tj").Text);
        Equal("12 34 56", Other("(12) Tj 20 0 Td (34) Tj 20 0 Td (56) Tj").Text);
        Equal("56 34 12", Other("/ReversedChars BMC (12 34 56) Tj EMC").Text);
        Equal("12 34", Other("/ReversedChars <<>> BDC EMC (12 34) Tj").Text);
        Equal("56 34 12", Other("/ReversedChars <<>> BDC (12 34 56) Tj EMC").Text);
        // A letter among them is no row of numbers alone.
        Equal("12 34 a", Other("(12) Tj 100 0 Td (34) Tj 100 0 Td (a) Tj").Text);
        Equal("56 34 12", Other("(12) Tj 100 0 Td (34) Tj 100 0 Td (56) Tj").Text);
        // What follows the mark is not in it.
        Equal("12 34", Other("/ReversedChars BMC EMC (12 34) Tj").Text);
    }

    /// <summary>The number of a note stands at the right of a number also in Hebrew, and was read before it: 10% with note 1 as 110%.</summary>
    [Theory]
    [InlineData("100, סכום 10%")]
    [InlineData("סכום 42.50")]
    [InlineData("סכום 42.50 שקל")]
    [InlineData("סכום 2026.")]
    [InlineData("סכום 42.50₪")]
    [InlineData("10% הנחה")]
    [InlineData("42.50")]
    [InlineData("סכום (5)")]
    [InlineData("סכום")]
    public static void TheNumberOfANoteFollowsItsNumber(string text)
    {
        foreach (string language in new[] { "he", "en-GB" })
            foreach (bool tagged in new[] { true, false })
            {
                var doc = new Document { Title = "Bill", Language = language, Tagged = tagged };
                doc.AddSection().AddParagraph(text).AddFootnote("הערה").AddText(" סוף").AddFootnote("הערה");
                string first = RoundTrip(doc.Render()).Pages[0].ReadText().Lines[0].Text;
                Equal(text + " 1 סוף 2", first, $"{language}, tagged {tagged}");
            }
    }

    /// <summary>With tags, each cell and what stands behind the sign of a list is a text of its own, with the mark at its end where it was written, whatever the language of the document.</summary>
    [Theory]
    [InlineData("שלום עולם!")]
    [InlineData("כמה?")]
    [InlineData("מחיר:")]
    [InlineData("סכום 10%.")]
    [InlineData("(שלום)")]
    [InlineData("5 (חמישה)")]
    [InlineData("שלום ABC.")]
    public static void HebrewBesideOtherTextOfATaggedFileKeepsItsMarks(string text)
    {
        foreach (string language in new[] { "en-GB", "he" })
        {
            void Same(string expected, Action<Section> add)
            {
                var doc = new Document { Title = "Test", Language = language };
                add(doc.AddSection());
                var read = RoundTrip(doc.Render()).Pages[0].ReadText();
                Equal(expected, read.Text, language);
                Equal(1, read.Find(text).Count, $"{language}: {expected}");
            }
            Same("• " + text, to => to.AddBullet(text));
            Same("1. " + text, to => to.AddNumbered(1, text));
            foreach (string other in new[] { "Peace", "Peace and quiet at home", "No. 5!", "12", "42.50 2026" })
            {
                Same($"{text} {other}", to => to.AddTable().AddRow(text, other));
                Same($"{other} {text} {other}", to => to.AddTable().AddRow(other, text, other));
            }
            Same($"{text} שלום?", to => to.AddTable().AddRow(text, "שלום?"));
        }
    }

    /// <summary>Hebrew is drawn in pieces. The space between two of them is not the one between two columns, which other text on the page has.</summary>
    [Theory]
    [InlineData("הזמנה מחיר שולחן כיסא תודה רבה שלום עולם לקוח חשבון")]
    [InlineData("הַזְמָנָה מְחִיר שֻׁלְחָן כִּסֵּא תּוֹדָה רַבָּה שָׁלוֹם עוֹלָם")]
    public static void ALineOverTheWholePageStaysWholeBeneathColumns(string words)
    {
        string[] all = words.Split(' ');
        var random = new Random(260);
        string Some(int count) => string.Join(' ', Enumerable.Range(0, count).Select(_ => all[random.Next(all.Length)]));
        foreach (bool columns in new[] { true, false })
            foreach (int bold in new[] { 1, 2, 100 })
            {
                var doc = new Document { Title = "Test", Language = "he", Tagged = false };
                var section = doc.AddSection();
                string left = Some(columns ? 60 : 25), right = Some(25), whole = Some(20);
                if (columns) section.AddColumns(2).AddParagraph(left);
                else
                {
                    var boxes = section.AddSideBySide();
                    boxes.AddBox().AddParagraph(left);
                    boxes.AddBox().AddParagraph(right);
                }
                var paragraph = section.AddParagraph("");
                foreach (var (word, i) in whole.Split(' ').Select((word, i) => (word, i)))
                {
                    if (i > 0) paragraph.AddText(" ");
                    if (i % bold == bold - 1) paragraph.AddBold(word); else paragraph.AddText(word);
                }
                string text = RoundTrip(doc.Render()).Pages[0].ReadText().Text.Replace('\n', ' ');
                True(text.EndsWith(whole.Normalize(), StringComparison.Ordinal), $"columns {columns}, bold {bold}: {whole} in {text}");
            }
    }

    /// <summary>Without tags, the right one of two columns is read first where the document or its text is in Hebrew and the file has it first. A document in another language has the first column at the left, and a few words in Hebrew change nothing.</summary>
    [Theory]
    [InlineData(1, "he")]
    [InlineData(1, "en-GB")]
    [InlineData(1, null)]
    [InlineData(8, "he")]
    [InlineData(8, "en-GB")]
    [InlineData(8, null)]
    [InlineData(0, "he")]
    [InlineData(0, "en-GB")]
    public static void TheFirstColumnIsReadFirst(int oneInHebrewOf, string? language)
    {
        string[] hebrew = "הזמנה מחיר שולחן כיסא תודה רבה שלום עולם לקוח חשבון".Split(' '), latin = "order price table chair thank much peace world client bill".Split(' ');
        for (int seed = 0; seed < 12; seed++)
        {
            var random = new Random(seed);
            string Some(int count) => string.Join(' ', Enumerable.Range(0, count).Select(_ => (oneInHebrewOf > 0 && random.Next(oneInHebrewOf) == 0 ? hebrew : latin)[random.Next(10)]));
            string heading = Some(40), first = Some(45), second = Some(45);
            var doc = new Document { Title = "Test", Tagged = false };
            if (language is not null) doc.Language = language;
            var section = doc.AddSection();
            section.AddParagraph(heading);
            if (seed % 2 == 0) section.AddColumns(2).AddParagraph($"{first} {second}");
            else
            {
                var boxes = section.AddSideBySide();
                boxes.AddBox().AddParagraph(first);
                boxes.AddBox().AddParagraph(second);
            }
            string[] read = RoundTrip(doc.Render()).Pages[0].ReadText().Lines.Select(line => line.Text).ToArray();
            // Within a line, words of two scripts take turns. So each line has to have the words that come next, in any order.
            var left = new Queue<string>($"{heading} {first} {second}".Split(' '));
            foreach (string line in read)
            {
                string[] words = line.Split(' ');
                Equal(string.Join(' ', Enumerable.Range(0, Math.Min(words.Length, left.Count)).Select(_ => left.Dequeue()).Order(StringComparer.Ordinal)), string.Join(' ', words.Order(StringComparer.Ordinal)), $"seed {seed}:");
            }
            Equal(0, left.Count);
        }
    }

    /// <summary>A file that has the left column first is read so, also in Hebrew.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public static void ColumnsInHebrewAreReadInTheOrderOfTheFile(bool rightFirst)
    {
        var pdf = new PdfDocument { Language = "he" };
        var page = pdf.AddPage();
        var font = new PdfFont(PdfFontFamily.Arimo.Regular, 11);
        foreach (bool right in new[] { rightFirst, !rightFirst })
            for (int i = 0; i < 5; i++) page.Graphics.DrawString(right ? "שלום עולם תודה רבה לקוח" : "הזמנה מחיר שולחן כיסא חשבון", font, PdfColor.Black, right ? 330 : 60, 80 + 15 * i);
        string text = PdfDocument.Open(pdf.ToArray()).Pages[0].ReadText().Text;
        Equal(rightFirst, text.StartsWith("שלום", StringComparison.Ordinal), text);
        Equal(1, Enumerable.Range(1, 9).Count(i => text.Split('\n')[i] != text.Split('\n')[i - 1]), "one column after the other:");
    }

    /// <summary>A justified line beneath columns has wide spaces, and one of them can be beneath the gap of the columns. It stays whole where its style changes too.</summary>
    [Theory]
    [InlineData(9, 5)]
    [InlineData(13, 3)]
    [InlineData(18, 2)]
    [InlineData(25, 3)]
    public static void AJustifiedLineBeneathColumnsStaysWhole(int seed, int bold)
    {
        string[] all = "הזמנתיכם מחיריהם שולחנות כיסאותיה תודותינו רבותיהם שלומותינו עולמותיהם לקוחותינו חשבונותיכם".Split(' ');
        var random = new Random(seed);
        string Some(int count) => string.Join(' ', Enumerable.Range(0, count).Select(_ => all[random.Next(all.Length)]));
        var doc = new Document { Title = "Test", Language = "he", Tagged = false, PageSetup = new PageSetup { Size = new PageSize(435, 842), Margins = new Margins(40) } };
        var section = doc.AddSection();
        string columns = Some(60), whole = Some(20);
        section.AddColumns(2).AddParagraph(columns);
        var paragraph = section.AddParagraph("");
        paragraph.Alignment = TextAlignment.Justify;
        foreach (var (word, i) in whole.Split(' ').Select((word, i) => (word, i)))
        {
            if (i > 0) paragraph.AddText(" ");
            if (i % bold == bold - 1) paragraph.AddBold(word); else paragraph.AddText(word);
        }
        Equal($"{columns} {whole}", RoundTrip(doc.Render()).Pages[0].ReadText().Text.Replace('\n', ' '));
    }

    /// <summary>Merged files that are all in one language stay in it, with tags or without, and a row of numbers is read as before.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public static void MergedFilesKeepTheirLanguage(bool tagged)
    {
        PdfDocument One(string? language)
        {
            var doc = new Document { Title = "Test", Tagged = tagged };
            if (language is not null) doc.Language = language;
            var table = doc.AddSection().AddTable();
            table.AddHeaderRow("שם", "מחיר", "כמות");
            table.AddRow("10", "20", "30");
            return RoundTrip(doc.Render());
        }
        var merged = RoundTrip(PdfDocument.Merge(One("he"), One("he")));
        Equal("he", merged.Language);
        Equal("שם מחיר כמות\n10 20 30", merged.Pages[1].ReadText().Text);
        Equal(null, PdfDocument.Merge(One("he"), One("en-GB")).Language);
        Equal(null, PdfDocument.Merge().Language);
    }

    /// <summary>Quotation marks stay where they were written in a list and a cell of a document in another language, with tags and without.</summary>
    [Theory]
    [InlineData("שלום \"עולם\"")]
    [InlineData("\"שלום\" עולם")]
    [InlineData("שלום “עולם”")]
    [InlineData("שלום „עולם”.")]
    [InlineData("שלום עולם 'טוב'")]
    [InlineData("רח' הרצל")]
    [InlineData("מס' 5")]
    [InlineData("צה\"ל בא")]
    public static void QuotationMarksOfAHebrewItemStayWithTheirWords(string text)
    {
        var doc = new Document { Title = "Test", Language = "en-GB" };
        var section = doc.AddSection();
        section.AddBullet(text);
        section.AddNumbered(10, text);
        section.AddTable().AddRow("Peace", text);
        Equal($"• {text}\n10. {text}\nPeace {text}", RoundTrip(doc.Render()).Pages[0].ReadText().Text);
    }

    /// <summary>In a row of a table too, where those of two cells would go in pairs across the cells.</summary>
    [Theory]
    [InlineData("שלום \"עולם\"", "k136v", "\"הזמנה\" חשבון")]
    [InlineData("שלום \"עולם\"", "12", "\"הזמנה\" חשבון")]
    [InlineData("\"הזמנה\" חשבון", "12", "שלום \"עולם\"")]
    public static void QuotationMarksOfTwoHebrewCellsStayWithTheirWords(string first, string second, string third)
    {
        foreach (string language in new[] { "en-GB", "he" })
        {
            var doc = new Document { Title = "Test", Language = language };
            doc.AddSection().AddTable().AddRow(first, second, third);
            Equal($"{first} {second} {third}", RoundTrip(doc.Render()).Pages[0].ReadText().Text, language);
        }
    }

    /// <summary>Without tags too, the sign or number of a Hebrew item that stands at its left comes first.</summary>
    [Theory]
    [InlineData("שלום עולם")]
    [InlineData("שלום עולם!")]
    [InlineData("\"שלום\" עולם")]
    [InlineData("מחיר: 5")]
    [InlineData("5 (חמישה)")]
    [InlineData("שלום ABC")]
    public static void TheSignOfAListWithoutTagsComesFirst(string text)
    {
        var doc = new Document { Title = "Test", Language = "en-GB", Tagged = false };
        var section = doc.AddSection();
        section.AddBullet(text);
        section.AddNumbered(1, text);
        section.AddNumbered(10, text).AddFootnote("הערה");
        section.AddParagraph(text);
        string read = RoundTrip(doc.Render()).Pages[0].ReadText().Text;
        True(read.StartsWith($"• {text}\n1. {text}\n10. {text}", StringComparison.Ordinal) && read.Contains($"\n{text}\n", StringComparison.Ordinal), read);
        // Two in a line are cells, not the sign of a list and its text.
        var table = new Document { Title = "Test", Language = "en-GB", Tagged = false };
        table.AddSection().AddTable().AddRow("7.", "7.", "1,204", "לקוח");
        Equal("7. 7. 1,204 לקוח", RoundTrip(table.Render()).Pages[0].ReadText().Text);
        // In a document in Hebrew it stands at the right.
        doc.Language = "he";
        read = RoundTrip(doc.Render()).Pages[0].ReadText().Text;
        True(read.StartsWith($"• {text}\n1. {text}\n10. {text}", StringComparison.Ordinal), read);
    }

    /// <summary>Pages that are imported into a new document bring their language, for as long as all have the same and nobody sets one.</summary>
    [Fact]
    public static void ImportedPagesBringTheirLanguage()
    {
        foreach (bool tagged in new[] { true, false })
        {
            PdfDocument File(string? language)
            {
                var doc = new Document { Title = "Test", Tagged = tagged };
                if (language is not null) doc.Language = language;
                doc.AddSection().AddTable().AddRow("10", "20", "30");
                return RoundTrip(doc.Render());
            }
            PdfDocument hebrew = File("he"), english = File("en-GB"), none = File("he");
            none.Language = null;
            string? After(PdfDocument into, params PdfDocument[] from) { foreach (var one in from) into.ImportPages(one); return RoundTrip(into).Language; }
            var made = new PdfDocument();
            Equal("he", After(made, hebrew, hebrew));
            Equal("10 20 30", RoundTrip(made).Pages[0].ReadText().Text);
            Equal(null, After(new PdfDocument(), hebrew, english), "two languages:");
            Equal(null, After(new PdfDocument(), hebrew, english, english), "and the last one again:");
            Equal(null, After(new PdfDocument(), hebrew, none), "one without:");
            Equal(null, After(new PdfDocument(), none, hebrew), "the first without:");
            Equal("fr", After(new PdfDocument { Language = "fr" }, hebrew), "set before:");
            made = new PdfDocument();
            made.ImportPages(hebrew);
            made.Language = "fr";
            Equal("fr", After(made, english), "set after:");
            made = new PdfDocument();
            made.AddPage();
            Equal(null, After(made, hebrew), "with a page of its own:");
            Equal("en-GB", After(File("en-GB"), hebrew), "a file:");
            made = new PdfDocument();
            made.ImportPages(hebrew, 0, 0);
            Equal(null, made.Language, "no page:");
            Equal(null, PdfDocument.Merge(hebrew, english).Language, "merged:");
            Equal("he", PdfDocument.Merge(hebrew, hebrew).Language, "merged:");
        }
        // The language that a document starts with is one that nobody named.
        var unnamed = new Document { Title = "Test" };
        unnamed.AddSection().AddParagraph("Text");
        var target = new PdfDocument();
        target.ImportPages(unnamed.Render());
        Equal(null, target.Language);
    }

    /// <summary>A label and what stands at a tab behind it are one line, drawn from the left as one piece or as two, whatever the language and however wide the gap.</summary>
    [Theory]
    [InlineData("(abc) Tj 120 0 Td (def) Tj")]
    [InlineData("(abc) Tj ET EMC /ReversedChars BMC BT /F 12 Tf 170 700 Td (def) Tj")]
    public static void AWideGapInAHebrewLineIsNoColumn(string shown)
    {
        foreach (string language in new[] { "/Lang (he)", "/Lang (en-GB)", "" })
            Equal("והד גבא", TaggedHebrew($"/P <</MCID 0>> BDC /ReversedChars BMC BT /F 12 Tf 50 700 Td {shown} ET EMC EMC", language), language);
    }

    /// <summary>One raised letter of a file can stand for text with a space, and is then part of two words: the number of a note and what follows it.</summary>
    [Fact]
    public static void ARaisedLetterThatStandsForTwoWordsIsRead()
    {
        // # is "1 x", by the map of the font or by what the file says that it is.
        foreach (string raised in new[] { "(#) Tj", "/Span <</ActualText (1 x)>> BDC (#) Tj EMC", "/Span <</ActualText (1 x)>> BDC (1) Tj EMC" })
        {
            string text = TaggedHebrew($"/P <</MCID 0>> BDC BT /F 20 Tf 50 700 Td (abc 10) Tj /F 10 Tf 8 Ts {raised} ET EMC", "");
            foreach (string word in new[] { "גבא", "10", "1", "x" }) True(text.Split(' ').Contains(word), $"{word} in {text}");
        }
    }

    // A tagged page whose font has the letters a to j as those of Hebrew.
    private static string TaggedHebrew(string content, string language) => PdfDocument.Open(ReadTextOfOtherFilesTests.File(content, "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica /ToUnicode 6 0 R>>", page: "/StructParents 0",
        catalog: $"{language} /MarkInfo <</Marked true>> /StructTreeRoot 7 0 R", others:
        [
            ReadTextOfOtherFilesTests.Data("begincmap 1 begincodespacerange <00> <FF> endcodespacerange 3 beginbfrange <61> <6A> <05D0> <20> <22> <0020> <30> <39> <0030> endbfrange 1 beginbfchar <23> <003100200078> endbfchar endcmap"),
            "<</Type /StructTreeRoot /K [<</S /P /Pg 3 0 R /K 0>>]>>",
        ])).Pages[0].ReadText().Text;

    /// <summary>Words that are far apart in a justified line are no columns.</summary>
    [Fact]
    public static void AJustifiedLineWithWideSpacesIsOneLine()
    {
        var doc = new Document { Title = "Test", Language = "en-GB", PageSetup = new PageSetup { Size = new PageSize(200, 200), Margins = new Margins(40) } };
        doc.AddSection().AddParagraph("שלום עולם גינותיהםמלאותורדים").Alignment = TextAlignment.Justify;
        var lines = RoundTrip(doc.Render()).Pages[0].ReadText().Lines;
        Equal("שלום עולם", lines[0].Text);
        True(lines[0].Words[0].Area.X - lines[0].Words[1].Area.Right > 24, "the space is wide");
    }

    [Fact]
    public static void LongParagraphsComeBackWhole()
    {
        string text = string.Join(' ', Enumerable.Range(1, 60).Select(i => i % 7 == 0 ? $"({i}%)" : i % 5 == 0 ? "דחוף," : "הַזְמָנָה"));
        foreach (bool tagged in new[] { true, false }) Equal(text.Normalize(), Back(text, "he-IL", tagged).Text.Replace('\n', ' '));
    }

    /// <summary>Letters that are set apart are still one word, with points too, and stand where they did.</summary>
    [Theory]
    [InlineData("\u05D7\u05E9\u05D1\u05D5\u05E0\u05D9\u05EA")]
    [InlineData("\u05E9\u05DC\u05D5\u05DD \u05E2\u05D5\u05DC\u05DD")]
    [InlineData("\u05D4\u05B7\u05D6\u05BC\u05B0\u05DE\u05B8\u05E0\u05B8\u05D4")]
    public static void LettersSetApartAreOneWord(string text)
    {
        foreach (bool tagged in new[] { true, false })
            foreach (double spacing in new[] { 0.3, 1.5, 4 })
            {
                var doc = new Document { Title = "Test", Language = "he", FontSize = 12, Tagged = tagged };
                doc.AddSection().AddParagraph("").AddText(text, new TextStyle { LetterSpacing = spacing });
                var read = PdfDocument.Open(doc.Render().ToArray()).Pages[0].ReadText();
                Equal(text.Normalize(), read.Text, $"tagged {tagged}, {spacing} points:");
                Equal(1, read.Find(text).Count);
            }
    }
}
