using System.Text;
using NuxPdf;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>NUXPDF-140: the border of a field is drawn as wide and in the style the file gives it. Each was 1 point wide and solid.</summary>
public static class FieldBorderTests
{
    private const string Solid = "0 0 1 RG 1 w 0.5 0.5 199 29 re S ";

    /// <summary>A text field 200 points wide and 30 high with a blue border.</summary>
    private static PdfDocument Form(string border, string field = "/FT /Tx /V (Ada)", string mk = "/BC [0 0 1]", int height = 30, string more = "null", bool strict = false) => PdfDocument.Open(RawPdf.Build("/Root 1 0 R", [
        "<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [5 0 R] /DR <</Font <</Helv 4 0 R>>>> /DA (/Helv 10 Tf 0 g)>>>>",
        "<</Type /Pages /Kids [3 0 R] /Count 1>>",
        "<</Type /Page /Parent 2 0 R /MediaBox [0 0 240 70] /Resources <<>> /Annots [5 0 R]>>",
        "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding>>",
        $"<</Type /Annot /Subtype /Widget /T (f) /F 4 /Rect [20 20 220 {20 + height}] /MK <<{mk}>> {border} {field}>>", more]), new PdfOpenOptions { Strict = strict });

    private static string Drawn(PdfDocument doc) => Encoding.Latin1.GetString(((PdfStream)doc.Form!["f"].Dictionary.GetDict("AP")!.Get("N")!).Decode());

    private static string Set(string border, string value = "Ada", string field = "/FT /Tx", string mk = "/BC [0 0 1]", int height = 30)
    {
        var doc = Form(border, field, mk, height);
        doc.Form!["f"].SetValue(value);
        Equal("", string.Join(' ', doc.Warnings.Select(warning => warning.Kind)), $"warnings with {border}:");
        return Drawn(doc);
    }

    private static string BorderOf(string border)
    {
        string drawn = Set(border);
        return drawn[..drawn.IndexOf("/Tx BMC", StringComparison.Ordinal)];
    }

    [Theory]
    [InlineData("", Solid)]
    [InlineData("/BS <</W 1 /S /S>>", Solid)]
    [InlineData("/BS <<>>", Solid)]
    [InlineData("/BS <</D [2]>>", Solid)]                       // dashes of a border that is solid
    [InlineData("/BS <</W -2 /S /Other>>", Solid)]
    [InlineData("/BS <</W /Two>>", Solid)]
    [InlineData("/Border [0 0]", Solid)]
    [InlineData("/Border [0 0 1 []]", Solid)]
    [InlineData("/BS <</W 0>>", Solid)]                          // no border by the format, but the public forms that say so show a thin line
    [InlineData("/Border [0 0 0 [3]]", Solid)]
    [InlineData("/BS <</W 0 /S /U>>", Solid)]
    [InlineData("/BS <</W 0.0004 /S /D>>", Solid)]
    [InlineData("/Border [0 0 0] /BS <</W 1>>", Solid)]         // /BS goes before /Border
    [InlineData("/BS <</W 2>>", "0 0 1 RG 2 w 1 1 198 28 re S ")]
    [InlineData("/Border [5 5 0.5]", "0 0 1 RG 0.5 w 0.25 0.25 199.5 29.5 re S ")]
    [InlineData("/BS <</W 99>>", "0 0 1 RG 9.5 w 4.75 4.75 190.5 20.5 re S ")]
    [InlineData("/BS <</S /D>>", "0 0 1 RG 1 w [3] 0 d 0.5 0.5 199 29 re S ")]
    [InlineData("/BS <</S /D /W 2 /D [4 1.5]>>", "0 0 1 RG 2 w [4 1.5] 0 d 1 1 198 28 re S ")]
    [InlineData("/BS <</S /D /D [0 0]>>", "0 0 1 RG 1 w [3] 0 d 0.5 0.5 199 29 re S ")]
    [InlineData("/BS <</S /D /D [-1 2]>>", "0 0 1 RG 1 w [3] 0 d 0.5 0.5 199 29 re S ")]
    [InlineData("/BS <</S /D /D [2147483648 2]>>", "0 0 1 RG 1 w [2147483647 2] 0 d 0.5 0.5 199 29 re S ")]     // the largest number that may be written
    [InlineData("/BS <</S /D /D [1 2 3 4 5 6 7 8 9 10]>>", "0 0 1 RG 1 w [1 2 3 4 5 6 7 8 9 10] 0 d 0.5 0.5 199 29 re S ")]
    [InlineData("/BS <</S /D /D [1 2 3 4 5 6 7 8 9 10 11]>>", "0 0 1 RG 1 w [3] 0 d 0.5 0.5 199 29 re S ")]
    [InlineData("/Border [0 0 1 [2 1]]", "0 0 1 RG 1 w [2 1] 0 d 0.5 0.5 199 29 re S ")]
    [InlineData("/BS <</S /U /W 3>>", "0 0 1 RG 3 w 0 1.5 m 200 1.5 l S ")]
    [InlineData("/BS <</S /B>>", Solid + "1 g 1 1 m 1 29 l 199 29 l 198 28 l 2 28 l 2 2 l f 0.5 g 1 1 m 199 1 l 199 29 l 198 28 l 198 2 l 2 2 l f ")]
    [InlineData("/BS <</S /I>>", Solid + "0.5 g 1 1 m 1 29 l 199 29 l 198 28 l 2 28 l 2 2 l f 0.75 g 1 1 m 199 1 l 199 29 l 198 28 l 198 2 l 2 2 l f ")]
    [InlineData("/BS <</S /B /W 10>>", "0 0 1 RG 9.5 w 4.75 4.75 190.5 20.5 re S ")]     // no room inside
    public static void TheBorderIsWhatTheFileSays(string border, string drawn) => Equal(drawn, BorderOf(border), border + ":");

