using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static NewFormFieldTests;
using static TestSupport;

/// <summary>NUXPDF-189: where new form fields stand: between blocks, in lines, cells, headers, frames and at fixed places, and what happens at a page break.</summary>
public static class NewFormFieldLayoutTests
{
    // A Letter page with margins of an inch: the text is 468 points wide, from 72 to 540.
    private const double Left = 72, Right = 540;

    private static double RightOf((int Page, double X, double Y, double Width, double Height) place) => place.X + place.Width;

    /// <summary>The page with each text on it and where it starts, from the bottom left.</summary>
    private static (int Page, double X, double Y) TextAt(PdfDocument pdf, string text)
    {
        for (int i = 0; i < pdf.Pages.Count; i++)
            foreach (Match m in Regex.Matches(ContentOf(pdf.Pages[i]), @"1 0 0 -1 (\S+) (\S+) Tm \((.*?)\) Tj"))
                if (m.Groups[3].Value.Trim() == text) return (i + 1, Of(m.Groups[1]), pdf.Pages[i].Height - Of(m.Groups[2]));
        throw new Exception($"\"{text}\" is not on a page");
        static double Of(Group g) => double.Parse(g.Value, System.Globalization.CultureInfo.InvariantCulture);
    }

    private static PdfDocument WithHelvetica(Action<Document, Section> build, params LayoutWarningKind[] warnings)
    {
        var doc = new Document { Font = PdfFontFamily.Helvetica };
        build(doc, doc.AddSection());
        var pdf = RoundTrip(doc.Render());
        Equal(string.Join(", ", warnings), string.Join(", ", doc.Warnings.Select(warning => warning.Kind)), "warnings");
        return pdf;
    }

    // ---- between blocks ---------------------------------------------------------------------------------

    [Fact]
    public static void AFieldBetweenBlocksIsAsWideAsTheTextWithItsLabelAbove()
    {
        var pdf = WithHelvetica((_, section) =>
        {
            section.AddParagraph("Before");
            section.AddTextField("a", "Label");
            section.Add(new TextField("b") { Width = 100 });
            section.Add(new TextField("c") { Width = 9000 });
            section.AddParagraph("After");
        });
        var a = Places(pdf, "a").Single();
        Near(Left, a.X, "left"); Near(Right, RightOf(a), "right");
        var label = TextAt(pdf, "Label");
        True(label.Y > a.Y + a.Height && label.Y < a.Y + a.Height + 8, "the label is just above it");
        True(TextAt(pdf, "Before").Y > label.Y + 8, "and beneath what is before");
        Near(100, Places(pdf, "b").Single().Width, "its own width");
        Near(Right - Left, Places(pdf, "c").Single().Width, "no wider than the room");
        True(TextAt(pdf, "After").Y < Places(pdf, "c").Single().Y, "what follows is beneath");
        True(Places(pdf, "b").Single().Y + 20 < a.Y, "each beneath the one before");
    }

    [Fact]
    public static void TheHeightFollowsTheTextAndTheLines()
    {
        var pdf = WithHelvetica((_, section) =>
        {
            foreach (double size in new[] { 8.0, 10, 20 }) section.Add(new TextField("t" + size) { TextStyle = { FontSize = size } });
            section.Add(new TextField("lines") { Lines = 4, TextStyle = { FontSize = 10 }, Value = "1\n2\n3\n4" });
            section.Add(new CheckBox("box") { TextStyle = { FontSize = 10 } });
        });
        foreach (double size in new[] { 8.0, 10, 20 }) Near(size * 1.15 + 7, Places(pdf, "t" + size).Single().Height, "one line");
        Near(4 * 11.5 + 6, Places(pdf, "lines").Single().Height, "four lines");
        Near(10.2, Places(pdf, "box").Single().Height, "a box");
        Near(10.2, Places(pdf, "box").Single().Width, "a box is square");
        Equal(4, Regex.Matches(Drawing(WidgetsOn(pdf.Pages[0]).Single(widget => NameOf(widget) == "lines")), @"\) Tj").Count, "all four lines are drawn");
        Equal(0, pdf.Warnings.Count);
    }

    [Fact]
    public static void AWrappedLabelBesideABoxHangs()
    {
        string many = string.Join(' ', Enumerable.Repeat("words", 60));
        var pdf = WithHelvetica((_, section) => section.AddCheckBox("box", "Start " + many));
        var xs = Regex.Matches(ContentOf(pdf.Pages[0]), @"1 0 0 -1 (\S+) (\S+) Tm").Select(m => m.Groups[1].Value).Distinct().ToList();
        Equal(1, xs.Count, "every line starts at the same place: " + string.Join(", ", xs));
        True(double.Parse(xs[0], System.Globalization.CultureInfo.InvariantCulture) > RightOf(Places(pdf, "box").Single()) + 2, "beside the box");
    }

    // ---- in a line of text ------------------------------------------------------------------------------

