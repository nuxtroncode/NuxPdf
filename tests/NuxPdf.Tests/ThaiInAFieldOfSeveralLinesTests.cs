using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// Adobe Reader was seen to show a field of several lines empty when its value has Thai letters (NUXPDF-283). SetValue draws the value and says so
/// once for the field, until the value is another one, or is part of the page.
/// </summary>
public static class ThaiInAFieldOfSeveralLinesTests
{
    private const int SeveralLines = 4096, RichText = 1 << 25, Password = 1 << 13;
    private const string Thai = "ที่ นา", Others = "田中 你好 한국";

    private static readonly PdfFontFamily Many = new(PdfFontFace.FromBytes(TestFonts.WithCharacters(TestFonts.BuiltIn("Arimo-Regular"), "Many", "0123456789 นาที่฿๑๒" + Others)));

    /// <summary>A form of two pages: on the first the field "f" in two places, and "g", on the second "h".</summary>
    private static PdfDocument Open(int flags = SeveralLines, int shown = 4, bool strict = false)
    {
        string Field(string name, int page, int y) => $"<</Type /Annot /Subtype /Widget /FT /Tx /T ({name}) /F {shown} /Ff {flags} /Rect [20 {y} 280 {y + 50}] /DA (/F 10 Tf 0 g) /P {page} 0 R>>";
        string Place(int y) => $"<</Type /Annot /Subtype /Widget /Parent 5 0 R /F {shown} /Rect [20 {y} 280 {y + 50}] /P 3 0 R>>";
        var doc = PdfDocument.Open(RawPdf.Build("/Root 1 0 R", [
            "<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [5 0 R 6 0 R 7 0 R] /DR <</Font <</F 8 0 R>>>>>>>>",
            "<</Type /Pages /Kids [3 0 R 4 0 R] /Count 2>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 300 300] /Resources <<>> /Annots [9 0 R 10 0 R 6 0 R]>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 300 300] /Resources <<>> /Annots [7 0 R]>>",
            $"<</FT /Tx /T (f) /Ff {flags} /DA (/F 10 Tf 0 g) /Kids [9 0 R 10 0 R]>>", Field("g", 3, 20), Field("h", 4, 20),
            "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding>>", Place(100), Place(180)]), new PdfOpenOptions { Strict = strict });
        doc.Form.Font = Many;
        return doc;
    }

    /// <summary>The warnings, but the one that the font of these tests does not say where marks stand.</summary>
    private static List<PdfWarning> Of(PdfDocument doc) => [.. doc.Warnings.Where(warning => warning.Kind != PdfWarningKind.ScriptNotSupported)];

    private static string Warned(PdfDocument doc)
    {
        var warnings = Of(doc);
        Assert.All(warnings, warning => Equal(PdfWarningKind.FieldMayShowEmpty, warning.Kind));
        return string.Join(" ", warnings.Select(warning => warning.Message.Split('\'')[1]));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void TheFieldIsDrawnAndToldOfOnce(bool strict)
    {
        var doc = Open(strict: strict);
        doc.Form["f"].SetValue(Thai);
        doc.Form["f"].SetValue("12 " + Thai);
        var warning = Assert.Single(Of(doc));
        Equal((PdfWarningKind.FieldMayShowEmpty, false), (warning.Kind, warning.IsRepair));
        Equal("The field 'f' has several lines, and its value has Thai letters. Adobe Reader may show such a field empty, as it did where this was tried, on a computer without its font package for Thai. If nobody has to type in the form any more, call Flatten: the value is then part of the page, and Adobe Reader showed it.", warning.Message);
        Equal("12 " + Thai, RoundTrip(doc).Form["f"].Value);
        True(doc.Form["f"].Dictionary.GetArray("Kids")!.Items.All(place => ((PdfDictionary)place.Resolve()).GetDict("AP") is not null), "it is drawn");
        doc.Form["g"].SetValue(Thai);
        Equal("f g", Warned(doc));
        // It goes with the value.
        doc.Form["f"].SetValue("Ann");
        Equal("g", Warned(doc));
        doc.Form["g"].SetValue("");
        Equal("", Warned(doc));
    }

    [Theory]
    [InlineData(SeveralLines, "น", true)]
    [InlineData(SeveralLines, "ที่", true)]
    [InlineData(SeveralLines | RichText, Thai, true)]
    [InlineData(0, Thai, false)]
    [InlineData(RichText, Thai, false)]
    [InlineData(SeveralLines, "Ann", false)]
    [InlineData(SeveralLines, Others, false)]
    [InlineData(SeveralLines, "שָׁלוֹם", false)]
    [InlineData(SeveralLines, "ẹ̀kọ́", false)]
    [InlineData(SeveralLines, "฿ ๑๒", false)]
    [InlineData(SeveralLines | Password, Thai, false)]   // nothing of it is drawn
    public static void OnlyThaiLettersInAFieldOfSeveralLinesAreToldOf(int flags, string value, bool told)
    {
        var doc = Open(flags);
        doc.Form["f"].SetValue(value);
        Equal(told ? "f" : "", Warned(doc));
    }

    [Fact]
    public static void AFieldThatIsHiddenOrWasNotDrawnIsNotToldOf()
    {
        var hidden = Open(shown: 2);
        hidden.Form["f"].SetValue(Thai);
        Equal("", Warned(hidden));
        var undrawn = Open();
        undrawn.Form.Font = null;
        undrawn.Form["f"].SetValue(Thai);
        Equal(PdfWarningKind.FieldNotDrawn, Assert.Single(Of(undrawn)).Kind);
    }

    [Fact]
    public static void ItGoesWithTheFormAndWithThePage()
    {
        var flat = Open();
        flat.Form["f"].SetValue(Thai);
        flat.Form.Flatten();
        Equal("", Warned(flat));

        var removed = Open();
        removed.Form["f"].SetValue(Thai);
        removed.Form["h"].SetValue(Thai);
        removed.RemovePage(1);
        Equal("f", Warned(removed));
        removed.ToArray();
        Equal("f", Warned(removed));
    }

    /// <summary>It stays when pages are imported, for which the form is read anew, and goes when the page is removed after that.</summary>
    [Fact]
    public static void ItIsKeptOverAnImport()
    {
        var doc = Open();
        doc.Form["h"].SetValue(Thai);
        doc.ImportPages(Open());
        Equal("h", Warned(doc));
        doc.RemovePage(1);
        Equal("", Warned(doc));
    }

    [Theory]
    [InlineData(3, "name")]
    [InlineData(1, "")]
    public static void AFieldThatNuxPdfMakesIsToldOfToo(int lines, string told)
    {
        var made = new Document { Font = PdfFontFamily.Arimo.WithFallback(Many) };
        var section = made.AddSection();
        // In a header it stands in as many places as there are pages.
        var field = section.Header.AddTextField("name");
        (field.Lines, field.Value) = (lines, Thai);
        section.AddParagraph("a");
        section.AddPageBreak();
        section.AddParagraph("b");
        Equal(told, Warned(made.Render()));
    }
}