    [Fact]
    public static void AFieldWithoutABorderColourHasNoBorder()
    {
        Assert.StartsWith("/Tx BMC", Set("/BS <</W 3 /S /I>>", mk: ""));
        Assert.StartsWith("1 g 0 0 200 30 re f /Tx BMC", Set("", mk: "/BG [1]"));
    }

    /// <summary>The place of the text of a field, from its left side.</summary>
    private static double Left(string drawn) => double.Parse(drawn[(drawn.IndexOf("1 0 0 1 ", StringComparison.Ordinal) + 8)..].Split(' ')[0], System.Globalization.CultureInfo.InvariantCulture);

    [Fact]
    public static void TheTextStandsBesideAWideBorderAndIsNeverCutForIt()
    {
        foreach (var (border, left) in new[] { ("", 2.0), ("/BS <</W 0>>", 2), ("/BS <</W 0.5>>", 2), ("/BS <</W 1>>", 2), ("/BS <</W 4 /S /U>>", 2), ("/BS <</W 2>>", 3), ("/BS <</W 1 /S /B>>", 3), ("/BS <</W 2 /S /I>>", 5) })
            Equal(left, Left(Set(border)), border + ":");
        double right = Left(Set("", field: "/FT /Tx /Q 2")), middle = Left(Set("", field: "/FT /Tx /Q 1"));
        Assert.Equal(right - 3, Left(Set("/BS <</W 4>>", field: "/FT /Tx /Q 2")), 3);
        Equal(middle, Left(Set("/BS <</W 4>>", field: "/FT /Tx /Q 1")), "in the middle:");
        // 195.5 points of text in 196: Set checks that there is no warning of a cut value.
        string full = new('i', 88);
        foreach (string side in new[] { "", " /Q 2" })
            True(Left(Set("/BS <</W 4>>", full, "/FT /Tx" + side)) is >= 2 and < 3, "a text that needs the room is where it is without the border" + side);
        // All lines of a field begin at one place.
        var lines = Set("/BS <</W 2>>", "Ada\nLovelace", "/FT /Tx /Ff 4096").Split("1 0 0 1 ").Skip(1).Select(line => line.Split(' ')[0]).ToList();
        Equal("3 3", string.Join(' ', lines), "two lines:");
        // Two rows of 11.5 points in 30 leave 3.5 at the top and the bottom.
        Assert.Contains("0.6 0.75 0.85 rg 3.5 15 193 11.5 re f", Set("/BS <</W 4>>", "a", "/FT /Ch /Opt [(a) (b)]"));
        Assert.Contains("0.6 0.75 0.85 rg 1 16.5 198 11.5 re f", Set("", "a", "/FT /Ch /Opt [(a) (b)]"));
    }

