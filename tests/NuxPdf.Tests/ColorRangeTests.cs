using NuxPdf;
using Xunit;
using static TestSupport;

/// <summary>The parts of a <see cref="PdfColor"/> go from 0 to 1, and anything else is refused where the color is made.</summary>
public static class ColorRangeTests
{
    [Theory]
    [InlineData(-0.1, 0.5, 0.5, "R", "red")]
    [InlineData(1.0001, 0.5, 0.5, "R", "red")]
    [InlineData(double.NaN, 0.5, 0.5, "R", "red")]
    [InlineData(double.PositiveInfinity, 0.5, 0.5, "R", "red")]
    [InlineData(double.NegativeInfinity, 0.5, 0.5, "R", "red")]
    [InlineData(0.5, -0.1, 0.5, "G", "green")]
    [InlineData(0.5, 1.5, 0.5, "G", "green")]
    [InlineData(0.5, double.NaN, 0.5, "G", "green")]
    [InlineData(0.5, double.PositiveInfinity, 0.5, "G", "green")]
    [InlineData(0.5, 0.5, -1, "B", "blue")]
    [InlineData(0.5, 0.5, 2, "B", "blue")]
    [InlineData(0.5, 0.5, double.NaN, "B", "blue")]
    [InlineData(0.5, 0.5, double.NegativeInfinity, "B", "blue")]
    public static void APartOutsideNoughtToOneIsRefused(double r, double g, double b, string parameter, string name)
    {
        var e = Assert.Throws<ArgumentOutOfRangeException>(() => new PdfColor(r, g, b));
        Equal(parameter, e.ParamName, "parameter name;");
        True(e.Message.Contains($"The {name} part of a color is "), "names the part: " + e.Message);
        True(e.Message.Contains("go from 0 to 1"), "says the range: " + e.Message);
        True(e.Message.Contains("PdfColor.FromRgb"), "names the 0 to 255 call: " + e.Message);
    }

    [Fact]
    public static void TheMessageCarriesTheCallersNumbers()
    {
        var e = Assert.Throws<ArgumentOutOfRangeException>(() => new PdfColor(31, 58, 95));
        Equal("R", e.ParamName, "parameter name;");
        True(e.Message.StartsWith("The red part of a color is 31, and the parts go from 0 to 1."), e.Message);
        True(e.Message.Contains("use PdfColor.FromRgb(31, 58, 95)."), e.Message);
    }

    [Fact]
    public static void WithoutWholeNumbersFrom0To255TheCallIsSuggestedWithoutNumbers()
    {
        foreach (var (r, g, b) in new[] { (1.5, 0.2, 0.3), (300.0, 2.0, 3.0), (31.0, 58.0, -1.0), (double.NaN, 1.0, 1.0) })
        {
            var e = Assert.Throws<ArgumentOutOfRangeException>(() => new PdfColor(r, g, b));
            True(e.Message.Contains("PdfColor.FromRgb(r, g, b)"), e.Message);
        }
    }

    [Fact]
    public static void ZeroAndOneThemselvesAreAccepted()
    {
        var c = new PdfColor(0, 1, 0.5);
        Equal(0.0, c.R); Equal(1.0, c.G); Equal(0.5, c.B);
        Equal(new PdfColor(0, 0, 0), new PdfColor(0, 0, 0), "equal;");
        var (r, g, b) = new PdfColor(1, 1, 1);
        Equal(3.0, r + g + b, "deconstruction;");
    }

    [Fact]
    public static void TheDefaultColorIsBlackAndIsValid()
    {
        Equal(PdfColor.Black, default, "default is black;");
        Equal(0.0, default(PdfColor).R);
        var pdf = new PdfDocument();
        pdf.AddPage().Graphics.DrawRectangle(null, default(PdfColor), 1, 1, 5, 5);
    }

    [Fact]
    public static void ChangingOnePartWithWithIsCheckedToo()
    {
        Equal(new PdfColor(1, 0, 0), PdfColor.Black with { R = 1 }, "valid change;");
        var e = Assert.Throws<ArgumentOutOfRangeException>(() => PdfColor.Black with { G = 255 });
        Equal("G", e.ParamName, "parameter name;");
        Throws<ArgumentOutOfRangeException>(() => _ = PdfColor.Black with { B = double.NaN });
        Throws<ArgumentOutOfRangeException>(() => _ = PdfColor.Black with { R = -1 });
    }

    [Fact]
    public static void GrayLevelsAreCheckedAndTheNamedColorsAreValid()
    {
        Equal(new PdfColor(0.5, 0.5, 0.5), PdfColor.FromGray(0.5), "gray;");
        Equal(PdfColor.Black, PdfColor.FromGray(0), "gray 0;");
        Equal(PdfColor.White, PdfColor.FromGray(1), "gray 1;");
        foreach (double level in new[] { -0.01, 1.01, double.NaN, double.PositiveInfinity })
        {
            var e = Assert.Throws<ArgumentOutOfRangeException>(() => PdfColor.FromGray(level));
            Equal("level", e.ParamName, "parameter name;");
        }
        foreach (var c in new[] { PdfColor.Black, PdfColor.White, PdfColor.Gray, PdfColor.LightGray, PdfColor.DarkGray, PdfColor.Red, PdfColor.Green, PdfColor.Blue })
            True(c.R >= 0 && c.R <= 1 && c.G >= 0 && c.G <= 1 && c.B >= 0 && c.B <= 1, "named color in range");
    }

    [Fact]
    public static void FromRgbAndFromHexStillTakeNoughtTo255()
    {
        Equal(new PdfColor(0, 0, 0), PdfColor.FromRgb(0, 0, 0), "0;");
        Equal(new PdfColor(1, 1, 1), PdfColor.FromRgb(255, 255, 255), "255;");
        Near(31 / 255.0, PdfColor.FromRgb(31, 58, 95).R);
        Equal(PdfColor.FromRgb(31, 58, 95), PdfColor.FromHex("#1F3A5F"), "with #;");
        Equal(PdfColor.FromRgb(31, 58, 95), PdfColor.FromHex("1f3a5f"), "without #;");
        Equal(PdfColor.White, PdfColor.FromHex("#FFFFFF"), "white;");
    }

    [Fact]
    public static void AValidColorIsWrittenAsBefore()
    {
        var pdf = new PdfDocument();
        var g = pdf.AddPage().Graphics;
        g.DrawRectangle(null, new PdfColor(0.25, 0.5, 1), 10, 10, 10, 10);
        string content = ContentOf(RoundTrip(pdf).Pages[0]);
        True(content.Contains("0.25 0.5 1 rg"), content);
    }
}
