using NuxPdf;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>An opacity goes from 0, transparent, to 1, opaque, and anything else is refused where it is set.</summary>
public static class OpacityRangeTests
{
    [Theory]
    [InlineData(-0.0001)]
    [InlineData(1.0001)]
    [InlineData(1.00001)]
    [InlineData(-1)]
    [InlineData(50)]
    [InlineData(255)]
    [InlineData(double.MaxValue)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public static void AnOpacityOutsideNoughtToOneIsRefused(double opacity)
    {
        var doc = new PdfDocument();
        var g = doc.AddPage().Graphics;
        var e = Assert.Throws<ArgumentOutOfRangeException>(() => g.SetOpacity(opacity));
        Equal("opacity", e.ParamName, "parameter name;");
        True(e.Message.StartsWith(string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"The opacity is {opacity}, and it goes from 0, transparent, to 1, opaque.")), e.Message);
        Equal(opacity, e.ActualValue, "the value refused;");

        // Nothing of the refused call is in the page: no graphics state, and the drawing after it is opaque.
        g.DrawRectangle(null, PdfColor.Black, 10, 10, 10, 10);
        var page = RoundTrip(doc).Pages[0];
        True(!ContentOf(page).Contains(" gs"), "no graphics state is set: " + ContentOf(page));
        True(page.Dictionary.GetDict("Resources")?.GetDict("ExtGState") is null, "and none is in the resources");
    }

    [Fact]
    public static void TheMessageCarriesTheCallersNumber()
    {
        var g = new PdfDocument().AddPage().Graphics;
        var e = Assert.Throws<ArgumentOutOfRangeException>(() => g.SetOpacity(50));
        True(e.Message.StartsWith("The opacity is 50, and it goes from 0, transparent, to 1, opaque."), e.Message);
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(1.0)]
    [InlineData(0.5)]
    [InlineData(double.Epsilon)]
    public static void NoughtAndOneAndWhatIsBetweenThemAreAccepted(double opacity)
    {
        var doc = new PdfDocument();
        var g = doc.AddPage().Graphics;
        g.SetOpacity(opacity);
        g.DrawRectangle(null, PdfColor.Black, 10, 10, 10, 10);
        var page = RoundTrip(doc).Pages[0];
        var states = page.Dictionary.GetDict("Resources")!.GetDict("ExtGState")!;
        var state = (PdfDictionary)states.Entries.Values.Single().Resolve();
        double written = state.GetNumber("ca")!.Value;
        Equal(Math.Round(opacity, 4), written, "fill opacity;");
        Equal(written, state.GetNumber("CA")!.Value, "stroke opacity;");
        True(ContentOf(page).Contains(" gs"), "the state is used");
    }
}
