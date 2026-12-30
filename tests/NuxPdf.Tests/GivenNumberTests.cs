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
    // The largest number of a page, and of a file (NUXPDF-218): one beyond it was taken, and saving failed or wrote what strict mode refuses.
    private const double Most = int.MaxValue, MostInFile = 6.81e38, Beyond = 2147483648;
    private static readonly double[] NoSize = [-1, -0.001, Nan, Inf, -Inf, Beyond], NoText = [0, -1, -0.001, Nan, Inf, -Inf, 14_400.5, Beyond], NoWidth = [-1, -0.001, Nan, Inf, -Inf], NoSizeOrEndless = [-1, -0.001, Nan, -Inf], NotFinite = [Nan, Inf, -Inf],
        NoPlace = [Nan, Inf, -Inf, Beyond, -Beyond], NoSpace = [Nan, -Inf, -Beyond], NoHeight = [Nan, Beyond, 1e300], NotInFile = [Nan, Inf, -Inf, 1e300, -1e300, 6.82e38, -6.82e38], NotANumber = [Nan];

    /// <summary>One place that takes a number: what it is given, what it holds afterwards, what it refuses and what it takes.</summary>
    private sealed record Place(string Message, string Parameter, Func<double, double?> Give, double[] Refused, double[] Taken);

    private static readonly PdfFontFace Face = PdfFontFace.Helvetica;

    private static Place Set<T>(string message, T on, Action<T, double> set, Func<T, double?> get, double[] refused, params double[] taken) =>
        new(message, "value", number => { set(on, number); return get(on); }, refused, taken);

    private static Place Made(string message, string parameter, Func<double, double?> give, double[] refused, params double[] taken) => new(message, parameter, give, refused, taken);

    private static readonly Dictionary<string, Func<Place>> Places = new()
    {
        ["Document.FontSize"] = () => Set("The size of text", new Document(), (d, n) => d.FontSize = n, d => d.FontSize, NoText, 0.001, 11, 14_400),
        ["TextStyle.FontSize"] = () => Set("The size of text", new TextStyle(), (s, n) => s.FontSize = n, s => s.FontSize, NoText, 0.001, 11, 14_400),
        ["ParagraphStyle.FontSize"] = () => Set("The size of text", new Document().Styles.Add("Own"), (s, n) => s.FontSize = n, s => s.FontSize, NoText, 0.001, 11, 14_400),
        ["PdfFont"] = () => Made("The size of text", "size", n => new PdfFont(Face, n).Size, NoSize, 0, 0.001, 11, Most),
        ["PdfPen"] = () => Made("The width of a pen", "Width", n => new PdfPen(PdfColor.Red, n).Width, NoSize, 0, 0.001, 3, Most),
        ["PdfPen.Black"] = () => Made("The width of a pen", "width", n => PdfPen.Black(n).Width, NoSize, 0, 3, Most),
        ["PdfPen with"] = () => Made("The width of a pen", "Width", n => (PdfPen.Black() with { Width = n }).Width, NoSize, 0, 3, Most),
        ["PdfPen.DashPattern"] = () => Made("A length in the dash pattern of a pen", "DashPattern", n => new PdfPen(PdfColor.Red) { DashPattern = [2, n] }.DashPattern![1], NoSize, 0, 3, Most),
        ["Spacer"] = () => Made("The height of a spacer", "height", n => new Spacer(n).Height, NoSizeOrEndless, 0, 20, Inf),
        ["AddSpacer"] = () => Made("The height of a spacer", "height", n => new Document().AddSection().AddSpacer(n).Height, NoSizeOrEndless, 0, 20, Inf),
        ["Spacer.Height"] = () => Set("The height of a spacer", new Spacer(5), (s, n) => s.Height = n, s => s.Height, NoSizeOrEndless, 0, 20, Inf),
        ["ImageBlock.Width"] = () => Set("The width of an image", new ImageBlock(PdfImage.FromFile(Asset("logo.png"))), (i, n) => i.Width = n, i => i.Width, NoSizeOrEndless, 0, 20, Inf),
        ["Chart.Height"] = () => Set("The height of a chart", AChart(), (o, n) => o.Height = n, o => o.Height, NoSize, 0, 20, Most),
        ["Chart.Width"] = () => Set("The width of a chart", AChart(), (o, n) => o.Width = n, o => o.Width, NoSizeOrEndless, 0, 20, Inf),
        ["Chart.SpaceBefore"] = () => Set("The space above a chart", AChart(), (o, n) => o.SpaceBefore = n, o => o.SpaceBefore, NoSpace, 0, -6, 12, Inf, 1e300, -Most),
        ["Chart.SpaceAfter"] = () => Set("The space beneath a chart", AChart(), (o, n) => o.SpaceAfter = n, o => o.SpaceAfter, NoSpace, 0, -6, 12, Inf, 1e300, -Most),
        ["QrCodeBlock.Width"] = () => Set("The width of a QR code", new QrCodeBlock("a"), (o, n) => o.Width = n, o => o.Width, NoSizeOrEndless, 0, 20, Inf),
        ["QrCodeBlock.SpaceBefore"] = () => Set("The space above a QR code", new QrCodeBlock("a"), (o, n) => o.SpaceBefore = n, o => o.SpaceBefore, NoSpace, 0, -6, 12, Inf, 1e300, -Most),
        ["QrCodeBlock.SpaceAfter"] = () => Set("The space beneath a QR code", new QrCodeBlock("a"), (o, n) => o.SpaceAfter = n, o => o.SpaceAfter, NoSpace, 0, -6, 12, Inf, 1e300, -Most),
        ["DataMatrixBlock.Width"] = () => Set("The width of a Data Matrix", new DataMatrixBlock("a"), (o, n) => o.Width = n, o => o.Width, NoSizeOrEndless, 0, 20, Inf),
        ["DataMatrixBlock.SpaceBefore"] = () => Set("The space above a Data Matrix", new DataMatrixBlock("a"), (o, n) => o.SpaceBefore = n, o => o.SpaceBefore, NoSpace, 0, -6, 12, Inf, 1e300, -Most),
        ["DataMatrixBlock.SpaceAfter"] = () => Set("The space beneath a Data Matrix", new DataMatrixBlock("a"), (o, n) => o.SpaceAfter = n, o => o.SpaceAfter, NoSpace, 0, -6, 12, Inf, 1e300, -Most),
        ["AddDataMatrix width"] = () => Made("The width of a Data Matrix", "width", n => new Document().AddSection().AddDataMatrix("a", n).Width, NoSizeOrEndless, 0, 20, Inf),
        ["TextFrame.AddDataMatrix width"] = () => Made("The width of a Data Matrix", "width", n => new TextFrame().AddDataMatrix("a", n).Width, NoSizeOrEndless, 0, 20, Inf),
        ["DrawDataMatrix x"] = () => Made("The left edge of a Data Matrix", "x", n => Drawn(g => g.DrawDataMatrix("a", n, 0, 90)), NoPlace, 0, -20, 14, -Most),
        ["DrawDataMatrix y"] = () => Made("The top edge of a Data Matrix", "y", n => Drawn(g => g.DrawDataMatrix("a", 0, n, 90)), NoPlace, 0, -20, 14, -Most),
        ["DrawDataMatrix width"] = () => Made("The width of a Data Matrix", "width", n => Drawn(g => g.DrawDataMatrix("a", 0, 0, n)), NoSize, 0, 20, Most),
        ["AddQrCode width"] = () => Made("The width of a QR code", "width", n => new Document().AddSection().AddQrCode("a", n).Width, NoSizeOrEndless, 0, 20, Inf),
        ["TextFrame.AddQrCode width"] = () => Made("The width of a QR code", "width", n => new TextFrame().AddQrCode("a", n).Width, NoSizeOrEndless, 0, 20, Inf),
        ["DrawQrCode x"] = () => Made("The left edge of a QR code", "x", n => Drawn(g => g.DrawQrCode("a", n, 0, 90)), NoPlace, 0, -20, 14, -Most),
        ["DrawQrCode y"] = () => Made("The top edge of a QR code", "y", n => Drawn(g => g.DrawQrCode("a", 0, n, 90)), NoPlace, 0, -20, 14, -Most),
        ["DrawQrCode width"] = () => Made("The width of a QR code", "width", n => Drawn(g => g.DrawQrCode("a", 0, 0, n)), NoSize, 0, 20, Most),
        ["BarcodeBlock.Width"] = () => Set("The width of a barcode", new BarcodeBlock("a"), (o, n) => o.Width = n, o => o.Width, NoSizeOrEndless, 0, 20, Inf),
        ["BarcodeBlock.Height"] = () => Set("The height of a barcode", new BarcodeBlock("a"), (o, n) => o.Height = n, o => o.Height, NoSize, 0, 20, Most),
        ["BarcodeBlock.SpaceBefore"] = () => Set("The space above a barcode", new BarcodeBlock("a"), (o, n) => o.SpaceBefore = n, o => o.SpaceBefore, NoSpace, 0, -6, 12, Inf, 1e300, -Most),
        ["BarcodeBlock.SpaceAfter"] = () => Set("The space beneath a barcode", new BarcodeBlock("a"), (o, n) => o.SpaceAfter = n, o => o.SpaceAfter, NoSpace, 0, -6, 12, Inf, 1e300, -Most),
        ["AddBarcode width"] = () => Made("The width of a barcode", "width", n => new Document().AddSection().AddBarcode("a", width: n).Width, NoSizeOrEndless, 0, 20, Inf),
        ["AddBarcode height"] = () => Made("The height of a barcode", "height", n => new Document().AddSection().AddBarcode("a", height: n).Height, NoSize, 0, 20, Most),
        ["TextFrame.AddBarcode width"] = () => Made("The width of a barcode", "width", n => new TextFrame().AddBarcode("a", width: n).Width, NoSizeOrEndless, 0, 20, Inf),
        ["TextFrame.AddBarcode height"] = () => Made("The height of a barcode", "height", n => new TextFrame().AddBarcode("a", height: n).Height, NoSize, 0, 20, Most),
        ["DrawBarcode x"] = () => Made("The left edge of a barcode", "x", n => Drawn(g => g.DrawBarcode("a", BarcodeType.Code128, n, 0, 90, 50)), NoPlace, 0, -20, 14, -Most),
        ["DrawBarcode y"] = () => Made("The top edge of a barcode", "y", n => Drawn(g => g.DrawBarcode("a", BarcodeType.Code128, 0, n, 90, 50)), NoPlace, 0, -20, 14, -Most),
        ["DrawBarcode width"] = () => Made("The width of a barcode", "width", n => Drawn(g => g.DrawBarcode("a", BarcodeType.Code128, 0, 0, n, 50)), NoSize, 0, 20, 1e6),
        ["DrawBarcode height"] = () => Made("The height of a barcode", "height", n => Drawn(g => g.DrawBarcode("a", BarcodeType.Code128, 0, 0, 90, n)), NoSize, 0, 20, 1e6),
        ["TextFrame.Width"] = () => Set("The width of a text frame", new TextFrame(), (f, n) => f.Width = n, f => f.Width, NoWidth, 0, 20, 1e300),
        ["TextFrame.Height"] = () => Set("The height of a text frame", new TextFrame(), (f, n) => f.Height = n, f => f.Height, NoWidth, 0, 20, 1e300),
        ["TableRow.Height"] = () => Set("The height of a table row", new TableRow(), (r, n) => r.Height = n, r => r.Height, NoHeight, 0, -5, 20, Most, Inf),
        ["Paragraph.LineSpacing"] = () => Set("The line spacing of a paragraph", new Paragraph(), (p, n) => p.LineSpacing = n, p => p.LineSpacing, NoSize, 0, 1.5, Most),
        ["ParagraphStyle.LineSpacing"] = () => Set("The line spacing of a paragraph", new Document().Styles.Add("Own"), (p, n) => p.LineSpacing = n, p => p.LineSpacing, NoSize, 0, 1.5, Most),
        ["Paragraph.LineHeight"] = () => Set("The line height of a paragraph", new Paragraph(), (p, n) => p.LineHeight = n, p => p.LineHeight ?? 0, [-1, -0.001, Nan, Inf, 14_400.5, Beyond], 0, 0.001, 14, 14_400),
        ["ParagraphStyle.LineHeight"] = () => Set("The line height of a paragraph", new Document().Styles.Add("Own"), (p, n) => p.LineHeight = n, p => p.LineHeight, [-1, -0.001, Nan, Inf, 14_400.5, Beyond], 0, 14, 14_400),
        ["Paragraph.RightIndent"] = () => Set("The right indent of a paragraph", new Paragraph(), (p, n) => p.RightIndent = n, p => p.RightIndent, NotFinite, 0, -20, 14),
        ["ParagraphStyle.RightIndent"] = () => Set("The right indent of a paragraph", new Document().Styles.Add("Own"), (p, n) => p.RightIndent = n, p => p.RightIndent, NotFinite, 0, -20, 14),
        ["Paragraph.Padding"] = () => Set("The padding of a paragraph", new Paragraph(), (p, n) => p.Padding = n, p => p.Padding, [Nan, Inf, -Inf, Beyond], 0, -8, 14),
        ["ParagraphStyle.Padding"] = () => Set("The padding of a paragraph", new Document().Styles.Add("Own"), (p, n) => p.Padding = n, p => p.Padding, [Nan, Inf, -Inf, Beyond], 0, -8, 14),
        ["Paragraph.SpaceBefore"] = () => Set("The space above a paragraph", new Paragraph(), (o, n) => o.SpaceBefore = n, o => o.SpaceBefore, NoSpace, 0, -6, 12, Inf, 1e300, -Most),
        ["Paragraph.SpaceAfter"] = () => Set("The space beneath a paragraph", new Paragraph(), (o, n) => o.SpaceAfter = n, o => o.SpaceAfter, NoSpace, 0, -6, 12, Inf, 1e300, -Most),
        ["Paragraph.LeftIndent"] = () => Set("The left indent of a paragraph", new Paragraph(), (o, n) => o.LeftIndent = n, o => o.LeftIndent, NoPlace, 0, -20, 14, Most, -Most),
        ["Paragraph.FirstLineIndent"] = () => Set("The indent of the first line of a paragraph", new Paragraph(), (o, n) => o.FirstLineIndent = n, o => o.FirstLineIndent, NoPlace, 0, -20, 14, Most, -Most),
        ["ParagraphStyle.SpaceBefore"] = () => Set("The space above a paragraph", new Document().Styles.Add("Own"), (o, n) => o.SpaceBefore = n, o => o.SpaceBefore, NoSpace, 0, -6, 12, Inf, 1e300, -Most),
        ["ParagraphStyle.SpaceAfter"] = () => Set("The space beneath a paragraph", new Document().Styles.Add("Own"), (o, n) => o.SpaceAfter = n, o => o.SpaceAfter, NoSpace, 0, -6, 12, Inf, 1e300, -Most),
        ["ParagraphStyle.LeftIndent"] = () => Set("The left indent of a paragraph", new Document().Styles.Add("Own"), (o, n) => o.LeftIndent = n, o => o.LeftIndent, NoPlace, 0, -20, 14, Most, -Most),
        ["ParagraphStyle.FirstLineIndent"] = () => Set("The indent of the first line of a paragraph", new Document().Styles.Add("Own"), (o, n) => o.FirstLineIndent = n, o => o.FirstLineIndent, NoPlace, 0, -20, 14, Most, -Most),
        ["HorizontalLine.SpaceBefore"] = () => Set("The space above a horizontal line", new HorizontalLine(), (o, n) => o.SpaceBefore = n, o => o.SpaceBefore, NoSpace, 0, -6, 12, Inf, 1e300, -Most),
        ["HorizontalLine.SpaceAfter"] = () => Set("The space beneath a horizontal line", new HorizontalLine(), (o, n) => o.SpaceAfter = n, o => o.SpaceAfter, NoSpace, 0, -6, 12, Inf, 1e300, -Most),
        ["ImageBlock.SpaceBefore"] = () => Set("The space above an image", new ImageBlock(PdfImage.FromFile(Asset("logo.png"))), (o, n) => o.SpaceBefore = n, o => o.SpaceBefore, NoSpace, 0, -6, 12, Inf, 1e300, -Most),
        ["ImageBlock.SpaceAfter"] = () => Set("The space beneath an image", new ImageBlock(PdfImage.FromFile(Asset("logo.png"))), (o, n) => o.SpaceAfter = n, o => o.SpaceAfter, NoSpace, 0, -6, 12, Inf, 1e300, -Most),
        ["Table.SpaceBefore"] = () => Set("The space above a table", new Table(), (o, n) => o.SpaceBefore = n, o => o.SpaceBefore, NoSpace, 0, -6, 12, Inf, 1e300, -Most),
        ["Table.SpaceAfter"] = () => Set("The space beneath a table", new Table(), (o, n) => o.SpaceAfter = n, o => o.SpaceAfter, NoSpace, 0, -6, 12, Inf, 1e300, -Most),
        ["SideBySide.SpaceBefore"] = () => Set("The space above boxes", new SideBySide(), (o, n) => o.SpaceBefore = n, o => o.SpaceBefore, NoSpace, 0, -6, 12, Inf, 1e300, -Most),
        ["SideBySide.SpaceAfter"] = () => Set("The space beneath boxes", new SideBySide(), (o, n) => o.SpaceAfter = n, o => o.SpaceAfter, NoSpace, 0, -6, 12, Inf, 1e300, -Most),
        ["SideBySide.Gap"] = () => Set("The gap between two boxes", new SideBySide(), (o, n) => o.Gap = n, o => o.Gap, NoSize, 0, 6, Most),
        ["SideBySide.AddBox width"] = () => Made("The width of a box", "width", n => new SideBySide().AddBox(n).Width, NoSize, 0, 20, Most),
        ["Box.Width"] = () => Set("The width of a box", new SideBySide().AddBox(), (o, n) => o.Width = n, o => o.Width, NoSize, 0, 20, Most),
        ["Box.Padding"] = () => Set("The padding of a box", new SideBySide().AddBox(), (o, n) => o.Padding = n, o => o.Padding, NoSize, 0, 6, Most),
        ["TextFrame.Left"] = () => Set("The place of a text frame from the left", new TextFrame(), (o, n) => o.Left = n, o => o.Left, NoPlace, 0, -20, 14, Most, -Most),
        ["TextFrame.Top"] = () => Set("The place of a text frame from the top", new TextFrame(), (o, n) => o.Top = n, o => o.Top, NoPlace, 0, -20, 14, Most, -Most),
        ["TextFrame.Padding"] = () => Set("The padding of a text frame", new TextFrame(), (o, n) => o.Padding = n, o => o.Padding, NoSize, 0, 6, Most),
        ["Table.CellPadding"] = () => Set("The padding of the cells of a table", new Table(), (o, n) => o.CellPadding = n, o => o.CellPadding, NoSize, 0, 6, Most),
        ["TableColumn.Weight"] = () => Set("The weight of a table column", new TableColumn(), (o, n) => o.Weight = n, o => o.Weight, NoWidth, 0, 0.5, 3, 1e300),
        ["TableRow.MinHeight"] = () => Set("The least height of a table row", new TableRow(), (o, n) => o.MinHeight = n, o => o.MinHeight, [Nan, Inf, -Inf, Beyond], 0, -5, 20),
        ["PageSetup.HeaderDistance"] = () => Set("The distance of the header", new PageSetup(), (o, n) => o.HeaderDistance = n, o => o.HeaderDistance, NoPlace, 0, -5, 20, Most, -Most),
        ["PageSetup.FooterDistance"] = () => Set("The distance of the footer", new PageSetup(), (o, n) => o.FooterDistance = n, o => o.FooterDistance, NoPlace, 0, -5, 20, Most, -Most),
        ["Margins, all"] = () => Made("The margin", "all", n => new Margins(n).Left, NoSize, 0, 14, Most),
        ["AddTextFrame left"] = () => Made("The place of a text frame from the left", "left", n => new Document().AddSection().AddTextFrame(n, 1).Left, NoPlace, 0, -5, Most, -Most),
        ["AddTextFrame top"] = () => Made("The place of a text frame from the top", "top", n => new Document().AddSection().AddTextFrame(1, n).Top, NoPlace, 0, -5, Most, -Most),
        ["AddTextFrame width"] = () => Made("The width of a text frame", "width", n => new Document().AddSection().AddTextFrame(1, 1, n).Width, NoWidth, 0, 20, 1e300),
        ["AddImage width"] = () => Made("The width of an image", "width", n => new Document().AddSection().AddImage(PdfImage.FromFile(Asset("logo.png")), n).Width, NoSizeOrEndless, 0, 20, Inf),
        ["Margins.Top"] = () => Made("The Top margin", "Top", n => new Margins(n, 1, 1, 1).Top, NoSize, 0, 14, Most),
        ["Margins.Right"] = () => Made("The Right margin", "Right", n => new Margins(1, n, 1, 1).Right, NoSize, 0, 14, Most),
        ["Margins.Bottom"] = () => Made("The Bottom margin", "Bottom", n => new Margins(1, 1, n, 1).Bottom, NoSize, 0, 14, Most),
        ["Margins.Left"] = () => Made("The Left margin", "Left", n => (new Margins(1) with { Left = n }).Left, NoSize, 0, 14, Most),
        ["TabStop"] = () => Made("The position of a tab stop", "Position", n => new TabStop(n).Position, NotANumber, 0, -5, 100, Inf),
        ["TabStop with"] = () => Made("The position of a tab stop", "Position", n => (new TabStop(5) with { Position = n }).Position, NotANumber, 0, -5, 100, Inf),
        ["AddLink x"] = () => Made("A number of the area of a link", "area", n => LinkOf(new PdfRect(n, 0, 1, 1), 0), NotInFile, 0, -5, 1e17, MostInFile, -MostInFile),
        ["AddLink y"] = () => Made("A number of the area of a link", "area", n => LinkOf(new PdfRect(0, n, 1, 1), 0), NotInFile, 0, -5, 1e17, MostInFile, -MostInFile),
        ["AddLink width"] = () => Made("A number of the area of a link", "area", n => LinkOf(new PdfRect(0, 0, n, 1), 0), NotInFile, 0, -5, 1e17, MostInFile, -MostInFile),
        ["AddLink height"] = () => Made("A number of the area of a link", "area", n => LinkOf(new PdfRect(0, 0, 1, n), 0), NotInFile, 0, -5, 1e17, MostInFile, -MostInFile),
        ["AddLink target"] = () => Made("The place on the page that a link leads to", "targetTop", n => LinkOf(new PdfRect(0, 0, 1, 1), n), NotInFile, 0, -5, 1e17, MostInFile, -MostInFile),
        ["Outline.Add"] = () => { var doc = new PdfDocument(); var page = doc.AddPage(); return Made("The place on the page that a bookmark leads to", "top", n => doc.Outline.Add("a", page, n).Top, NotInFile, 0, -5, 1e17, MostInFile, -MostInFile, 300); },
        ["PdfOutlineItem.Top"] = () => Set("The place on the page that a bookmark leads to", new PdfOutlineItem("a", new PdfDocument().AddPage()), (i, n) => i.Top = n, i => i.Top, NotInFile, 0, -5, 1e17, MostInFile, -MostInFile, 300),
    };

    /// <summary>Draws on a page; what is refused leaves nothing on it.</summary>
    private static double? Drawn(Action<PdfGraphics> draw)
    {
        var g = new PdfDocument().AddPage().Graphics;
        string before = g.ContentSoFar;
        try { draw(g); }
        catch (ArgumentOutOfRangeException)
        {
            Equal(before, g.ContentSoFar, "the page;");
            throw;
        }
        return null;
    }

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

    private static Chart AChart() => Chart.Bar(null, new[] { 1 }, i => i, i => i);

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
            if (place.Give(number) is { } kept) Equal(number, kept, name);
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
        var style = new TextStyle { FontSize = 5 };
        style.FontSize = null;
        Equal<double?>(null, style.FontSize);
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

    /// <summary>The level of a heading was moved to the nearest of 1 to 6, and an item of a list was put beside the paper (NUXPDF-315).</summary>
    [Theory]
    [InlineData("heading", 1, 6)]
    [InlineData("bullet", 0, 19)]
    [InlineData("number", 0, 19)]
    public static void ALevelThatThereIsNotIsRefusedAndNothingIsAdded(string what, int first, int last)
    {
        var section = new Document().AddSection();
        Paragraph Add(int level) => what switch { "heading" => section.AddHeading("a", level), "bullet" => section.AddBullet("a", level), _ => section.AddNumbered(1, "a", level) };
        foreach (int level in new[] { int.MinValue, first - 1, last + 1, int.MaxValue })
        {
            var refused = Assert.Throws<ArgumentOutOfRangeException>(() => Add(level));
            Equal("level", refused.ParamName);
            True(refused.Message.Contains($"{first}, ") && refused.Message.Contains($" to {last}."), "the range is named: " + refused.Message);
        }
        Equal(0, section.Blocks.Count);
        Add(first);
        Add(last);
        Equal(2, section.Blocks.Count);
    }

    /// <summary>What a text of strangers holds, and a level that goes on from a heading of level 6, is no error of the program.</summary>
    [Fact]
    public static void MarkdownIsNeverRefusedForItsLevels()
    {
        var text = new System.Text.StringBuilder("####### a\n\n###### b\n\n# c\n\n###### d\n\n");
        for (int i = 0; i < 60; i++) text.Append(' ', 2 * i).Append("- item\n");
        text.Append('\n').Append('>', 60).Append(" quoted\n\n999999999. last\n");
        foreach (int level in new[] { -3, 1, 6, 7 })
        {
            var doc = new Document();
            doc.AddSection().AddMarkdown(text.ToString(), headingLevel: level);
            True(doc.ToArray().Length > 0 && doc.ToRtf().Length > 0, "it is laid out");
        }
    }
}
