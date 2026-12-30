using System.Text;
using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>NUXPDF-260. The text of files that NuxPdf made is read back whole, and each word lies where it was drawn.</summary>
public static class ReadTextTests
{
    private static PdfPageText Read(Document doc, int page = 0) => RoundTrip(doc.Render()).Pages[page].ReadText();

    private static PdfDocument Drawn(Action<PdfGraphics> draw, Action<PdfPage>? page = null)
    {
        var pdf = new PdfDocument();
        var one = pdf.AddPage(PageSize.A4);
        page?.Invoke(one);
        draw(one.Graphics);
        return RoundTrip(pdf);
    }

    private static readonly PdfFont Font = new(PdfFontFamily.Arimo.Regular, 12);

    [Fact]
    public static void EveryKindOfTextComesBackInTheOrderItIsRead()
    {
        var doc = new Document { Title = "Report" };
        var section = doc.AddSection();
        section.AddHeading("Report for March");
        section.AddParagraph("The first sentence is short. Größe, Łódź, Ελλάδα and Москва are in it.");
        var table = section.AddTable();
        table.AddColumn(120); table.AddColumn(80);
        table.AddHeaderRow("Item", "Total");
        table.AddRow("Two words", "1,204.50 €");
        table.AddRow("Last", "7");
        section.AddParagraph("It ends here.");
        section.Footer.AddParagraph("Page 1");
        string expected = "Report for March\nThe first sentence is short. Größe, Łódź, Ελλάδα and Москва are in it.\nItem Total\nTwo words 1,204.50 €\nLast 7\nIt ends here.\nPage 1";
        var read = Read(doc);
        Equal(expected, read.Text);
        Equal(expected, read.ToString());
        True(!read.LooksScanned, "a page with text is no scan");
        Equal("Two words 1,204.50 €", read.Lines[3].Text);
        Equal("Two|words|1,204.50|€", string.Join('|', read.Lines[3].Words));
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(90, false)]
    [InlineData(180, false)]
    [InlineData(270, false)]
    [InlineData(90, true)]
    public static void AWordLiesWhereItWasDrawnAlsoOnATurnedAndACutPage(int rotation, bool cut)
    {
        // Drawn as somebody who looks at the page would, so the numbers are the same on each.
        var pdf = new PdfDocument();
        var page = pdf.AddPage(PageSize.A4);
        page.Rotation = rotation;
        if (cut) page.Dictionary["CropBox"] = new PdfArray { Items = { new PdfNumber(50), new PdfNumber(40), new PdfNumber(500), new PdfNumber(700) } };
        var g = page.Graphics;
        g.DrawString("Total amount", Font, PdfColor.Black, 72, 100);
        double word = g.MeasureString("Total", Font).Width, before = g.MeasureString("Total ", Font).Width;
        var line = RoundTrip(pdf).Pages[0].ReadText().Lines.Single();
        Equal("Total amount", line.Text);
        Near(72, line.Words[0].Area.X, "X:");
        Near(word, line.Words[0].Area.Width, "Width:");
        Near(72 + before, line.Words[1].Area.X, "X of the second:");
        True(line.Words[0].Area.Y is > 86 and < 92 && line.Words[0].Area.Bottom is > 102 and < 105, $"around the baseline at 100: {line.Words[0].Area}");
        Near(line.Words[1].Area.Right, line.Area.Right, "the line ends where its last word does:");
    }

    [Fact]
    public static void FindTellsEveryPlaceAndOneRectangleForEachLine()
    {
        var doc = new Document();
        var section = doc.AddSection();
        section.AddParagraph("The notice period is three months. A Notice may be sent by post.");
        section.AddParagraph("Notice\nperiod");
        var read = Read(doc);
        Equal(2, read.Find("notice period").Count);
        Equal("notice period|Notice period", string.Join('|', read.Find("notice period")));
        Equal(1, read.Find("notice period")[0].Areas.Count);
        Equal(2, read.Find("notice\tperiod")[1].Areas.Count, "it goes on in the next line:");
        Equal(1, read.Find("notice period", matchCase: true).Count);
        Equal(3, read.Find("notice").Count);
        Equal(0, read.Find("absent").Count);
        // A part of a word has the place of that part.
        var part = read.Find("months").Single().Areas[0];
        var piece = read.Find("onth").Single().Areas[0];
        True(piece.X > part.X && piece.Right < part.Right, "a part of a word is narrower than the word");
        Throws<ArgumentException>(() => read.Find(" "));
        Throws<ArgumentException>(() => read.Find(null!));
    }

