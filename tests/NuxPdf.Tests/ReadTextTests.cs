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
        pdf.Form!["name"].SetValue("Ada Lovelace");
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
}