    [Fact]
    public static void AFieldInALineTakesWhatIsLeft()
    {
        var pdf = WithHelvetica((_, section) =>
        {
            section.AddParagraph("One: ").AddTextField("one");
            section.AddParagraph("Two: ").AddTextField("two").AddText(" and ").AddDropDown("three", ["a"]).AddText(" end");
            section.AddParagraph("Fixed: ").AddTextField("fixed", 100).AddText(" after");
        });
        Near(Right, RightOf(Places(pdf, "one").Single()), "up to the edge");
        Near(Places(pdf, "two").Single().Width, Places(pdf, "three").Single().Width, "two share the line");
        var end = TextAt(pdf, "end");
        True(end.X > RightOf(Places(pdf, "three").Single()) - 0.01 && end.X > Right - 30, "the text after them ends at the edge");
        Near(100, Places(pdf, "fixed").Single().Width);
        // The text stands on the line that the text in the field stands on.
        True(TextAt(pdf, "end").Y is var line && line > Places(pdf, "two").Single().Y + 2 && line < Places(pdf, "two").Single().Y + 8, "the field is around the line");
    }

    [Fact]
    public static void AFieldThatHasNoRoomGoesToTheNextLine()
    {
        string many = string.Join(' ', Enumerable.Repeat("word", 17));
        var pdf = WithHelvetica((_, section) =>
        {
            section.AddParagraph(many + ": ").AddTextField("a");                                     // less than 72 points are left
            section.AddParagraph(many + ": ").AddTextField("b", 300);
            section.AddParagraph("").AddField(new TextField("c") { Width = 300 }).AddField(new TextField("d") { Width = 300 });
        });
        foreach (string name in new[] { "a", "b", "c", "d" }) Near(Left, Places(pdf, name).Single().X, name + " starts a line");
        Near(Right, RightOf(Places(pdf, "a").Single()), "all of the next line");
        var (c, d) = (Places(pdf, "c").Single(), Places(pdf, "d").Single());
        True(c.Y >= d.Y + d.Height + 2, "the borders of lines beneath one another do not touch");
    }

    [Theory]
    [InlineData(TextAlignment.Left)]
    [InlineData(TextAlignment.Center)]
    [InlineData(TextAlignment.Right)]
    [InlineData(TextAlignment.Justify)]
    public static void FieldsFollowTheAlignmentOfTheParagraph(TextAlignment alignment)
    {
        var pdf = WithHelvetica((_, section) => section.AddParagraph("").AddField(new TextField("a") { Width = 100, Value = "x" }).Alignment = alignment);
        var place = Places(pdf, "a").Single();
        Near(alignment switch { TextAlignment.Center => 256, TextAlignment.Right => 440, _ => Left }, place.X);
        Equal(alignment switch { TextAlignment.Center => 1, TextAlignment.Right => 2, _ => 0 }, WidgetsOn(pdf.Pages[0]).Single().GetInt("Q"), "and so does what is typed");
    }

    [Fact]
    public static void AFieldAfterATabAndInAList()
    {
        var pdf = WithHelvetica((_, section) =>
        {
            var tabbed = section.AddParagraph("Name:");
            tabbed.TabStops.Add(new TabStop(120));
            tabbed.AddTab().AddTextField("tabbed");
            section.AddBullet("Item: ").AddTextField("item");
            section.AddNumbered(1, "").AddTextField("numbered");
        });
        Near(Left + 120, Places(pdf, "tabbed").Single().X, "at the tab stop");
        foreach (string name in new[] { "tabbed", "item", "numbered" }) Near(Right, RightOf(Places(pdf, name).Single()), name);
    }

    [Fact]
    public static void AFieldInALineOfExactHeightIsNotCutOff()
    {
        var pdf = WithHelvetica((_, section) =>
        {
            for (int i = 0; i < 3; i++) section.AddParagraph("Line ").AddTextField("a" + i).LineHeight = 10;
        });
        var places = Enumerable.Range(0, 3).Select(i => Places(pdf, "a" + i).Single()).ToList();
        for (int i = 1; i < 3; i++) True(places[i].Y + places[i].Height < places[i - 1].Y, "none is over another");
    }

    [Fact]
    public static void AParagraphWithNothingButAFieldIsNoEmptyLine()
    {
        // At the top of a page an empty paragraph is left out in some places. A field never is.
        var pdf = WithHelvetica((_, section) => { section.AddParagraph().AddTextField("a"); section.AddPageBreak(); section.AddParagraph().AddCheckBox("b"); });
        Equal((1, 2), (Places(pdf, "a").Single().Page, Places(pdf, "b").Single().Page));
    }

    [Theory]
    [InlineData(71, false)]
    [InlineData(73, true)]
    public static void AFieldWithoutAWidthStaysWhereTheLineHas72PointsLeft(double left, bool stays)
    {
        var pdf = WithHelvetica((_, section) => section.AddParagraph("").AddField(new TextField("before") { Width = 468 - left }).AddTextField("a"));
        var place = Places(pdf, "a").Single();
        Near(stays ? left : 468, place.Width);
        Equal(stays, Math.Abs(place.Y - Places(pdf, "before").Single().Y) < 0.1);
    }

    [Fact]
    public static void AFieldBeforeATabKeepsItsLeastWidth()
    {
        var pdf = WithHelvetica((_, section) =>
        {
            var paragraph = section.AddParagraph("");
            paragraph.TabStops.Add(new TabStop(200));
            paragraph.AddTextField("before").AddTab().AddTextField("after");
        });
        Near(72, Places(pdf, "before").Single().Width);
        Near(Left + 200, Places(pdf, "after").Single().X);
        Near(268, Places(pdf, "after").Single().Width);
    }

