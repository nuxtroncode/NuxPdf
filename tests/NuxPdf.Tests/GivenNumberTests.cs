using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>
/// A size or a place that can never be meant is refused where it is given, with a message that says what it is
/// (NUXPDF-183): text of a negative size was drawn upside down, a table row took NaN for "no height", and a link
/// with NaN in it led to the wrong place. What draws something sensible is still taken.
/// </summary>
public static class GivenNumberTests
{
    private const double Nan = double.NaN, Inf = double.PositiveInfinity;
    private static readonly double[] NoSize = [-1, -0.001, Nan, Inf, -Inf], NoSizeOrEndless = [-1, -0.001, Nan, -Inf], NotFinite = [Nan, Inf, -Inf], NotANumber = [Nan];

    /// <summary>One place that takes a number: what it is given, what it holds afterwards, what it refuses and what it takes.</summary>
    private sealed record Place(string Message, string Parameter, Func<double, double?> Give, double[] Refused, double[] Taken);

    private static readonly PdfFontFace Face = PdfFontFace.Helvetica;

    private static Place Set<T>(string message, T on, Action<T, double> set, Func<T, double?> get, double[] refused, params double[] taken) =>
        new(message, "value", number => { set(on, number); return get(on); }, refused, taken);

    private static Place Made(string message, string parameter, Func<double, double?> give, double[] refused, params double[] taken) => new(message, parameter, give, refused, taken);