    [Fact]
    public static void ADividedWordIsWholeInTheTextAndFoundWhole()
    {
        var doc = new Document();
        var section = doc.AddSection();
        // Broken after the soft hyphen, and an e-mail address after a hyphen of its own.
        var table = section.AddTable();
        table.AddColumn(75);
        table.AddRow("About the liefer\u00ADbedingungen now");
        var read = Read(doc);
        True(read.Lines.Count > 1 && read.Lines.Any(line => line.Text.EndsWith("liefer-", StringComparison.Ordinal)), "the word is divided: " + string.Join('|', read.Lines));
        True(read.Text.Contains("lieferbedingungen", StringComparison.Ordinal), "and whole in the text: " + read.Text);
        Equal(2, read.Find("Lieferbedingungen").Single().Areas.Count);
    }

    [Fact]
    public static void AFixedHyphenAtTheEndOfALineStays()
    {
        var read = Drawn(g => { g.DrawString("Write an e-", Font, PdfColor.Black, 72, 100); g.DrawString("mail to us", Font, PdfColor.Black, 72, 115); }).Pages[0].ReadText();
        Equal("Write an e-\nmail to us", read.Text);
        Equal(2, read.Find("e-mail").Concat(read.Find("email")).Count(), "found with it and without it:");
    }

    [Fact]
    public static void ColumnsAreReadOneAfterTheOtherAlsoWithoutTags()
    {
        string[] left = [.. Enumerable.Range(1, 8).Select(i => $"Left line {i} goes on for some words")], right = [.. Enumerable.Range(1, 8).Select(i => $"Right line {i} goes on for some words")];
        void Lines(PdfGraphics g, string[] lines, double x) { for (int i = 0; i < lines.Length; i++) g.DrawString(lines[i], Font, PdfColor.Black, x, 150 + 15 * i); }
        var read = Drawn(g => { g.DrawString("A heading over both of the columns of this page, wide enough", Font, PdfColor.Black, 72, 100); Lines(g, left, 72); Lines(g, right, 320); }).Pages[0].ReadText();
        Equal(string.Join('\n', ["A heading over both of the columns of this page, wide enough", .. left, .. right]), read.Text);
        // A table is written row by row, and is read so.
        read = Drawn(g => { for (int i = 0; i < 8; i++) { g.DrawString(left[i], Font, PdfColor.Black, 72, 150 + 15 * i); g.DrawString(right[i], Font, PdfColor.Black, 320, 150 + 15 * i); } }).Pages[0].ReadText();
        Equal(string.Join('\n', left.Zip(right, (one, other) => one + " " + other)), read.Text);
    }

    /// <summary>Headers, footers and what form fields show are not in the tags. A short last page can have more of them than of its own text.</summary>
    [Theory]
    [InlineData("Ltd")]
    [InlineData("Example Ltd, 1 Example Street, Example Town, telephone 01632 960000")]
    public static void AShortPageIsReadInTheOrderOfItsTags(string header)
    {
        var doc = new Document { Title = "Bill", Language = "en-GB" };
        var section = doc.AddSection();
        section.Header.AddParagraph(header);
        section.Footer.AddParagraph(header);
        var boxes = section.AddSideBySide();
        // The smaller letters of the second box stand higher.
        boxes.AddBox().AddHeading("Invoice");
        boxes.AddBox().AddParagraph("No. 1");
        Equal($"{header}\nInvoice\nNo. 1\n{header}", Read(doc).Text);
    }