    [Theory]
    [InlineData(TabAlignment.Left)]
    [InlineData(TabAlignment.Center)]
    [InlineData(TabAlignment.Right)]
    public static void AFieldAfterATabIsNoWiderThanTheRoom(TabAlignment alignment)
    {
        var pdf = WithHelvetica((_, section) =>
        {
            void Tabbed(Paragraph paragraph, string name)
            {
                paragraph.TabStops.Add(new TabStop(53, alignment));
                paragraph.AddTab().AddTextField(name, 900);
            }
            Tabbed(section.AddParagraph(""), "line");
            var table = section.AddTable();
            table.CellPadding = 0;
            table.AddColumn(100);
            table.AddColumn(100);
            Tabbed(table.AddRow().AddCell().AddParagraph(""), "cell");
        });
        Near(Left, Places(pdf, "line").Single().X); Near(Right, RightOf(Places(pdf, "line").Single()));
        Near(Left, Places(pdf, "cell").Single().X); Near(100, Places(pdf, "cell").Single().Width);
    }

    [Fact]
    public static void ABoxStandsOnTheLineWithAGapBeforeTheText()
    {
        var pdf = WithHelvetica((_, section) =>
        {
            section.AddParagraph("Before ").AddField(new CheckBox("tight") { TextStyle = { FontSize = 20 } }).AddText("after");
            section.AddParagraph("").AddField(new CheckBox("spaced") { TextStyle = { FontSize = 20 } }).AddText(" then");
        });
        var box = Places(pdf, "tight").Single();
        Near(box.X + box.Width + 8, TextAt(pdf, "after").X, "0.4 of the size");
        Near(TextAt(pdf, "after").Y - 2.8, box.Y, "0.14 of the size beneath the line of the text");
        // A text that starts with a space has its gap already: 3.336 points, of Helvetica at 12.
        True(TextAt(pdf, "then").X < RightOf(Places(pdf, "spaced").Single()) + 3.4, "no second gap");
    }

    [Fact]
    public static void TheLabelIsALittleSmallerThanTheText()
    {
        var pdf = WithHelvetica((_, section) => section.Add(new TextField("a") { Label = "Label", TextStyle = { FontSize = 20 } }));
        True(Regex.IsMatch(ContentOf(pdf.Pages[0]), @" 17\.4 Tf[^(]*\(Label\)"), ContentOf(pdf.Pages[0]));
    }

