using System.Globalization;
using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>What <see cref="PdfGraphics.MeasureString"/> gives: the room of one line, as it is drawn.</summary>
public static class PdfSizeTests
{
    private static readonly PdfFontFace[] Faces = [PdfFontFace.Helvetica, PdfFontFace.Courier, PdfFontFamily.Arimo.Regular, PdfFontFamily.Tinos.BoldItalic, PdfFontFamily.Cousine.Regular, PdfFontFace.FromFile(Asset("DejaVuSans.ttf"))];

    [Fact]
    public static void TheHeightIsWhatDrawTextGivesOneLineAndTheWidthIsWhatFitsIt()
    {
        var g = new PdfDocument().AddPage().Graphics;
        foreach (var face in Faces)
            foreach (double size in new[] { 6, 11.5, 40 })
                foreach (string text in new[] { "", " ", ".", "Ag", "Total", "LAVA To Yo, AV", "one two  three" })
                {
                    var font = new PdfFont(face, size);
                    string what = $"{face.Name} {size} \"{text}\"";
                    var measured = g.MeasureString(text, font);
                    Equal(font.MeasureWidth(text), measured.Width, what + ": the width;");
                    // In a rectangle of just that size the text stays on one line, and takes the height of it.
                    Equal(measured.Height, g.DrawText(text, font, PdfColor.Black, new PdfRect(20, 20, measured.Width, measured.Height)), what + ": the height;");
                    True(measured.Height > 0, what + " has a height");
                }
    }

    [Fact]
    public static void ALineBreakDoesNotMakeItHigherAsDrawStringDrawsOneLine()
    {
        var g = new PdfDocument().AddPage().Graphics;
        var font = new PdfFont(PdfFontFamily.Arimo.Regular, 12);
        var spaced = g.MeasureString("Anna Meyer Hill Road 5", font);
        foreach (string text in new[] { "Anna Meyer\nHill Road 5", "Anna Meyer\r\nHill Road 5", "Anna Meyer\u2028Hill Road 5", "Anna Meyer\tHill Road 5" })
            Equal(spaced, g.MeasureString(text, font), "the size of one line;");
        Near(2 * spaced.Height, g.DrawText("Anna Meyer\nHill Road 5", font, PdfColor.Black, new PdfRect(0, 0, 400, 100)), "DrawText makes two lines, twice as high:");
    }

    [Fact]
    public static void AnEmptyTextHasNoWidthAndTheHeightOfALine()
    {
        var font = new PdfFont(PdfFontFace.Helvetica, 10);
        Equal(new PdfSize(0, font.LineHeight), new PdfDocument().AddPage().Graphics.MeasureString("", font), "the size of no text;");
    }

    [Fact]
    public static void MeasuringDrawsNothing()
    {
        var pdf = new PdfDocument();
        pdf.AddPage().Graphics.MeasureString("Text", new PdfFont(PdfFontFamily.Arimo.Regular, 12));
        var page = RoundTrip(pdf).Pages[0];
        True(!ContentOf(page).Contains("Tj") && !ContentOf(page).Contains("Tf") && FontPrograms(pdf.ToArray()).Count == 0, "no text and no font: " + ContentOf(page));
    }

    /// <summary>Every public record that has numbers, with the text it has whatever language the thread is set to.</summary>
    [Fact]
    public static void TheTextOfAValueHasADecimalPointInEveryLanguage()
    {
        var values = new (object Value, string Text)[]
        {
            (new PdfSize(30.5, 12.25), "PdfSize { Width = 30.5, Height = 12.25 }"),
            (new PdfRect(1.5, -2.5, 3.25, 4.5), "PdfRect { X = 1.5, Y = -2.5, Width = 3.25, Height = 4.5, Right = 4.75, Bottom = 2 }"),
            (new PageSize(595.28, 841.89), "PageSize { Width = 595.28, Height = 841.89 }"),
            (new PdfColor(0.25, 0.5, 1), "PdfColor { R = 0.25, G = 0.5, B = 1 }"),
            (new PdfPen(new PdfColor(0, 0.5, 0), 1.5), "PdfPen { Color = PdfColor { R = 0, G = 0.5, B = 0 }, Width = 1.5, DashPattern = [] }"),
            (new PdfPen(PdfColor.Black, 0.5) { DashPattern = [3.5, 2] }, "PdfPen { Color = PdfColor { R = 0, G = 0, B = 0 }, Width = 0.5, DashPattern = [3.5, 2] }"),
            (new Margins(1.5, 2.5, 3, 4.75), "Margins { Top = 1.5, Right = 2.5, Bottom = 3, Left = 4.75 }"),
            (new TabStop(150.5, TabAlignment.Right, TabLeader.Dots), "TabStop { Position = 150.5, Alignment = Right, Leader = Dots }"),
            (TabStop.RightEdge(), "TabStop { Position = Infinity, Alignment = Right, Leader = None }"),
        };
        var records = typeof(PdfDocument).Assembly.GetExportedTypes().Where(type => type.GetMethod("PrintMembers", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic) is not null
            && type.GetProperties().Any(property => property.PropertyType == typeof(double))).Select(type => type.Name).Order(StringComparer.Ordinal).ToList();
        Equal(string.Join(", ", records), string.Join(", ", values.Select(one => one.Value.GetType().Name).Distinct().Order(StringComparer.Ordinal)), "each public record with numbers is in this test;");
        var before = CultureInfo.CurrentCulture;
        try
        {
            // Swedish and Persian have a minus sign of their own.
            foreach (string culture in new[] { "de-DE", "sv-SE", "fa-IR", "en-US" })
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
                foreach (var (value, text) in values)
                {
                    Equal(text, value.ToString(), culture + ";");
                    Equal(text, $"{value}", culture + ", written into a text;");
                }
            }
        }
        finally { CultureInfo.CurrentCulture = before; }
    }

    [Fact]
    public static void ASizeIsAValueLikeARectangle()
    {
        var size = new PdfSize(30, 12);
        True(size == new PdfSize(30, 12) && size != new PdfSize(12, 30) && size.GetHashCode() == new PdfSize(30, 12).GetHashCode(), "sizes with the same numbers are equal");
        Equal("PdfSize { Width = 30, Height = 12 }", size.ToString(), "as text;");
        var (width, height) = size with { Height = 14 };
        True(width == 30 && height == 14 && default(PdfSize) == new PdfSize(0, 0), "it comes apart, is changed with \"with\", and is nought by nought by default");
        True(WritableMembers(typeof(PdfSize)).Count == 0, "it does not change after it is made");
    }
}