    /// <summary>The dots of a table of contents are no part of the tags either, and stand in the line that they fill, whether they are more than the text or not.</summary>
    [Fact]
    public static void TheDotsOfATableOfContentsStayInTheirLines()
    {
        foreach (string more in new[] { "", string.Join(' ', Enumerable.Repeat("Text of the first part.", 40)) })
        {
            var doc = new Document { Title = "Report", Language = "en-GB" };
            var section = doc.AddSection();
            section.AddTableOfContents();
            if (more.Length > 0) section.AddParagraph(more);
            section.AddPageBreak();
            section.AddHeading("Bread");
            section.AddHeading("Tea and milk");
            var lines = Read(doc).Lines.Select(line => line.Text).ToList();
            foreach (string heading in new[] { "Bread", "Tea and milk" })
                True(lines.Exists(line => line.StartsWith(heading + " ...", StringComparison.Ordinal) && line.EndsWith(". 2", StringComparison.Ordinal)), string.Join('|', lines));
        }
    }

    [Fact]
    public static void WhatFormFieldsShowIsNotCountedAgainstTheTags()
    {
        var doc = new Document { Title = "Form", Language = "en-GB" };
        var section = doc.AddSection();
        var boxes = section.AddSideBySide();
        boxes.AddBox().AddHeading("Form");
        boxes.AddBox().AddParagraph("No. 1");
        section.AddTextField("name", "Name").Value = "Somebody with a name that is longer than all of the rest";
        string text = Read(doc).Text;
        True(text.StartsWith("Form\nNo. 1\nName", StringComparison.Ordinal), text);
        True(text.Contains("longer than all"), text);
    }

    /// <summary>Tags that have little of a page do not put it in order, and tags for nothing on it are none.</summary>
    [Fact]
    public static void TagsThatLeaveOutMostOfThePageAreNotFollowed()
    {
        static string Text(string first, string second)
        {
            byte[] file = RawPdf.Build("/Root 1 0 R",
            [
                "<</Type /Catalog /Pages 2 0 R /MarkInfo <</Marked true>> /StructTreeRoot 6 0 R>>", "<</Type /Pages /Kids [3 0 R] /Count 1>>",
                "<</Type /Page /Parent 2 0 R /MediaBox [0 0 600 800] /Contents 4 0 R /Resources <</Font <</F 5 0 R>>>> /StructParents 0>>",
                RawPdf.Stream("", System.Text.Encoding.Latin1.GetBytes($"{first} BT /F 12 Tf 72 700 Td (Above) Tj ET EMC {second} BT /F 12 Tf 72 600 Td (Beneath) Tj ET EMC")),
                "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding>>",
                "<</Type /StructTreeRoot /K [<</S /P /Pg 3 0 R /K 1>> <</S /P /Pg 3 0 R /K 0>>]>>",
            ]);
            return PdfDocument.Open(file).Pages[0].ReadText().Text;
        }
        Equal("Beneath\nAbove", Text("/P <</MCID 0>> BDC", "/P <</MCID 1>> BDC"));
        Equal("Above\nBeneath", Text("/P <</MCID 0>> BDC", "/Span BMC"));
        Equal("Above\nBeneath", Text("/Artifact BMC", "/Artifact <</Type /Pagination>> BDC"));
        Equal("Above\nBeneath", Text("/Artifact BMC", "/P <</MCID 1>> BDC"));
    }

