using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>
/// Reference document 1, the sheets of mailing labels of samples/Reference/MailingLabels.cs. A label that is
/// printed a point too far to one side is on the wrong label, so the tests measure the saved file: where the
/// text of each label starts, and that nothing is painted outside a label.
/// </summary>
public static class ReferenceLabelTests
{
    // The label stock, as its maker gives it: US Letter, two labels across and five down, each 4 by 2 inches,
    // half an inch above the first row, 0.156 inch at each side and 0.188 inch between the two columns.
    private const double Inch = 72;
    private const double LabelWidth = 4 * Inch, LabelHeight = 2 * Inch;
    private const double Above = 0.5 * Inch, AtTheSide = 0.156 * Inch, Between = 0.188 * Inch;
    private const int Across = 2, Down = 5, Sheets = 3;

    // What the builder decides: the text starts a quarter of an inch inside its label, and the first line, the
    // name, is 18 points high.
    private const double Inset = 0.25 * Inch, FirstLineHeight = 18;

    /// <summary>How far a position may be from where the stock puts it.</summary>
    private const double Tolerance = 0.5;

    /// <summary>The too-long address is the third of the second sheet: the left label of its second row.</summary>
    private const int LongAddress = 12;

    private static ReferenceDocuments.Built Labels => ReferenceDocuments.Get(ReferenceDocuments.Labels);

    /// <summary>Where the stock has a label on its sheet.</summary>
    private static PdfRect LabelAt(int column, int row) =>
        new(AtTheSide + column * (LabelWidth + Between), Above + row * LabelHeight, LabelWidth, LabelHeight);

    private static bool Inside(PdfRect inner, PdfRect outer, double slack = 0.01) =>
        inner.X >= outer.X - slack && inner.Right <= outer.Right + slack && inner.Y >= outer.Y - slack && inner.Bottom <= outer.Bottom + slack;

    /// <summary>
    /// The runs of text of each label of a sheet, in the order they are drawn. A run belongs to the label it
    /// starts in, and a run that is clipped belongs to the label it is clipped to.
    /// </summary>
    private static List<PageContent.Text>[,] TextByLabel(PageContent sheet)
    {
        var byLabel = new List<PageContent.Text>[Across, Down];
        for (int column = 0; column < Across; column++)
            for (int row = 0; row < Down; row++) byLabel[column, row] = new();
        foreach (var text in sheet.Texts)
        {
            bool placed = false;
            for (int column = 0; column < Across; column++)
                for (int row = 0; row < Down; row++)
                {
                    var label = LabelAt(column, row);
                    bool here = text.Clip is { } clip ? Inside(clip, label) : text.X >= label.X && text.X < label.Right && text.Y >= label.Y && text.Y < label.Bottom;
                    if (!here) continue;
                    byLabel[column, row].Add(text);
                    placed = true;
                }
            Assert.True(placed, $"\"{text.Value}\" at {text.X:0.###}, {text.Y:0.###} starts in no label, or is clipped to something that is not a label.");
        }
        return byLabel;
    }

    [Fact]
    public static void TheStockFillsTheWidthOfTheSheet()
    {
        // The numbers above describe a sheet: two labels, the gap and the two sides are 8.5 inches.
        Near(ReferenceDocuments.LetterWidth, LabelAt(1, 0).Right + AtTheSide);
        Near(ReferenceDocuments.LetterHeight, LabelAt(0, Down - 1).Bottom + 0.5 * Inch);
    }

    [Fact]
    public static void ThirtyAddressesAreThreeSheetsOfLetterPaper()
    {
        Equal(Sheets * Across * Down, MailingLabels.Addresses().Count);
        Equal(Sheets, Labels.Pages.Count);
        foreach (var sheet in Labels.Pages)
            Equal((ReferenceDocuments.LetterWidth, ReferenceDocuments.LetterHeight), (sheet.Width, sheet.Height));
        // Every address has three to five lines.
        Assert.All(MailingLabels.Addresses(), lines => Assert.InRange(lines.Length, 3, 5));
    }

    [Fact]
    public static void TheFirstLineOfEveryLabelStartsWhereTheStockPutsIt()
    {
        var addresses = MailingLabels.Addresses();
        for (int sheet = 0; sheet < Sheets; sheet++)
        {
            var byLabel = TextByLabel(Labels.Pages[sheet]);
            for (int row = 0; row < Down; row++)
                for (int column = 0; column < Across; column++)
                {
                    string[] address = addresses[sheet * Across * Down + row * Across + column];
                    var label = LabelAt(column, row);
                    string where = $"Sheet {sheet + 1}, row {row + 1}, column {column + 1}:";
                    Assert.True(byLabel[column, row].Count > 0, $"{where} the label is empty.");

                    // The name. The one of the long address takes two lines, and its first line is its start.
                    var first = byLabel[column, row][0];
                    Assert.True(address[0].StartsWith(first.Value, StringComparison.Ordinal) && first.Value.Length > 10,
                        $"{where} the first line is \"{first.Value}\", and the address starts with \"{address[0]}\".");
                    Equal((14.0, "Arimo-Bold", PdfColor.Black), (first.Size, first.Font, first.Color), where);

                    // Its top-left corner: the left end of the run, and the top of the 18 points that the line is high.
                    double left = first.X, top = first.TopOfLine(FirstLineHeight);
                    Assert.True(Math.Abs(left - (label.X + Inset)) <= Tolerance && Math.Abs(top - (label.Y + Inset)) <= Tolerance,
                        $"{where} the first line starts at {left:0.###}, {top:0.###}. A quarter of an inch inside the label is {label.X + Inset:0.###}, {label.Y + Inset:0.###}.");
                }
        }
    }