    private static readonly Dictionary<string, Func<Place>> Places = new()
    {
        ["Document.FontSize"] = () => Set("The size of text", new Document(), (d, n) => d.FontSize = n, d => d.FontSize, NoSize, 0, 0.001, 11),
        ["TextStyle.Size"] = () => Set("The size of text", new TextStyle(), (s, n) => s.Size = n, s => s.Size, NoSize, 0, 0.001, 11),
        ["ParagraphStyle.Size"] = () => Set("The size of text", new Document().Styles.Add("Own"), (s, n) => s.Size = n, s => s.Size, NoSize, 0, 0.001, 11),
        ["PdfFont"] = () => Made("The size of text", "size", n => new PdfFont(Face, n).Size, NoSize, 0, 0.001, 11),
        ["PdfPen"] = () => Made("The width of a pen", "Width", n => new PdfPen(PdfColor.Red, n).Width, NoSize, 0, 0.001, 3),
        ["PdfPen.Black"] = () => Made("The width of a pen", "Width", n => PdfPen.Black(n).Width, NoSize, 0, 3),
        ["PdfPen with"] = () => Made("The width of a pen", "Width", n => (PdfPen.Black() with { Width = n }).Width, NoSize, 0, 3),
        ["PdfPen.DashPattern"] = () => Made("A length in the dash pattern of a pen", "DashPattern", n => new PdfPen(PdfColor.Red) { DashPattern = [2, n] }.DashPattern![1], NoSize, 0, 3),
        ["Spacer"] = () => Made("The height of a spacer", "height", n => new Spacer(n).Height, NoSizeOrEndless, 0, 20, Inf),
        ["AddSpacer"] = () => Made("The height of a spacer", "height", n => new Document().AddSection().AddSpacer(n).Height, NoSizeOrEndless, 0, 20, Inf),
        ["Spacer.Height"] = () => Set("The height of a spacer", new Spacer(5), (s, n) => s.Height = n, s => s.Height, NoSizeOrEndless, 0, 20, Inf),
        ["ImageBlock.Width"] = () => Set("The width of an image", new ImageBlock(PdfImage.FromFile(Asset("logo.png"))), (i, n) => i.Width = n, i => i.Width, NoSizeOrEndless, 0, 20, Inf),
        ["TextFrame.Width"] = () => Set("The width of a text frame", new TextFrame(), (f, n) => f.Width = n, f => f.Width, NoSize, 0, 20),
        ["TextFrame.Height"] = () => Set("The height of a text frame", new TextFrame(), (f, n) => f.Height = n, f => f.Height, NoSize, 0, 20),
        ["TableRow.Height"] = () => Set("The height of a table row", new TableRow(), (r, n) => r.Height = n, r => r.Height, NotANumber, 0, -5, 20, Inf),
        ["Paragraph.LineSpacing"] = () => Set("The line spacing of a paragraph", new Paragraph(), (p, n) => p.LineSpacing = n, p => p.LineSpacing, NoSize, 0, 1.5),
        ["ParagraphStyle.LineSpacing"] = () => Set("The line spacing of a paragraph", new Document().Styles.Add("Own"), (p, n) => p.LineSpacing = n, p => p.LineSpacing, NoSize, 0, 1.5),
        ["Paragraph.LineHeight"] = () => Set("The line height of a paragraph", new Paragraph(), (p, n) => p.LineHeight = n, p => p.LineHeight, NotANumber, 0, -5, 14),
        ["ParagraphStyle.LineHeight"] = () => Set("The line height of a paragraph", new Document().Styles.Add("Own"), (p, n) => p.LineHeight = n, p => p.LineHeight, NotANumber, 0, -5, 14),
        ["Paragraph.RightIndent"] = () => Set("The right indent of a paragraph", new Paragraph(), (p, n) => p.RightIndent = n, p => p.RightIndent, NotFinite, 0, -20, 14),
        ["ParagraphStyle.RightIndent"] = () => Set("The right indent of a paragraph", new Document().Styles.Add("Own"), (p, n) => p.RightIndent = n, p => p.RightIndent, NotFinite, 0, -20, 14),
        ["Paragraph.Padding"] = () => Set("The padding of a paragraph", new Paragraph(), (p, n) => p.Padding = n, p => p.Padding, NotFinite, 0, -8, 14),
        ["ParagraphStyle.Padding"] = () => Set("The padding of a paragraph", new Document().Styles.Add("Own"), (p, n) => p.Padding = n, p => p.Padding, NotFinite, 0, -8, 14),
        ["Paragraph.SpaceBefore"] = () => Set("The space above a paragraph", new Paragraph(), (o, n) => o.SpaceBefore = n, o => o.SpaceBefore, NotANumber, 0, -6, 12, Inf),
        ["Paragraph.SpaceAfter"] = () => Set("The space beneath a paragraph", new Paragraph(), (o, n) => o.SpaceAfter = n, o => o.SpaceAfter, NotANumber, 0, -6, 12, Inf),
        ["Paragraph.LeftIndent"] = () => Set("The left indent of a paragraph", new Paragraph(), (o, n) => o.LeftIndent = n, o => o.LeftIndent, NotFinite, 0, -20, 14),
        ["Paragraph.FirstLineIndent"] = () => Set("The indent of the first line of a paragraph", new Paragraph(), (o, n) => o.FirstLineIndent = n, o => o.FirstLineIndent, NotFinite, 0, -20, 14),
        ["ParagraphStyle.SpaceBefore"] = () => Set("The space above a paragraph", new Document().Styles.Add("Own"), (o, n) => o.SpaceBefore = n, o => o.SpaceBefore, NotANumber, 0, -6, 12, Inf),
        ["ParagraphStyle.SpaceAfter"] = () => Set("The space beneath a paragraph", new Document().Styles.Add("Own"), (o, n) => o.SpaceAfter = n, o => o.SpaceAfter, NotANumber, 0, -6, 12, Inf),
        ["ParagraphStyle.LeftIndent"] = () => Set("The left indent of a paragraph", new Document().Styles.Add("Own"), (o, n) => o.LeftIndent = n, o => o.LeftIndent, NotFinite, 0, -20, 14),
        ["ParagraphStyle.FirstLineIndent"] = () => Set("The indent of the first line of a paragraph", new Document().Styles.Add("Own"), (o, n) => o.FirstLineIndent = n, o => o.FirstLineIndent, NotFinite, 0, -20, 14),
        ["HorizontalLine.SpaceBefore"] = () => Set("The space above a horizontal line", new HorizontalLine(), (o, n) => o.SpaceBefore = n, o => o.SpaceBefore, NotANumber, 0, -6, 12, Inf),
        ["HorizontalLine.SpaceAfter"] = () => Set("The space beneath a horizontal line", new HorizontalLine(), (o, n) => o.SpaceAfter = n, o => o.SpaceAfter, NotANumber, 0, -6, 12, Inf),
        ["ImageBlock.SpaceBefore"] = () => Set("The space above an image", new ImageBlock(PdfImage.FromFile(Asset("logo.png"))), (o, n) => o.SpaceBefore = n, o => o.SpaceBefore, NotANumber, 0, -6, 12, Inf),
        ["ImageBlock.SpaceAfter"] = () => Set("The space beneath an image", new ImageBlock(PdfImage.FromFile(Asset("logo.png"))), (o, n) => o.SpaceAfter = n, o => o.SpaceAfter, NotANumber, 0, -6, 12, Inf),
        ["Table.SpaceBefore"] = () => Set("The space above a table", new Table(), (o, n) => o.SpaceBefore = n, o => o.SpaceBefore, NotANumber, 0, -6, 12, Inf),
        ["Table.SpaceAfter"] = () => Set("The space beneath a table", new Table(), (o, n) => o.SpaceAfter = n, o => o.SpaceAfter, NotANumber, 0, -6, 12, Inf),
        ["TextFrame.Left"] = () => Set("The place of a text frame from the left", new TextFrame(), (o, n) => o.Left = n, o => o.Left, NotFinite, 0, -20, 14),
        ["TextFrame.Top"] = () => Set("The place of a text frame from the top", new TextFrame(), (o, n) => o.Top = n, o => o.Top, NotFinite, 0, -20, 14),
        ["TextFrame.Padding"] = () => Set("The padding of a text frame", new TextFrame(), (o, n) => o.Padding = n, o => o.Padding, NoSize, 0, 6),
        ["Table.CellPadding"] = () => Set("The padding of the cells of a table", new Table(), (o, n) => o.CellPadding = n, o => o.CellPadding, NoSize, 0, 6),
        ["TableColumn.Weight"] = () => Set("The weight of a table column", new TableColumn(), (o, n) => o.Weight = n, o => o.Weight, NoSize, 0, 0.5, 3),
        ["TableRow.MinHeight"] = () => Set("The least height of a table row", new TableRow(), (o, n) => o.MinHeight = n, o => o.MinHeight, NotFinite, 0, -5, 20),
        ["PageSetup.HeaderDistance"] = () => Set("The distance of the header", new PageSetup(), (o, n) => o.HeaderDistance = n, o => o.HeaderDistance, NotFinite, 0, -5, 20),
        ["PageSetup.FooterDistance"] = () => Set("The distance of the footer", new PageSetup(), (o, n) => o.FooterDistance = n, o => o.FooterDistance, NotFinite, 0, -5, 20),
        ["Margins, all"] = () => Made("The margin", "all", n => new Margins(n).Left, NotFinite, 0, -20, 14),
        ["AddTextFrame left"] = () => Made("The place of a text frame from the left", "left", n => new Document().AddSection().AddTextFrame(n, 1).Left, NotFinite, 0, -5),
        ["AddTextFrame top"] = () => Made("The place of a text frame from the top", "top", n => new Document().AddSection().AddTextFrame(1, n).Top, NotFinite, 0, -5),
        ["AddTextFrame width"] = () => Made("The width of a text frame", "width", n => new Document().AddSection().AddTextFrame(1, 1, n).Width, NoSize, 0, 20),
        ["AddImage width"] = () => Made("The width of an image", "width", n => new Document().AddSection().AddImage(PdfImage.FromFile(Asset("logo.png")), n).Width, NoSizeOrEndless, 0, 20, Inf),
        ["Margins.Top"] = () => Made("The Top margin", "Top", n => new Margins(n, 1, 1, 1).Top, NotFinite, 0, -20, 14),
        ["Margins.Right"] = () => Made("The Right margin", "Right", n => new Margins(1, n, 1, 1).Right, NotFinite, 0, -20, 14),
        ["Margins.Bottom"] = () => Made("The Bottom margin", "Bottom", n => new Margins(1, 1, n, 1).Bottom, NotFinite, 0, -20, 14),
        ["Margins.Left"] = () => Made("The Left margin", "Left", n => (new Margins(1) with { Left = n }).Left, NotFinite, 0, -20, 14),
        ["TabStop"] = () => Made("The position of a tab stop", "Position", n => new TabStop(n).Position, NotANumber, 0, -5, 100, Inf),
        ["TabStop with"] = () => Made("The position of a tab stop", "Position", n => (new TabStop(5) with { Position = n }).Position, NotANumber, 0, -5, 100, Inf),
        ["AddLink x"] = () => Made("A number of the area of a link", "area", n => LinkOf(new PdfRect(n, 0, 1, 1), 0), NotFinite, 0, -5),
        ["AddLink y"] = () => Made("A number of the area of a link", "area", n => LinkOf(new PdfRect(0, n, 1, 1), 0), NotFinite, 0, -5),
        ["AddLink width"] = () => Made("A number of the area of a link", "area", n => LinkOf(new PdfRect(0, 0, n, 1), 0), NotFinite, 0, -5),
        ["AddLink height"] = () => Made("A number of the area of a link", "area", n => LinkOf(new PdfRect(0, 0, 1, n), 0), NotFinite, 0, -5),
        ["AddLink target"] = () => Made("The place on the page that a link leads to", "targetTop", n => LinkOf(new PdfRect(0, 0, 1, 1), n), NotFinite, 0, -5),
        ["Outline.Add"] = () => { var doc = new PdfDocument(); var page = doc.AddPage(); return Made("The place on the page that a bookmark leads to", "top", n => doc.Outline.Add("a", page, n).Top, NotFinite, 0, -5, 300); },
        ["PdfOutlineItem.Top"] = () => Set("The place on the page that a bookmark leads to", new PdfOutlineItem("a", new PdfDocument().AddPage()), (i, n) => i.Top = n, i => i.Top, NotFinite, 0, -5, 300),
    };