    /// <summary>A page of another file that lies beneath tagged text is decoration, and keeps its columns.</summary>
    [Fact]
    public static void ColumnsBesideTheTagsStayColumns()
    {
        string[] left = [.. Enumerable.Range(1, 8).Select(i => $"The left column has line {i} here")], right = [.. Enumerable.Range(1, 8).Select(i => $"The right column has line {i} here")];
        string columns = string.Concat(new[] { (left, 72), (right, 320) }.SelectMany(one => one.Item1.Select((line, i) => $"BT /F 12 Tf {one.Item2} {600 - 15 * i} Td ({line}) Tj ET ")));
        byte[] file = RawPdf.Build("/Root 1 0 R",
        [
            "<</Type /Catalog /Pages 2 0 R /MarkInfo <</Marked true>> /StructTreeRoot 6 0 R>>", "<</Type /Pages /Kids [3 0 R] /Count 1>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 600 800] /Contents 4 0 R /Resources <</Font <</F 5 0 R>>>> /StructParents 0>>",
            RawPdf.Stream("", System.Text.Encoding.Latin1.GetBytes($"/Artifact BMC {columns} EMC /P <</MCID 0>> BDC BT /F 12 Tf 72 700 Td (Above) Tj ET EMC /P <</MCID 1>> BDC BT /F 12 Tf 72 300 Td (Beneath) Tj ET EMC")),
            "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding>>",
            "<</Type /StructTreeRoot /K [<</S /P /Pg 3 0 R /K 0>> <</S /P /Pg 3 0 R /K 1>>]>>",
        ]);
        Equal(string.Join('\n', ["Above", .. left, .. right, "Beneath"]), PdfDocument.Open(file).Pages[0].ReadText().Text);
    }

    /// <summary>The number of a note is a word of its own at a number, and never part of it, with what a number can have around it.</summary>
    [Theory]
    [InlineData("42.50")]
    [InlineData("10%")]
    [InlineData("42.50 €", "42.50€")]
    [InlineData("(5)")]
    [InlineData("in 1995.")]
    [InlineData("12?")]
    [InlineData("(5)!")]
    public static void TheNumberOfANoteIsNoPartOfANumber(string text, string? close = null)
    {
        foreach (bool tagged in new[] { true, false })
            foreach (string one in new[] { "Total " + (close ?? text), close ?? text })
            {
                var doc = new Document { Title = "Bill", Language = "en-GB", Tagged = tagged };
                doc.AddSection().AddParagraph(one).AddFootnote("Of all");
                Equal(one + " 1\n1 Of all", Read(doc).Text.Replace("\n1\nOf all", "\n1 Of all"), $"tagged {tagged}");
            }
    }

    /// <summary>Raised figures in many lines cut each into pieces, and are no sign of columns: a price stays whole, with its cents.</summary>
    [Fact]
    public static void RaisedFiguresInRunningTextMakeNoColumns()
    {
        var raised = new TextStyle { Superscript = true };
        foreach (bool tagged in new[] { false, true })
            foreach (string text in new[]
            {
                "word11 word12 word13 word14 word15 16.^99 17m^2|word18 19.^99 20.^99 21m^2 22m^2 23.^99 24.^99 25.^99 26m^2 27m^2 word28|word29 30m^2 word31|word32 33.^99 34.^99 35.^99 36m^2 word37 word38",
                "11m^2 word12 13m^2 14m^2 15.^99 word16 17m^2 word18 19m^2|word20 21m^2 22.^99 23.^99 word24 25m^2 word26 27.^99 28m^2 29m^2|30.^99 31m^2 32m^2 33m^2 34m^2 word35 word36 word37",
            })
            {
                var doc = new Document { Title = "Prices", Language = "en-GB", Tagged = tagged };
                var section = doc.AddSection();
                foreach (string line in text.Split('|'))
                {
                    var paragraph = section.AddParagraph("");
                    foreach (string word in line.Split(' '))
                    {
                        string[] parts = word.Split('^');
                        paragraph.AddText(parts[0]);
                        if (parts.Length > 1) paragraph.AddText(parts[1], raised);
                        paragraph.AddText(" ");
                    }
                }
                Equal(text.Replace("^", "").Replace('|', '\n'), Read(doc).Text, $"tagged {tagged}");
            }
    }

