using System.Text;
using System.Xml;
using System.Xml.Linq;
using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

#pragma warning disable NUXPDF001

/// <summary>NUXPDF-262. What a text box says of its look beside its drawing, which Adobe Reader asks for: <c>/RC</c>, <c>/DS</c> and <c>/DA</c>.</summary>
public static class CommentTextBoxTests
{
    private static readonly XNamespace Html = "http://www.w3.org/1999/xhtml";

    private static PdfDocument WithBox(string text, PdfRect? area = null, PdfALevel level = PdfALevel.None, PdfColor? color = null)
    {
        var doc = new Document { Title = "Offer", Language = "en-GB", PdfUA = level == PdfALevel.None ? PdfUALevel.None : PdfUALevel.UA1, PdfA = level };
        doc.AddSection().AddParagraph("A shed of larch.");
        var pdf = doc.Render();
        pdf.Pages[0].AddComment(area ?? new PdfRect(72, 200, 300, 60), new PdfComment(PdfCommentKind.TextBox, text) { Author = "Eva Lindgren", Color = color });
        return pdf;
    }

    private static PdfDictionary Box(PdfDocument pdf) => pdf.Pages[0].Dictionary.GetArray("Annots")!.Items.Select(item => (PdfDictionary)item.Resolve()).Single(one => one.GetName("Subtype") == "FreeText");

    private static string Rich(PdfDictionary box) => box.Get("RC") switch
    {
        PdfString text => text.ToText(),
        PdfStream stream => new PdfString(stream.Decode()).ToText(),
        _ => throw new Exception("no formatted text"),
    };