    [Fact]
    public static void EveryLineOfALabelStartsAtTheSameLeftEdge()
    {
        foreach (var sheet in Labels.Pages)
        {
            var byLabel = TextByLabel(sheet);
            for (int row = 0; row < Down; row++)
                for (int column = 0; column < Across; column++)
                    Assert.All(byLabel[column, row], text => Near(LabelAt(column, row).X + Inset, text.X, $"\"{text.Value}\" starts at"));
        }
    }

    [Fact]
    public static void NothingIsPaintedOutsideALabel()
    {
        int clipped = 0;
        for (int sheet = 0; sheet < Sheets; sheet++)
        {
            var byLabel = TextByLabel(Labels.Pages[sheet]);
            for (int row = 0; row < Down; row++)
                for (int column = 0; column < Across; column++)
                {
                    var label = LabelAt(column, row);
                    foreach (var text in byLabel[column, row])
                    {
                        // Either the whole run is inside the label, from its ascent to its descent, or the page
                        // content cuts it off at the edges of the label.
                        if (text.Clip is { } clip) { Assert.True(Inside(clip, label), $"\"{text.Value}\" is clipped to more than its label."); clipped++; }
                        else Assert.True(Inside(text.Box, label), $"\"{text.Value}\" on sheet {sheet + 1} reaches outside its label: {text.Box} against {label}.");
                        // And it keeps the quarter of an inch at the right as well.
                        Assert.True(text.Right <= label.Right - Inset + 0.01, $"\"{text.Value}\" on sheet {sheet + 1} ends at {text.Right:0.###}, past the inset of its label.");
                    }
                }
            // The sheet has nothing but the text of the labels: no lines, no shading, no pictures.
            Equal((0, 0, 0), (Labels.Pages[sheet].Lines.Count, Labels.Pages[sheet].Fills.Count, Labels.Pages[sheet].Pictures.Count), $"Sheet {sheet + 1}:");
        }
        Assert.True(clipped > 0, "No text is clipped, so the long address was not put to the test.");
    }

    [Fact]
    public static void TheAddressThatIsTooLongIsCutOffAtItsLabelAndTheDocumentSaysSo()
    {
        // The second sheet, second row, left label.
        const int sheet = LongAddress / (Across * Down), row = LongAddress % (Across * Down) / Across, column = LongAddress % Across;
        var label = LabelAt(column, row);
        var texts = TextByLabel(Labels.Pages[sheet])[column, row];

        // It is too long: its last line reaches beneath the label, and that is why it is clipped.
        Assert.All(texts, text => Assert.True(text.Clip is { } clip && Inside(clip, label) && Inside(label, clip), $"\"{text.Value}\" is not clipped to its label."));
        Assert.True(texts.Max(text => text.Box.Bottom) > label.Bottom, "The long address fits its label after all.");
        // Only that label is clipped.
        for (int s = 0; s < Sheets; s++)
            Equal(s == sheet ? texts.Count : 0, Labels.Pages[s].Texts.Count(text => text.Clip is not null), $"Clipped runs on sheet {s + 1}:");

        // The label beneath it is where the stock has it: that is the point of a row of an exact height.
        var beneath = TextByLabel(Labels.Pages[sheet])[column, row + 1][0];
        Assert.True(Math.Abs(beneath.TopOfLine(FirstLineHeight) - (LabelAt(column, row + 1).Y + Inset)) <= Tolerance, "The label beneath the long address has moved.");

        var warning = Assert.Single(Labels.Warnings);
        Equal(LayoutWarningKind.ContentClipped, warning.Kind);
        Equal(sheet + 1, warning.PageNumber);
        Assert.Contains("Dr. Casey Coldwater", warning.Message);
    }

    [Fact]
    public static void PrintScalingIsSwitchedOffInTheSavedFile()
    {
        var saved = PdfDocument.Open(Labels.Pdf);

        // A viewer that scales the page to the printable area of the printer moves every label.
        Equal("None", saved.Catalog.GetDict("ViewerPreferences")?.GetName("PrintScaling"), "/ViewerPreferences /PrintScaling:");
        True(!saved.PrintScaling, "The saved file asks for printing at exact size.");

        // The other documents do not ask for it, so the entry is the builder's doing.
        var form = PdfDocument.Open(ReferenceDocuments.Get(ReferenceDocuments.Form).Pdf);
        True(form.Catalog.GetDict("ViewerPreferences")?.Get("PrintScaling") is null, "The form has no /PrintScaling entry.");
        True(form.PrintScaling, "A document that does not ask leaves print scaling to the viewer.");
    }

    [Fact]
    public static void AnotherReaderFindsEveryAddressOnItsSheetInTheOrderOfTheLabels()
    {
        var addresses = MailingLabels.Addresses();
        for (int sheet = 0; sheet < Sheets; sheet++)
        {
            string text = IndependentReader.TextOf(Labels.Pdf, page: sheet + 1);
            var onSheet = addresses.Skip(sheet * Across * Down).Take(Across * Down).ToList();

            // The first line of every label, each after the one before it.
            int from = 0;
            foreach (string[] address in onSheet)
            {
                int at = text.IndexOf(address[0], from, StringComparison.Ordinal);
                Assert.True(at >= 0, $"Sheet {sheet + 1}: \"{address[0]}\" is not in the text after position {from}. The text is: {text}");
                from = at + address[0].Length;
            }
            // And the whole sheet is its ten addresses, with the long one in full although part of it is cut off.
            Assert.Equal(string.Join(" ", onSheet.SelectMany(lines => lines)), text);
        }
    }
}