    /// <summary>Two short columns with raised cents beneath a paragraph with some stay columns, and the rows of a table with long cells stay rows.</summary>
    [Fact]
    public static void RaisedFiguresLeaveShortColumnsAndTablesAsTheyAre()
    {
        var raised = new TextStyle { Superscript = true };
        void Prices(Paragraph paragraph, int from, int to)
        {
            for (int i = from; i <= to; i++) paragraph.AddText($"{(i > from ? " " : "")}{i},").AddText("99", raised);
        }
        static string All(int from, int to) => string.Join(' ', Enumerable.Range(from, to - from + 1).Select(i => $"{i},99"));
        var doc = new Document { Title = "Prices", Language = "en-GB", Tagged = false };
        var section = doc.AddSection();
        Prices(section.AddParagraph(""), 10, 40);
        var boxes = section.AddSideBySide();
        Prices(boxes.AddBox().AddParagraph(""), 41, 54);
        Prices(boxes.AddBox().AddParagraph(""), 55, 68);
        Equal(string.Join(' ', All(10, 40), All(41, 54), All(55, 68)), Read(doc).Text.Replace('\n', ' '));

        doc = new Document { Title = "Prices", Language = "en-GB", Tagged = false };
        var table = doc.AddSection().AddTable();
        for (int i = 1; i <= 2; i++)
        {
            var row = table.AddRow("", "Note that is as long as the text of the item beside it", "", "5 EUR");
            row.Cells[0].AddParagraph("Item").AddText("2", raised).AddText(" with a text that is longer than its cell is wide");
            Prices(row.Cells[2].AddParagraph(""), 10 + i, 10 + i);
        }
        var lines = Read(doc).Lines.Select(line => line.Text).ToList();
        for (int i = 1; i <= 2; i++) True(lines.Exists(line => line.StartsWith("Item2 with", StringComparison.Ordinal) && line.Contains(" Note that", StringComparison.Ordinal) && line.EndsWith($" 1{i},99 5 EUR", StringComparison.Ordinal)), string.Join('|', lines));
    }

    [Fact]
    public static void PricesOfNeighbouringColumnsAreNotOneText()
    {
        // The text of both columns first, then the prices: the left one ends close to where the right column begins.
        string Shown(double room) => Drawn(g =>
        {
            void Price(double x, string euros, string cents, string tail)
            {
                var large = new PdfFont(PdfFontFamily.Arimo.Regular, 14);
                var small = new PdfFont(PdfFontFamily.Arimo.Regular, 7);
                g.DrawString(euros, large, PdfColor.Black, x, 160);
                g.DrawString(cents, small, PdfColor.Black, x += large.MeasureWidth(euros), 154);
                g.DrawString(tail, Font, PdfColor.Black, x + small.MeasureWidth(cents), 160);
            }
            for (int i = 1; i <= 4; i++) g.DrawString($"the left column, line {i}", Font, PdfColor.Black, 50, 80 + i * 15);
            for (int i = 1; i <= 7; i++) if (i != 5) g.DrawString($"the right column, line {i}", Font, PdfColor.Black, 220, 80 + i * 15);
            double wide = new PdfFont(PdfFontFamily.Arimo.Regular, 14).MeasureWidth("1 299,") + new PdfFont(PdfFontFamily.Arimo.Regular, 7).MeasureWidth("95");
            Price(220 - room - wide, "1 299,", "95", "");
            Price(220, "18,", "69", " each");
        }).Pages[0].ReadText().Text;
        foreach (double room in (double[])[5, 7, 10, 13])
            Equal("the left column, line 1\nthe left column, line 2\nthe left column, line 3\nthe left column, line 4\n1 299,95\n"
                + "the right column, line 1\nthe right column, line 2\nthe right column, line 3\nthe right column, line 4\n18,69 each\nthe right column, line 6\nthe right column, line 7", Shown(room));
    }