    /// <summary>Makes a link; a refused one leaves nothing on the page.</summary>
    private static double? LinkOf(PdfRect area, double top)
    {
        var page = new PdfDocument().AddPage();
        try { page.AddLink(area, page, top); }
        catch (ArgumentOutOfRangeException)
        {
            True(page.Dictionary.GetArray("Annots") is null, "nothing is added");
            throw;
        }
        return null;
    }

    public static TheoryData<string> Names => new(Places.Keys);

    [Theory]
    [MemberData(nameof(Names))]
    public static void WhatCanNeverBeMeantIsRefusedWhereItIsGiven(string name)
    {
        var place = Places[name]();
        foreach (double number in place.Refused)
        {
            var refused = Assert.Throws<ArgumentOutOfRangeException>(() => place.Give(number));
            Equal(place.Parameter, refused.ParamName, "the parameter");
            Equal(number, (double)refused.ActualValue!, "the value");
            True(refused.Message.StartsWith(place.Message + " is " + (double.IsNaN(number) ? "not a number (NaN)" : FormattableString.Invariant($"{number}")) + ", and it has to be a ", StringComparison.Ordinal), refused.Message);
        }
    }

    [Theory]
    [InlineData("de-DE")]
    [InlineData("en-US")]
    public static void TheMessageDoesNotFollowTheLanguageOfTheComputer(string language)
    {
        var before = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo(language);
            var below = Assert.Throws<ArgumentOutOfRangeException>(() => new Spacer(-0.5));
            True(below.Message.StartsWith("The height of a spacer is -0.5, and it has to be ", StringComparison.Ordinal), below.Message);
            var endless = Assert.Throws<ArgumentOutOfRangeException>(() => new TextFrame { Left = double.PositiveInfinity });
            True(endless.Message.Contains(" is Infinity, and it has to be ", StringComparison.Ordinal), endless.Message);
            var tooLarge = Assert.ThrowsAny<ArgumentException>(() => new PdfDocument().AddPage().Graphics.DrawLine(PdfPen.Black(1), 0, 0, 3000000000.5, 0));
            True(tooLarge.Message.Contains(" comes to 3000000000.5, and it has to be ", StringComparison.Ordinal), tooLarge.Message);
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = before; }
    }

    [Theory]
    [MemberData(nameof(Names))]
    public static void WhatCanBeMeantIsTaken(string name)
    {
        var place = Places[name]();
        foreach (double number in place.Taken)
            if (place.Give(number) is { } kept && !(name == "Paragraph.LineHeight" && number <= 0)) Equal(number, kept, name);
    }

    [Fact]
    public static void ARefusedNumberLeavesWhatWasThere()
    {
        var doc = new Document { FontSize = 9 };
        Assert.Throws<ArgumentOutOfRangeException>(() => doc.FontSize = -9);
        Equal(9.0, doc.FontSize);
        var row = new TableRow { Height = 20 };
        Assert.Throws<ArgumentOutOfRangeException>(() => row.Height = Nan);
        Equal<double?>(20, row.Height);
        row.Height = null;
        Equal<double?>(null, row.Height);
        // Null takes the value of what is around it, as before.
        var style = new TextStyle { Size = 5 };
        style.Size = null;
        Equal<double?>(null, style.Size);
    }

    [Fact]
    public static void ALinkToAnAddressIsHeldToTheSame()
    {
        var page = new PdfDocument().AddPage();
        Equal("area", Assert.Throws<ArgumentOutOfRangeException>(() => page.AddLink(new PdfRect(0, 0, Nan, 10), "https://example.com")).ParamName);
        True(page.Dictionary.GetArray("Annots") is null, "nothing is added");
    }

    [Fact]
    public static void ADashPatternOfNothingButZerosIsRefusedAndAnEmptyOneIsASolidLine()
    {
        Equal("DashPattern", Assert.Throws<ArgumentException>(() => new PdfPen(PdfColor.Red) { DashPattern = [0, 0] }).ParamName);
        Equal(new PdfPen(PdfColor.Red), new PdfPen(PdfColor.Red) { DashPattern = [] });
        Equal(new PdfPen(PdfColor.Red), new PdfPen(PdfColor.Red) { DashPattern = null });
    }

    [Fact]
    public static void TheSizeOfAFontOfACollectionIsHeldToTheSame()
    {
        var fonts = new PdfFontCollection().AddFile(Asset("DejaVuSans.ttf"));
        Equal("size", Assert.Throws<ArgumentOutOfRangeException>(() => fonts.GetFont("DejaVu Sans", -12)).ParamName);
    }
}