    /// <summary>What shows with a border of 1 point shows with every other: the border ends before the text does, on every side.</summary>
    [Fact]
    public static void NoBorderCoversTheText()
    {
        double N(string number) => double.Parse(number, System.Globalization.CultureInfo.InvariantCulture);
        foreach (string style in new[] { "S", "D", "B", "I", "U" })
            foreach (int height in new[] { 14, 16, 30, 60 })
                foreach (string field in new[] { "", " /Q 2", " /Ff 4096", " /Ff 16777216 /MaxLen 20", "list" })
                    foreach (double width in new[] { 1.5, 3, 6, 99 })
                    {
                        string what = $"{style} {width} wide, {height} high, {field}:";
                        string drawn = Set(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"/BS <</W {width} /S /{style}>>"), "Ada gypsy", field == "list" ? "/FT /Ch /Opt [(Ada gypsy) (b)]" : "/FT /Tx" + field, height: height);
                        var words = drawn.Split(' ');
                        double border = N(words[Array.IndexOf(words, "w") - 1]) * (drawn.Contains(" l f ") ? 2 : 1);
                        // A border of 1 point stays, however little room there is.
                        True(border >= 1 && border <= width * 2, what + " the border is " + border);
                        if (border == 1) continue;
                        var at = drawn.Split("1 0 0 1 ").Skip(1).Select(line => line.Split(' ')).Select(line => (X: N(line[0]), Y: N(line[1]))).ToList();
                        True(at.Min(one => one.Y) - 2.1 >= border, $"{what} the border of {border} and the lowest line at {at.Min(one => one.Y)}");
                        if (style == "U") continue;
                        True(at.Max(one => one.Y) + 7.2 <= height - border, $"{what} the border of {border} and the highest line at {at.Max(one => one.Y)}");
                        True(at.Min(one => one.X) >= border, $"{what} the border of {border} and the text at {at.Min(one => one.X)}");
                    }
        Assert.StartsWith("0 0 1 RG 1.5 w ", Set("/BS <</W 3>>", height: 14));
        // An accent on a capital needs more room above the text than there is below it.
        Assert.StartsWith("0 0 1 RG 7.9 w ", Set("/BS <</W 99>>", "Äg"));
        // As wide as it is asked for where there is room, also above the first line.
        Assert.StartsWith("0 0 1 RG 6 w ", Set("/BS <</W 6>>", "a\nb", "/FT /Tx /Ff 4096", height: 60));
    }

    /// <summary>With Strict a damaged object stops SetValue before anything is changed, wherever the border names it.</summary>
    [Theory]
    [InlineData("/BS 6 0 R")]
    [InlineData("/BS <</W 6 0 R>>")]
    [InlineData("/BS <</S 6 0 R>>")]
    [InlineData("/BS <</S /D /D 6 0 R>>")]
    [InlineData("/BS <</S /D /D [2 6 0 R]>>")]
    [InlineData("/Border 6 0 R")]
    [InlineData("/Border [0 0 6 0 R]")]
    [InlineData("/Border [0 0 1 6 0 R]")]
    [InlineData("/Border [0 0 1 [2 6 0 R]]")]
    [InlineData("", "/BC [0 6 0 R 1]")]
    [InlineData("", "/BG [6 0 R]")]
    public static void ADamagedBorderIsFoundBeforeAnythingIsChanged(string border, string mk = "/BC [0 0 1]")
    {
        var doc = Form(border, mk: mk, more: "(abc", strict: true);
        Assert.Throws<PdfFormatException>(() => doc.Form!["f"].SetValue("new"));
        Equal("Ada", doc.Form!["f"].Value, "the value:");
        Assert.False(doc.Form["f"].Dictionary.ContainsKey("AP"), "it has a drawing");
    }

    /// <summary>Flatten draws a field without a drawing the same way, and a turned field has the border of its own sides.</summary>
    [Fact]
    public static void FlattenDrawsTheSameBorder()
    {
        var doc = Form("/BS <</W 2 /S /D /D [6 2]>>");
        doc.Form!.Flatten();
        byte[] saved = TestOutput.Record(doc.ToArray());
        var drawing = PdfDocument.Open(saved).Pages[0].Dictionary.GetDict("Resources")!.GetDict("XObject")!.Entries.Values.Single().Resolve();
        Assert.StartsWith("0 0 1 RG 2 w [6 2] 0 d 1 1 198 28 re S /Tx BMC", Encoding.Latin1.GetString(((PdfStream)drawing).Decode()));
        Assert.StartsWith("0 0 1 RG 1 w 0 0.5 m 30 0.5 l S ", Set("/BS <</S /U>>", "A", mk: "/BC [0 0 1] /R 90"));
    }
}