    [Fact]
    public static void RaisedFiguresElsewhere()
    {
        PdfPageText Shown(params (string Text, bool Raised)[] parts) => Drawn(g =>
        {
            double x = 50;
            foreach (var (text, raised) in parts)
            {
                var font = new PdfFont(PdfFontFamily.Arimo.Regular, raised ? 7 : 12);
                g.DrawString(text, font, PdfColor.Black, x, raised ? 95 : 100);
                x += font.MeasureWidth(text);
            }
        }).Pages[0].ReadText();
        // In front of a number, with the sign or the currency that begins it.
        Equal("1 42.50", Shown(("1", true), ("42.50", false)).Text);
        Equal("1 €42.50", Shown(("1", true), ("€42.50", false)).Text);
        Equal("1 -42.50", Shown(("1", true), ("-42.50", false)).Text);
        Equal("12 (5)", Shown(("12", true), ("(5)", false)).Text);
        // A unit and a word keep theirs, as before.
        Equal("20 m2", Shown(("20 m", false), ("2", true)).Text);
        Equal("5m2", Shown(("5m", false), ("2", true)).Text);
        Equal("word1", Shown(("word", false), ("1", true)).Text);
        Equal("the 5th", Shown(("the 5", false), ("th", true)).Text);
        // Raised cents, and what else goes on behind a sign within a number, is never torn off. So one behind a point can be either, but for a year.
        Equal("12,99 EUR", Shown(("12,", false), ("99", true), (" EUR", false)).Text);
        Equal("$4.50", Shown(("$4.", false), ("50", true)).Text);
        Equal("€ 2.5", Shown(("€ 2.", false), ("5", true)).Text);
        Equal("555-1234", Shown(("555-", false), ("1234", true)).Text);
        Equal("1/2", Shown(("1/", false), ("2", true)).Text);
        Equal("1995.50", Shown(("1995.", false), ("50", true)).Text);
        Equal("in 2026. 2 So", Shown(("in 2026.", false), ("2", true), (" So", false)).Text);
        // A sign behind raised figures goes on as well: nothing is less than zero here.
        Equal("12 99-15", Shown(("12", false), ("99", true), ("-15", false)).Text);
        Equal("10% 1,2 less", Shown(("10%", false), ("1,2", true), (" less", false)).Text);
    }

    [Fact]
    public static void TurnedTextComesAfterTheRestAndIsReadWhole()
    {
        var read = Drawn(g =>
        {
            g.Save();
            g.Rotate(-45, 300, 400);
            g.DrawString("NOT YET SIGNED", Font, PdfColor.Red, 250, 400);
            g.Restore();
            g.DrawString("The words of the page", Font, PdfColor.Black, 72, 100);
            g.DrawString("and more of them", Font, PdfColor.Black, 72, 700);
        }).Pages[0].ReadText();
        Equal("The words of the page\nand more of them\nNOT YET SIGNED", read.Text);
    }

    [Fact]
    public static void WhatAFormFieldShowsStandsBehindItsLabel()
    {
        var pdf = PdfDocument.Open(Asset("form.pdf"));
        pdf.Form["name"].SetValue("Ada Lovelace");
        // Not before it was saved: the page shows it then.
        var read = RoundTrip(pdf).Pages[0].ReadText();
        Equal(1, read.Find("Ada Lovelace").Count, read.Text);
    }

    [Fact]
    public static void APageOfAPictureIsAScanAndAnEmptyPageIsNot()
    {
        var picture = PdfImage.FromBytes(File.ReadAllBytes(Asset("photo.jpg")));
        Equal(true, Drawn(g => g.DrawImage(picture, 0, 0, 595, 842)).Pages[0].ReadText().LooksScanned);
        var small = Drawn(g => g.DrawImage(picture, 0, 0, 100, 100)).Pages[0].ReadText();
        Equal((false, "", 0), (small.LooksScanned, small.Text, small.Lines.Count));
        Equal(false, Drawn(_ => { }).Pages[0].ReadText().LooksScanned);
        Equal(false, Drawn(g => { g.DrawImage(picture, 0, 0, 595, 842); g.DrawString("Seen", Font, PdfColor.Black, 72, 72); }).Pages[0].ReadText().LooksScanned, "a picture with text on it:");
    }