    [Fact]
    public static void AFieldThatDoesNotFitBesideALongMarkerIsOnTheNextLine()
    {
        var pdf = WithHelvetica((_, section) =>
        {
            section.AddNumbered(1_000_000_000, "").AddTextField("wide", 440);
            section.AddNumbered(1_000_000_000, "").AddTextField("beside", 200);
        });
        var (wide, beside) = (Places(pdf, "wide").Single(), Places(pdf, "beside").Single());
        Near(440, wide.Width, "it keeps its width");
        True(beside.X > wide.X + 20, $"the narrow one is beside the marker: {beside.X}, {wide.X}");
        var markers = Regex.Matches(ContentOf(pdf.Pages[0]), @"1 0 0 -1 \S+ (\S+) Tm \(1000000000").Select(m => 792 - double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)).ToList();
        True(markers[0] > wide.Y + wide.Height, "beneath its marker");
        True(markers[1] > beside.Y && markers[1] < beside.Y + beside.Height, "on the line of its marker");
    }

    [Fact]
    public static void AFieldIsBesideACodeInARow()
    {
        var pdf = WithHelvetica((_, section) =>
        {
            var table = section.AddTable();
            table.AddColumn(100);
            table.AddColumn();
            var row = table.AddRow();
            var cell = row.AddCell();
            cell.AddQrCode("https://example.com/", 60);
            cell.AddTextField("beneath");
            row.AddCell().AddTextField("beside", "Seen on");
            section.AddBarcode("DN-2027-00410");
            section.AddTextField("after");
        });
        var (beneath, beside) = (Places(pdf, "beneath").Single(), Places(pdf, "beside").Single());
        True(beside.Y > beneath.Y + 30 && beside.X > RightOf(beneath), $"{beneath}, {beside}");
        True(beneath.Y + beneath.Height < 720 - 60 && beneath.Width < 100, "beneath the code, in its cell");
        True(Places(pdf, "after").Single().Y < beneath.Y - 40, "beneath the barcode");
    }

    [Fact]
    public static void AFieldWithoutAnyRoomIsLeftOutWithAWarning()
    {
        var doc = new Document();
        var section = doc.AddSection();
        var zero = section.Add(new TextField("zero") { Width = 0, Value = "gone" });
        section.AddParagraph("In a line: ").AddTextField("line", 0);
        var row = section.AddTable().AddRow();
        row.Height = 10;
        var cut = row.AddCell().AddTextField("cut", "Label");
        section.AddTextField("there");
        Equal("there", doc.Render().Form.Fields.Single().Name);
        foreach (string name in new[] { "zero", "line", "cut" })
            Equal(1, doc.Warnings.Count(warning => warning.Kind == LayoutWarningKind.ContentClipped && warning.Source is FormField field && field.Name == name && warning.Message.Contains($"\"{name}\" has no room at its place on page 1")), name);
        Equal(4, doc.Warnings.Count, "and one of the row");
    }

    // ---- what a screen reader says ----------------------------------------------------------------------

    [Fact]
    public static void ATextBesideAFieldSaysWhatItIs()
    {
        var pdf = WithHelvetica((_, section) =>
        {
            section.AddParagraph("Name *: ").AddTextField("a").AddText(" Born:\u00AD ").AddTextField("b");
            section.AddParagraph("").AddCheckBox("c").AddText(" I  agree\nto all ");
            section.AddParagraph("Kind: ").AddRadioButton("r", "x").AddText("First").AddTab().AddRadioButton("r", "y").AddText("Second");
            section.AddTextField("alone");
            section.AddParagraph("Text ").AddField(new TextField("own") { Description = "Own", Label = "Label" });
            section.AddParagraph("Text ").AddField(new TextField("label") { Label = "Label" });
        });
        string Says(string name) => Field(pdf, name).Dictionary.GetText("TU")!;
        Equal("Name, Born, I agree to all, Kind, alone, Own, Label", string.Join(", ", new[] { "a", "b", "c", "r", "alone", "own", "label" }.Select(Says)));
        Equal("First, Second", string.Join(", ", WidgetsOn(pdf.Pages[0]).Where(widget => NameOf(widget) == "r").Select(widget => widget.GetText("TU"))));
    }

    [Fact]
    public static void EachGroupInALineHasTheTextBeforeItsButtons()
    {
        var pdf = WithHelvetica((_, section) =>
        {
            section.AddParagraph("Name: ").AddTextField("name", 100).AddText("  Sex: ").AddRadioButton("sex", "f").AddText("female ").AddRadioButton("sex", "m").AddText("male");
            section.AddParagraph("Smoker: ").AddRadioButton("smoke", "y").AddText("yes ").AddRadioButton("smoke", "n").AddText("no   Driver: ")
                .AddRadioButton("drive", "y").AddText("yes ").AddRadioButton("drive", "n").AddText("no");
            section.AddParagraph("").AddCheckBox("news").AddText("Send me news").AddTab().AddText("E-mail: ").AddTextField("mail");
            // Nothing divides these two, so both have all of it.
            section.AddParagraph("").AddCheckBox("agree").AddText("I agree to pay ").AddTextField("amount");
            // A group without a text of its own is not named after the button before it.
            section.AddParagraph("").AddRadioButton("one", "a").AddText("A ").AddRadioButton("two", "b").AddText("B");
        });
        string Says(string name) => Field(pdf, name).Dictionary.GetText("TU")!;
        string Buttons(string name) => string.Join("|", WidgetsOn(pdf.Pages[0]).Where(widget => NameOf(widget) == name).Select(widget => widget.GetText("TU")));
        Equal("Sex, Smoker, Driver, Send me news, E-mail, I agree to pay, I agree to pay, two", string.Join(", ", new[] { "sex", "smoke", "drive", "news", "mail", "agree", "amount", "two" }.Select(Says)));
        Equal("female|male, yes|no, yes|no, A, B", string.Join(", ", new[] { "sex", "smoke", "drive", "one", "two" }.Select(Buttons)));
    }

    // ---- in containers ----------------------------------------------------------------------------------

    [Fact]
    public static void FieldsInACellAreAsWideAsTheCell()
    {
        var pdf = WithHelvetica((_, section) =>
        {
            var table = section.AddTable();
            table.CellPadding = 5;
            table.AddColumn(100);
            table.AddColumn(200, TextAlignment.Center);
            table.AddColumn(30);
            var row = table.AddRow("Text");
            row.AddCell().AddTextField("a");
            row.AddCell().AddTextField("narrow");
            row = table.AddRow();
            row.AddCell().Add(new RadioButton("r", "x"));
            row.AddCell().Add(new RadioButton("r", "y"));
        });
        var a = Places(pdf, "a").Single();
        Near(Left + 105, a.X); Near(190, a.Width);
        Near(20, Places(pdf, "narrow").Single().Width, "also where that is less than a field wants");
        var y = Places(pdf, "r")[1];
        Near(Left + 200, y.X + y.Width / 2, "a button follows the alignment of the column");
        Equal(1, WidgetsOn(pdf.Pages[0]).First(widget => NameOf(widget) == "a").GetInt("Q"), "and so does what is typed");
    }

    [Fact]
    public static void AHeaderRowThatIsRepeatedHasItsFieldOnEachPage()
    {
        var pdf = WithHelvetica((_, section) =>
        {
            var table = section.AddTable();
            table.AddColumn();
            table.AddColumn();
            table.AddHeaderRow("Name").AddCell().AddTextField("total").Value = "7";
            for (int i = 0; i < 100; i++) table.AddRow("Row " + i, "x");
        });
        True(pdf.Pages.Count >= 3, "several pages");
        Equal(string.Join(", ", Enumerable.Range(1, pdf.Pages.Count)), string.Join(", ", Places(pdf, "total").Select(place => place.Page)));
        Equal(1, pdf.Form.Fields.Count);
        Field(pdf, "total").SetValue("8");
        foreach (var page in pdf.Pages) True(Drawing(WidgetsOn(page).Single()).Contains("(8) Tj"), "each shows what is set");
    }

    [Fact]
    public static void AFieldInAHeaderAndAFooterIsOnEveryPage()
    {
        var pdf = WithHelvetica((_, section) =>
        {
            section.Header.AddParagraph("Case: ").AddTextField("case", 100);
            section.Footer.AddCheckBox("seen", "Seen");
            for (int i = 0; i < 3; i++) { section.AddParagraph("Page"); if (i < 2) section.AddPageBreak(); }
        });
        Equal("1, 2, 3", string.Join(", ", Places(pdf, "case").Select(place => place.Page)));
        Equal("1, 2, 3", string.Join(", ", Places(pdf, "seen").Select(place => place.Page)));
        Field(pdf, "seen").SetChecked(true);
        Equal("Yes, Yes, Yes", string.Join(", ", pdf.Pages.SelectMany(WidgetsOn).Where(widget => NameOf(widget) == "seen").Select(widget => widget.GetName("AS"))));
    }

    [Fact]
    public static void AFieldInATextFrameIsWhereTheFrameIs()
    {
        var pdf = WithHelvetica((_, section) =>
        {
            var frame = section.AddTextFrame(100, 50, 150);
            frame.Content.AddTextField("a", "In a frame");
            section.AddParagraph("Text");
        });
        var place = Places(pdf, "a").Single();
        True(place.X >= Left + 100 - 0.01 && place.Width <= 150.01 && place.Y < 792 - 72 - 50, $"{place}");
    }

    [Fact]
    public static void ACutOffRowCutsOffItsField()
    {
        var pdf = WithHelvetica((_, section) =>
        {
            var table = section.AddTable();
            table.CellPadding = 2;
            table.AddColumn();
            var row = table.AddRow();
            row.Height = 30;
            var cell = row.AddCell();
            cell.Add(new TextField("a") { Lines = 6 });
            cell.AddTextField("hidden");
        }, LayoutWarningKind.ContentClipped, LayoutWarningKind.ContentClipped); // the row, and the field that is not there
        var place = Places(pdf, "a").Single();
        True(place.Height <= 30.01, $"it is no higher than the row: {place.Height}");
        Equal(0, Places(pdf, "hidden").Count, "one that would not be seen is not there");
    }

    [Fact]
    public static void AFieldThatIsTallerThanItsFrameIsSaid()
    {
        var doc = new Document();
        var frame = doc.AddSection().AddTextFrame(50, 50, 200);
        frame.Height = 20;
        frame.Content.Add(new TextField("a") { Lines = 6 });
        Equal(1, doc.Render().Form.Fields.Count);
        var warning = doc.Warnings.Single();
        True(ReferenceEquals(frame, warning.Source), warning.Kind + ": " + warning.Message);
    }

    // ---- page breaks ------------------------------------------------------------------------------------

    [Fact]
    public static void AFieldIsNotDividedAndKeepsItsLabel()
    {
        // From one height of the text before it to the next, the field comes to the edge of the page and over it.
        for (int gap = 560; gap <= 640; gap += 4)
        {
            var pdf = WithHelvetica((_, section) =>
            {
                section.AddSpacer(gap);
                section.Add(new TextField("a") { Label = "Label", Lines = 3 });
                section.AddParagraph("After");
            });
            var place = Places(pdf, "a").Single();
            True(place.Y >= 71.99, $"after {gap} points it is on the page: {place}");
            Equal(place.Page, TextAt(pdf, "Label").Page, $"the label after {gap} points");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void AFieldThatIsTallerThanAPageIsMadeLower(bool label)
    {
        var pdf = WithHelvetica((_, section) =>
        {
            section.AddParagraph("Before");
            section.Add(new TextField("a") { Lines = 500, Label = label ? "Label" : null });
            section.AddParagraph("After");
        });
        var place = Places(pdf, "a").Single();
        True(place.Height is > 550 and < 648 && place.Y >= 71.9, $"{place}");
        if (label) Equal(place.Page, TextAt(pdf, "Label").Page, "the page of the label");
        True(pdf.Pages.Count <= 3, "no pages without end");
    }

    [Theory]
    [InlineData(700, 0, 0, 0)]        // a box alone
    [InlineData(1500, 0, 0, 0)]
    [InlineData(0, 958, 0, 0)]        // a field of one line in a text that is larger than the page
    [InlineData(0, 0, 500, 0)]
    [InlineData(0, 0, 500, 40)]       // the space of a high line
    [InlineData(20, 958, 500, 0)]     // one reaches far above the line of the text, and one far beneath it
    public static void ALineWithATallFieldStaysOnThePage(double box, double size, int lines, double lineHeight)
    {
        var pdf = WithHelvetica((_, section) =>
        {
            section.AddParagraph("Before");
            var paragraph = section.AddParagraph("");
            if (lineHeight > 0) paragraph.LineHeight = lineHeight;
            if (box > 0) paragraph.AddField(new CheckBox("box") { TextStyle = { FontSize = box } });
            if (size > 0) paragraph.AddField(new TextField("large") { Width = 100, TextStyle = { FontSize = size } });
            if (lines > 0) paragraph.AddField(new TextField("many") { Width = 100, Lines = lines });
        });
        foreach (var field in pdf.Form.Fields)
        {
            var place = Places(pdf, field.Name).Single();
            True(place.Y >= 71.9 && place.Y + place.Height <= 720.1 && RightOf(place) <= Right + 0.1, $"{field.Name}: {place}");
            True(field.Name == "box" && box == 20 ? place.Height > 20 : place.Height > 400, $"{field.Name} is high: {place}");
            if (field.Name == "box") Near(place.Width, place.Height, "a box is square");
        }
    }

    [Theory]
    [InlineData(20)]
    [InlineData(24)]
    [InlineData(40)]
    public static void ABoxWithALabelKeepsItsSizeInANarrowColumn(double size)
    {
        // The label has no room beside the box. The box has.
        var pdf = WithHelvetica((_, section) =>
        {
            var table = section.AddTable();
            table.AddColumn(60); table.AddColumn();
            table.AddRow().AddCell().Add(new CheckBox("box") { Label = "Y", TextStyle = { FontSize = size } });
            section.Add(new RadioButton("large", "x") { Label = "Y", TextStyle = { FontSize = 300 } });
        });
        Near(size * 1.02, Places(pdf, "box").Single().Width);
        Near(306, Places(pdf, "large").Single().Width);
    }

    [Theory]
    [InlineData(500)]
    [InlineData(800)]
    [InlineData(890)] // the tab behind the box reaches further down than the page has room
    public static void ABoxWithALabelThatIsLargerThanThePageStaysOnIt(double size)
    {
        var pdf = WithHelvetica((_, section) => section.Add(new CheckBox("box") { Label = "Y", TextStyle = { FontSize = size } }));
        var place = Places(pdf, "box").Single();
        Near(468, place.Width); Near(468, place.Height);
        True(place.X >= 71.9 && place.Y >= 71.9 && place.Y + place.Height <= 720.1, $"{place}");
    }

    [Theory]
    [InlineData(TextAlignment.Center, 455)]
    [InlineData(TextAlignment.Center, 720)]
    [InlineData(TextAlignment.Right, 455)]
    [InlineData(TextAlignment.Right, 720)]
    public static void ABoxAsWideAsTheLineStaysBetweenTheMargins(TextAlignment alignment, double size)
    {
        var pdf = WithHelvetica((_, section) =>
        {
            var paragraph = section.AddParagraph("");
            paragraph.Alignment = alignment;
            paragraph.AddField(new CheckBox("box") { TextStyle = { FontSize = size } }).AddText("text");
        });
        var place = Places(pdf, "box").Single();
        True(place.X >= 71.9 && RightOf(place) <= Right + 0.1, $"{place}");
    }

    [Theory]
    [InlineData(11, 80, false)]
    [InlineData(300, 1, true)]
    [InlineData(300, 7, true)]
    [InlineData(700, 1, true)]
    [InlineData(838, 3, true)]
    public static void AFieldWithALargeLabelStaysOnThePage(double size, int lines, bool nextPage)
    {
        foreach (bool cell in new[] { false, true })
        {
            var pdf = WithHelvetica((_, section) =>
            {
                var field = new TextField("f") { Label = "N", Lines = lines, TextStyle = { FontSize = size } };
                if (!cell) { section.Add(field); return; }
                var table = section.AddTable();
                table.AddColumn();
                table.AddRow().AddCell().Add(field);
            });
            var place = Places(pdf, "f").Single();
            Equal(nextPage ? 2 : 1, place.Page, "page:");
            True(place.Y >= 71.9 && place.Y + place.Height <= 720.1 && place.Height > 340, $"{place}");
        }
    }

    /// <summary>The room between a box and its text is none of the line where the text goes to the next one.</summary>
    [Theory]
    [InlineData(TextAlignment.Right, 11)]
    [InlineData(TextAlignment.Right, 40)]
    [InlineData(TextAlignment.Center, 40)]
    [InlineData(TextAlignment.Left, 40)]
    public static void ALineThatEndsWithABoxHasNoRoomAfterIt(TextAlignment alignment, double size)
    {
        var pdf = WithHelvetica((_, section) =>
        {
            var line = section.AddParagraph();
            line.Alignment = alignment;
            line.AddTextField("name", 468 - size * 1.02 - 10).AddField(new CheckBox("box") { TextStyle = { FontSize = size } }).AddText("No");
        });
        double free = alignment switch { TextAlignment.Right => 10, TextAlignment.Center => 5, _ => 0 };
        Near(72 + free, Places(pdf, "name").Single().X);
        var box = Places(pdf, "box").Single();
        Near(540 - 10 + free, box.X + box.Width);
        Near(size * 1.02, box.Width);
    }

    [Fact]
    public static void ABoxAtATabEndsAtItWhereTheTextIsOnTheNextLine()
    {
        var pdf = WithHelvetica((_, section) =>
        {
            var line = section.AddParagraph("a\t");
            line.TabStops.Add(new TabStop(468, TabAlignment.Right));
            line.AddField(new CheckBox("box") { TextStyle = { FontSize = 40 } }).AddText(new string('m', 50));
        });
        var box = Places(pdf, "box").Single();
        Near(540, box.X + box.Width);
    }

    [Fact]
    public static void AFieldAfterATextFrameHasTheRoomOfThePage()
    {
        var pdf = WithHelvetica((_, section) =>
        {
            section.AddTextFrame(0, 600, 200).Content.Add(new TextField("low"));
            section.Add(new TextField("high") { Lines = 20 });
        });
        True(Places(pdf, "high").Single().Height > 200, $"{Places(pdf, "high").Single()}");
    }

    [Fact]
    public static void AFieldInATextFrameEndsWithThePaper()
    {
        var pdf = WithHelvetica((_, section) =>
        {
            foreach (bool label in new[] { false, true })
                section.AddTextFrame(0, 100, 200).Content.Add(new TextField(label ? "with" : "without") { Label = label ? "N" : null, Lines = 90 });
        });
        foreach (string name in new[] { "with", "without" })
            True(Places(pdf, name).Single() is var place && place.Y >= 0 && place.Height > 590, $"{name}: {place}");
        // Where even the label leaves no room there is a warning.
        WithHelvetica((_, section) => section.AddTextFrame(0, 0, 200).Content.Add(new TextField("f") { Label = "N", TextStyle = { FontSize = 800 } }), LayoutWarningKind.ContentClipped);
    }

    [Fact]
    public static void AFieldBeneathAHighHeaderStaysOnThePaper()
    {
        var doc = new Document { PageSetup = new PageSetup { Size = new PageSize(300, 300), Margins = new Margins(20) } };
        var section = doc.AddSection();
        section.Header.AddSpacer(215);
        section.Add(new TextField("a") { Lines = 5 });
        var place = Places(RoundTrip(doc.Render()), "a").Single();
        True(place.Y >= -0.1, $"it goes up over the header where the paper ends: {place}");
    }

    [Fact]
    public static void ATableOfFieldsGoesOverPages()
    {
        var pdf = WithHelvetica((_, section) =>
        {
            var table = section.AddTable();
            table.AddColumn();
            table.AddColumn();
            for (int i = 0; i < 80; i++) table.AddRow("Row " + i).AddCell().AddTextField("f." + i).Value = i.ToString();
        });
        Equal(80, pdf.Form.Fields.Count);
        for (int i = 0; i < 80; i++)
        {
            var place = Places(pdf, "f." + i).Single();
            var text = TextAt(pdf, "Row " + i);
            True(text.Page == place.Page && text.Y > place.Y - 5 && text.Y < place.Y + place.Height + 5, $"field {i} is in its row");
        }
    }

    [Fact]
    public static void ADocumentCanBeRenderedAgain()
    {
        var doc = new Document();
        var section = doc.AddSection();
        section.AddTextField("a", "A").Value = "x";
        section.AddDropDown("d", ["1"]);
        byte[] Bytes() { var pdf = doc.Render(); pdf.Reproducible = true; return pdf.ToArray(); }
        True(Bytes().SequenceEqual(Bytes()), "the same document");
    }

    [Fact]
    public static void TheLineUnderTextDoesNotRunThroughAField()
    {
        var doc = new Document();
        var paragraph = doc.AddSection().AddParagraph();
        paragraph.TextStyle = new TextStyle { Underline = true };
        paragraph.AddText("One").AddField(new TextField("a") { Width = 80, Border = null, Background = null }).AddText("Two");
        Equal(2, System.Text.RegularExpressions.Regex.Matches(ContentOf(doc.Render().Pages[0]), @"\bS\b").Count, "a line under each of the texts");
    }

    // ---- at a fixed place -------------------------------------------------------------------------------

    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    [InlineData(180)]
    [InlineData(270)]
    public static void AFieldAtAFixedPlaceIsThereAsThePageIsShown(int rotation)
    {
        var pdf = new PdfDocument();
        var page = pdf.AddPage(new PageSize(400, 300));
        page.Rotation = rotation;
        var area = new PdfRect(30, 40, 120, 20);
        page.AddField(area, new TextField("a") { Value = "Up" });
        page.AddField(new PdfRect(30, 80, 120, 20), new DropDown("d", ["Up"]) { Border = null, Background = null });
        page.AddField(new PdfRect(30, 120, 20, 40), new RadioButton("r", "x") { IsChecked = true });
        var read = RoundTrip(pdf);
        var place = Places(read, "a").Single();
        var (x, y) = rotation switch { 0 => (30.0, 240.0), 90 => (40, 30), 180 => (250, 40), _ => (340, 150) };
        // The page is 400 by 300 before it is turned.
        Near(x, place.X, "x"); Near(y, place.Y, "y");
        Near(rotation % 180 == 0 ? 120 : 20, place.Width, "width");
        foreach (var widget in WidgetsOn(read.Pages[0])) Equal(rotation, widget.GetDict("MK")!.GetInt("R"));
        // A button that is higher than wide is so as the page is shown, with its ring in the middle.
        var button = (PdfStream)WidgetsOn(read.Pages[0]).Last().GetDict("AP")!.GetDict("N")!.Get("x")!;
        Equal("0 0 20 40", string.Join(" ", button.Dictionary.GetArray("BBox")!.Items.Select(item => ((PdfNumber)item).Value)), "the drawing is laid out upright");
        // The arrow of a drop-down that shows nothing is at the end of the text, whichever way the page is turned.
        Equal("0 0 120 20", string.Join(" ", ((PdfStream)WidgetsOn(read.Pages[0]).ElementAt(1).GetDict("AP")!.Get("N")!).Dictionary.GetArray("BBox")!.Items.Select(item => ((PdfNumber)item).Value)));
        Field(read, "a").SetValue("Also");
        read.Form.Flatten();
        TestOutput.Record(read.ToArray());
        if (rotation == 0) True(ContentOf(read.Pages[0]).Contains("Do"), "it is drawn");
    }

    [Fact]
    public static void AFieldIsAddedToAPageOfAFileWithAForm()
    {
        var pdf = PdfDocument.Open(Asset("form.pdf"));
        int before = pdf.Form.Fields.Count;
        var given = pdf.Form.Fields;
        foreach (string name in new[] { "new", "group.one", "group.two" }) pdf.Pages[0].AddField(new PdfRect(300, 20, 80, 18), new TextField(name));
        Equal(before + 3, pdf.Form.Fields.Count);
        Equal(before, given.Count, "the list that was given before stays as it is");
        pdf.Form["new"].SetValue("x");
        pdf.Form["name"].SetValue("Ada");
        pdf = RoundTrip(pdf);
        Equal((before + 3, "x", "Ada", ""), (pdf.Form.Fields.Count, pdf.Form["new"].Value, pdf.Form["name"].Value, pdf.Form["group.two"].Value));
        string message = Assert.Throws<InvalidOperationException>(() => pdf.Pages[0].AddField(new PdfRect(0, 0, 9, 9), new TextField("name"))).Message;
        True(message.Contains("\"name\" already"), message);
        // One that was made here and saved is a field of the file now.
        Assert.Throws<InvalidOperationException>(() => pdf.Pages[0].AddField(new PdfRect(0, 0, 9, 9), new TextField("new")));
        pdf.Pages[0].AddField(new PdfRect(0, 0, 50, 9), new TextField("group.three"));
        Equal(3, pdf.OwnForm!.Dictionary.GetArray("Fields")!.Items.Select(item => (PdfDictionary)item.Resolve()).Single(field => field.GetText("T") == "group").GetArray("Kids")!.Count);
    }

    [Fact]
    public static void WhatIsRefusedAtAFixedPlaceChangesNothing()
    {
        var pdf = new PdfDocument();
        var page = pdf.AddPage();
        var area = new PdfRect(10, 10, 100, 20);
        foreach (var bad in new[] { new PdfRect(double.NaN, 0, 9, 9), new PdfRect(0, 3e9, 9, 9), new PdfRect(0, 0, 0, 9), new PdfRect(0, 0, 9, -9), new PdfRect(0, 0, 9, double.PositiveInfinity) })
            Assert.Throws<ArgumentOutOfRangeException>("area", () => page.AddField(bad, new TextField("a")));
        Assert.Throws<ArgumentNullException>("field", () => page.AddField(area, null!));
        Assert.Throws<InvalidOperationException>(() => page.AddField(area, new TextField("a") { MaxLength = 1, Value = "xx" }));
        True(pdf.Form.Fields.Count == 0 && !page.Dictionary.ContainsKey("Annots") && !pdf.Catalog.ContainsKey("AcroForm"), "nothing was made");

        var field = new TextField("a") { Value = "x" };
        page.AddField(area, field);
        Assert.Throws<InvalidOperationException>(() => page.AddField(area, new TextField("a")));
        Equal(1, page.Dictionary.GetArray("Annots")!.Count);
        // The same object again is one more place, and what was set since stays.
        pdf.Form["a"].SetValue("set");
        page.AddField(new PdfRect(10, 50, 100, 20), field);
        Equal("set", pdf.Form["a"].Value);
        foreach (var widget in WidgetsOn(page)) True(Drawing(widget).Contains("set"), "every place shows it");
        // Buttons of a group are one object each.
        page.AddField(area, new RadioButton("r", "1"));
        page.AddField(area, new RadioButton("r", "2") { IsChecked = true });
        Assert.Throws<InvalidOperationException>(() => page.AddField(area, new RadioButton("r", "2")));
        Assert.Throws<InvalidOperationException>(() => page.AddField(area, new RadioButton("r", "3") { IsChecked = true }));
        Equal("2", RoundTrip(pdf).Form["r"].Value);

        var gone = pdf.AddPage();
        pdf.RemovePage(1);
        Assert.Throws<InvalidOperationException>(() => gone.AddField(area, new TextField("b")));
        Assert.Null(pdf.Form.FindField("b"));
    }

    // ---- RTF --------------------------------------------------------------------------------------------

    [Fact]
    public static void RtfHasTheValueOrALineToWriteOn()
    {
        var doc = new Document();
        var section = doc.AddSection();
        section.AddTextField("a", "Name").Value = "Ada {1}";
        section.AddTextField("b", "Address").Lines = 2;
        section.AddDropDown("c", ["x"], "Country");
        section.Add(new CheckBox("d") { Label = "Yes", IsChecked = true });
        section.AddParagraph("Kind: ").AddRadioButton("r", "1", true).AddText("One ").AddRadioButton("r", "2").AddText("Two");
        section.AddTable().AddRow().AddCell().AddTextField("e", "In a cell").Value = "cell";
        string rtf = doc.ToRtf();
        foreach (string part in new[] { "Name", "Ada \\{1\\}", "Address", "Country", "____________________", "\\u9746?", "\\u9673?", "\\u9675?", "One", "In a cell", "cell" }) True(rtf.Contains(part), part);
        Equal(3, Regex.Matches(rtf, "_{20}").Count, "two lines to write on, and one");
        Equal(3, Regex.Matches(rtf, @"\\sa180\b").Count, "9 points beneath each field but the one in the cell");
    }
}
