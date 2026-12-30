using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>What the tickets of one preview do together: text that is read (NUXPDF-260), comments (NUXPDF-262) and Hebrew (NUXPDF-248).</summary>
public static class ReadAndCommentedTests
{
    private const string Words = "The notice period is three months. After that the notice period is a year, unless both agree on something else.";

    private static PdfDocument Lease(int rotation = 0, string words = Words, string language = "en-GB")
    {
        var doc = new Document { Title = "Lease", Language = language };
        doc.AddSection().AddParagraph(words);
        var pdf = doc.Render();
        pdf.Pages[0].Rotation = rotation;
        return RoundTrip(pdf);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    [InlineData(180)]
    [InlineData(270)]
    public static void WordsThatWereFoundAreHighlightedWhereTheyStand(int rotation)
    {
        var pdf = Lease(rotation);
        var page = pdf.Pages[0];
        string before = page.ReadText().Text;
        // Reading and marking in turns, as a program does that looks for several words.
        foreach (string word in new[] { "notice period", "three months" })
            foreach (var found in page.ReadText().Find(word)) page.AddComment(found.Areas, new PdfComment(PdfCommentKind.Highlight, "See " + word));
        var again = RoundTrip(pdf).Pages[0];
        Equal(3, again.Comments.Count);
        Equal(before, again.ReadText().Text, "a highlight adds no words:");
        foreach (var comment in again.Comments)
        {
            var place = again.ReadText().Find(comment.Text[4..]).SelectMany(found => found.Areas).MinBy(area => Math.Abs(area.X - comment.Areas[0].X) + Math.Abs(area.Y - comment.Areas[0].Y));
            Near(place, comment.Areas[0]);
        }
    }

    private static void Near(PdfRect expected, PdfRect actual)
    {
        foreach (var (a, b) in new[] { (expected.X, actual.X), (expected.Y, actual.Y), (expected.Width, actual.Width), (expected.Height, actual.Height) })
            True(Math.Abs(a - b) < 0.02, $"{actual} is where {expected} is");
    }

    [Fact]
    public static void TheWordsOfAStampAreReadAndGoWithIt()
    {
        var pdf = Lease();
        pdf.Pages[0].AddComment(new PdfRect(300, 300, 160, 40), new PdfComment(PdfCommentKind.Stamp, "Approved"));
        pdf.Pages[0].AddComment(new PdfRect(300, 400, 160, 40), new PdfComment(PdfCommentKind.Note, "Never on the page"));
        pdf = RoundTrip(pdf);
        var text = pdf.Pages[0].ReadText();
        var at = text.Find("Approved").Single().Areas.Single();
        True(at.X >= 300 && at.Y >= 300 && at.Right <= 460 && at.Bottom <= 340, $"in its frame: {at}");
        Equal(0, text.Find("Never").Count);
        foreach (var comment in pdf.Pages[0].Comments) comment.Remove();
        Equal(Lease().Pages[0].ReadText().Text, RoundTrip(pdf).Pages[0].ReadText().Text);
    }

    [Fact]
    public static void AHebrewTextBoxStandsAtTheRightOfItsArea()
    {
        const string hebrew = "\u05E9\u05DC\u05D5\u05DD", english = "Peace";
        var pdf = Lease();
        pdf.Pages[0].AddComment(new PdfRect(100, 300, 300, 40), new PdfComment(PdfCommentKind.TextBox, hebrew));
        pdf.Pages[0].AddComment(new PdfRect(100, 400, 300, 40), new PdfComment(PdfCommentKind.TextBox, english));
        pdf = RoundTrip(pdf);
        Equal(hebrew + " " + english, string.Join(' ', pdf.Pages[0].Comments.Select(comment => comment.Text)));
        var text = pdf.Pages[0].ReadText();
        var (right, left) = (text.Find(hebrew).Single().Areas.Single(), text.Find(english).Single().Areas.Single());
        True(Math.Abs(right.Right - 395) < 1, $"at the right: {right}");
        True(Math.Abs(left.X - 105) < 1, $"at the left: {left}");
        Equal(0, pdf.Warnings.Count);
        // What a viewer goes by that draws the box anew.
        var says = pdf.Pages[0].Dictionary.GetArray("Annots")!.Items.Select(item => (NuxPdf.Objects.PdfDictionary)item.Resolve()).Where(one => one.GetName("Subtype") == "FreeText").ToList();
        Equal("2 0", $"{says[0].GetInt("Q")} {says[1].GetInt("Q")}");
        True(says[0].GetText("RC")!.Contains($"<p dir=\"rtl\"><span style=\"font-size:10pt;text-align:right;") && says[0].GetText("RC")!.Contains($">{hebrew}</span></p></body>"), says[0].GetText("RC")!);
        True(says[0].GetText("DS")!.Contains("text-align:right") && says[1].GetText("DS")!.Contains("text-align:left") && says[1].GetText("RC")!.Contains("dir=\"ltr\""), "sides");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public static void AMergedFileIsReadAsItsPartsAreWithTheirComments(bool tagged)
    {
        PdfDocument Part(string title, string words)
        {
            var doc = new Document { Title = title, Language = "en-GB", Tagged = tagged };
            var section = doc.AddSection();
            section.Footer.AddParagraph("Page ").AddPageNumber();
            section.AddHeading(title);
            var columns = section.AddColumns(2);
            for (int i = 0; i < 8; i++) columns.AddParagraph(words + " " + i + ". " + Words);
            var table = section.AddTable();
            table.AddHeaderRow("Item", "Price");
            table.AddRow("Rent", "\u20AC900");
            section.AddPageBreak();
            section.AddParagraph("The end of " + title);
            var pdf = doc.Render();
            pdf.Pages[0].AddComment(new PdfRect(300, 700, 160, 30), new PdfComment(PdfCommentKind.Stamp, "Seen " + title)).Reply("Good");
            return RoundTrip(pdf);
        }
        PdfDocument[] parts = [Part("Lease", "First"), Part("Annex", "Second")];
        var expected = parts.SelectMany(part => part.Pages).Select(page => page.ReadText().Text).ToList();
        True(expected[0].Contains("Seen Lease") && expected[0].Contains("Rent \u20AC900"), expected[0]);
        var merged = RoundTrip(PdfDocument.Merge(parts));
        Assert.Equal(expected, merged.Pages.Select(page => page.ReadText().Text));
        Equal("Seen Lease: Good; Seen Annex: Good", string.Join("; ", merged.Pages.SelectMany(page => page.Comments).Select(comment => comment.Text + ": " + comment.Replies.Single().Text)));
        // Taken out of the merged file, a comment is gone from what is read, and only that.
        foreach (var page in merged.Pages) foreach (var comment in page.Comments) comment.Remove();
        Assert.Equal(expected.Select(text => text.Replace("Seen Lease\n", "").Replace("Seen Annex\n", "")), RoundTrip(merged).Pages.Select(page => page.ReadText().Text));
    }

    [Fact]
    public static void WhatWasFilledInIsReadBesideCommentsAndInTheFormMadeFlat()
    {
        var doc = new Document { Title = "Order", Language = "en-GB" };
        var section = doc.AddSection();
        section.AddTextField("name", "Name");
        section.AddTextField("city", "City");
        var pdf = RoundTrip(doc.Render());
        pdf.Form!["name"].SetValue("Ada Lovelace");
        pdf.Form!["city"].SetValue("\u05D7\u05D9\u05E4\u05D4");
        pdf.Pages[0].AddComment(new PdfRect(300, 400, 160, 30), new PdfComment(PdfCommentKind.TextBox, "Is that right?"));
        pdf = RoundTrip(pdf);
        var filled = pdf.Pages[0].ReadText();
        foreach (string word in new[] { "Name", "Ada Lovelace", "City", "\u05D7\u05D9\u05E4\u05D4", "Is that right?" }) Equal(1, filled.Find(word).Count, word + " in " + filled.Text + ":");
        var before = filled.Find("Ada Lovelace").Single().Areas.Single();
        pdf.Form!.Flatten();
        pdf = RoundTrip(pdf);
        var flat = pdf.Pages[0].ReadText();
        Near(before, flat.Find("Ada Lovelace").Single().Areas.Single());
        Equal(1, flat.Find("\u05D7\u05D9\u05E4\u05D4").Count);
        Equal("Is that right?", pdf.Pages[0].Comments.Single().Text);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public static void ChineseIsFoundOverLineEndsAndHighlighted(bool tagged)
    {
        const string chinese = "\u7F16\u53F7 INV-42 \u5DF2\u7ECF\u5F00\u5177\u3002\u91D1\u989D\uFF08\u542B\u7A0E\uFF09\u4E3A 12,000\uFF0C\u8BF7\u4ED8\u6B3E\u3001\u8C22\u8C22\uFF01", part = "\u91D1\u989D\uFF08\u542B\u7A0E\uFF09\u4E3A 12,000";
        // A glyph of its own for each character: what is drawn with one glyph cannot be told apart.
        var han = chinese.Where(c => c > 0x7E).Distinct().Order().Select((c, i) => ((uint)c, (uint)c, 200u + (uint)i));
        var face = PdfFontFace.FromBytes(HostileFiles.WithTable(File.ReadAllBytes(Asset("DejaVuSans.ttf")), "cmap", HostileFiles.CharacterMapOfGroups([(0x20u, 0x7Eu, 3u), .. han])));
        var doc = new Document { Title = "Bill", Language = "zh-CN", Tagged = tagged, Font = new PdfFontFamily(face) };
        var section = doc.AddSection();
        for (int i = 0; i < 4; i++) section.AddParagraph(string.Concat(Enumerable.Repeat(chinese, 5))).AddBold(chinese);
        var pdf = RoundTrip(doc.Render());
        var page = pdf.Pages[0];
        var found = page.ReadText().Find(part);
        Equal(24, found.Count, page.ReadText().Text + "\n");
        True(found.Any(one => one.Areas.Count == 2), "one goes on in the next line");
        foreach (var one in found) page.AddComment(one.Areas, new PdfComment(PdfCommentKind.Highlight, one.Text));
        var again = RoundTrip(pdf).Pages[0];
        Assert.Equal(found.Select(one => one.Areas.Count), again.Comments.Select(comment => comment.Areas.Count));
        Equal(24, again.ReadText().Find(part).Count);
    }
}