    [Fact]
    public static void OnlyThePageOfAFileCanBeRead()
    {
        var pdf = new PdfDocument();
        var made = pdf.AddPage();
        made.Graphics.DrawString("Hello", Font, PdfColor.Black, 72, 72);
        True(Assert.Throws<InvalidOperationException>(() => made.ReadText()).Message.Contains("Save the document"), "it says what to do");

        var opened = RoundTrip(pdf);
        var page = opened.Pages[0];
        Equal("Hello", page.ReadText().Text);
        page.Graphics.DrawString("More", Font, PdfColor.Black, 72, 90);
        True(Assert.Throws<InvalidOperationException>(() => page.ReadText()).Message.Contains("drawn on"), "it says why");
        Equal("Hello\nMore", RoundTrip(opened).Pages[0].ReadText().Text);

        var other = new PdfDocument();
        other.ImportPages(RoundTrip(pdf));
        Assert.Throws<InvalidOperationException>(() => other.Pages[0].ReadText());
        Equal("Hello", RoundTrip(other).Pages[0].ReadText().Text);
    }

    [Fact]
    public static void AFileThatForbidsCopyingIsReadWithItsOwnerPasswordOnly()
    {
        byte[] Protected(PdfPermissions permissions)
        {
            var pdf = new PdfDocument();
            pdf.AddPage().Graphics.DrawString("Hello", Font, PdfColor.Black, 72, 72);
            pdf.Security.Encrypt("", "owner", permissions);
            return pdf.ToArray();
        }
        var forbids = Protected(PdfPermissions.Print);
        True(Assert.Throws<PdfPasswordException>(() => PdfDocument.Open(forbids).Pages[0].ReadText()).Message.Contains("read its text"), "it says what for");
        Equal("Hello", PdfDocument.Open(forbids, "owner").Pages[0].ReadText().Text);
        Equal("Hello", PdfDocument.Open(Protected(PdfPermissions.CopyContent)).Pages[0].ReadText().Text);
    }

    [Fact]
    public static void ReadingChangesNothingInTheFile()
    {
        byte[] file = File.ReadAllBytes(Asset("form.pdf"));
        var read = PdfDocument.Open(file);
        foreach (var page in read.Pages) page.ReadText();
        // Twice gives the same, and the fonts of the file are read once.
        Equal(read.Pages[0].ReadText().Text, read.Pages[0].ReadText().Text);
        PdfDocument untouched = PdfDocument.Open(file);
        (read.Reproducible, untouched.Reproducible) = (true, true);
        True(untouched.ToArray().AsSpan().SequenceEqual(read.ToArray()), "saved, it is the same as a file that was not read");
    }