    /// <summary>The lines that the formatted text has, read as strictly as XML can be.</summary>
    private static string Lines(string rich)
    {
        using var reader = XmlReader.Create(new StringReader(rich), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, CheckCharacters = true });
        var body = XDocument.Load(reader, LoadOptions.PreserveWhitespace).Root!;
        Equal(Html + "body", body.Name);
        True(body.Elements().All(p => p.Name == Html + "p" && p.Elements().Single().Name == Html + "span" && !p.Descendants().Descendants().Any()), "only lines");
        return string.Join('\n', body.Elements().Select(p => p.Value));
    }

    private static string Plain(PdfDocument pdf)
    {
        pdf.CompressObjects = false;
        return Encoding.Latin1.GetString(pdf.ToArray());
    }

    [Theory]
    [InlineData("A text box", "A text box")]
    [InlineData("a < b && c > d \"e\" 'f' &amp; <script>x</script> ]]> <!-- -->", "a < b && c > d \"e\" 'f' &amp; <script>x</script> ]]> <!-- -->")]
    [InlineData("one\ntwo\r\nthree\rfour\n\nsix\u2028seven\u2029eight\n", "one\ntwo\nthree\nfour\n\nsix\nseven\neight\n")]
    [InlineData("  two  spaces\tand a tab ", "  two  spaces\tand a tab ")]
    [InlineData("\u05E9\u05DC\u05D5\u05DD \u0416 \u03A9 \u00E9 \u20AC \U0001F600", "\u05E9\u05DC\u05D5\u05DD \u0416 \u03A9 \u00E9 \u20AC \U0001F600")]
    [InlineData("a\u0000b\u0007c\u000Bd\u001Fe\u007F\u0085", "a b c d e\u007F\u0085")]
    public static void TheFormattedTextIsTheTextOfTheComment(string text, string lines)
    {
        var pdf = RoundTrip(WithBox(text));
        Equal(lines, Lines(Rich(Box(pdf))));
        Equal(text, pdf.Pages[0].Comments.Single().Text);
    }

    [Fact]
    public static void HalfACharacterIsReplacedAsItIsInTheText()
    {
        // Made here: a test runner does not hand such a text over as it is.
        string text = "a" + (char)0xD83D + "b" + (char)0xDE00 + "c" + (char)0xFFFE + (char)0xFFFF + (char)0xD83D;
        var pdf = RoundTrip(WithBox(text));
        Equal("a\uFFFDb\uFFFDc\uFFFD\uFFFD\uFFFD", Lines(Rich(Box(pdf))));
        Equal("a\uFFFDb\uFFFDc", pdf.Pages[0].Comments.Single().Text[..5]);
    }

    [Fact]
    public static void AnyTextIsWellFormed()
    {
        var random = new Random(262);
        const string Signs = "ab <>&\"'\t\r\n\u2028\u0001\uFFFE\uD83D\uDE00\u05D0;#x";
        for (int i = 0; i < 300; i++)
        {
            string text = new([.. Enumerable.Range(0, random.Next(1, 40)).Select(_ => Signs[random.Next(Signs.Length)])]);
            var pdf = new PdfDocument();
            pdf.AddPage(PageSize.A4).AddComment(new PdfRect(10, 10, 200, 100), new PdfComment(PdfCommentKind.TextBox, text));
            _ = Lines(Rich(Box(PdfDocument.Open(pdf.ToArray()))));
        }
    }

    [Theory, InlineData(300, 60, "10"), InlineData(150, 34, "8"), InlineData(60, 20, "6")]
    public static void TheSizeIsTheOneThatIsDrawn(double width, double height, string size)
    {
        var pdf = RoundTrip(WithBox("A longer text in a box, whose letters are smaller where it has no room.", new PdfRect(72, 200, width, height), color: new PdfColor(0.9, 0.2, 0.2)));
        var box = Box(pdf);
        string drawn = Encoding.Latin1.GetString(((PdfStream)box.GetDict("AP")!.Get("N")!).Decode());
        True(drawn.Contains($" {size} Tf"), drawn);
        Equal($"0 0 0 rg /Helv {size} Tf", box.GetText("DA"));
        Equal($"font: {size}pt Arimo,Arial,sans-serif; text-align:left; color:#000000", box.GetText("DS"));
        string style = $"font-size:{size}pt;text-align:left;color:#000000;";
        Equal(2, Rich(box).Split(style).Length - 1, "body and line");
        True(!box.ContainsKey("Q") && Rich(box).Contains("<p dir=\"ltr\">"), "from the left");
    }

    [Fact]
    public static void ALongTextStandsInAStreamAndTheFileIsStillPdfA()
    {
        string text = string.Concat(Enumerable.Repeat("Birch & Daughters\n", 900));
        var pdf = RoundTrip(WithBox(text, level: PdfALevel.A2u));
        True(Box(pdf).Get("RC") is PdfStream, "a stream");
        Equal(text, Lines(Rich(Box(pdf))));
        Equal(text, pdf.Pages[0].Comments.Single().Text);
        pdf.Pages[0].Comments.Single().Remove();
        True(pdf.ToArray().Length < 40_000 && !Plain(pdf).Contains("FreeText"), "nothing is left");
    }

    [Theory, InlineData(PdfALevel.A2u), InlineData(PdfALevel.A3u)]
    public static void AFileForYearsCanHaveIt(PdfALevel level)
    {
        // Kept for the outside checker, with PDF/UA-1.
        var pdf = RoundTrip(WithBox("a < b & c\n\"d\"", level: level));
        Equal("a < b & c\n\"d\"", Lines(Rich(Box(pdf))));
    }

    [Fact]
    public static void OnlyATextBoxWithATextHasIt()
    {
        var pdf = new PdfDocument();
        var page = pdf.AddPage(PageSize.A4);
        foreach (var kind in Enum.GetValues<PdfCommentKind>().Where(kind => kind is not (PdfCommentKind.Other or PdfCommentKind.TextBox)))
            page.AddComment(new PdfRect(10, 10, 90, 30), new PdfComment(kind, "words")).Reply("more words");
        page.AddComment(new PdfRect(10, 10, 90, 30), new PdfComment(PdfCommentKind.TextBox, ""));
        string file = Plain(pdf);
        True(!file.Contains("/RC") && !file.Contains("/DS") && file.Contains("/DA"), file);
    }

    [Theory, InlineData("removed"), InlineData("with its page"), InlineData("removed and merged"), InlineData("merged and removed")]
    public static void NothingOfTheFormattedTextIsLeft(string how)
    {
        var pdf = WithBox("SECRET words");
        pdf.Pages[0].Comments.Single().Reply("Yes");
        pdf.AddPage(PageSize.A4);
        pdf = PdfDocument.Open(pdf.ToArray());
        True(Plain(pdf).Split("SECRET").Length == 3, "in the text and in the formatted text");
        pdf = PdfDocument.Open(pdf.ToArray());
        if (how == "merged and removed") pdf = PdfDocument.Merge(pdf);
        if (how == "with its page") pdf.RemovePage(0); else pdf.Pages[0].Comments.Single().Remove();
        if (how == "removed and merged") pdf = PdfDocument.Merge(pdf);
        string left = Plain(pdf);
        True(!left.Contains("SECRET") && !left.Contains("/RC") && !left.Contains("sans-serif"), left);
    }

    [Fact]
    public static void MergingBringsItAlong()
    {
        var pdf = RoundTrip(PdfDocument.Merge(WithBox("one"), WithBox("two < three")));
        Equal("two < three", Lines(Rich((PdfDictionary)pdf.Pages[1].Dictionary.GetArray("Annots")!.Items[0].Resolve())));
    }

    // Formatted text of another program is not read: it can say something else than the text, and hold links and scripts.
    [Theory, InlineData("(<body><p>SECRET</p></body>)", ""), InlineData("(<body><p>SECRET</p></body>) /Contents (said)", "said"), InlineData("5 0 R", ""), InlineData("5 0 R /Contents ()", "")]
    public static void FormattedTextOfOthersIsNotReadAndGoesWithTheComment(string entries, string text)
    {
        var pdf = PdfDocument.Open(RawPdf.Build("/Root 1 0 R", "<</Type /Catalog /Pages 2 0 R>>", "<</Type /Pages /Kids [3 0 R] /Count 1>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 300 300] /Resources <<>> /Annots [4 0 R]>>", $"<</Type /Annot /Subtype /FreeText /Rect [0 0 99 99] /DA (0 g) /DS (font: SECRET) /RC {entries}>>",
            RawPdf.Stream("", "<body><p>SECRET</p></body>"u8.ToArray())));
        var comment = pdf.Pages[0].Comments.Single();
        Equal(text, comment.Text);
        True(Plain(pdf).Contains("SECRET"), "kept as it is");
        pdf.Pages[0].Comments.Single().Remove();
        True(!Plain(pdf).Contains("SECRET"), "gone");
    }
}