    [Fact]
    public static void WhatOtherProgramsReadIsReadHereToo()
    {
        foreach (string name in new[] { "form.pdf" })
        {
            byte[] file = File.ReadAllBytes(Asset(name));
            static HashSet<string> Words(string text) => [.. text.Normalize(NormalizationForm.FormKC).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)];
            var mine = Words(string.Join('\n', PdfDocument.Open(file).Pages.Select(page => page.ReadText().Text)));
            var missing = Words(IndependentReader.TextOf(file)).Except(mine).ToList();
            True(missing.Count == 0, $"{name}: not read here: {string.Join(' ', missing)}");
        }
    }

    /// <summary>A comment gets its font when the document is saved. Until then its text is left out, and nothing is unknown or warned of.</summary>
    [Fact]
    public static void ACommentThatWasJustAddedIsReadAfterSaving()
    {
        var doc = new Document { Title = "Test" };
        doc.AddSection().AddParagraph("On the page");
        var pdf = PdfDocument.Open(doc.Render().ToArray());
        pdf.Pages[0].AddComment(new PdfRect(72, 200, 200, 40), new PdfComment(PdfCommentKind.TextBox, "Fresh one"));
        pdf.Pages[0].AddComment(new PdfRect(72, 300, 200, 40), new PdfComment(PdfCommentKind.Stamp, "Approved"));
        Equal("On the page", pdf.Pages[0].ReadText().Text);
        Equal(0, pdf.Warnings.Count);
        string saved = PdfDocument.Open(pdf.ToArray()).Pages[0].ReadText().Text;
        Assert.Contains("Fresh one", saved);
        Assert.Contains("Approved", saved, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\uFFFD", saved);
    }

    /// <summary>
    /// Numbers one beneath the other, a large word beside them and a third text: each number is a word, and one line of them is not in the other.
    /// Until version 1.0.0 the large word made one line of all, and 100 and 250 were read as 100250.
    /// </summary>
    [Theory]
    [InlineData("100", "250", 40, 11.5, "100 Invoice 12.03.2027|250")]
    [InlineData("1,250.00", "3,400.00", 40, 11.5, "1,250.00 Invoice 12.03.2027|3,400.00")]
    [InlineData("3,400.00", "250", 62.2, 11.5, "3,400.00 Invoice 12.03.2027|250")]
    [InlineData("100", "250", 40, 10, "100 Invoice 12.03.2027|250")]
    // Lines that are closer than their size are one line here, and the numbers are still two.
    [InlineData("100", "250", 40, 9, "100 250 Invoice 12.03.2027")]
    // The second one right behind the first and lower.
    [InlineData("100", "250", 56.7, 11.5, "100|250 Invoice 12.03.2027")]
    public static void TwoNumbersBesideALargeWordAreNotOne(string first, string second, double x, double beneath, string expected)
    {
        var read = Drawn(g =>
        {
            void Text(string text, double size, double x, double y) => g.DrawString(text, new PdfFont(PdfFontFamily.Arimo.Regular, size), PdfColor.Black, x, y);
            Text(first, 10, 40, 50); Text(second, 10, x, 50 + beneath); Text("Invoice", 20, 150, 59); Text("12.03.2027", 10, 280, 50);
        }).Pages[0].ReadText();
        foreach (string number in new[] { first, second }) True(read.Text.Split(' ', '\n').Contains(number), $"{number} in {read.Text}");
        if (beneath < 11 || x < 50) Equal(expected, read.Text.Replace('\n', '|'));
    }

    /// <summary>What is raised or lowered at a large word stays with it: the cents of a price, also above a small word, and a figure above another one.</summary>
    [Fact]
    public static void WhatIsRaisedStaysWithItsWordAlsoBesideOtherText()
    {
        static string Read(params (string Text, double Size, double X, double Y)[] all) => Drawn(g =>
        {
            foreach (var (text, size, x, y) in all) g.DrawString(text, new PdfFont(PdfFontFamily.Arimo.Regular, size), PdfColor.Black, x, y);
        }).Pages[0].ReadText().Text;
        Equal("4.50 Total", Read(("4.", 20, 40, 60), ("50", 10, 56.7, 53), ("Total", 10, 100, 60)));
        Equal("4.50\nkg", Read(("4.", 20, 40, 60), ("50", 10, 56.7, 52), ("kg", 10, 56.7, 62)));
        Equal("SO42- ion", Read(("SO", 20, 40, 60), ("4", 12, 69, 63), ("2-", 12, 75.7, 53), ("ion", 20, 100, 60)));
    }

    /// <summary>The lines of a cell beside a large title come back as lines in a file without tags, for numbers and for words, and with Hebrew in the row.</summary>
    [Theory]
    [InlineData("1,250.00", "3,400.00", "Invoice", "en")]
    [InlineData("Example Ltd", "1 Example Street", "Invoice", "en")]
    [InlineData("Example Ltd", "1 Example Street", "\u05D7\u05E9\u05D1\u05D5\u05E0\u05D9\u05EA", "en")]
    [InlineData("Example Ltd", "1 Example Street", "\u05D7\u05E9\u05D1\u05D5\u05E0\u05D9\u05EA", "he")]
    public static void TheLinesOfACellBesideALargeTitleComeBackWhole(string first, string second, string title, string language)
    {
        var doc = new Document { Title = "Invoice", Language = language, FontSize = 10, Tagged = false };
        var row = doc.AddSection().AddTable().AddRow();
        row.AddCell(first + "\n" + second);
        row.AddCell("").AddParagraph(title).TextStyle.FontSize = 20;
        row.AddCell("12.03.2027");
        var read = Read(doc);
        foreach (string text in new[] { first, second, title, "12.03.2027" }) Equal(1, read.Find(text).Count, $"{text} in {read.Text}:");
        Equal(2, read.Lines.Count);
    }
}
