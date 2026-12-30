using System.Globalization;
using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// The named styles of a document (<see cref="Document.Styles"/>): what a style holds, what it takes from the
/// style it is based on, how a paragraph uses one, and what the paragraph and its runs of text set over it.
/// Most tests either ask the library what it decided for a paragraph, or compare the page content and the RTF
/// of a document that uses styles with those of the same document with every value set by hand. The documents
/// are in Helvetica, whose text is written to the page as readable characters.
/// </summary>
public static class ParagraphStyleTests
{
    // Letter paper with margins of one inch: the body is 468 points wide and 648 high.
    private const double Left = 72, Top = 72;

    private static readonly PdfFont Body = new(PdfFontFace.Helvetica, 11);
    private static readonly double LineHeight = Body.LineHeight;
    private static readonly PdfPen Red = new(PdfColor.Red, 1), Blue = new(PdfColor.Blue, 3);

    private static readonly string[] BuiltIn = ["Normal", "Heading1", "Heading2", "Heading3", "Heading4", "Heading5", "Heading6"];

    private static Document NewDocument(bool tagged = false) => new() { Font = PdfFontFamily.Helvetica, Tagged = tagged };

    /// <summary>What the library decides for a paragraph of a document, as the layout and the RTF export ask for it.</summary>
    private static ParagraphFormat FormatOf(Document doc, Paragraph paragraph) => doc.Styles.FormatOf(paragraph, doc.BaseTextStyle());

    private static List<string> Pages(Document doc) => RoundTrip(doc.Render()).Pages.Select(ContentOf).ToList();

    private static string OnePage(Document doc)
    {
        var pages = Pages(doc);
        Equal(1, pages.Count, "pages");
        return pages[0];
    }

    private static void SamePages(Document expected, Document actual, string what)
    {
        var first = Pages(expected);
        var second = Pages(actual);
        Equal(first.Count, second.Count, what + ": pages");
        for (int i = 0; i < first.Count; i++) Equal(first[i], second[i], $"{what}: the content of page {i + 1}");
    }

    /// <summary>A run of text on a page: where its baseline starts, its font, its size and its colour.</summary>
    private readonly record struct Run(string Text, double X, double Y, string Font, double Size, PdfColor Color);

    private const string Number = @"(-?[\d.]+)";
    private static readonly Regex TextRun = new(
        Number + " " + Number + " " + Number + @" rg BT /(\S+) " + Number + " Tf 1 0 0 -1 " + Number + " " + Number + @" Tm \(((?:[^()\\]|\\.)*)\)\s*Tj");

    private static double N(Group g) => double.Parse(g.Value, CultureInfo.InvariantCulture);

    /// <summary>The runs of text of a page. The font is the name the file gives it, such as Helvetica-Bold.</summary>
    private static List<Run> Runs(PdfPage page)
    {
        var fonts = page.Dictionary.GetDict("Resources")?.GetDict("Font");
        return TextRun.Matches(ContentOf(page)).Select(m => new Run(m.Groups[8].Value, N(m.Groups[6]), N(m.Groups[7]),
            ((PdfDictionary)fonts!.Get(m.Groups[4].Value)!).GetName("BaseFont")!, N(m.Groups[5]), new PdfColor(N(m.Groups[1]), N(m.Groups[2]), N(m.Groups[3])))).ToList();
    }

    private static List<Run> Runs(Document doc) => RoundTrip(doc.Render()).Pages.SelectMany(Runs).ToList();

    private static Run RunOf(IEnumerable<Run> runs, string text) => runs.Single(run => run.Text == text);

    /// <summary>
    /// The RTF of a document without what names its own styles: their entries in the style sheet, which hold
    /// the formatting of each, and the number that a paragraph in one of them is written with. What is left
    /// is the formatting written with each paragraph, which can be compared with a document that has no styles.
    /// </summary>
    private static string WithoutStyleNames(string rtf) =>
        Regex.Replace(Regex.Replace(rtf, @"\{\\s[1-9]\d+\\sbasedon\d+[^{}]*;\}", ""), @"\\s[1-9]\d+(?![0-9])", "");

    private static T Thrown<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T expected) { return expected; }
        throw new Exception($"expected {typeof(T).Name}");
    }

    // ---- the collection --------------------------------------------------------------------------------------

    [Fact]
    public static void EveryDocumentHasTheBaseStyleAndAStyleForEachLevelOfHeading()
    {
        var styles = new Document().Styles;
        Equal(7, styles.Count, "styles of a new document");
        Equal(string.Join(",", BuiltIn), string.Join(",", styles.Select(style => style.Name)), "their names, in order");
        True(ReferenceEquals(styles.Normal, styles["Normal"]), "the base style is found by its name");
        ParagraphStyle[] headings = [styles.Heading1, styles.Heading2, styles.Heading3, styles.Heading4, styles.Heading5, styles.Heading6];
        for (int level = 1; level <= 6; level++)
        {
            True(ReferenceEquals(headings[level - 1], styles["Heading" + level]), $"the style of level {level} is found by its name");
            True(ReferenceEquals(headings[level - 1], styles.Heading(level)), $"and by its level");
            Equal("Heading" + level, headings[level - 1].Name);
        }
        Equal(6, headings.Distinct().Count(), "each level has a style of its own");
        True(styles.Contains("Normal") && styles.Contains("Heading3") && !styles.Contains("Heading7") && !styles.Contains("Label"), "Contains knows the names");
        Assert.Throws<ArgumentOutOfRangeException>(() => styles.Heading(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => styles.Heading(7));
        True(!ReferenceEquals(styles.Normal, new Document().Styles.Normal), "each document has styles of its own");
    }

    [Fact]
    public static void TheHeadingStylesStartWithTheLookHeadingsAlwaysHad()
    {
        var styles = new Document().Styles;
        (double Size, double Before, double After)[] look = [(20, 14, 8), (15, 12, 6), (12, 10, 4), (11, 8, 4), (11, 8, 4), (11, 8, 4)];
        for (int level = 1; level <= 6; level++)
        {
            var heading = styles.Heading(level);
            Equal(look[level - 1].Size, heading.FontSize, $"size of level {level}");
            Equal(look[level - 1].Before, heading.SpaceBefore, $"space before level {level}");
            Equal(look[level - 1].After, heading.SpaceAfter, $"space after level {level}");
            Equal(true, heading.Bold, $"level {level} is bold");
            Equal(true, heading.KeepWithNext, $"level {level} is kept with the next block");
            Equal(level, heading.OutlineLevel, $"level {level} makes headings of its level");
            True(heading.Font is null && heading.Color is null && heading.Italic is null && heading.Underline is null && heading.Alignment is null
                && heading.LineSpacing is null && heading.LineHeight is null && heading.LeftIndent is null && heading.RightIndent is null
                && heading.FirstLineIndent is null && heading.PageBreakBefore is null && heading.WidowControl is null && heading.Borders is null
                && heading.Padding is null && heading.TabStops.Count == 0, $"level {level} sets nothing else");
        }
        True(styles.Normal.OutlineLevel is null, "the base style makes no headings");
    }

    [Fact]
    public static void AStyleIsAddedUnderANameAndFoundAgainByIt()
    {
        var doc = new Document();
        var label = doc.Styles.Add("Label");
        var note = doc.Styles.Add("Note", basedOn: label);
        var small = doc.Styles.Add("Small note", basedOn: "Note");
        Equal("Label", label.Name);
        Equal("Label", label.ToString());
        True(ReferenceEquals(label, doc.Styles["Label"]) && ReferenceEquals(note, doc.Styles["Note"]) && ReferenceEquals(small, doc.Styles["Small note"]), "found by name");
        True(ReferenceEquals(label, doc.Styles["label"]) && ReferenceEquals(label, doc.Styles["LABEL"]), "upper and lower case make no difference");
        True(doc.Styles.Contains("small NOTE"), "nor to Contains");
        Equal(10, doc.Styles.Count);
        Equal(string.Join(",", BuiltIn) + ",Label,Note,Small note", string.Join(",", doc.Styles.Select(style => style.Name)), "in the order they were added");
        True(ReferenceEquals(doc.Styles.Normal, label.BasedOn) && ReferenceEquals(label, note.BasedOn) && ReferenceEquals(note, small.BasedOn), "each is based on what it was given");
        True(!new Document().Styles.Contains("Label"), "another document does not have it");
    }

    [Fact]
    public static void AnUnknownNameIsAnErrorThatListsTheNamesAndTheClosestOne()
    {
        var doc = new Document();
        doc.Styles.Add("Label");
        doc.Styles.Add("Note");
        const string names = "The document has the styles \"Normal\" and \"Heading1\" to \"Heading6\", and 2 of its own: \"Label\", \"Note\".";

        var unknown = Thrown<KeyNotFoundException>(() => _ = doc.Styles["Lable"]);
        Equal("This document has no style named \"Lable\". Did you mean \"Label\"? " + names +
            " A style of the document's own is added with document.Styles.Add(\"Lable\") before the document is laid out.", unknown.Message);

        var basedOn = Thrown<KeyNotFoundException>(() => doc.Styles.Add("Fine print", basedOn: "Notes"));
        Assert.StartsWith("The style \"Fine print\" cannot be based on \"Notes\": this document has no style of that name.", basedOn.Message);
        Assert.Contains("Did you mean \"Note\"? " + names, basedOn.Message);
        True(!doc.Styles.Contains("Fine print"), "a style that could not be based on anything was not added");

        Assert.Throws<ArgumentNullException>(() => _ = doc.Styles[null!]);
        Assert.Throws<ArgumentNullException>(() => doc.Styles.Contains(null!));

        // A document without styles of its own, and one with a single one.
        Assert.Contains("The document has the styles \"Normal\" and \"Heading1\" to \"Heading6\". A style", Thrown<KeyNotFoundException>(() => _ = new Document().Styles["Label"]).Message);
        var one = new Document();
        one.Styles.Add("Only");
        Assert.Contains("to \"Heading6\", and one of its own: \"Only\". A style", Thrown<KeyNotFoundException>(() => _ = one.Styles["Label"]).Message);
        // What was reported: "nope" was answered with "Normal", the nearest of names that are all far from it.
        Assert.StartsWith("This document has no style named \"nope\". The document has the styles", Thrown<KeyNotFoundException>(() => _ = one.Styles["nope"]).Message);
    }

    [Theory]
    // Written another way: spaces, hyphens, underscores and case make no difference to what was meant.
    [InlineData("heading 2", "Heading2")]
    [InlineData("HEADING-2", "Heading2")]
    [InlineData("small_note", "Small note")]
    // One letter wrong in a name of up to four letters, two in one of up to eight, three in a longer one.
    [InlineData("Nite", "Note")]
    [InlineData("nope", "Note")]
    [InlineData("Lable", "Label")]
    [InlineData("Lxbxl", "Label")]
    [InlineData("Labels", "Label")]
    [InlineData("Haeding2", "Heading2")]
    [InlineData("Smal nota", "Small note")]
    [InlineData("Smoll nuta", "Small note")]
    // Of names that are equally close, the first in the alphabet.
    [InlineData("Heading7", "Heading1")]
    // The start of a name, of three letters or more, means the shortest name that starts so; and a name that
    // starts with the name of a style means the longest such style.
    [InlineData("Norm", "Normal")]
    [InlineData("Head", "Heading1")]
    [InlineData("Sma", "Small note")]
    [InlineData("Label for the address", "Label")]
    [InlineData("Small note, indented twice", "Small note")]
    // Nothing is close: no name is offered, where the nearest of all would only mislead.
    [InlineData("nada", null)]
    [InlineData("Nita", null)]
    [InlineData("Lxbxx", null)]
    [InlineData("Caption", null)]
    [InlineData("Body text", null)]
    [InlineData("No", null)]
    [InlineData("H", null)]
    [InlineData("", null)]
    public static void ANameIsOfferedForAnUnknownOneOnlyWhenItIsClose(string asked, string? offered)
    {
        var doc = new Document();
        doc.Styles.Add("Label");
        doc.Styles.Add("Note");
        doc.Styles.Add("Small note");
        string message = Thrown<KeyNotFoundException>(() => _ = doc.Styles[asked]).Message;
        string start = $"This document has no style named \"{asked}\".";
        Assert.StartsWith(start + (offered is null ? " The document has the styles" : $" Did you mean \"{offered}\"? The document has the styles"), message);
        Equal(offered is null ? 0 : 1, Regex.Matches(message, "Did you mean").Count, "one name is offered, or none");
    }

    [Theory]
    // The slips of typing a name are one change each. A name of up to four letters may have one of them.
    // Two letters next to each other changed places:
    [InlineData("Bdoy", "Body")]
    [InlineData("Boyd", "Body")]
    [InlineData("oBdy", "Body")]
    [InlineData("Tpi", "Tip")]
    // A letter is missing:
    [InlineData("Bdy", "Body")]
    [InlineData("Ody", "Body")]
    // A letter is too many:
    [InlineData("Tipp", "Tip")]
    [InlineData("Tiip", "Tip")]
    [InlineData("Bodyy", "Body")]
    // A letter is wrong:
    [InlineData("Bady", "Body")]
    [InlineData("Top", "Tip")]
    // Two changes are one too many for such a name: no name is offered.
    [InlineData("Bdyo", null)]
    [InlineData("Dboy", null)]
    [InlineData("Ydob", null)]
    [InlineData("Bday", null)]
    [InlineData("Bdo", null)]
    [InlineData("Tpix", null)]
    [InlineData("Ipt", null)]
    // Two letters count as having changed places only when both are there: here one of the pair is another
    // letter, which makes it a letter too many and a letter missing.
    [InlineData("Xbdy", null)]
    [InlineData("Bdxy", null)]
    // A name of five to eight letters may have two: letters that changed places and one that is wrong.
    [InlineData("Lbael", "Label")]
    [InlineData("Lbaex", "Label")]
    [InlineData("aLbxl", "Label")]
    // And not three.
    [InlineData("aLbxx", null)]
    [InlineData("Lbaxx", null)]
    public static void ASlipOfTypingInANameIsOneChangeAndLettersThatChangedPlacesAreOne(string asked, string? offered)
    {
        var doc = new Document();
        doc.Styles.Add("Body");
        doc.Styles.Add("Tip");
        doc.Styles.Add("Label");
        string then = offered is null ? " The document has the styles" : $" Did you mean \"{offered}\"? The document has the styles";
        Assert.StartsWith($"This document has no style named \"{asked}\"." + then, Thrown<KeyNotFoundException>(() => _ = doc.Styles[asked]).Message);
        // A paragraph that names the style is told the same when the document is laid out.
        doc.AddSection().AddParagraph("Text", asked);
        Assert.StartsWith($"The paragraph that begins \"Text\" names the style \"{asked}\", and this document has no style of that name." + then,
            Thrown<KeyNotFoundException>(() => doc.Render()).Message);
    }

    [Fact]
    public static void AMessageNamesTheFirstTenStylesOfADocumentThatHasMany()
    {
        var doc = new Document();
        for (int i = 1; i <= 2500; i++) doc.Styles.Add("Style " + i);
        string message = Thrown<KeyNotFoundException>(() => _ = doc.Styles["Style 2501"]).Message;
        Equal("This document has no style named \"Style 2501\". Did you mean \"Style 1501\"? The document has the styles \"Normal\" and \"Heading1\" to \"Heading6\", and 2500 of its own: " +
            string.Join(", ", Enumerable.Range(1, 10).Select(i => $"\"Style {i}\"")) + ", and 2490 more (document.Styles has them all). " +
            "A style of the document's own is added with document.Styles.Add(\"Style 2501\") before the document is laid out.", message);
        // The same holds for the message of a paragraph that names a style the document does not have.
        doc.AddSection().AddParagraph("Text", "Missing");
        string atLayout = Thrown<KeyNotFoundException>(() => doc.Render()).Message;
        True(atLayout.Length < 700 && atLayout.Contains("and 2490 more"), $"a message of {atLayout.Length} characters");
    }

    [Fact]
    public static void AStyleCannotBeAddedTwiceOrWithoutAName()
    {
        var doc = new Document();
        doc.Styles.Add("Label");
        var twice = Thrown<ArgumentException>(() => doc.Styles.Add("label"));
        Assert.StartsWith("This document already has a style named \"Label\". Change that one through document.Styles[\"Label\"], or add the new style under another name.", twice.Message);
        Assert.Contains("already has a style named \"Normal\"", Thrown<ArgumentException>(() => doc.Styles.Add("Normal")).Message);
        Assert.Contains("already has a style named \"Heading4\"", Thrown<ArgumentException>(() => doc.Styles.Add("heading4", basedOn: "Label")).Message);
        Assert.Contains("A style needs a name", Thrown<ArgumentException>(() => doc.Styles.Add("")).Message);
        Assert.Contains("A style needs a name", Thrown<ArgumentException>(() => doc.Styles.Add("   ")).Message);
        Assert.Contains("cannot start or end with a space", Thrown<ArgumentException>(() => doc.Styles.Add(" Label 2")).Message);
        // What would end a name in an RTF file, or break its line, is not part of a name.
        Assert.StartsWith("The name of a style cannot hold a semicolon: \"a;b\". A semicolon ends the name of a style in an RTF file. Use a comma or a dash.",
            Thrown<ArgumentException>(() => doc.Styles.Add("a;b")).Message);
        foreach (string broken in new[] { "two\nlines", "a\tb", "a\rb", "bell\u0007" })
            Assert.StartsWith("The name of a style cannot hold a line break, a tab or another control character.", Thrown<ArgumentException>(() => doc.Styles.Add(broken)).Message);
        // The names an RTF file has for the heading styles are theirs.
        Assert.StartsWith("A style of your own cannot be named \"heading 1\": that is the name an RTF file has for the document's style \"Heading1\". " +
            "Change that style through document.Styles.Heading1, or add yours under another name.", Thrown<ArgumentException>(() => doc.Styles.Add("heading 1")).Message);
        Assert.Contains("the document's style \"Heading6\"", Thrown<ArgumentException>(() => doc.Styles.Add("HEADING 6", basedOn: "Label")).Message);
        Assert.Throws<ArgumentNullException>(() => doc.Styles.Add(null!));
        Assert.Throws<ArgumentNullException>(() => doc.Styles.Add("Other", (string)null!));
        Equal(8, doc.Styles.Count, "nothing was added by the calls that failed");
    }

    [Fact]
    public static void AnAccentedLetterStoredInEitherOfItsTwoWaysIsOneName()
    {
        // The last letter as one character, and as an "e" with a combining accent after it. They look the same.
        const string oneCharacter = "Caf\u00e9", withAnAccent = "Cafe\u0301";
        True(oneCharacter.Length == 4 && withAnAccent.Length == 5 && oneCharacter != withAnAccent, "two texts");
        foreach (var (added, asked) in new[] { (oneCharacter, withAnAccent), (withAnAccent, oneCharacter) })
        {
            var doc = NewDocument();
            var style = doc.Styles.Add(added);
            style.FontSize = 17;
            True(style.Name == added, "a style keeps its name as it was given");

            // The other way of storing the name is the same name: it cannot be added again, in any case of letters.
            foreach (string again in new[] { asked, asked.ToUpperInvariant(), added.ToLowerInvariant() })
                Assert.StartsWith($"This document already has a style named \"{added}\".", Thrown<ArgumentException>(() => doc.Styles.Add(again)).Message);
            Equal(8, doc.Styles.Count, "one style of that name");

            // And it finds the style: asked for, based on, and named by a paragraph.
            True(doc.Styles.Contains(asked) && ReferenceEquals(style, doc.Styles[asked]) && ReferenceEquals(style, doc.Styles[asked.ToUpperInvariant()]), "found");
            True(ReferenceEquals(style, doc.Styles.Add("Based on it", basedOn: asked).BasedOn), "based on it by its name");
            var s = doc.AddSection();
            var named = s.AddParagraph("Named", asked);
            var based = s.AddParagraph("Based", "Based on it");
            True(ReferenceEquals(style, named.ParagraphStyle), "read from the paragraph that names it");
            var runs = Runs(doc);
            Equal("17 17", $"{RunOf(runs, "Named").Size} {RunOf(runs, "Based").Size}", "on the page");
            Equal(1, Regex.Matches(doc.ToRtf(), @"\{\\s10\\sbasedon0[^{}]*;\}").Count, "one entry in the style sheet of the RTF");
        }

        // A name that is something else stays something else.
        var other = NewDocument();
        other.Styles.Add(oneCharacter);
        other.Styles.Add("Cafe");
        Assert.StartsWith("This document has no style named \"Cafe\u0300\".", Thrown<KeyNotFoundException>(() => _ = other.Styles["Cafe\u0300"]).Message);
        // A text that is not valid Unicode has no normal form. It is a name as it is.
        var half = other.Styles.Add("Half \ud83d of a pair");
        True(ReferenceEquals(half, other.Styles["Half \ud83d of a pair"]) && !other.Styles.Contains("Half \ud83e of a pair"), "half of a surrogate pair");
    }

    // ---- based on ----------------------------------------------------------------------------------------------

    [Fact]
    public static void AStyleTakesWhatItDoesNotSetThroughAChainOfThreeStyles()
    {
        var doc = NewDocument();
        var borders = Borders.All(Red);
        var first = doc.Styles.Add("First");
        first.Font = PdfFontFamily.Times;
        first.FontSize = 14;
        first.Color = PdfColor.Red;
        first.Underline = true;
        first.SpaceAfter = 20;
        first.LeftIndent = 30;
        first.LineSpacing = 1.5;
        first.Borders = borders;
        first.Padding = 4;
        first.TabStops.Add(new TabStop(100));
        var second = doc.Styles.Add("Second", basedOn: first);
        second.Color = PdfColor.Blue;
        second.Bold = true;
        second.SpaceBefore = 9;
        second.Alignment = TextAlignment.Right;
        second.KeepWithNext = true;
        var third = doc.Styles.Add("Third", basedOn: second);
        third.Italic = true;
        third.SpaceAfter = 3;
        third.RightIndent = 12;
        third.WidowControl = false;

        var format = FormatOf(doc, doc.AddSection().AddParagraph("Text", third));
        True(ReferenceEquals(third, format.Style), "the style of the paragraph");
        // From the third style itself.
        True(format.Text.Italic, "italic, from the third");
        Equal(3, format.SpaceAfter, "space after, from the third, which sets it over the first");
        Equal(12, format.RightIndent, "right indent, from the third");
        Equal(false, format.WidowControl, "widow control, from the third");
        // From the second, one step away.
        Equal(PdfColor.Blue, format.Text.Color, "colour, from the second, which sets it over the first");
        True(format.Text.Bold, "bold, from the second");
        Equal(9, format.SpaceBefore, "space before, from the second");
        Equal(TextAlignment.Right, format.Alignment, "alignment, from the second");
        Equal(true, format.KeepWithNext, "keep with next, from the second");
        // From the first, two steps away.
        True(ReferenceEquals(PdfFontFamily.Times, format.Text.Font), "font, from the first");
        Equal(14, format.Text.Size, "size, from the first");
        True(format.Text.Underline, "underline, from the first");
        Equal(30, format.LeftIndent, "left indent, from the first");
        Equal(1.5, format.LineSpacing, "line spacing, from the first");
        True(ReferenceEquals(borders, format.Borders), "borders, from the first");
        Equal(4, format.Padding, "padding, from the first");
        Equal(new TabStop(100), format.TabStops.Single(), "tab stops, from the first");
        // What none of them sets is what a paragraph has without a style.
        Equal(0, format.FirstLineIndent, "first-line indent");
        Equal(false, format.PageBreakBefore, "page break before");
        True(format.LineHeight is null, "no exact line height");

        // A paragraph in the second style has nothing of the third, and one in the first nothing of the second.
        var middle = FormatOf(doc, new Paragraph("Text") { ParagraphStyle = second });
        True(!middle.Text.Italic && middle.SpaceAfter == 20 && middle.RightIndent == 0 && middle.WidowControl, "the second style has nothing of the third");
        True(middle.Text.Bold && middle.Text.Color == PdfColor.Blue && middle.SpaceBefore == 9, "and all of its own");
        var outer = FormatOf(doc, new Paragraph("Text") { ParagraphStyle = first });
        True(!outer.Text.Bold && outer.Text.Color == PdfColor.Red && outer.SpaceBefore == 0 && outer.Alignment == TextAlignment.Left && !outer.KeepWithNext, "the first style has nothing of the second");
    }

    [Fact]
    public static void TheChainOfThreeStylesReachesThePage()
    {
        var doc = NewDocument();
        var first = doc.Styles.Add("First");
        first.FontSize = 14;
        first.LeftIndent = 30;
        first.SpaceAfter = 20;
        var second = doc.Styles.Add("Second", basedOn: "First");
        second.Bold = true;
        second.Color = PdfColor.Red;
        var third = doc.Styles.Add("Third", basedOn: "Second");
        third.Italic = true;
        third.SpaceAfter = 3;
        var s = doc.AddSection();
        s.AddParagraph("In the third", "Third");
        s.AddParagraph("In the first", "First");
        s.AddParagraph("In none");
        var runs = Runs(doc);

        var big = new PdfFont(PdfFontFace.Helvetica, 14);
        var inThird = RunOf(runs, "In the third");
        Equal("Helvetica-BoldOblique", inThird.Font, "bold from the second style and italic from the third");
        Equal(14, inThird.Size, "the size of the first style");
        Equal(PdfColor.Red, inThird.Color, "the colour of the second style");
        Near(Left + 30, inThird.X, "the indent of the first style");
        var inFirst = RunOf(runs, "In the first");
        Equal("Helvetica", inFirst.Font, "the first style is neither bold nor italic");
        Equal(PdfColor.Black, inFirst.Color);
        Near(inThird.Y + big.LineHeight + 3, inFirst.Y, "3 points beneath the paragraph in the third style");
        var inNone = RunOf(runs, "In none");
        Equal(11, inNone.Size);
        Near(Left, inNone.X, "no indent without a style");
        // Both lines are centred between their top and bottom, so the baselines differ by half of each line height and ascent.
        double baseline14 = (big.LineHeight - (big.Ascent + big.Descent)) / 2 + big.Ascent, baseline11 = (LineHeight - (Body.Ascent + Body.Descent)) / 2 + Body.Ascent;
        Near(inFirst.Y - baseline14 + big.LineHeight + 20 + baseline11, inNone.Y, "20 points beneath the paragraph in the first style");
    }

    [Fact]
    public static void AChainThatLoopsIsRefusedWhenItIsMadeAndTheMessageNamesTheStyles()
    {
        var doc = NewDocument();
        var a = doc.Styles.Add("Alpha");
        var b = doc.Styles.Add("Beta", basedOn: a);
        var c = doc.Styles.Add("Gamma", basedOn: b);

        var self = Thrown<ArgumentException>(() => a.BasedOn = a);
        Assert.StartsWith("The style \"Alpha\" cannot be based on itself.", self.Message);

        var two = Thrown<ArgumentException>(() => a.BasedOn = b);
        Assert.StartsWith("The style \"Alpha\" cannot be based on \"Beta\", because \"Beta\" is based on \"Alpha\": each would take its values from the other, without end.", two.Message);

        var three = Thrown<ArgumentException>(() => a.BasedOn = c);
        Assert.StartsWith("The style \"Alpha\" cannot be based on \"Gamma\", because \"Gamma\" is based on \"Beta\" and \"Beta\" is based on \"Alpha\": each would take its values from the other, without end.", three.Message);

        // Nothing changed, and the document is laid out as before.
        True(ReferenceEquals(doc.Styles.Normal, a.BasedOn) && ReferenceEquals(a, b.BasedOn) && ReferenceEquals(b, c.BasedOn), "the chain is what it was");
        a.FontSize = 17;
        Equal(17, FormatOf(doc, doc.AddSection().AddParagraph("Text", c)).Text.Size, "the third style still takes its size from the first");
        Equal(1, doc.Render().Pages.Count);

        // A chain that does not loop can be changed freely: the third style on the first, then the second on the third.
        c.BasedOn = a;
        b.BasedOn = c;
        True(ReferenceEquals(c, b.BasedOn) && ReferenceEquals(a, c.BasedOn), "another order of the same three");
        Assert.Throws<ArgumentException>(() => a.BasedOn = b);
        // A heading style can be based on another, and loops are refused there too.
        doc.Styles.Heading2.BasedOn = doc.Styles.Heading1;
        Assert.Contains("\"Heading2\" is based on \"Heading1\"", Thrown<ArgumentException>(() => doc.Styles.Heading1.BasedOn = doc.Styles.Heading2).Message);
    }

    [Fact]
    public static void AStyleIsBasedOnTheBaseStyleUnlessItSaysOtherwise()
    {
        var doc = new Document();
        var label = doc.Styles.Add("Label");
        var note = doc.Styles.Add("Note", basedOn: label);
        True(ReferenceEquals(doc.Styles.Normal, label.BasedOn), "a new style is based on the base style");
        True(ReferenceEquals(doc.Styles.Normal, doc.Styles.Heading3.BasedOn), "and so is a heading style");
        note.BasedOn = null;
        True(ReferenceEquals(doc.Styles.Normal, note.BasedOn), "null stands for the base style");
        note.BasedOn = doc.Styles.Normal;
        True(ReferenceEquals(doc.Styles.Normal, note.BasedOn), "which can be given as well");

        True(doc.Styles.Normal.BasedOn is null, "the base style is based on nothing");
        doc.Styles.Normal.BasedOn = null;
        var based = Thrown<InvalidOperationException>(() => doc.Styles.Normal.BasedOn = label);
        Assert.StartsWith("\"Normal\" is the base style of its document: every other style is based on it in the end, so it cannot be based on \"Label\".", based.Message);
        True(doc.Styles.Normal.BasedOn is null, "and stays so");
    }

    [Fact]
    public static void AStyleCannotBeBasedOnAStyleOfAnotherDocument()
    {
        var doc = new Document();
        var other = new Document();
        var label = doc.Styles.Add("Label");
        var foreign = other.Styles.Add("Label");

        var set = Thrown<ArgumentException>(() => label.BasedOn = other.Styles.Heading1);
        Assert.StartsWith("The style \"Label\" cannot be based on \"Heading1\", because that style belongs to another document.", set.Message);
        var added = Thrown<ArgumentException>(() => doc.Styles.Add("Note", basedOn: foreign));
        Assert.StartsWith("The style \"Note\" cannot be based on \"Label\", because that style belongs to another document.", added.Message);
        True(!doc.Styles.Contains("Note") && ReferenceEquals(doc.Styles.Normal, label.BasedOn), "nothing changed");
        // The base style of another document is a style of another document too.
        Assert.Throws<ArgumentException>(() => label.BasedOn = other.Styles.Normal);
    }

    [Fact]
    public static void AChainOfStylesCanBeAHundredLongAndNoLonger()
    {
        Equal(100, ParagraphStyleCollection.MaxChainLength);
        var doc = NewDocument();
        var chain = new List<ParagraphStyle> { doc.Styles.Add("Style 1") };
        for (int i = 2; i <= 100; i++) chain.Add(doc.Styles.Add("Style " + i, basedOn: chain[^1]));
        chain[0].FontSize = 17;
        Equal(17, FormatOf(doc, new Paragraph("Text") { ParagraphStyle = chain[^1] }).Text.Size, "the hundredth style takes its size from the first");

        // One more is refused when it is added, and is not added.
        const string tooLong = "The style \"Style 101\" cannot be based on \"Style 100\": that makes a chain of 101 styles, each based on the next, and a chain can be 100 styles long at most. " +
            "Base the style on one that is nearer to the document's base style.";
        Assert.StartsWith(tooLong, Thrown<ArgumentException>(() => doc.Styles.Add("Style 101", basedOn: chain[^1])).Message);
        Assert.StartsWith(tooLong, Thrown<ArgumentException>(() => doc.Styles.Add("Style 101", basedOn: "Style 100")).Message);
        True(!doc.Styles.Contains("Style 101") && doc.Styles.Count == 107, "the style that was refused was not added");

        // So is a style that is based on another afterwards, with the styles that are based on it counted.
        var a = doc.Styles.Add("A");
        var b = doc.Styles.Add("B", basedOn: a);
        var c = doc.Styles.Add("C", basedOn: b);
        Assert.StartsWith("The style \"A\" cannot be based on \"Style 98\": that makes a chain of 101 styles,", Thrown<ArgumentException>(() => a.BasedOn = chain[97]).Message);
        True(ReferenceEquals(doc.Styles.Normal, a.BasedOn), "the style that was refused is based on what it was");
        a.BasedOn = chain[96];
        Equal(17, FormatOf(doc, new Paragraph("Text") { ParagraphStyle = c }).Text.Size, "a chain of exactly 100: 97, then A, B and C");
        Assert.StartsWith("The style \"Too far\" cannot be based on \"C\": that makes a chain of 101 styles,", Thrown<ArgumentException>(() => doc.Styles.Add("Too far", basedOn: c)).Message);
        // A style that is based on another no longer counts for the one it left.
        c.BasedOn = null;
        a.BasedOn = chain[97];
        Assert.StartsWith("The style \"C\" cannot be based on \"B\": that makes a chain of 101 styles,", Thrown<ArgumentException>(() => c.BasedOn = b).Message);
        c.BasedOn = a;
        Equal(17, FormatOf(doc, new Paragraph("Text") { ParagraphStyle = c }).Text.Size, "98, then A and C, with B beside C");

        // A loop through a long chain is told by its start and its end.
        string loop = Thrown<ArgumentException>(() => chain[0].BasedOn = chain[^1]).Message;
        Assert.StartsWith("The style \"Style 1\" cannot be based on \"Style 100\", because \"Style 100\" is based on \"Style 99\", \"Style 99\" is based on \"Style 98\", " +
            "\"Style 98\" is based on \"Style 97\", and so on through 94 more styles until \"Style 3\" is based on \"Style 2\" and \"Style 2\" is based on \"Style 1\": " +
            "each would take its values from the other, without end. Base one of them on another style, or on null for the document's base style.", loop);
        True(loop.Length < 600, $"a message of {loop.Length} characters");
        // A loop of seven is the longest that is told in full.
        string seven = Thrown<ArgumentException>(() => chain[0].BasedOn = chain[6]).Message;
        Equal(6, Regex.Matches(seven, "is based on").Count, "the six steps of a loop of seven styles");
        True(!seven.Contains("and so on"), "told in full");
        Assert.Contains("and so on through 2 more styles until", Thrown<ArgumentException>(() => chain[0].BasedOn = chain[7]).Message);
    }

    [Fact]
    public static void ADocumentCanHaveThousandsOfStylesAndAddingThemStaysQuick()
    {
        // Each style is checked against its own chain, which is short, and not against the styles there are.
        var doc = new Document();
        double started = ThreadCpu.Seconds();
        ParagraphStyle? previous = null;
        for (int i = 0; i < 20_000; i++) previous = doc.Styles.Add("Style " + i, basedOn: i % 100 == 0 ? null : previous);
        for (int i = 0; i < 20_000; i += 100) doc.Styles["Style " + (i + 99)].BasedOn = doc.Styles["Style " + (i + 98)];
        double cpu = ThreadCpu.Seconds() - started;
        Equal(20_007, doc.Styles.Count);
        True(cpu < 10, $"adding 20,000 styles took {cpu:0.0} seconds of processor time");
        string unknown = Thrown<KeyNotFoundException>(() => _ = doc.Styles["Style 20000"]).Message;
        True(unknown.Length < 700, $"a message of {unknown.Length} characters");
    }

    // ---- the base style ----------------------------------------------------------------------------------------

    [Fact]
    public static void TheBaseStyleHoldsTheFontSizeAndColourOfTheDocument()
    {
        var doc = new Document();
        // Not set: the document's properties read the defaults, as they always did.
        True(doc.Styles.Normal.FontSize is null && doc.Styles.Normal.Color is null && doc.Styles.Normal.Font is null, "a new base style sets nothing");
        Equal(11, doc.FontSize);
        Equal(PdfColor.Black, doc.TextColor);
        True(ReferenceEquals(PdfFontFamily.Arimo, doc.Font), "the default font");

        // Set on the document: the base style has it.
        doc.FontSize = 9;
        doc.TextColor = PdfColor.DarkGray;
        doc.Font = PdfFontFamily.Times;
        Equal(9, doc.Styles.Normal.FontSize);
        Equal(PdfColor.DarkGray, doc.Styles.Normal.Color);
        True(ReferenceEquals(PdfFontFamily.Times, doc.Styles.Normal.Font), "the font");

        // Set on the base style: the document has it.
        doc.Styles.Normal.FontSize = 12.5;
        doc.Styles.Normal.Color = PdfColor.Blue;
        doc.Styles.Normal.Font = PdfFontFamily.Courier;
        Equal(12.5, doc.FontSize);
        Equal(PdfColor.Blue, doc.TextColor);
        True(ReferenceEquals(PdfFontFamily.Courier, doc.Font), "the font");

        // Taken back: the defaults again.
        doc.Styles.Normal.FontSize = null;
        doc.Styles.Normal.Color = null;
        doc.Styles.Normal.Font = null;
        Equal(11, doc.FontSize);
        Equal(PdfColor.Black, doc.TextColor);
        True(ReferenceEquals(PdfFontFamily.Arimo, doc.Font), "the default font again");
        Assert.Throws<ArgumentNullException>(() => doc.Font = null!);
    }

    [Fact]
    public static void SettingTheBaseStyleGivesTheDocumentThatSettingTheDocumentGives()
    {
        static Document Build(Action<Document> set)
        {
            var doc = new Document { Tagged = false };
            set(doc);
            var s = doc.AddSection();
            s.Header.AddParagraph("Header");
            s.AddHeading("Heading", 4);
            s.AddParagraph("Body ").AddBold("bold");
            s.AddBullet("Bullet");
            s.AddTable().AddRow("cell", "cell");
            s.AddTextFrame(300, 300, 100).AddParagraph("Frame");
            return doc;
        }
        var byDocument = Build(doc => { doc.Font = PdfFontFamily.Helvetica; doc.FontSize = 9; doc.TextColor = PdfColor.Blue; });
        var byStyle = Build(doc => { doc.Styles.Normal.Font = PdfFontFamily.Helvetica; doc.Styles.Normal.FontSize = 9; doc.Styles.Normal.Color = PdfColor.Blue; });
        SamePages(byDocument, byStyle, "set on the base style");
        Equal(byDocument.ToRtf(), byStyle.ToRtf(), "the RTF");
        var runs = Runs(byStyle);
        True(runs.Count >= 7 && runs.All(run => run.Color == PdfColor.Blue), "all text is blue");
        Equal("9,11", string.Join(",", runs.Select(run => run.Size).Distinct().Order()), "all text is 9 points, but for the heading of level 4, which sets 11");
    }

    [Fact]
    public static void TheBaseStyleFormatsEveryParagraphThatSaysNothingElse()
    {
        Document Build(bool styled)
        {
            var doc = NewDocument();
            if (styled)
            {
                doc.Styles.Normal.SpaceAfter = 15;
                doc.Styles.Normal.LeftIndent = 20;
                doc.Styles.Normal.Italic = true;
            }
            var s = doc.AddSection();
            void Set(Paragraph p)
            {
                if (styled) return;
                p.SpaceAfter = 15;
                p.LeftIndent = 20;
                p.TextStyle.Italic = true;
            }
            Set(s.Header.AddParagraph("Header"));
            Set(s.Footer.AddParagraph("Footer"));
            Set(s.AddParagraph("Body"));
            Set(s.AddParagraph("In a style that sets nothing", doc.Styles.Add("Empty")));
            var cell = s.AddTable().AddRow().AddCell();
            Set(cell.AddParagraph("Cell, first"));
            Set(cell.AddParagraph("Cell, second"));
            var frame = s.AddTextFrame(250, 300, 150);
            Set(frame.AddParagraph("Frame, first"));
            Set(frame.AddParagraph("Frame, second"));
            // These set a value of their own, which the base style leaves alone: a heading its space after (8,
            // through its style), a bullet its indent (18) and its space after (3), a cell made from text its
            // space after (0).
            var heading = s.AddHeading("Heading");
            var bullet = s.AddBullet("Bullet");
            var made = s.AddTable().AddRow("Made from text")[0].Blocks.OfType<Paragraph>().Single();
            if (!styled)
            {
                heading.LeftIndent = 20;
                heading.TextStyle.Italic = true;
                bullet.TextStyle.Italic = true;
                made.LeftIndent = 20;
                made.TextStyle.Italic = true;
            }
            Set(s.AddParagraph("Last"));
            return doc;
        }
        SamePages(Build(styled: false), Build(styled: true), "the base style, against the same values set on every paragraph");
        Equal(WithoutStyleNames(Build(styled: false).ToRtf()), WithoutStyleNames(Build(styled: true).ToRtf()), "the RTF");
        Assert.Contains("\\sa300", Regex.Match(Build(styled: true).ToRtf(), @"\{\\s10\\sbasedon0[^{}]*Empty;\}").Value);

        var runs = Runs(Build(styled: true));
        True(runs.Count >= 12, "the text of the twelve paragraphs");
        Equal("", string.Join("|", runs.Where(run => !run.Font.EndsWith("Oblique")).Select(run => run.Text)), "text that is not italic");
        Near(Left + 20, RunOf(runs, "Body").X, "the indent of the base style");
        Near(RunOf(runs, "Body").Y + LineHeight + 15, RunOf(runs, "In a style that sets nothing").Y, "the space after of the base style");
    }

    [Fact]
    public static void ATableRowStillSetsTheTextOfItsParagraphsOverTheBaseStyle()
    {
        var doc = NewDocument();
        doc.Styles.Normal.FontSize = 10;
        var large = doc.Styles.Add("Large");
        large.FontSize = 16;
        var bold = doc.Styles.Add("Bold only");
        bold.Bold = true;
        var s = doc.AddSection();
        var row = s.AddTable().AddRow();
        row.TextStyle.FontSize = 8;
        row.TextStyle.Color = PdfColor.Blue;
        var cell = row.AddCell();
        cell.AddParagraph("Plain in the row");
        cell.AddParagraph("Named base style in the row", doc.Styles.Normal);
        cell.AddParagraph("Bold in the row", bold);
        cell.AddParagraph("Large in the row", large);
        s.AddParagraph("Outside");
        var runs = Runs(doc);

        Equal(8, RunOf(runs, "Plain in the row").Size, "the row sets the size for its paragraphs");
        Equal(8, RunOf(runs, "Named base style in the row").Size, "naming the base style is the same as naming none");
        Equal(8, RunOf(runs, "Bold in the row").Size, "a style that sets no size leaves the row's");
        Equal("Helvetica-Bold", RunOf(runs, "Bold in the row").Font);
        Equal(16, RunOf(runs, "Large in the row").Size, "a style that sets a size wins over the row");
        True(runs.Where(run => run.Text.EndsWith("in the row")).All(run => run.Color == PdfColor.Blue), "the colour of the row, which no style sets");
        Equal(10, RunOf(runs, "Outside").Size, "the base style outside the table");
    }

    // ---- using a style on a paragraph --------------------------------------------------------------------------

    [Fact]
    public static void AParagraphUsesAStyleAsAnObjectOrByItsNameAndBothGiveTheSame()
    {
        Document Build(int way)
        {
            var doc = NewDocument();
            var label = doc.Styles.Add("Label");
            label.Bold = true;
            label.FontSize = 9;
            label.SpaceAfter = 1;
            label.LeftIndent = 12;
            var s = doc.AddSection();
            var cell = s.AddTable().AddRow().AddCell();
            var frame = s.AddTextFrame(250, 300, 150);
            Paragraph inSection, inCell, inFrame;
            switch (way)
            {
                case 0:
                    inSection = s.AddParagraph("In the section", label);
                    inCell = cell.AddParagraph("In a cell", label);
                    inFrame = frame.AddParagraph("In a frame", label);
                    break;
                case 1:
                    inSection = s.AddParagraph("In the section", "Label");
                    inCell = cell.AddParagraph("In a cell", "LABEL");
                    inFrame = frame.AddParagraph("In a frame", "label");
                    break;
                case 2:
                    (inSection = s.AddParagraph("In the section")).ParagraphStyle = doc.Styles["Label"];
                    (inCell = cell.AddParagraph("In a cell")).ParagraphStyle = label;
                    (inFrame = frame.AddParagraph("In a frame")).ParagraphStyle = label;
                    break;
                case 3:
                    (inSection = s.AddParagraph("In the section")).Style = "Label";
                    (inCell = cell.AddParagraph("In a cell")).Style = "Label";
                    (inFrame = frame.AddParagraph("In a frame")).Style = "Label";
                    break;
                default:
                    // By hand, without the style.
                    inSection = s.AddParagraph("In the section");
                    inCell = cell.AddParagraph("In a cell");
                    inFrame = frame.AddParagraph("In a frame");
                    foreach (var p in new[] { inSection, inCell, inFrame })
                    {
                        p.TextStyle = new TextStyle { Bold = true, FontSize = 9 };
                        p.SpaceAfter = 1;
                        p.LeftIndent = 12;
                    }
                    break;
            }
            Equal(way == 4 ? null : "Label", inSection.Style, "the name of the paragraph's style");
            s.AddParagraph("After");
            return doc;
        }
        var byHand = Build(4);
        string[] ways = ["AddParagraph(text, style)", "AddParagraph(text, name)", "ParagraphStyle", "Style"];
        for (int way = 0; way < ways.Length; way++) SamePages(byHand, Build(way), ways[way]);
        var runs = Runs(Build(1));
        Equal("Helvetica-Bold 9", $"{RunOf(runs, "In a cell").Font} {RunOf(runs, "In a cell").Size}", "the style is used");
        Near(Left + 12, RunOf(runs, "In the section").X, "with its indent");
    }

    [Fact]
    public static void AnEmptyParagraphInAStyleGetsItsTextAfterwards()
    {
        var doc = NewDocument();
        doc.Styles.Add("Label").FontSize = 9;
        var s = doc.AddSection();
        s.AddParagraph("", "Label").AddText("Name: ").AddBold("Ada");
        s.AddParagraph("", doc.Styles["Label"]).AddText("Second");
        var runs = Runs(doc);
        Equal("9,9,9", string.Join(",", runs.Select(run => run.Size)));
        Equal("Helvetica-Bold", RunOf(runs, "Ada").Font);
        Assert.Throws<ArgumentNullException>(() => s.AddParagraph("x", (string)null!));
        Assert.Throws<ArgumentNullException>(() => s.AddParagraph("x", (ParagraphStyle)null!));
        Equal(2, s.Blocks.Count, "a paragraph that was refused its style was not added");
    }

    [Fact]
    public static void TheStyleOfAParagraphIsTheOneGivenLast()
    {
        var doc = NewDocument();
        var label = doc.Styles.Add("Label");
        label.FontSize = 9;
        var note = doc.Styles.Add("Note");
        note.FontSize = 13;
        var p = doc.AddSection().AddParagraph("Text");
        True(p.ParagraphStyle is null && p.Style is null, "a new paragraph has no style");

        p.ParagraphStyle = label;
        Equal("Label", p.Style, "the name of the style that was given as an object");
        p.Style = "Note";
        True(ReferenceEquals(note, p.ParagraphStyle), "a name takes the place of the object, and reads as the style of that name");
        Equal("Note", p.Style);
        Equal(13, FormatOf(doc, p).Text.Size, "the style named last");
        p.ParagraphStyle = label;
        Equal("Label", p.Style, "an object takes the place of the name");
        Equal(9, FormatOf(doc, p).Text.Size, "the style given last");

        p.Style = null;
        True(p.ParagraphStyle is null && p.Style is null && FormatOf(doc, p).Style is null, "null takes the style away");
        Equal(11, FormatOf(doc, p).Text.Size);
        p.Style = "Note";
        p.ParagraphStyle = null;
        True(p.Style is null && FormatOf(doc, p).Style is null, "null for the object does too");

        // A name reads as an object where the paragraph knows its document and the document has the style.
        p.Style = "Added later";
        True(p.ParagraphStyle is null && p.Style == "Added later", "a name the document does not have yet reads as no object, and keeps the name");
        var later = doc.Styles.Add("Added later");
        True(ReferenceEquals(later, p.ParagraphStyle), "and as the style once the document has it");
        var alone = new Paragraph("Text") { Style = "Note" };
        True(alone.ParagraphStyle is null && alone.Style == "Note", "a paragraph that is in no document has the name alone");
        doc.Sections[0].Add(alone);
        True(ReferenceEquals(note, alone.ParagraphStyle), "until it is added to one");
        // So the style of one paragraph can be given to another, whichever way the first got it.
        var heading = doc.Sections[0].AddHeading("Heading", 2);
        True(ReferenceEquals(doc.Styles.Heading2, heading.ParagraphStyle), "a heading reads the heading style of its level");
        var like = doc.Sections[0].AddParagraph("Like the heading");
        like.ParagraphStyle = heading.ParagraphStyle;
        Equal(15, FormatOf(doc, like).Text.Size, "the size of a heading of level 2");
        p.Style = null;

        Assert.Contains("cannot be empty", Thrown<ArgumentException>(() => p.Style = "").Message);
        Assert.Throws<ArgumentException>(() => p.Style = "  ");
        True(p.Style is null, "a name that was refused changed nothing");
    }

    /// <summary>One value of a style, the same value set on a paragraph, and a second value for the paragraph to set over the style.</summary>
    private sealed record Value(string Name, Action<ParagraphStyle> OnStyle, Action<Paragraph> OnParagraph, Action<Paragraph> Otherwise, Func<ParagraphFormat, object?> Read)
    {
        public override string ToString() => Name;
    }

    private static readonly Borders Boxed = Borders.All(Red), Underlined = new() { Bottom = Blue };

    private static readonly Value[] Values =
    [
        new("Font", s => s.Font = PdfFontFamily.Times, p => p.TextStyle.Font = PdfFontFamily.Times, p => p.TextStyle.Font = PdfFontFamily.Courier, f => f.Text.Font.Name),
        new("FontSize", s => s.FontSize = 15, p => p.TextStyle.FontSize = 15, p => p.TextStyle.FontSize = 11, f => f.Text.Size),
        new("Color", s => s.Color = PdfColor.Red, p => p.TextStyle.Color = PdfColor.Red, p => p.TextStyle.Color = PdfColor.Black, f => f.Text.Color),
        new("Bold", s => s.Bold = true, p => p.TextStyle.Bold = true, p => p.TextStyle.Bold = false, f => f.Text.Bold),
        new("Italic", s => s.Italic = true, p => p.TextStyle.Italic = true, p => p.TextStyle.Italic = false, f => f.Text.Italic),
        new("Underline", s => s.Underline = true, p => p.TextStyle.Underline = true, p => p.TextStyle.Underline = false, f => f.Text.Underline),
        new("Strikethrough", s => s.Strikethrough = true, p => p.TextStyle.Strikethrough = true, p => p.TextStyle.Strikethrough = false, f => f.Text.Extras?.Strikethrough ?? false),
        new("Highlight", s => s.Highlight = PdfColor.Red, p => p.TextStyle.Highlight = PdfColor.Red, p => p.TextStyle.Highlight = PdfColor.White, f => f.Text.Extras?.Highlight),
        new("LetterSpacing", s => s.LetterSpacing = 2, p => p.TextStyle.LetterSpacing = 2, p => p.TextStyle.LetterSpacing = 0, f => f.Text.Extras?.LetterSpacing ?? 0),
        new("Alignment", s => s.Alignment = TextAlignment.Justify, p => p.Alignment = TextAlignment.Justify, p => p.Alignment = TextAlignment.Left, f => f.Alignment),
        new("SpaceBefore", s => s.SpaceBefore = 17, p => p.SpaceBefore = 17, p => p.SpaceBefore = 0, f => f.SpaceBefore),
        new("SpaceAfter", s => s.SpaceAfter = 13, p => p.SpaceAfter = 13, p => p.SpaceAfter = 6, f => f.SpaceAfter),
        new("LineSpacing", s => s.LineSpacing = 1.7, p => p.LineSpacing = 1.7, p => p.LineSpacing = 1, f => f.LineSpacing),
        new("LineHeight", s => s.LineHeight = 21, p => p.LineHeight = 21, p => p.LineHeight = null, f => f.LineHeight),
        new("LeftIndent", s => s.LeftIndent = 30, p => p.LeftIndent = 30, p => p.LeftIndent = 0, f => f.LeftIndent),
        new("RightIndent", s => s.RightIndent = 44, p => p.RightIndent = 44, p => p.RightIndent = 0, f => f.RightIndent),
        new("FirstLineIndent", s => s.FirstLineIndent = 25, p => p.FirstLineIndent = 25, p => p.FirstLineIndent = 0, f => f.FirstLineIndent),
        new("KeepWithNext", s => s.KeepWithNext = true, p => p.KeepWithNext = true, p => p.KeepWithNext = false, f => f.KeepWithNext),
        new("PageBreakBefore", s => s.PageBreakBefore = true, p => p.PageBreakBefore = true, p => p.PageBreakBefore = false, f => f.PageBreakBefore),
        new("WidowControl", s => s.WidowControl = false, p => p.WidowControl = false, p => p.WidowControl = true, f => f.WidowControl),
        new("MaxLines", s => s.MaxLines = 2, p => p.MaxLines = 2, p => p.MaxLines = int.MaxValue, f => f.MaxLines),
        new("Hyphenate", s => s.Hyphenate = false, p => p.Hyphenate = false, p => p.Hyphenate = true, f => f.Hyphenate),
        new("Language", s => s.Language = "de", p => p.Language = "de", p => p.Language = "en", f => f.Language),
        new("Borders", s => s.Borders = Boxed, p => p.Borders = Boxed, p => p.Borders = null, f => f.Borders),
        new("Padding", s => { s.Borders = Underlined; s.Padding = 5; }, p => { p.Borders = Underlined; p.Padding = 5; }, p => p.Padding = 0, f => f.Padding),
        new("TabStops", s => s.TabStops.Add(new TabStop(200, TabAlignment.Right, TabLeader.Dots)), p => p.TabStops.Add(new TabStop(200, TabAlignment.Right, TabLeader.Dots)),
            p => p.TabStops.Add(new TabStop(90)), f => string.Join(";", f.TabStops)),
    ];

    public static TheoryData<string> ValueNames => new(Values.Select(value => value.Name));

    [Fact]
    public static void TheValuesTestedAreAllThatAStyleHas()
    {
        // A value added to the class has to be added to the tests of this file as well.
        // The outline level is not in the list: it changes no page, and the tests of headings have it.
        // Nor is Size, the old name of FontSize: OldNameOfFontSizeTests has it.
        var tested = Values.Select(value => value.Name).Append("BasedOn").Append("OutlineLevel").Append("Size").Order().ToList();
        Equal(string.Join(",", tested), string.Join(",", WritableMembers(typeof(ParagraphStyle)).Append("TabStops").Order()), "what can be set on a style");
    }

    /// <summary>
    /// Two paragraphs near the end of a page, where every value shows: a line with tabs and a text of several
    /// lines, for which the first page has room for one line and a half. A last paragraph follows them.
    /// </summary>
    private static Document NearThePageEnd(Action<Document, Paragraph> format, bool tagged = false)
    {
        var doc = NewDocument(tagged);
        // Every third word can be divided, but not in German.
        doc.Hyphenation.Add(new HyphenationPatterns("en", "1mo"));
        var s = doc.AddSection();
        s.AddSpacer(648 - (2.5 * LineHeight + 6));
        var tabbed = s.AddParagraph("Tabbed\tstart\tend");
        var wrapped = s.AddParagraph(string.Join(" ", Enumerable.Range(0, 70).Select(i => i % 3 == 0 ? "momomomomomomo" : "word" + i)));
        format(doc, tabbed);
        format(doc, wrapped);
        s.AddParagraph("After");
        return doc;
    }

    [Theory]
    [MemberData(nameof(ValueNames))]
    public static void AValueOfAStyleDoesWhatTheSameValueDoesOnAParagraph(string name)
    {
        var value = Values.Single(v => v.Name == name);
        var plain = NearThePageEnd((_, _) => { });
        var byHand = NearThePageEnd((_, p) => value.OnParagraph(p));
        ParagraphStyle Styled(Document doc)
        {
            if (doc.Styles.Contains("Styled")) return doc.Styles["Styled"];
            var style = doc.Styles.Add("Styled");
            value.OnStyle(style);
            return style;
        }
        var byStyle = NearThePageEnd((doc, p) => p.ParagraphStyle = Styled(doc));
        // Through a second style that is based on the first and sets nothing.
        var byBase = NearThePageEnd((doc, p) => p.ParagraphStyle = doc.Styles.Contains("Derived") ? doc.Styles["Derived"] : doc.Styles.Add("Derived", basedOn: Styled(doc)));
        // Through the base style of the document, which formats the paragraph that has no style. The last
        // paragraph is given what it has without one, so that only the two paragraphs are changed.
        var byNormal = NearThePageEnd((doc, p) =>
        {
            if (doc.Styles.Contains("Plain")) return;
            value.OnStyle(doc.Styles.Normal);
            doc.Styles.Add("Plain");
        });
        var last = (Paragraph)byNormal.Sections[0].Blocks[^1];
        last.ParagraphStyle = byNormal.Styles["Plain"];
        value.Otherwise(last);
        if (name == "Padding") last.Borders = null;
        if (name == "TabStops") last.TabStops.Clear();

        var expected = Pages(byHand);
        True(!expected.SequenceEqual(Pages(plain)), $"{name} changes the pages of this document, so the comparison says something");
        SamePages(byHand, byStyle, $"{name} from the style of the paragraph");
        SamePages(byHand, byBase, $"{name} from the style that the paragraph's style is based on");
        // The text of the base style is the text of the whole document, the last paragraph included; the test
        // of the base style covers that. Here only what it does to a paragraph is compared.
        if (value.Read(FormatOf(byNormal, last))?.Equals(value.Read(FormatOf(plain, new Paragraph()))) == true)
            SamePages(byHand, byNormal, $"{name} from the base style");

        // The RTF is that of the values set by hand, but for the entry and the number that name the style.
        static string WithoutNames(Document doc) => WithoutStyleNames(doc.ToRtf());
        Equal(WithoutNames(byHand), WithoutNames(byStyle), $"RTF with {name} from the style");
        Equal(WithoutNames(byHand), WithoutNames(byBase), $"RTF with {name} from the style it is based on");
        // RTF has no word for the most lines of a text.
        True(name == "MaxLines" || WithoutNames(byStyle) != WithoutNames(plain), $"{name} changes the RTF of this document, so the comparison says something");
    }

    [Theory]
    [MemberData(nameof(ValueNames))]
    public static void WhatIsSetOnTheParagraphWinsOverItsStyle(string name)
    {
        var value = Values.Single(v => v.Name == name);
        var doc = NewDocument();
        var style = doc.Styles.Add("Styled");
        value.OnStyle(style);
        // Every other value is set on the style too, so that the paragraph is seen to change one value only.
        var others = doc.Styles.Add("Everything else", basedOn: style);
        foreach (var other in Values.Where(v => v.Name != name && !(name is "Padding" or "Borders" && v.Name is "Padding" or "Borders"))) other.OnStyle(others);

        var styled = new Paragraph("Text") { ParagraphStyle = others };
        var own = new Paragraph("Text") { ParagraphStyle = others };
        value.Otherwise(own);
        var without = new Paragraph("Text");
        value.Otherwise(without);

        var fromStyle = FormatOf(doc, styled);
        var fromParagraph = FormatOf(doc, own);
        True(!Equals(value.Read(fromStyle), value.Read(fromParagraph)), $"{name}: the paragraph sets another value than its style, {value.Read(fromParagraph)} and not {value.Read(fromStyle)}");
        Equal(value.Read(FormatOf(doc, without)), value.Read(fromParagraph), $"{name}: the value of the paragraph is used");
        foreach (var other in Values.Where(v => v.Name != name && !(name is "Padding" or "Borders" && v.Name is "Padding" or "Borders")))
            Equal(other.Read(fromStyle), other.Read(fromParagraph), $"{other.Name} is still the style's when the paragraph sets {name}");

        // On the page: the paragraph that sets the value over its style is the paragraph with that value and no style.
        if (name is "Padding" or "TabStops") return;
        var overStyle = NearThePageEnd((d, p) =>
        {
            if (!d.Styles.Contains("Styled")) value.OnStyle(d.Styles.Add("Styled"));
            p.ParagraphStyle = d.Styles["Styled"];
            value.Otherwise(p);
        });
        SamePages(NearThePageEnd((_, p) => value.Otherwise(p)), overStyle, $"{name} set on the paragraph over its style");
    }

    [Fact]
    public static void AValueSetBackToItsDefaultOnTheParagraphStillWinsOverTheStyle()
    {
        var doc = NewDocument();
        var style = doc.Styles.Add("Styled");
        style.SpaceAfter = 12;
        style.Alignment = TextAlignment.Center;
        style.WidowControl = false;
        style.KeepWithNext = true;
        style.LineSpacing = 2;
        style.LineHeight = 30;
        style.Borders = Boxed;
        // The values a paragraph has when nothing is set, set on purpose.
        var p = new Paragraph("Text") { ParagraphStyle = style, SpaceAfter = 6, Alignment = TextAlignment.Left, WidowControl = true, KeepWithNext = false, LineSpacing = 1, LineHeight = null, Borders = null };
        var format = FormatOf(doc, p);
        Equal(6, format.SpaceAfter);
        Equal(TextAlignment.Left, format.Alignment);
        True(format.WidowControl && !format.KeepWithNext, "widow control and keep with next");
        Equal(1, format.LineSpacing);
        True(format.LineHeight is null, "null takes the exact line height of the style away");
        True(format.Borders is null && format.BorderInsets(468) is null, "null takes the border lines of the style away");

        // A paragraph that was never told keeps the style's.
        format = FormatOf(doc, new Paragraph("Text") { ParagraphStyle = style });
        True(format.SpaceAfter == 12 && format.Alignment == TextAlignment.Center && !format.WidowControl && format.KeepWithNext && format.LineSpacing == 2 && format.LineHeight == 30 && format.Borders == Boxed, "the style's values");

        // Inside styles, 0 takes an exact line height away and Borders.None the lines.
        var derived = doc.Styles.Add("Derived", basedOn: style);
        derived.LineHeight = 0;
        derived.Borders = Borders.None;
        format = FormatOf(doc, new Paragraph("Text") { ParagraphStyle = derived });
        True(format.LineHeight is null && format.BorderInsets(468) is null, "a style that is based on another can take both away");
        var line = Assert.IsType<LineFragment>(LayoutEngine.LayoutParagraph(new Paragraph("Text") { ParagraphStyle = derived }, 400, new LayoutContext { Document = doc }, doc.BaseTextStyle()).Single());
        Near(2 * LineHeight + 12, line.Height, "twice the line height of the font, and the space after");
    }

    [Fact]
    public static void TabStopsOfTheParagraphTakeThePlaceOfThoseOfItsStyle()
    {
        var doc = NewDocument();
        var style = doc.Styles.Add("Columns");
        style.TabStops.Add(new TabStop(100));
        style.TabStops.Add(new TabStop(300));
        var derived = doc.Styles.Add("Other columns", basedOn: style);
        var s = doc.AddSection();
        s.AddParagraph("a\tb\tc", style);
        var own = s.AddParagraph("d\te\tf", style);
        own.TabStops.Add(new TabStop(250));
        s.AddParagraph("g\th\ti", derived);
        var runs = Runs(doc);
        Equal("172,372", $"{RunOf(runs, "b").X},{RunOf(runs, "c").X}", "the stops of the style");
        // After the paragraph's one stop a tab moves to the next half inch, 288 points in, and not to the
        // style's stop at 300.
        Equal("322,360", $"{RunOf(runs, "e").X},{RunOf(runs, "f").X}", "the stop of the paragraph, and none of the style's");
        Equal("172,372", $"{RunOf(runs, "h").X},{RunOf(runs, "i").X}", "a style with no stops has those of the style it is based on");
        derived.TabStops.Add(new TabStop(50));
        runs = Runs(doc);
        Equal("122", $"{RunOf(runs, "h").X}", "and its own once it has any");
        True(RunOf(runs, "i").X < 172, "of which there is one, so the second tab moves to the next half inch");
    }

    [Fact]
    public static void ARunOfTextWinsOverTheParagraphAndTheParagraphOverItsStyle()
    {
        var doc = NewDocument();
        var style = doc.Styles.Add("Styled");
        style.Bold = true;
        style.Color = PdfColor.Red;
        style.FontSize = 14;
        style.Italic = true;
        var p = doc.AddSection().AddParagraph("", style);
        // The paragraph sets the colour over its style, and takes the italic away.
        p.TextStyle.Color = PdfColor.Blue;
        p.TextStyle.Italic = false;
        p.AddText("styled ");
        // The run sets the size over the style, and takes the bold away.
        p.AddText("run", new TextStyle { Bold = false, FontSize = 8 });
        p.AddText(" green", new TextStyle { Color = PdfColor.Green });
        p.AddBold(" bold");
        var runs = Runs(doc);

        var styled = RunOf(runs, "styled ");
        Equal("Helvetica-Bold 14", $"{styled.Font} {styled.Size}", "bold and size from the style, italic taken away by the paragraph");
        Equal(PdfColor.Blue, styled.Color, "colour from the paragraph");
        var run = RunOf(runs, "run");
        Equal("Helvetica 8", $"{run.Font} {run.Size}", "the run is not bold and has its own size");
        Equal(PdfColor.Blue, run.Color, "what the run does not set is the paragraph's");
        Equal(PdfColor.Green, RunOf(runs, " green").Color, "the run's colour wins over the paragraph's and the style's");
        Equal("Helvetica-Bold 14", $"{RunOf(runs, " green").Font} {RunOf(runs, " green").Size}", "what it does not set is the style's");
        Equal("Helvetica-Bold", RunOf(runs, " bold").Font);

        string rtf = doc.ToRtf();
        Assert.Matches(@"\{\\f0\\fs28\\cf\d\\b styled \}\{\\f0\\fs16\\cf\d run\}", rtf);
    }

    [Fact]
    public static void AStyleChangedAfterItsParagraphsWereAddedStillAppliesToThem()
    {
        var doc = NewDocument();
        var s = doc.AddSection();
        // The paragraphs come first: one names a style that the document does not have yet.
        var label = doc.Styles.Add("Label");
        var first = s.AddParagraph("First", label);
        var second = s.AddParagraph("Second", "Added later");
        var heading = s.AddHeading("Heading", 2);
        s.AddParagraph("Plain");

        var later = doc.Styles.Add("Added later", basedOn: label);
        later.Italic = true;
        label.FontSize = 16;
        label.LeftIndent = 40;
        doc.Styles.Heading2.Color = PdfColor.Red;
        doc.Styles.Normal.FontSize = 10;
        var runs = Runs(doc);
        Equal("16,16,15,10", string.Join(",", runs.Select(run => run.Size)), "sizes");
        Near(Left + 40, RunOf(runs, "First").X, "the indent set after the paragraph was added");
        Equal("Helvetica-Oblique", RunOf(runs, "Second").Font, "the style that was added after the paragraph that names it");
        Equal(PdfColor.Red, RunOf(runs, "Heading").Color, "the heading style changed after the heading was added");

        // Changed again after the document was laid out: the next layout has the new values, and so has the RTF.
        label.FontSize = 8;
        label.LeftIndent = null;
        later.BasedOn = null;
        doc.Styles.Heading2.Color = null;
        runs = Runs(doc);
        Equal("8,10,15,10", string.Join(",", runs.Select(run => run.Size)), "sizes after the change");
        Near(Left, RunOf(runs, "First").X, "the indent taken back");
        Equal(PdfColor.Black, RunOf(runs, "Heading").Color);
        Assert.Contains("\\fs16\\cf1 First", doc.ToRtf());
        label.FontSize = 30;
        Assert.Contains("\\fs60\\cf1 First", doc.ToRtf());
    }

    // ---- reading a paragraph -----------------------------------------------------------------------------------

    private static string Sides(Borders? b) =>
        b is null ? "null" : "[" + (b.Left is null ? "" : "L") + (b.Top is null ? "" : "T") + (b.Right is null ? "" : "R") + (b.Bottom is null ? "" : "B") + "]";

    /// <summary>What a paragraph reads for each value of its formatting.</summary>
    private static string Read(Paragraph p) => FormattableString.Invariant(
        $"{p.Alignment} before {p.SpaceBefore} after {p.SpaceAfter} spacing {p.LineSpacing} height {p.LineHeight} indents {p.LeftIndent} {p.RightIndent} {p.FirstLineIndent} keep {p.KeepWithNext} break {p.PageBreakBefore} widows {p.WidowControl} borders {Sides(p.Borders)} padding {p.Padding} lines {p.MaxLines} divided {p.Hyphenate} {p.Language} level {p.OutlineLevel} {p.StructureType ?? "P"}");

    /// <summary>The same values as the layout and the RTF export have them for the paragraph.</summary>
    private static string LaidOut(ParagraphFormat f) => FormattableString.Invariant(
        $"{(f.AlignmentGiven ? f.Alignment : null)} before {f.SpaceBefore} after {f.SpaceAfter} spacing {f.LineSpacing} height {f.LineHeight} indents {f.LeftIndent} {f.RightIndent} {f.FirstLineIndent} keep {f.KeepWithNext} break {f.PageBreakBefore} widows {f.WidowControl} borders {Sides(f.Borders)} padding {f.Padding} lines {f.MaxLines} divided {f.Hyphenate} {f.Language} level {f.OutlineLevel} {f.StructureType ?? "P"}");

    private const string AsWithoutAStyle = " before 0 after 6 spacing 1 height  indents 0 0 0 keep False break False widows True borders null padding 0 lines  divided True  level 0 P";

    /// <summary>The values of the paragraph formatting that a paragraph reads; its text and its tab stops it reads as its own.</summary>
    public static TheoryData<string> ValuesThatAreRead => new(Values.Select(value => value.Name).Where(name => name is not ("Font" or "FontSize" or "Color" or "Bold" or "Italic" or "Underline" or "Strikethrough" or "Highlight" or "LetterSpacing" or "TabStops")));

    [Theory]
    [MemberData(nameof(ValuesThatAreRead))]
    public static void AParagraphReadsTheValueItIsLaidOutWith(string name)
    {
        var value = Values.Single(v => v.Name == name);
        var doc = NewDocument();
        var styled = doc.Styles.Add("Styled");
        value.OnStyle(styled);
        var derived = doc.Styles.Add("Derived", basedOn: styled);
        var third = doc.Styles.Add("Third", basedOn: "Derived");
        var s = doc.AddSection();
        var table = s.AddTable();
        var cell = table.AddRow().AddCell();
        var nested = cell.AddTable().AddRow().AddCell();
        var frame = s.AddTextFrame(100, 100, 200);
        BlockContainer[] places = [s, s.Header, s.Footer, cell, nested, frame.Content, nested.AddTextFrame(0, 0, 50).Content];
        string expected = LaidOut(FormatOf(doc, new Paragraph("Text") { ParagraphStyle = styled }));
        True(expected != AsWithoutAStyle, $"{name} of the style is seen in what is read: {expected}");
        foreach (var place in places)
        {
            // The style as an object, by its name, and through one and two styles that are based on it.
            Paragraph[] paragraphs = [place.AddParagraph("Text", styled), place.AddParagraph("Text", "styled"), place.AddParagraph("Text", derived), place.AddParagraph("Text", "Third")];
            foreach (var p in paragraphs)
            {
                Equal(expected, Read(p), $"{name}, read from a paragraph in the style \"{p.Style}\"");
                Equal(LaidOut(FormatOf(doc, p)), Read(p), $"{name}: what is read is what the paragraph is laid out with");
            }
            // A value set on the paragraph is the one that is read, and the rest stays the style's.
            value.Otherwise(paragraphs[0]);
            Equal(LaidOut(FormatOf(doc, paragraphs[0])), Read(paragraphs[0]), $"{name}, set on the paragraph");
            True(Read(paragraphs[0]) != expected, $"{name}: the paragraph's own value is read");
            // A paragraph without a style reads none of it.
            Equal(AsWithoutAStyle, Read(place.AddParagraph("Text")), "a paragraph without a style");
        }

        // The same value on the base style is read by every paragraph that does not say otherwise.
        var other = NewDocument();
        value.OnStyle(other.Styles.Normal);
        var empty = other.Styles.Add("Empty");
        var section = other.AddSection();
        Paragraph[] plain = [section.AddParagraph("Text"), section.Header.AddParagraph("Text"), section.AddTable().AddRow().AddCell().AddParagraph("Text"), section.AddTextFrame(0, 0, 100).AddParagraph("Text"),
            section.AddParagraph("Text", empty), section.AddParagraph("Text", "Normal")];
        foreach (var p in plain)
        {
            Equal(expected, Read(p), $"{name} of the base style");
            Equal(LaidOut(FormatOf(other, p)), Read(p), $"{name} of the base style: what is read is what the paragraph is laid out with");
        }
        // A style that is changed afterwards is read as it is at that moment.
        value.OnStyle(empty);
        other.Styles.Normal.SpaceBefore = 77;
        Assert.Contains(name == "SpaceBefore" ? "before 17 " : "before 77 ", Read(plain[4]));
        Equal(LaidOut(FormatOf(other, plain[4])), Read(plain[4]), "after the styles changed");
    }

    [Theory]
    [InlineData(1, 20, 14, 8)]
    [InlineData(2, 15, 12, 6)]
    [InlineData(3, 12, 10, 4)]
    [InlineData(4, 11, 8, 4)]
    [InlineData(5, 11, 8, 4)]
    [InlineData(6, 11, 8, 4)]
    public static void AHeadingReadsTheSpacingAndTheLevelItHadBeforeThereWereStyles(int level, double size, double before, double after)
    {
        var doc = NewDocument();
        var s = doc.AddSection();
        BlockContainer[] places = [s, s.Header, s.AddTable().AddRow().AddCell(), s.AddTextFrame(0, 0, 100).Content, new BlockContainer()];
        foreach (var place in places)
        {
            var heading = place.AddHeading("Heading", level);
            Equal(before, heading.SpaceBefore, "space before");
            Equal(after, heading.SpaceAfter, "space after");
            True(heading.KeepWithNext, "a heading is kept with the next block");
            Equal(level, heading.OutlineLevel, "outline level");
            Equal("H" + level, heading.StructureType, "structure type");
            True(heading.Alignment is null && heading.LineSpacing == 1 && heading.LineHeight is null && heading.WidowControl && !heading.PageBreakBefore && heading.Borders is null, "the rest is as for any paragraph");
            // The text formatting of the paragraph itself is null where nothing was set, as everywhere: the look is in the style.
            True(heading.TextStyle.FontSize is null && heading.TextStyle.Bold is null, "the heading sets no text formatting of its own");
            Equal("Heading" + level, heading.Style);
        }
        Equal(size, doc.Styles.Heading(level).FontSize, "the size of the heading is that of its style");
        True(ReferenceEquals(doc.Styles.Heading(level), s.Blocks.OfType<Paragraph>().Single().ParagraphStyle), "which the heading gives as an object");
        True(((Paragraph)places[4].Blocks[0]).ParagraphStyle is null, "where the heading is in a document");

        // Changed for all headings of the level, the style is what each of them reads.
        doc.Styles.Heading(level).SpaceAfter = 30;
        doc.Styles.Heading(level).KeepWithNext = false;
        foreach (var place in places.Take(4)) True(place.Blocks.OfType<Paragraph>().Single() is { SpaceAfter: 30, KeepWithNext: false }, "the style of the document");
        True(places[4].Blocks.OfType<Paragraph>().Single() is { KeepWithNext: true } outside && outside.SpaceAfter == after, "a heading outside a document reads the heading style every document starts with");
    }

    [Fact]
    public static void ReadingAndThenWritingAValueOfAHeadingDoesWhatItDidBeforeThereWereStyles()
    {
        // Four statements that went wrong while a heading read 0, 6 and false where its style said otherwise.
        var bold = new PdfFont(PdfFontFace.HelveticaBold, 20);
        Document Build(bool byHand, bool keep = true)
        {
            var doc = NewDocument();
            var s = doc.AddSection();
            // Room for the heading and one line and a half: the four lines beneath cannot start on this page.
            s.AddSpacer(648 - (24 + bold.LineHeight + 8 + 1.5 * LineHeight));
            var h = byHand ? s.Add(HeadingByHand("Heading", 1)) : s.AddHeading("Heading");
            Equal(8, h.SpaceAfter, "the space after a heading of level 1");
            True(h.KeepWithNext, "a heading reads that it is kept with the next block");
            h.SpaceBefore += 10;
            Equal(24, h.SpaceBefore, "10 points more than the 14 it had");
            h.KeepWithNext = h.KeepWithNext;
            True(h.KeepWithNext, "what was read and written back is what it was");
            if (!keep) h.KeepWithNext = false;
            s.AddParagraph("one\ntwo\nthree\nfour");
            return doc;
        }
        var styled = Build(byHand: false);
        SamePages(Build(byHand: true), styled, "the heading that was read and written");
        Equal(Build(byHand: true).ToRtf(), styled.ToRtf(), "the RTF");
        Assert.Contains("\\pard\\plain\\s1\\outlinelevel0\\ql\\li0\\ri0\\fi0\\sb480\\sa160\\keepn\\widctlpar ", styled.ToRtf());
        var pages = Pages(styled);
        True(pages.Count == 2 && !pages[0].Contains(" Tf "), "the heading is still kept with the next block: it went to the second page with it");
        True(Pages(Build(byHand: false, keep: false))[0].Contains(" Tf "), "a heading that is not kept stays on the first page, so the pages tell the two apart");
        Assert.DoesNotContain("\\keepn", Build(byHand: false, keep: false).ToRtf());
    }

    [Fact]
    public static void AParagraphOutsideADocumentReadsTheStylesEveryDocumentStartsWith()
    {
        var doc = NewDocument();
        doc.Styles.Normal.SpaceAfter = 20;
        doc.Styles.Heading2.SpaceBefore = 40;
        var label = doc.Styles.Add("Label");
        label.LeftIndent = 30;

        // In no document: the base style counts as unchanged, a heading style as the one every document
        // starts with, and a name of a document's own as no style.
        var plain = new Paragraph("Text");
        Equal(AsWithoutAStyle, Read(plain));
        var heading = new Paragraph("Text") { Style = "Heading2" };
        Equal(" before 12 after 6 spacing 1 height  indents 0 0 0 keep True break False widows True borders null padding 0 lines  divided False  level 2 H2", Read(heading));
        var named = new Paragraph("Text") { Style = "Label" };
        Equal(AsWithoutAStyle, Read(named));
        // A style that was given as an object is read wherever the paragraph is, with the styles it is based on.
        var byObject = new Paragraph("Text") { ParagraphStyle = label };
        True(byObject.LeftIndent == 30 && byObject.SpaceAfter == 20, "the style, and the base style of its document");

        // Added to a document, each reads what that document lays it out with.
        var s = doc.AddSection();
        foreach (var p in new[] { plain, heading, named, byObject }) Equal(LaidOut(FormatOf(doc, s.Add(p))), Read(p), "added to the document");
        True(plain.SpaceAfter == 20 && heading.SpaceBefore == 40 && heading.SpaceAfter == 6 && named.LeftIndent == 30, "the styles of the document");

        // A name the document does not have is read as no style. Laying the document out is what refuses it.
        var missing = s.AddParagraph("Text", "Missing");
        Equal(20, missing.SpaceAfter, "the base style");
        Assert.Throws<KeyNotFoundException>(() => FormatOf(doc, missing));
        missing.Style = null;

        // A paragraph or a section that was put into a list directly does not know its document. It reads the
        // styles every document starts with; the layout, which has the document, uses the document's.
        var direct = new Paragraph("Text") { Style = "Heading2" };
        s.Blocks.Add(direct);
        Equal(12, direct.SpaceBefore, "read");
        Equal(40, FormatOf(doc, direct).SpaceBefore, "laid out");
        var section = new Section();
        doc.Sections.Add(section);
        Equal(6, section.AddParagraph("Text").SpaceAfter, "in a section that was not made by AddSection");
        Equal(6, section.Footer.AddParagraph("Text").SpaceAfter);

        // A paragraph reads the document it was added to last.
        var second = NewDocument();
        second.Styles.Normal.SpaceAfter = 3;
        second.AddSection().AddTable().AddRow().AddCell().Add(plain);
        Equal(3, plain.SpaceAfter, "moved into a cell of another document");
    }

    [Fact]
    public static void AParagraphPutIntoTheListOfBlocksReadsItsOwnValuesAndTheDefaultsNotTheStylesOfTheDocument()
    {
        var doc = NewDocument();
        doc.Styles.Normal.SpaceAfter = 30;
        doc.Styles.Normal.Alignment = TextAlignment.Center;
        var s = doc.AddSection();

        // Put into the list of blocks, a paragraph is not told where it is. It reads the defaults that are built
        // in, and the document lays it out with its styles. (The list becomes one that checks: NUXPDF-44.)
        var listed = new Paragraph("Listed");
        s.Blocks.Add(listed);
        Equal("6 ", $"{listed.SpaceAfter} {listed.Alignment}", "read");
        Equal("30 Center", $"{FormatOf(doc, listed).SpaceAfter} {FormatOf(doc, listed).Alignment}", "laid out");
        // What is set on the paragraph is read, and is what it is laid out with.
        listed.SpaceAfter = 9;
        Equal("9 ", $"{listed.SpaceAfter} {listed.Alignment}", "read, with a value of its own");
        Equal("9 Center", $"{FormatOf(doc, listed).SpaceAfter} {FormatOf(doc, listed).Alignment}", "laid out, with a value of its own");

        // Added with a method that builds the document, a paragraph reads what it is laid out with.
        var added = s.Add(new Paragraph("Added"));
        Equal("30 Center", $"{added.SpaceAfter} {added.Alignment}", "read by a paragraph that was added with Add");
        Equal(LaidOut(FormatOf(doc, added)), Read(added));
        Equal("30 Center", $"{s.AddParagraph("Added too").SpaceAfter} {s.AddParagraph("And this").Alignment}", "read by a paragraph of AddParagraph");
    }

    [Fact]
    public static void AParagraphAddedToTwoDocumentsReadsTheStylesOfTheOneItWasAddedToLast()
    {
        var first = NewDocument();
        first.Styles.Normal.SpaceAfter = 20;
        first.Styles.Heading1.SpaceBefore = 50;
        var second = NewDocument();
        second.Styles.Normal.SpaceAfter = 3;

        // A paragraph belongs to one document. Nothing refuses a second one today (NUXPDF-44 will).
        var text = first.AddSection().AddParagraph("Text");
        var heading = first.Sections[0].AddHeading("Heading");
        Equal("20 50", $"{text.SpaceAfter} {heading.SpaceBefore}", "read in the first document");
        var there = second.AddSection();
        there.Add(text);
        there.Add(heading);
        Equal("3 14", $"{text.SpaceAfter} {heading.SpaceBefore}", "read once they are in the second document as well");
        // Each document lays them out with its own styles all the same.
        Equal("20 50", $"{FormatOf(first, text).SpaceAfter} {FormatOf(first, heading).SpaceBefore}", "laid out by the first document");
        Equal("3 14", $"{FormatOf(second, text).SpaceAfter} {FormatOf(second, heading).SpaceBefore}", "laid out by the second document");
    }

    // ---- headings ----------------------------------------------------------------------------------------------

    /// <summary>A paragraph that is a heading the way AddHeading made one before there were styles: every value set on the paragraph.</summary>
    private static Paragraph HeadingByHand(string text, int level)
    {
        var p = new Paragraph(text) { KeepWithNext = true, OutlineLevel = level, StructureType = "H" + level };
        WriteOut(p, level);
        return p;
    }

    private static void WriteOut(Paragraph heading, int level)
    {
        heading.Style = null;
        heading.OutlineLevel = level;
        heading.StructureType = "H" + level;
        heading.KeepWithNext = true;
        heading.TextStyle.Bold = true;
        (heading.TextStyle.FontSize, heading.SpaceBefore, heading.SpaceAfter) = level switch { <= 1 => (20, 14, 8), 2 => (15, 12, 6), 3 => (12, 10, 4), _ => (11, 8, 4) };
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public static void AHeadingOfEveryLevelLooksAsItAlwaysDid(int level)
    {
        (double size, double before, double after) = level switch { 1 => (20, 14, 8), 2 => (15, 12, 6), 3 => (12, 10, 4), _ => (11, 8, 4) };
        Document Build(bool byHand, bool tagged, bool keep = true)
        {
            var doc = new Document { Tagged = tagged, FontSize = 9.5 };
            var s = doc.AddSection();
            void Heading(BlockContainer container, string text)
            {
                if (byHand) container.Add(HeadingByHand(text, level)).KeepWithNext = keep;
                else container.AddHeading(text, level);
            }
            Heading(s.Header, "In the header");
            s.AddTableOfContents().MaxLevel = 6;
            Heading(s, "In the text, with enough words to need a second line on a page that is as narrow as this one is made");
            s.AddParagraph("Text beneath it.");
            var row = s.AddTable().AddRow();
            Heading(row.AddCell(), "Alone in a cell");
            var cell = row.AddCell();
            cell.AddParagraph("Above");
            Heading(cell, "In a cell");
            Heading(s.AddTextFrame(200, 400, 150).Content, "In a frame");
            // At the end of a page with room for the heading and one line and a half: the paragraph of four
            // lines cannot start there, and a heading goes to the next page with it.
            var end = doc.AddSection();
            double room = before + new PdfFont(PdfFontFamily.Arimo.Bold, size).LineHeight + after + 1.5 * new PdfFont(PdfFontFamily.Arimo.Regular, 9.5).LineHeight;
            end.AddSpacer(648 - room);
            Heading(end, "Kept with the next");
            end.AddParagraph("one\ntwo\nthree\nfour");
            return doc;
        }
        foreach (bool tagged in new[] { false, true })
        {
            var byHand = Build(byHand: true, tagged);
            var byStyle = Build(byHand: false, tagged);
            SamePages(byHand, byStyle, $"level {level}, tagged {tagged}");
            Equal(byHand.ToRtf(), byStyle.ToRtf(), $"RTF of level {level}");
            var pages = Pages(byStyle);
            True(pages.Count == 3 && !pages[1].Contains(" Tf ") && pages[2].Contains(" Tf "), "the last heading went to the third page with its paragraph, and left the second without text");
        }
        True(Pages(Build(byHand: true, tagged: false, keep: false))[1].Contains(" Tf "), "a paragraph that is not kept with the next stays on the second page, so the page end tells the two apart");
        var readable = Build(byHand: false, tagged: false);
        readable.Font = PdfFontFamily.Helvetica;
        // The first run of that text is its entry in the contents list.
        var run = Runs(readable).Where(shown => shown.Text == "Alone in a cell").Skip(1).Single();
        Equal($"Helvetica-Bold {size}", $"{run.Font} {run.Size}", "bold, in the size of its level");
    }

    [Theory]
    [InlineData(-3, 1)]
    [InlineData(0, 1)]
    [InlineData(7, 6)]
    [InlineData(40, 6)]
    public static void ALevelOutsideOneToSixCountsAsTheNearest(int given, int used)
    {
        var doc = NewDocument();
        var heading = doc.AddSection().AddHeading("Heading", given);
        Equal("Heading" + used, heading.Style);
        Equal(used, heading.OutlineLevel);
        Equal("H" + used, heading.StructureType);
        var other = NewDocument();
        other.AddSection().Add(HeadingByHand("Heading", used));
        SamePages(other, doc, "the heading");
    }

    [Fact]
    public static void ChangingAHeadingStyleRestylesEveryHeadingOfThatLevelAndNoOther()
    {
        var doc = NewDocument();
        var s = doc.AddSection();
        // The headings are added first, everywhere a heading can be.
        s.Header.AddHeading("H1 in the header");
        s.AddHeading("H1 in the text");
        s.AddHeading("H2 in the text", 2);
        var cell = s.AddTable().AddRow().AddCell();
        cell.AddHeading("H1 in a cell");
        cell.AddHeading("H3 in a cell", 3);
        s.AddTextFrame(250, 300, 200).Content.AddHeading("H1 in a frame");
        s.AddParagraph("Body");

        doc.Styles.Heading1.FontSize = 18;
        doc.Styles.Heading1.Color = PdfColor.Blue;
        doc.Styles.Heading1.Bold = false;
        doc.Styles.Heading1.Italic = true;
        var runs = Runs(doc);
        var ones = runs.Where(run => run.Text.StartsWith("H1")).ToList();
        Equal(4, ones.Count, "headings of level 1");
        foreach (var one in ones) Equal("Helvetica-Oblique 18 blue", $"{one.Font} {one.Size} {(one.Color == PdfColor.Blue ? "blue" : "another colour")}", one.Text);
        Equal("Helvetica-Bold 15", $"{RunOf(runs, "H2 in the text").Font} {RunOf(runs, "H2 in the text").Size}", "level 2 is as it was");
        Equal("Helvetica-Bold 12", $"{RunOf(runs, "H3 in a cell").Font} {RunOf(runs, "H3 in a cell").Size}", "level 3 is as it was");
        Equal(PdfColor.Black, RunOf(runs, "H2 in the text").Color);
        Equal("Helvetica 11", $"{RunOf(runs, "Body").Font} {RunOf(runs, "Body").Size}", "and so is the text");

        // The space around a heading is its style's too: level 2 is 12 points beneath the heading above it by
        // default, and 40 once its style says so.
        double Gap() => RunOf(Runs(doc), "H2 in the text").Y - RunOf(Runs(doc), "H1 in the text").Y;
        double before = Gap();
        doc.Styles.Heading2.SpaceBefore = 40;
        Near(before + 28, Gap(), "space before the heading of level 2");
        doc.Styles.Heading(1).SpaceAfter = 0;
        Near(before + 28 - 8, Gap(), "less the space after the heading of level 1");
    }

    [Fact]
    public static void TheOwnTextStyleOfAHeadingHoldsOnlyWhatWasSetOnThatHeading()
    {
        var doc = NewDocument();
        var s = doc.AddSection();
        string Look(string text)
        {
            var run = RunOf(Runs(doc), text);
            return FormattableString.Invariant($"{run.Font} {run.Size}");
        }

        // The look of a heading is in the style of its level. Its own TextStyle starts with nothing set.
        var heading = s.AddHeading("Heading");
        var own = heading.TextStyle;
        True(own.Font is null && own.FontSize is null && own.Color is null && own.Bold is null && own.Italic is null && own.Underline is null, "no value is set on a new heading");
        foreach (var made in new[] { s.AddHeading("Level 3", 3), s.AddParagraph("By name", "Heading2"), s.AddParagraph("By object", doc.Styles.Heading4) })
            True(made.TextStyle.FontSize is null && made.TextStyle.Bold is null, "nor on a heading of another level, or one that was added in its style");
        True(doc.Styles.Heading1.FontSize == 20 && doc.Styles.Heading1.Bold == true, "the size and the bold are read from the style");
        // So code that reads the size of a heading from the heading finds none, and changes nothing.
        if (heading.TextStyle.FontSize is { } found) heading.TextStyle.FontSize = found + 4;
        True(heading.TextStyle.FontSize is null, "nothing was found");
        Equal("Helvetica-Bold 20", Look("Heading"));

        // Setting one value sets that value alone: the heading stays bold.
        heading.TextStyle.FontSize = 24;
        True(heading.TextStyle.FontSize == 24 && heading.TextStyle.Bold is null && heading.TextStyle.Font is null, "one value is set");
        Equal("Helvetica-Bold 24", Look("Heading"));

        // Its TextStyle given to another paragraph takes along what was set on the heading, and not the look of a heading.
        var other = s.AddParagraph("Other");
        other.TextStyle = heading.TextStyle;
        Equal("Helvetica 24", Look("Other"), "the size that was set, and not the bold of the heading style");
        var copyOfNothing = s.AddParagraph("Copy of nothing");
        copyOfNothing.TextStyle = s.AddHeading("Untouched", 2).TextStyle;
        Equal("Helvetica 11", Look("Copy of nothing"), "nothing was set on that heading, so nothing is taken along");

        // The two ways that do what was meant. The look is read and changed through the style of the level:
        doc.Styles.Heading2.FontSize += 4;
        Equal("Helvetica-Bold 19", Look("Untouched"), "four points more than the 15 of the style");
        // and a paragraph gets the look of a heading, without being one, from a style that is based on the
        // heading style and has the outline level 0.
        var banner = doc.Styles.Add("Banner", basedOn: doc.Styles.Heading2);
        banner.OutlineLevel = 0;
        var plain = s.AddParagraph("Banner", banner);
        Equal("Helvetica-Bold 19", Look("Banner"));
        True(plain.OutlineLevel == 0 && plain.StructureType is null && plain.KeepWithNext, "a plain paragraph (its structure type reads null for P) that is kept with the next block, as a heading is");
        True(s.Blocks.OfType<Paragraph>().Single(p => p.PlainText == "Untouched").OutlineLevel == 2, "the heading is one");
    }

    [Fact]
    public static void AHeadingKeepsWhatWasSetOnItself()
    {
        var doc = NewDocument();
        doc.Styles.Heading1.FontSize = 18;
        doc.Styles.Heading1.Color = PdfColor.Blue;
        doc.Styles.Heading1.Alignment = TextAlignment.Center;
        var s = doc.AddSection();
        var larger = s.AddHeading("Larger");
        larger.TextStyle.FontSize = 30;
        larger.Alignment = TextAlignment.Left;
        var plain = s.AddHeading("Not bold");
        plain.TextStyle.Bold = false;
        // A whole TextStyle of its own: what that sets wins, and what it leaves unset is the heading style's.
        var red = s.AddHeading("Red");
        red.TextStyle = new TextStyle { Color = PdfColor.Red };
        s.AddParagraph("Body");
        var runs = Runs(doc);
        Equal("Helvetica-Bold 30", $"{RunOf(runs, "Larger").Font} {RunOf(runs, "Larger").Size}");
        Near(Left, RunOf(runs, "Larger").X, "left-aligned by itself");
        Equal("Helvetica 18", $"{RunOf(runs, "Not bold").Font} {RunOf(runs, "Not bold").Size}");
        True(RunOf(runs, "Not bold").X > Left + 100, "centred by its style");
        Equal("Helvetica-Bold 18", $"{RunOf(runs, "Red").Font} {RunOf(runs, "Red").Size}", "bold and size from the heading style");
        Equal(PdfColor.Red, RunOf(runs, "Red").Color, "its own colour");
        Equal(PdfColor.Blue, RunOf(runs, "Larger").Color, "the colour of the heading style");
    }

    /// <summary>The structure types of a tagged file, in the order of the structure tree.</summary>
    private static string Structure(PdfDocument pdf)
    {
        var types = new List<string>();
        void Walk(PdfDictionary element)
        {
            types.Add(element.GetName("S")!);
            if (element.Get("K") is not PdfArray kids) return;
            foreach (var kid in kids.Items)
                if (kid.Resolve() is PdfDictionary child && child.ContainsKey("S") && child.GetName("Type") is not ("MCR" or "OBJR")) Walk(child);
        }
        Walk((PdfDictionary)pdf.Catalog.GetDict("StructTreeRoot")!.GetArray("K")![0]);
        return string.Join(",", types);
    }

    private static List<string> OutlineTitles(PdfDocument pdf)
    {
        var titles = new List<string>();
        void Walk(IEnumerable<PdfOutlineItem> items, int depth)
        {
            foreach (var item in items)
            {
                titles.Add(new string('>', depth) + item.Title);
                Walk(item.Children, depth + 1);
            }
        }
        Walk(pdf.Outline.Items, 0);
        return titles;
    }

    /// <summary>
    /// The saved file of a document as text, with its dates set and without its identifier, which is new with
    /// every save. Two documents that are the same give the same text.
    /// </summary>
    private static string FileOf(Document doc)
    {
        var pdf = doc.Render();
        pdf.Info.CreationDate = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
        pdf.Info.ModificationDate = new DateTimeOffset(2026, 1, 2, 3, 4, 6, TimeSpan.Zero);
        string file = System.Text.Encoding.Latin1.GetString(pdf.ToArray());
        var identifier = Regex.Matches(file, @"/ID\s*\[\s*<[0-9A-Fa-f]+>\s*<[0-9A-Fa-f]+>\s*\]");
        Equal(1, identifier.Count, "the identifier of the file");
        return file.Replace(identifier[0].Value, "/ID");
    }

    /// <summary>Two documents give the same file and the same RTF. The files are long, so a failure says where they part.</summary>
    private static void SameFiles(Document expected, Document actual, string what)
    {
        string first = FileOf(expected), second = FileOf(actual);
        int same = first.Zip(second).TakeWhile(pair => pair.First == pair.Second).Count();
        True(first == second, $"{what}: the files of {first.Length} and {second.Length} bytes differ from byte {same}");
        Equal(expected.ToRtf(), actual.ToRtf(), $"{what}: the RTF");
    }

    /// <summary>A document with a heading everywhere a heading can be, each made by the function given, and a contents list.</summary>
    private static Document WithHeadings(bool tagged, Func<Document, BlockContainer, string, Paragraph> heading)
    {
        var doc = NewDocument(tagged);
        doc.Title = "Headings";
        var s = doc.AddSection();
        heading(doc, s.Header, "In the header");
        s.AddTableOfContents().MaxLevel = 6;
        heading(doc, s, "In the text");
        s.AddParagraph("Text beneath it.");
        var table = s.AddTable();
        table.AddColumn(150, TextAlignment.Right);
        table.AddColumn(150);
        var row = table.AddRow();
        heading(doc, row.AddCell(), "Alone in a cell");
        var cell = row.AddCell();
        cell.AddParagraph("Above");
        heading(doc, cell, "In a cell");
        heading(doc, s.AddTextFrame(200, 400, 150).Content, "In a frame");
        heading(doc, s, "The last, with enough words to need a second line on a page that is as narrow as this one is made to be");
        s.AddParagraph("The end.");
        return doc;
    }

    [Fact]
    public static void TheSameDocumentSavedTwiceGivesTheFileThatIsCompared()
    {
        // What the comparisons of whole files rest on: the same document gives the same text, and another one another.
        Paragraph One(Document _, BlockContainer c, string text) => c.AddHeading(text);
        Paragraph Two(Document _, BlockContainer c, string text) => c.AddHeading(text, 2);
        foreach (bool tagged in new[] { false, true })
        {
            True(FileOf(WithHeadings(tagged, One)) == FileOf(WithHeadings(tagged, One)), "the same document twice");
            True(FileOf(WithHeadings(tagged, One)) != FileOf(WithHeadings(tagged, Two)), "another level is another file");
        }
        True(FileOf(WithHeadings(true, One)).Length > FileOf(WithHeadings(false, One)).Length, "a tagged file holds more");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public static void AParagraphInAHeadingStyleIsTheHeadingThatAddHeadingMakes(int level)
    {
        string name = "Heading" + level;
        (string Way, Func<Document, BlockContainer, string, Paragraph> Make)[] ways =
        [
            ("AddParagraph(text, name)", (_, c, text) => c.AddParagraph(text, name)),
            ("AddParagraph(text, name in lower case)", (_, c, text) => c.AddParagraph(text, name.ToLowerInvariant())),
            ("AddParagraph(text, style)", (doc, c, text) => c.AddParagraph(text, doc.Styles.Heading(level))),
            ("Style", (_, c, text) => { var p = c.AddParagraph(text); p.Style = name; return p; }),
            ("ParagraphStyle", (doc, c, text) => { var p = c.AddParagraph(text); p.ParagraphStyle = doc.Styles[name]; return p; }),
            ("new Paragraph", (_, c, text) => c.Add(new Paragraph(text) { Style = name })),
            ("a heading of another level in this style", (_, c, text) => { var p = c.AddHeading(text, 7 - level); p.Style = name; return p; }),
        ];
        foreach (bool tagged in new[] { false, true })
        {
            var byAddHeading = WithHeadings(tagged, (_, c, text) => c.AddHeading(text, level));
            foreach (var (way, make) in ways) SameFiles(byAddHeading, WithHeadings(tagged, make), $"{way}, level {level}, tagged {tagged}");
            // And all of them are the heading that a paragraph with every value set by hand was before there were styles.
            SameFiles(WithHeadings(tagged, (_, c, text) => c.Add(HeadingByHand(text, level))), byAddHeading, $"by hand, level {level}, tagged {tagged}");
        }

        // What makes it a heading, seen in the file: its tag, its bookmark and its entry in the contents list.
        var doc = WithHeadings(tagged: true, ways[0].Make);
        var rendered = doc.Render();
        var pdf = RoundTrip(rendered);
        string h = "H" + level;
        Equal($"Document,TOC,{h},P,Table,TR,TD,{h},TD,P,{h},{h},{h},P", Regex.Replace(Structure(pdf), "(TOCI,P,(Link,)+)+", ""), "the structure");
        Equal("In the text|Alone in a cell|In a cell|In a frame|The last, with enough words to need a second line on a page that is as narrow as this one is made to be", string.Join("|", OutlineTitles(rendered)), "the bookmarks");
        Equal(5, Regex.Matches(Structure(pdf), "TOCI").Count, "the entries of the contents list");
        string rtf = doc.ToRtf();
        Equal(6, Regex.Matches(rtf, $@"\\pard\\plain(\\intbl)?\\s{level}\\outlinelevel{level - 1}\\q").Count, "in RTF each of the six is in the heading style, with its outline level");

        // A text style given to the paragraph afterwards wins over the heading style value by value, and what it
        // leaves unset stays the heading style's. That is so for a heading of AddHeading and for a paragraph that
        // got the heading style in any other way: they are the same file then too.
        var shared = new TextStyle { Underline = true };
        (string What, Action<Paragraph> Assign)[] assignments =
        [
            ("a new TextStyle", p => p.TextStyle = new TextStyle { Italic = true, Color = PdfColor.Red }),
            ("a TextStyle that other paragraphs have too", p => p.TextStyle = shared),
            ("a TextStyle that sets nothing", p => p.TextStyle = new TextStyle()),
            ("a TextStyle that says not bold, and a size set on it afterwards", p => { p.TextStyle = new TextStyle { Bold = false }; p.TextStyle.FontSize = 13; }),
            ("one TextStyle and then another", p => { p.TextStyle = new TextStyle { FontSize = 30 }; p.TextStyle = new TextStyle { Font = PdfFontFamily.Times }; }),
        ];
        foreach (var (what, assign) in assignments)
            foreach (bool tagged in new[] { false, true })
            {
                var byAddHeading = WithHeadings(tagged, (_, c, text) => { var p = c.AddHeading(text, level); assign(p); return p; });
                foreach (var (way, make) in ways)
                    SameFiles(byAddHeading, WithHeadings(tagged, (d, c, text) => { var p = make(d, c, text); assign(p); return p; }), $"{what}, {way}, level {level}, tagged {tagged}");
            }
        // Value by value: a whole TextStyle does what its values do when they are set one at a time, and a
        // TextStyle that sets nothing changes nothing.
        Paragraph Whole(Document _, BlockContainer c, string text) { var p = c.AddHeading(text, level); p.TextStyle = new TextStyle { Italic = true, Color = PdfColor.Red }; return p; }
        Paragraph OneAtATime(Document _, BlockContainer c, string text) { var p = c.AddHeading(text, level); p.TextStyle.Italic = true; p.TextStyle.Color = PdfColor.Red; return p; }
        Paragraph Nothing(Document _, BlockContainer c, string text) { var p = c.AddHeading(text, level); p.TextStyle = new TextStyle(); return p; }
        SameFiles(WithHeadings(true, OneAtATime), WithHeadings(true, Whole), "a whole TextStyle, and its values one at a time");
        SameFiles(WithHeadings(true, (_, c, text) => c.AddHeading(text, level)), WithHeadings(true, Nothing), "a TextStyle that sets nothing");
        // Seen on the page: the heading keeps the size and the bold of its style, and is italic and red as well.
        var styled = NewDocument();
        var section = styled.AddSection();
        section.AddHeading("By AddHeading", level).TextStyle = new TextStyle { Italic = true, Color = PdfColor.Red };
        section.AddParagraph("By its style", name).TextStyle = new TextStyle { Italic = true, Color = PdfColor.Red };
        var runs = Runs(styled);
        double size = level switch { 1 => 20, 2 => 15, 3 => 12, _ => 11 };
        foreach (string text in new[] { "By AddHeading", "By its style" })
        {
            Equal($"Helvetica-BoldOblique {size}", $"{RunOf(runs, text).Font} {RunOf(runs, text).Size}", text + ": bold and as large as its style says, and italic");
            Equal(PdfColor.Red, RunOf(runs, text).Color, text + ": red");
        }
    }

    [Fact]
    public static void AParagraphInAStyleBasedOnAHeadingStyleIsAHeading()
    {
        var doc = NewDocument(tagged: true);
        var chapter = doc.Styles.Add("Chapter", basedOn: doc.Styles.Heading1);
        chapter.FontSize = 26;
        chapter.PageBreakBefore = true;
        // Two steps from the heading style, and a style that is no heading style at all.
        var appendix = doc.Styles.Add("Appendix", basedOn: "Chapter");
        appendix.Italic = true;
        var body = doc.Styles.Add("Body text");
        var s = doc.AddSection();
        s.AddTableOfContents();
        s.AddParagraph("One", chapter);
        s.AddHeading("One point one", 2);
        s.AddParagraph("Two", "chapter");
        s.AddHeading("Three").ParagraphStyle = chapter;
        s.AddParagraph("A", appendix);
        s.AddParagraph("Body", body);
        var rendered = doc.Render();
        var pdf = RoundTrip(rendered);

        Equal("One|>One point one|Two|Three|A", string.Join("|", OutlineTitles(rendered)), "the bookmarks");
        Equal("Document,TOC,H1,H2,H1,H1,H1,P", Regex.Replace(Structure(pdf), "(TOCI,P,(Link,)+)+", ""), "the structure");
        Equal(5, Regex.Matches(Structure(pdf), "TOCI").Count, "the entries of the contents list");
        Equal(5, pdf.Pages.Count, "each paragraph in the chapter style starts a page");
        // Each with the space that its tab stands for.
        Equal("One ,One point one ,Two ,Three ,A ", string.Join(",", Runs(pdf.Pages[0]).Where(run => run.Size == 11 && char.IsLetter(run.Text[0])).Select(run => run.Text)), "the contents list names them");
        var one = RunOf(Runs(pdf.Pages[1]), "One");
        Equal("Helvetica-Bold 26", $"{one.Font} {one.Size}", "the look of its own style, with what that takes from the heading style");
        Equal("Helvetica-BoldOblique 26", $"{RunOf(Runs(pdf.Pages[4]), "A").Font} {RunOf(Runs(pdf.Pages[4]), "A").Size}");
        // What is read from such a paragraph is what it is.
        var first = s.Blocks.OfType<Paragraph>().First();
        True(first.OutlineLevel == 1 && first.StructureType == "H1" && first.KeepWithNext && first.PageBreakBefore, "a heading of level 1, read from the paragraph");

        // In RTF it has the number of its own style and the outline level that makes it a heading there.
        string rtf = doc.ToRtf();
        Equal(3, Regex.Matches(rtf, @"\\pard\\plain\\pagebb\\s10\\outlinelevel0\\ql").Count, "the three chapters, each of which starts a page");
        Equal(1, Regex.Matches(rtf, @"\\pard\\plain\\pagebb\\s11\\outlinelevel0\\ql").Count, "the appendix");
        Assert.Matches(@"\\pard\\plain\\s12\\ql\\li0\\ri0\\fi0\\sb0\\sa120\\widctlpar \{\\f0\\fs22\\cf1 Body\}", rtf);
        Assert.Contains("{\\s10\\sbasedon1\\outlinelevel0\\ql", rtf);
        Assert.Contains("{\\s11\\sbasedon10\\outlinelevel0\\ql", rtf);
        Assert.Contains("{\\s12\\sbasedon0\\ql", rtf);
    }

    [Fact]
    public static void AStyleSaysWhetherItsParagraphsAreHeadingsAndOfWhichLevel()
    {
        var doc = NewDocument(tagged: true);
        // The look of a heading without being one; a heading without the look; and styles based on each.
        var banner = doc.Styles.Add("Banner", basedOn: doc.Styles.Heading1);
        banner.OutlineLevel = 0;
        var title = doc.Styles.Add("Title");
        title.OutlineLevel = 2;
        var underBanner = doc.Styles.Add("Under banner", basedOn: banner);
        var underTitle = doc.Styles.Add("Under title", basedOn: title);
        var again = doc.Styles.Add("A heading again", basedOn: underBanner);
        again.OutlineLevel = 3;
        var s = doc.AddSection();
        s.AddParagraph("Banner", banner);
        s.AddParagraph("Title", title);
        s.AddParagraph("Under banner", underBanner);
        s.AddParagraph("Under title", underTitle);
        s.AddParagraph("Again", again);
        s.AddHeading("Four", 4);
        s.AddParagraph("Body");

        var rendered = doc.Render();
        Equal("Document,P,H2,P,H2,H3,H4,P", Structure(RoundTrip(rendered)), "the structure");
        Equal("Title|Under title|>Again|>>Four", string.Join("|", OutlineTitles(rendered)), "the bookmarks");
        var runs = Runs(doc);
        Equal("Helvetica-Bold 20", $"{RunOf(runs, "Banner").Font} {RunOf(runs, "Banner").Size}", "the banner has the look of a heading of level 1");
        Equal("Helvetica 11", $"{RunOf(runs, "Title").Font} {RunOf(runs, "Title").Size}", "the title has the look of the text");
        Equal("0 2 0 2 3 4 0", string.Join(" ", s.Blocks.OfType<Paragraph>().Select(p => p.OutlineLevel)), "the levels, read from the paragraphs");

        // Changed afterwards, a level holds for the paragraphs that are there, as every value of a style does.
        doc.Styles.Heading4.OutlineLevel = 0;
        title.OutlineLevel = null;
        banner.OutlineLevel = 1;
        rendered = doc.Render();
        Equal("Document,H1,P,H1,P,H3,P,P", Structure(RoundTrip(rendered)), "the structure after the change");
        Equal("Banner|Under banner|>Again", string.Join("|", OutlineTitles(rendered)), "the bookmarks after the change");
        Assert.Contains("{\\s4 heading 4;}", doc.ToRtf());
        Assert.Contains("\\pard\\plain\\s4\\ql", doc.ToRtf());
        // The base style can have a level too: then every paragraph that says nothing else is a heading.
        doc.Styles.Normal.OutlineLevel = 5;
        Equal("Document,H1,H5,H1,H5,H3,P,H5", Structure(RoundTrip(doc.Render())), "with a level on the base style");
        doc.Styles.Normal.OutlineLevel = null;

        // A level is 1 to 6, 0 for none, or null for the level of the style this one is based on.
        foreach (int level in new[] { -1, 7, 9, int.MaxValue })
        {
            var refused = Thrown<ArgumentOutOfRangeException>(() => title.OutlineLevel = level);
            Assert.StartsWith("The outline level of the style \"Title\" can be 1 to 6 for headings of that level, 0 for paragraphs that are not headings, or null to take the level of the style it is based on.", refused.Message);
        }
        True(title.OutlineLevel is null, "a level that was refused changed nothing");
        for (int level = 0; level <= 6; level++) { title.OutlineLevel = level; Equal(level, title.OutlineLevel); }
    }

    [Fact]
    public static void AHeadingThatIsGivenAnotherStyleIsWhatThatStyleSays()
    {
        var doc = NewDocument(tagged: true);
        var chapter = doc.Styles.Add("Chapter", basedOn: doc.Styles.Heading1);
        var body = doc.Styles.Add("Body text");
        var s = doc.AddSection();
        s.AddHeading("Stays level one");
        s.AddHeading("Now level three").Style = "Heading3";
        s.AddHeading("Now a chapter", 4).ParagraphStyle = chapter;
        s.AddHeading("Now body text").ParagraphStyle = body;
        s.AddHeading("Now without a style").Style = null;
        var rendered = doc.Render();
        Equal("Document,H1,H3,H1,P,P", Structure(RoundTrip(rendered)), "the structure");
        Equal("Stays level one|>Now level three|Now a chapter", string.Join("|", OutlineTitles(rendered)), "the bookmarks");
        var runs = Runs(doc);
        Equal("20,12,20,11,11", string.Join(",", runs.Select(run => run.Size)), "the sizes");

        // In RTF the style and the level are those the paragraph has now, not those it was added with.
        string rtf = doc.ToRtf();
        Assert.Matches(@"\\pard\\plain\\s3\\outlinelevel2\\ql\\li0\\ri0\\fi0\\sb200\\sa80\\keepn\\widctlpar \{\\\*\\bkmkstart _Toc\d+\}\{\\\*\\bkmkend _Toc\d+\}\{\\f0\\fs24\\cf1\\b Now level three\}", rtf);
        Assert.Matches(@"\\pard\\plain\\s10\\outlinelevel0\\ql[^{}]*\\keepn\\widctlpar \{\\\*\\bkmkstart _Toc\d+\}\{\\\*\\bkmkend _Toc\d+\}\{\\f0\\fs40\\cf1\\b Now a chapter\}", rtf);
        Assert.Contains("\\pard\\plain\\s11\\ql\\li0\\ri0\\fi0\\sb0\\sa120\\widctlpar {\\f0\\fs22\\cf1 Now body text}", rtf);
        Assert.Contains("\\pard\\plain\\ql\\li0\\ri0\\fi0\\sb0\\sa120\\widctlpar {\\f0\\fs22\\cf1 Now without a style}", rtf);
        // It is the heading that AddHeading makes of that level.
        var three = NewDocument(tagged: true);
        three.AddSection().AddHeading("Heading").Style = "Heading3";
        var made = NewDocument(tagged: true);
        made.AddSection().AddHeading("Heading", 3);
        SameFiles(made, three, "a heading of level 1 in the style of level 3");
    }

    /// <summary>What code written before there were styles did to a heading after AddHeading returned it.</summary>
    public static TheoryData<string> ChangesToAHeading => new(HeadingChanges.Keys);

    private static readonly Dictionary<string, Action<Paragraph>> HeadingChanges = new()
    {
        ["nothing"] = _ => { },
        ["OutlineLevel = 0"] = p => p.OutlineLevel = 0,
        ["OutlineLevel = 3"] = p => p.OutlineLevel = 3,
        ["OutlineLevel = 1"] = p => p.OutlineLevel = 1,
        ["OutlineLevel = 6"] = p => p.OutlineLevel = 6,
        ["OutlineLevel = OutlineLevel"] = p => p.OutlineLevel = p.OutlineLevel,
        ["OutlineLevel++"] = p => p.OutlineLevel++,
        ["StructureType = null"] = p => p.StructureType = null,
        ["StructureType = P"] = p => p.StructureType = "P",
        ["StructureType = H5"] = p => p.StructureType = "H5",
        ["StructureType = StructureType"] = p => p.StructureType = p.StructureType,
        ["SpaceBefore += 10"] = p => p.SpaceBefore += 10,
        ["SpaceAfter *= 2"] = p => p.SpaceAfter *= 2,
        ["KeepWithNext = KeepWithNext"] = p => p.KeepWithNext = p.KeepWithNext,
        ["KeepWithNext = false"] = p => p.KeepWithNext = false,
        ["KeepWithNext ^= true"] = p => p.KeepWithNext ^= true,
        ["WidowControl = !WidowControl"] = p => p.WidowControl = !p.WidowControl,
        ["Alignment = Alignment"] = p => p.Alignment = p.Alignment,
        ["Alignment = Center"] = p => p.Alignment = TextAlignment.Center,
        ["LineSpacing *= 1.5"] = p => p.LineSpacing *= 1.5,
        ["LineHeight = LineHeight"] = p => p.LineHeight = p.LineHeight,
        ["LeftIndent += 20"] = p => p.LeftIndent += 20,
        ["Padding and Borders"] = p => { p.Padding += 2; p.Borders ??= Borders.All(new PdfPen(PdfColor.Red, 1)); },
        ["Borders = Borders"] = p => p.Borders = p.Borders,
        ["TextStyle.FontSize = 24"] = p => p.TextStyle.FontSize = 24,
        ["TextStyle.Bold = false"] = p => p.TextStyle.Bold = false,
        ["no heading at all"] = p => { p.OutlineLevel = 0; p.StructureType = null; },
        ["Bookmark"] = p => p.Bookmark = "here",
        ["ListMarker"] = p => p.ListMarker = "1.",
    };

    [Theory]
    [MemberData(nameof(ChangesToAHeading))]
    public static void AHeadingChangedByHandIsWhatItWasBeforeThereWereStyles(string change)
    {
        // The same statement on the paragraph AddHeading makes now, in its heading style, and on the paragraph
        // it made before: every value set on the paragraph itself. Each reads and writes through the properties.
        var apply = HeadingChanges[change];
        foreach (int level in new[] { 1, 2, 4 })
            foreach (bool tagged in new[] { false, true })
            {
                var before = WithHeadings(tagged, (_, c, text) => { var p = c.Add(HeadingByHand(text, level)); apply(p); return p; });
                var now = WithHeadings(tagged, (_, c, text) => { var p = c.AddHeading(text, level); apply(p); return p; });
                SameFiles(before, now, $"{change}, level {level}, tagged {tagged}");
            }
    }

    [Fact]
    public static void TaggedOutputIsTheSameWithStylesAsWithTheirValuesSetByHand()
    {
        Document Build(bool styled)
        {
            var doc = NewDocument(tagged: true);
            var s = doc.AddSection();
            ParagraphStyle? note = null;
            if (styled)
            {
                note = doc.Styles.Add("Note");
                note.Italic = true;
                note.Borders = Boxed;
                note.Padding = 3;
                doc.Styles.Heading2.Color = PdfColor.Blue;
            }
            void Note(Paragraph p)
            {
                if (styled) { p.ParagraphStyle = note; return; }
                p.TextStyle.Italic = true;
                p.Borders = Boxed;
                p.Padding = 3;
            }
            s.Header.AddParagraph("Header");
            s.AddHeading("One");
            var two = s.AddHeading("Two", 2);
            if (!styled) two.TextStyle.Color = PdfColor.Blue;
            Note(s.AddParagraph("A note"));
            s.AddBullet("A bullet");
            var row = s.AddTable().AddRow();
            Note(row.AddCell().AddParagraph("Alone in a cell"));
            var cell = row.AddCell();
            Note(cell.AddParagraph("First of two"));
            cell.AddParagraph("Second of two");
            Note(s.AddParagraph().AddText("With ").AddLink("a link", "https://example.com/"));
            return doc;
        }
        var byHand = RoundTrip(Build(styled: false).Render());
        var byStyle = RoundTrip(Build(styled: true).Render());
        Equal("Document,H1,H2,P,L,LI,Lbl,LBody,Table,TR,TD,TD,P,P,P,Link", Structure(byStyle), "the structure");
        Equal(Structure(byHand), Structure(byStyle), "the structure, against the document without styles");
        Equal(ContentOf(byHand.Pages.Single()), ContentOf(byStyle.Pages.Single()), "the page content, with its marked content");
        string content = ContentOf(byStyle.Pages.Single());
        Equal(Regex.Matches(content, @"B[DM]C\b").Count, Regex.Matches(content, @"\bEMC\b").Count, "marked content is balanced");
        True(content.Contains("/H1 <</MCID") && content.Contains("/H2 <</MCID"), "the headings are marked as headings");
    }

    // ---- what stops a layout -----------------------------------------------------------------------------------

    [Fact]
    public static void AParagraphThatNamesAStyleTheDocumentDoesNotHaveStopsTheLayoutWithTheNamesThereAre()
    {
        var doc = NewDocument();
        doc.Styles.Add("Label");
        var s = doc.AddSection();
        s.AddParagraph("Fine", "Label");
        s.AddParagraph("Total due on the first day of the month after delivery", "Lable");

        const string expected = "The paragraph that begins \"Total due on the first day of...\" names the style \"Lable\", and this document has no style of that name. " +
            "Did you mean \"Label\"? The document has the styles \"Normal\" and \"Heading1\" to \"Heading6\", and one of its own: \"Label\". " +
            "A style of the document's own is added with document.Styles.Add(\"Lable\") before the document is laid out.";
        Equal(expected, Thrown<KeyNotFoundException>(() => doc.Render()).Message);
        Equal(expected, Thrown<KeyNotFoundException>(() => doc.Save(new MemoryStream())).Message);
        Equal(expected, Thrown<KeyNotFoundException>(() => doc.ToRtf()).Message);
        Equal(0, doc.Warnings.Count, "a layout that failed leaves no warnings");

        // Once the document has the style, it is laid out.
        doc.Styles.Add("Lable").FontSize = 7;
        Equal(7, RunOf(Runs(doc), "Total due on the first day of the month after delivery").Size);
        Assert.Contains("Total due", doc.ToRtf());
    }

    [Theory]
    [InlineData("Lable", "Label")]
    [InlineData("heading 2", "Heading2")]
    [InlineData("Lab", "Label")]
    [InlineData("nope", null)]
    [InlineData("Caption", null)]
    public static void AParagraphThatNamesAnUnknownStyleIsOfferedANameOnlyWhenOneIsClose(string named, string? offered)
    {
        var doc = NewDocument();
        doc.Styles.Add("Label");
        doc.AddSection().AddTable().AddRow().AddCell().AddParagraph("Total due", named);
        string expected = $"The paragraph that begins \"Total due\" names the style \"{named}\", and this document has no style of that name. " +
            (offered is null ? "" : $"Did you mean \"{offered}\"? ") +
            "The document has the styles \"Normal\" and \"Heading1\" to \"Heading6\", and one of its own: \"Label\". " +
            $"A style of the document's own is added with document.Styles.Add(\"{named}\") before the document is laid out.";
        Equal(expected, Thrown<KeyNotFoundException>(() => doc.Render()).Message);
        Equal(expected, Thrown<KeyNotFoundException>(() => doc.ToRtf()).Message);
    }

    [Theory]
    [InlineData("header")]
    [InlineData("footer")]
    [InlineData("cell")]
    [InlineData("nested cell")]
    [InlineData("frame")]
    [InlineData("empty")]
    public static void AnUnknownStyleNameIsFoundWhereverTheParagraphIs(string where)
    {
        var doc = NewDocument();
        var s = doc.AddSection();
        s.AddParagraph("Body");
        BlockContainer container = where switch
        {
            "header" => s.Header,
            "footer" => s.Footer,
            "cell" => s.AddTable().AddRow().AddCell(),
            "nested cell" => s.AddTable().AddRow().AddCell().AddTable().AddRow().AddCell(),
            "frame" => s.AddTextFrame(100, 100, 200).Content,
            _ => s,
        };
        container.AddParagraph(where == "empty" ? "" : "Somewhere", "Missing");
        var failure = Thrown<KeyNotFoundException>(() => doc.Render());
        Assert.StartsWith(where == "empty" ? "A paragraph without text names the style \"Missing\"" : "The paragraph that begins \"Somewhere\" names the style \"Missing\"", failure.Message);
        // The RTF export writes a table inside a cell as plain lines of text. A style that is not there is an
        // error all the same, so that both outputs refuse the same documents.
        Equal(failure.Message, Thrown<KeyNotFoundException>(() => doc.ToRtf()).Message, "the message of the RTF export");
    }

    [Fact]
    public static void AStyleOfAnotherDocumentIsRefusedWhenTheDocumentIsLaidOut()
    {
        var first = NewDocument();
        var second = NewDocument();
        var label = first.Styles.Add("Label");
        label.FontSize = 9;
        first.AddSection().AddParagraph("In the first", label);
        var misplaced = second.AddSection().AddParagraph("In the second document", label);

        Equal(9, RunOf(Runs(first), "In the first").Size, "the document the style belongs to uses it");
        const string expected = "The paragraph that begins \"In the second document\" uses the style \"Label\" of another document. " +
            "A style belongs to the document whose Styles it was added to. Add a style of that name to this document as well, with document.Styles.Add(\"Label\"), " +
            "and give the paragraph that one, or give the paragraph the name alone (paragraph.Style = \"Label\"), which is looked up in the document the paragraph is in.";
        Equal(expected, Thrown<InvalidOperationException>(() => second.Render()).Message);
        Equal(expected, Thrown<InvalidOperationException>(() => second.ToRtf()).Message);
        // The built-in styles of another document are styles of another document too.
        misplaced.ParagraphStyle = first.Styles.Heading1;
        Assert.Contains("uses the style \"Heading1\" of another document", Thrown<InvalidOperationException>(() => second.Render()).Message);
        misplaced.ParagraphStyle = first.Styles.Normal;
        Assert.Throws<InvalidOperationException>(() => second.Render());

        // By name the paragraph takes the style of the document it is in, which has a look of its own there.
        misplaced.Style = "Label";
        Assert.Throws<KeyNotFoundException>(() => second.Render());
        second.Styles.Add("Label").FontSize = 14;
        Equal(14, RunOf(Runs(second), "In the second document").Size);
        // One paragraph in two documents: each formats it with its own style of that name.
        first.Sections[0].Add(misplaced);
        Equal(9, RunOf(Runs(first), "In the second document").Size);
        Equal(14, RunOf(Runs(second), "In the second document").Size);
    }

    [Fact]
    public static void TextLaidOutWithoutADocumentHasTheStylesNoDocumentChanged()
    {
        // Text drawn on a page directly, and a paragraph the tests lay out themselves, belong to no document.
        var changed = new Document();
        changed.Styles.Normal.SpaceAfter = 50;
        changed.Styles.Heading1.FontSize = 40;
        var plain = new ResolvedStyle(PdfFontFamily.Helvetica, 11, PdfColor.Black, false, false, false);
        var body = Assert.IsType<LineFragment>(LayoutEngine.LayoutParagraph(new Paragraph("Text"), 400, new LayoutContext(), plain).Single());
        Near(LineHeight + 6, body.Height, "a line and the 6 points after a paragraph");
        var heading = Assert.IsType<LineFragment>(LayoutEngine.LayoutParagraph(new BlockContainer().AddHeading("Heading"), 400, new LayoutContext(), plain).Single());
        Equal(20, heading.Pieces[0].Style.Size, "the size of a heading of level 1");
        True(heading.Pieces[0].Style.Bold && heading.KeepWithNext, "bold and kept with the next block");
        // In the document that changed its styles the same paragraph is formatted by them.
        heading = Assert.IsType<LineFragment>(LayoutEngine.LayoutParagraph(new BlockContainer().AddHeading("Heading"), 400, new LayoutContext { Document = changed }, changed.BaseTextStyle()).Single());
        Equal(40, heading.Pieces[0].Style.Size);
    }

    [Fact]
    public static void AContentsListKeepsItsOwnParagraphFormatting()
    {
        Document Build(Action<Document> set)
        {
            var doc = NewDocument();
            set(doc);
            var s = doc.AddSection();
            s.AddTableOfContents();
            s.AddHeading("One");
            s.AddHeading("Two", 2);
            return doc;
        }
        static List<Run> Entries(Document doc) => Runs(doc).Where(run => !run.Font.EndsWith("Bold")).ToList();
        var plain = Entries(Build(_ => { }));
        True(plain.Count(run => run.Text is "One" or "Two") == 2, "the contents list has an entry for each heading");
        // The paragraph formatting of the base style is for paragraphs, not for the entries of the list.
        var formatted = Entries(Build(doc =>
        {
            doc.Styles.Normal.SpaceAfter = 30;
            doc.Styles.Normal.SpaceBefore = 30;
            doc.Styles.Normal.LeftIndent = 50;
            doc.Styles.Normal.FirstLineIndent = 20;
            doc.Styles.Normal.LineSpacing = 3;
            doc.Styles.Normal.Alignment = TextAlignment.Right;
            doc.Styles.Normal.Borders = Boxed;
            doc.Styles.Normal.TabStops.Add(new TabStop(20));
        }));
        Equal(string.Join("|", plain), string.Join("|", formatted), "the entries of the contents list");
        // Its text is the text of the document.
        var sized = Entries(Build(doc => { doc.Styles.Normal.FontSize = 8; doc.Styles.Normal.Color = PdfColor.Blue; }));
        Equal("8 blue", string.Join(", ", sized.Select(run => $"{run.Size} {(run.Color == PdfColor.Blue ? "blue" : "another colour")}").Distinct()), "the entries have the size and colour of the base style");
    }

    // ---- a paragraph in a table cell or a text frame ---------------------------------------------------------

    /// <summary>
    /// A table of two columns, the first right-aligned and the second as a column is from the start. Each
    /// paragraph is a line of the same width ("Row 1", "Row 2": the digits of Helvetica are equally wide), so
    /// that where a line starts says how it is aligned.
    /// </summary>
    private static (Document Doc, TableCell Right, TableCell Plain, TableCell LeftOnPurpose) WithAlignedCells()
    {
        var doc = NewDocument();
        doc.Styles.Normal.Alignment = TextAlignment.Center;
        doc.Styles.Add("Left").Alignment = TextAlignment.Left;
        doc.Styles.Add("Says nothing");
        doc.Styles.Add("Based on left", basedOn: "Left");
        var table = doc.AddSection().AddTable();
        table.AddColumn(150, TextAlignment.Right);
        table.AddColumn(150);
        table.AddColumn(150);
        var row = table.AddRow();
        var right = row.AddCell();
        var plain = row.AddCell();
        var leftOnPurpose = row.AddCell();
        leftOnPurpose.Alignment = TextAlignment.Left;
        return (doc, right, plain, leftOnPurpose);
    }

    [Fact]
    public static void InATableCellTheStyleOfAParagraphComesBeforeTheCellAndTheBaseStyleAfterIt()
    {
        var (doc, right, plain, leftOnPurpose) = WithAlignedCells();
        // In the right-aligned column.
        right.AddParagraph("Row 1");                                            // nothing said: the column, before the base style
        right.AddParagraph("Row 2", "Says nothing");                            // a style that says nothing: the column
        right.AddParagraph("Row 3", "Normal");                                  // the base style by name: the column
        right.AddParagraph("Row 4", "Left");                                    // a style that says left: left, over the column
        right.AddParagraph("Row 5", "Based on left");                           // and so through the style it is based on
        right.AddParagraph("Row 6", "Left").Alignment = TextAlignment.Center;   // the paragraph's own value: over its style
        right.AddParagraph("Row 7", "Left").Alignment = TextAlignment.Right;
        right.AddParagraph("Row 8").Alignment = TextAlignment.Left;             // left by itself: left, over the column
        // In a column that says nothing: the base style decides.
        plain.AddParagraph("Row 1");
        plain.AddParagraph("Row 2", "Left");
        plain.AddParagraph("Row 3").Alignment = TextAlignment.Right;
        // In a cell that says left itself: the cell, before the base style.
        leftOnPurpose.AddParagraph("Row 1");
        leftOnPurpose.AddParagraph("Row 2").Alignment = TextAlignment.Right;

        var runs = Runs(doc);
        string Where(IEnumerable<Run> column)
        {
            var xs = column.Select(run => run.X).ToList();
            double least = xs.Min(), most = xs.Max();
            return string.Join(" ", xs.Select(x => Math.Abs(x - least) < 0.01 ? "left" : Math.Abs(x - most) < 0.01 ? "right" : Math.Abs(x - (least + most) / 2) < 0.01 ? "centre" : "?"));
        }
        // The columns are 150 points wide, so a run belongs to the column its start lies in.
        var first = runs.Where(run => run.X < Left + 150).ToList();
        var second = runs.Where(run => run.X >= Left + 150 && run.X < Left + 300).ToList();
        var third = runs.Where(run => run.X >= Left + 300).ToList();
        Equal("right right right left left centre right left", Where(first), "the right-aligned column");
        Equal("centre left right", Where(second), "the column that says nothing");
        Equal("left right", Where(third), "the cell that says left");
        Equal("Row 1,Row 2,Row 3,Row 4,Row 5,Row 6,Row 7,Row 8", string.Join(",", first.Select(run => run.Text)));

        // The RTF has the same alignment for each.
        var words = Regex.Matches(doc.ToRtf(), @"\\pard\\plain\\intbl(?:\\s\d+)?\\q([lcrj])").Select(m => m.Groups[1].Value);
        Equal("rrrllcrl" + "clr" + "lr", string.Concat(words), "the alignment of each paragraph in RTF");

        // What was reported: with a justified base style, a right-aligned column lost its alignment.
        doc.Styles.Normal.Alignment = TextAlignment.Justify;
        var ofColumn = (Paragraph)right.Blocks[0];
        Equal(TextAlignment.Right, doc.Styles.FormatOf(ofColumn, doc.BaseTextStyle(), TextAlignment.Right).Alignment, "the column, over a justified base style");
        Equal(TextAlignment.Justify, doc.Styles.FormatOf(ofColumn, doc.BaseTextStyle()).Alignment, "the base style, where no cell says otherwise");
        Equal(TextAlignment.Left, doc.Styles.FormatOf((Paragraph)right.Blocks[3], doc.BaseTextStyle(), TextAlignment.Right).Alignment, "the paragraph's style, over the column");
        // Without styles, what a paragraph says goes before the cell.
        var before = NewDocument();
        foreach (var (own, cell, expected) in new[] { (TextAlignment.Left, TextAlignment.Right, TextAlignment.Left), (TextAlignment.Center, TextAlignment.Right, TextAlignment.Center), (TextAlignment.Justify, TextAlignment.Center, TextAlignment.Justify) })
            Equal(expected, before.Styles.FormatOf(new Paragraph("Text") { Alignment = own }, before.BaseTextStyle(), cell).Alignment, $"{own} in a cell that is {cell}");
    }

    [Fact]
    public static void LeftMeansLeftAndNullSaysNothing()
    {
        var doc = NewDocument();
        doc.Styles.Normal.Alignment = TextAlignment.Center;
        var table = doc.AddSection().AddTable();
        Equal(null, table.AddColumn(100).Alignment, "a column that says nothing");
        Equal(TextAlignment.Left, table.AddColumn(100, TextAlignment.Left).Alignment, "a column at the left");
        table.AddColumn(100, TextAlignment.Right).Alignment = null;     // taken back
        table.AddColumn(100).Alignment = TextAlignment.Left;
        table.AddRow("Row 1", "Row 2", "Row 3", "Row 4");
        var xs = Runs(doc).Select(run => run.X - Left).ToList();
        True(xs[0] > 20 && Math.Abs(xs[2] - xs[0] - 200) < 0.01, "the base style centres the two that say nothing");
        Near(100, xs[1] - table.CellPadding, "left as a parameter");
        Near(300, xs[3] - table.CellPadding, "left as a property");
        Equal("clcl", string.Concat(Regex.Matches(doc.ToRtf(), @"\\intbl(?:\\s\d+)?\\q([lcrj])").Select(m => m.Groups[1].Value)), "in RTF");

        // What is read is what was set, by the paragraph or a style, and null where nothing was.
        var plain = NewDocument().AddSection().AddParagraph("Text");
        Equal(null, plain.Alignment, "nothing is set");
        plain.Alignment = TextAlignment.Right;
        plain.Alignment = null;
        Equal(null, plain.Alignment, "taken back");
        Equal(TextAlignment.Center, doc.Sections[0].AddParagraph("Text").Alignment, "from the base style");
        // So copying it from one paragraph to another changes nothing in a cell.
        var amounts = NewDocument();
        var cells = amounts.AddSection().AddTable();
        cells.AddColumn(100, TextAlignment.Right);
        var cell = cells.AddRow().AddCell();
        cell.AddParagraph("Row 1").Alignment = plain.Alignment;
        cell.AddParagraph("Row 2");
        var both = Runs(amounts);
        Near(both[1].X, both[0].X, "a copied null");
    }

    [Theory]
    [InlineData("table")]
    [InlineData("row")]
    [InlineData("cell")]
    [InlineData("frame")]
    public static void TheTextOfAParagraphIsItsOwnThenItsStylesThenWhatItIsInThenTheBaseStyles(string container)
    {
        var doc = NewDocument();
        doc.Styles.Normal.FontSize = 10;
        doc.Styles.Normal.Italic = true;
        var large = doc.Styles.Add("Large");
        large.FontSize = 16;
        doc.Styles.Add("Based on large", basedOn: large);
        doc.Styles.Add("Says nothing");
        var s = doc.AddSection();
        BlockContainer place;
        TextStyle ofContainer;
        if (container == "frame")
        {
            var frame = s.AddTextFrame(0, 0, 300);
            (place, ofContainer) = (frame.Content, frame.TextStyle);
        }
        else
        {
            var table = s.AddTable();
            var row = table.AddRow();
            var cell = row.AddCell();
            (place, ofContainer) = (cell, container == "table" ? table.TextStyle : container == "row" ? row.TextStyle : cell.TextStyle);
        }
        ofContainer.FontSize = 8;
        ofContainer.Italic = false;
        place.AddParagraph("Nothing said");
        place.AddParagraph("A style that says nothing", "Says nothing");
        place.AddParagraph("The base style by name", "Normal");
        place.AddParagraph("In a style", large);
        place.AddParagraph("In a style based on it", "Based on large");
        place.AddParagraph("Its own", large).TextStyle.FontSize = 20;
        place.AddParagraph("").AddText("A run", new TextStyle { FontSize = 24 });
        s.AddParagraph("Outside");

        var sizes = Runs(doc).ToDictionary(run => run.Text, run => (run.Size, Italic: run.Font.EndsWith("Oblique")));
        Equal((8.0, false), sizes["Nothing said"], $"the {container}, before the base style");
        Equal((8.0, false), sizes["A style that says nothing"], $"the {container}, where the style says nothing");
        Equal((8.0, false), sizes["The base style by name"], $"the {container}, before the base style that was named");
        Equal((16.0, false), sizes["In a style"], $"the style, before the {container}");
        Equal((16.0, false), sizes["In a style based on it"], $"the style it is based on, before the {container}");
        Equal((20.0, false), sizes["Its own"], "the paragraph's own, before its style");
        Equal((24.0, false), sizes["A run"], "the run's own, before all");
        Equal((10.0, true), sizes["Outside"], "the base style, outside");
    }

    // ---- tab stops ---------------------------------------------------------------------------------------------

    [Fact]
    public static void AParagraphAndAStyleCanSayThatTheyHaveNoTabStops()
    {
        var doc = NewDocument();
        var columns = doc.Styles.Add("Columns");
        columns.TabStops.Add(new TabStop(100));
        columns.TabStops.Add(new TabStop(300));
        var none = doc.Styles.Add("No columns", basedOn: columns);
        none.ClearTabStops();
        var under = doc.Styles.Add("Under no columns", basedOn: none);
        var s = doc.AddSection();
        s.AddParagraph("a\tb\tc");
        s.AddParagraph("d\te\tf", columns);
        // Cleared on the paragraph: none of the style's.
        s.AddParagraph("g\th\ti", columns).ClearTabStops();
        // Emptied only: the list of the paragraph is empty, which is what it is before any stop is added.
        var emptied = s.AddParagraph("j\tk\tl", columns);
        emptied.TabStops.Add(new TabStop(50));
        emptied.TabStops.Clear();
        // Cleared on a style, and on the style that one is based on.
        s.AddParagraph("m\tn\to", none);
        s.AddParagraph("p\tq\tr", under);
        // Stops added after clearing are used, and they alone.
        var after = s.AddParagraph("s\tt\tu", columns);
        after.ClearTabStops();
        after.TabStops.Add(new TabStop(200));
        s.AddParagraph("v\tw\tx", none).TabStops.Add(new TabStop(250));

        var runs = Runs(doc);
        string At(string second, string third) => $"{RunOf(runs, second).X},{RunOf(runs, third).X}";
        // Without tab stops a tab moves to the next half inch.
        Equal("108,144", At("b", "c"), "a paragraph without a style");
        Equal("172,372", At("e", "f"), "the stops of the style");
        Equal("108,144", At("h", "i"), "cleared on the paragraph");
        Equal("172,372", At("k", "l"), "a list that was only emptied");
        Equal("108,144", At("n", "o"), "cleared on the style");
        Equal("108,144", At("q", "r"), "cleared on the style that the paragraph's style is based on");
        Equal("272,288", At("t", "u"), "a stop added after clearing, and then every half inch");
        Equal("322,360", At("w", "x"), "the paragraph's own stop over a style that has none");

        // In RTF a paragraph without tab stops has no \tx, and so has the entry of the style in the style sheet.
        string rtf = doc.ToRtf();
        // The words of the paragraph whose text starts so.
        string Line(string start) => Regex.Match(rtf, @"\\pard\\plain([^{} ]*) \{\\f0\\fs22\\cf1 " + start + @"\\tab ").Groups[1].Value;
        Assert.EndsWith("\\widctlpar\\tx2000\\tx6000", Line("d"));
        Assert.EndsWith("\\widctlpar", Line("g"));
        Assert.EndsWith("\\widctlpar\\tx2000\\tx6000", Line("j"));
        Assert.EndsWith("\\widctlpar", Line("m"));
        Assert.EndsWith("\\widctlpar", Line("p"));
        Assert.EndsWith("\\widctlpar\\tx4000", Line("s"));
        Assert.Contains("\\widctlpar\\tx2000\\tx6000\\f0\\fs22\\cf1 Columns;}", rtf);
        Assert.Contains("\\widctlpar\\f0\\fs22\\cf1 No columns;}", rtf);
        Assert.Contains("\\widctlpar\\f0\\fs22\\cf1 Under no columns;}", rtf);

        // A style that was cleared takes none from the base style either, and stops added to it are its own.
        doc.Styles.Normal.TabStops.Add(new TabStop(20));
        Equal(new TabStop(20), FormatOf(doc, (Paragraph)s.Blocks[0]).TabStops.Single(), "the stop of the base style");
        Equal(0, FormatOf(doc, (Paragraph)s.Blocks[4]).TabStops.Count, "none for the style that was cleared");
        Equal(0, FormatOf(doc, (Paragraph)s.Blocks[2]).TabStops.Count, "none for the paragraph that was cleared");
        none.TabStops.Add(new TabStop(60));
        Equal(new TabStop(60), FormatOf(doc, (Paragraph)s.Blocks[5]).TabStops.Single(), "a stop added to the cleared style, for the style based on it");
        // The list of a paragraph is its own: it does not hold the stops of its style.
        Equal(0, ((Paragraph)s.Blocks[1]).TabStops.Count, "the paragraph's own list");
        Equal(2, FormatOf(doc, (Paragraph)s.Blocks[1]).TabStops.Count, "the stops it is laid out with");
    }

    // ---- RTF ---------------------------------------------------------------------------------------------------

    private const string StyleSheetAsItAlwaysWas =
        "{\\stylesheet{\\s0 Normal;}{\\s1\\outlinelevel0 heading 1;}{\\s2\\outlinelevel1 heading 2;}{\\s3\\outlinelevel2 heading 3;}" +
        "{\\s4\\outlinelevel3 heading 4;}{\\s5\\outlinelevel4 heading 5;}{\\s6\\outlinelevel5 heading 6;}";

    [Fact]
    public static void RtfOfADocumentWithoutStylesOfItsOwnHasTheStyleSheetItAlwaysHad()
    {
        var doc = NewDocument();
        doc.Styles.Heading1.FontSize = 18;
        doc.Styles.Normal.SpaceAfter = 4;
        var s = doc.AddSection();
        s.AddHeading("Heading");
        s.AddParagraph("Body");
        s.AddParagraph("In a heading style", "Heading2");
        s.AddHeading("Was level one").Style = "Heading3";
        string rtf = doc.ToRtf();
        Assert.Contains(StyleSheetAsItAlwaysWas + "}\n", rtf);
        Assert.Contains("\\pard\\plain\\s1\\outlinelevel0\\ql\\li0\\ri0\\fi0\\sb280\\sa160\\keepn\\widctlpar ", rtf);
        Assert.Contains("{\\f0\\fs36\\cf1\\b Heading}", rtf);
        Assert.Contains("\\pard\\plain\\ql\\li0\\ri0\\fi0\\sb0\\sa80\\widctlpar {\\f0\\fs22\\cf1 Body}", rtf);
        // A paragraph in a heading style is a heading for the word processor too: the style, its level and a bookmark.
        Assert.Matches(@"\\pard\\plain\\s2\\outlinelevel1\\ql\\li0\\ri0\\fi0\\sb240\\sa120\\keepn\\widctlpar \{\\\*\\bkmkstart _Toc\d+\}\{\\\*\\bkmkend _Toc\d+\}\{\\f0\\fs30\\cf1\\b In a heading style\}", rtf);
        // The style and the level are those the paragraph has now: a heading of level 1 that was given the style of level 3.
        Assert.Matches(@"\\pard\\plain\\s3\\outlinelevel2\\ql\\li0\\ri0\\fi0\\sb200\\sa80\\keepn\\widctlpar \{\\\*\\bkmkstart _Toc\d+\}\{\\\*\\bkmkend _Toc\d+\}\{\\f0\\fs24\\cf1\\b Was level one\}", rtf);
        Equal(1, Regex.Matches(rtf, @"\\pard\\plain\\s1(?![0-9])").Count, "one paragraph is written in the style of level 1");

        // A level set on a paragraph by hand is written as it always was: in the heading style of that level.
        var byHand = NewDocument();
        var section = byHand.AddSection();
        section.AddParagraph("Level two by hand").OutlineLevel = 2;
        section.AddHeading("Level three by hand", 5).OutlineLevel = 3;
        section.AddHeading("No level by hand", 2).OutlineLevel = 0;
        rtf = byHand.ToRtf();
        Assert.Contains("\\pard\\plain\\s2\\outlinelevel1\\ql\\li0\\ri0\\fi0\\sb0\\sa120\\widctlpar {\\*\\bkmkstart", rtf);
        Assert.Contains("\\pard\\plain\\s3\\outlinelevel2\\ql\\li0\\ri0\\fi0\\sb160\\sa80\\keepn\\widctlpar {\\*\\bkmkstart", rtf);
        Assert.Contains("\\pard\\plain\\ql\\li0\\ri0\\fi0\\sb240\\sa120\\keepn\\widctlpar {\\f0\\fs30\\cf1\\b No level by hand}", rtf);

        // A heading style whose level the document changed has that level in the style sheet.
        byHand.Styles.Heading2.OutlineLevel = 4;
        byHand.Styles.Heading6.OutlineLevel = 0;
        Assert.Contains("{\\s1\\outlinelevel0 heading 1;}{\\s2\\outlinelevel3 heading 2;}", byHand.ToRtf());
        Assert.Contains("{\\s5\\outlinelevel4 heading 5;}{\\s6 heading 6;}}\n", byHand.ToRtf());
    }

    [Fact]
    public static void RtfNamesTheStylesInItsStyleSheetWithTheFormattingOfEach()
    {
        var doc = NewDocument();
        var label = doc.Styles.Add("Label");
        label.Bold = true;
        label.FontSize = 9;
        label.Color = PdfColor.FromRgb(10, 20, 30);
        label.SpaceBefore = 3;
        label.SpaceAfter = 2;
        label.LeftIndent = 12;
        label.RightIndent = 6;
        label.FirstLineIndent = -4;
        label.Alignment = TextAlignment.Right;
        label.LineSpacing = 1.5;
        label.KeepWithNext = true;
        label.WidowControl = false;
        label.Borders = new Borders { Top = new PdfPen(PdfColor.Black, 1) };
        label.Padding = 2;
        label.TabStops.Add(new TabStop(100, TabAlignment.Center, TabLeader.Dots));
        var note = doc.Styles.Add("Note, with {braces} and café", basedOn: label);
        note.Italic = true;
        note.LineHeight = 14;
        var chapter = doc.Styles.Add("Chapter", basedOn: doc.Styles.Heading2);
        chapter.Underline = true;
        // A style that no paragraph uses, with a font and a colour that no text of the document has.
        var unused = doc.Styles.Add("Unused");
        unused.Font = PdfFontFamily.Courier;
        unused.Color = PdfColor.FromRgb(200, 100, 50);
        unused.TabStops.Add(TabStop.RightEdge());
        var s = doc.AddSection();
        s.AddParagraph("Name", label);
        s.AddParagraph("A note", note.Name);
        s.AddParagraph("A chapter", chapter);
        s.AddHeading("A heading", 3);
        s.AddTable().AddRow().AddCell().AddParagraph("In a cell", label);
        s.AddParagraph("Body");
        string rtf = doc.ToRtf();

        var colors = Regex.Match(rtf, @"\{\\colortbl;([^}]*)\}").Groups[1].Value.Split(';');
        int ink = Array.IndexOf(colors, "\\red10\\green20\\blue30") + 1, rust = Array.IndexOf(colors, "\\red200\\green100\\blue50") + 1;
        True(ink > 0 && rust > 0, "the colours of the styles are in the colour table, also that of the style no paragraph uses");
        // Helvetica and Courier have the names in RTF that a word processor knows them by.
        Assert.Contains("{\\fonttbl{\\f0\\fnil Arial;}{\\f1\\fnil Courier New;}}", rtf);

        // The formatting of the style is written with each paragraph, and the number of the style names it.
        string words = "\\qr\\li240\\ri120\\fi-80\\sb60\\sa40";
        string ofLabel = $"{words}\\sl360\\slmult1\\keepn\\nowidctlpar\\brdrt\\brdrs\\brdrw20\\brsp40\\brdrcf1\\tqc\\tldot\\tx2000", textOfLabel = $"\\f0\\fs18\\cf{ink}\\b";
        string ofNote = $"{words}\\sl-280\\slmult0\\keepn\\nowidctlpar\\brdrt\\brdrs\\brdrw20\\brsp40\\brdrcf1\\tqc\\tldot\\tx2000", textOfNote = $"\\f0\\fs18\\cf{ink}\\b\\i";
        string ofChapter = "\\ql\\li0\\ri0\\fi0\\sb240\\sa120\\keepn\\widctlpar", textOfChapter = "\\f0\\fs30\\cf1\\b\\ul";
        Assert.Contains($"\\pard\\plain\\s10{ofLabel} {{{textOfLabel} Name}}\\par", rtf);
        Assert.Contains($"\\pard\\plain\\s11{ofNote} {{{textOfNote} A note}}\\par", rtf);
        Assert.Contains($"\\pard\\plain\\intbl\\s10{ofLabel} {{{textOfLabel} In a cell}}", rtf);
        // A paragraph in a style that is based on a heading style is a heading: the number of its style, and the outline level.
        Assert.Matches(@"\\pard\\plain\\s12\\outlinelevel1" + Regex.Escape(ofChapter) + @" \{\\\*\\bkmkstart _Toc000001\}\{\\\*\\bkmkend _Toc000001\}\{" + Regex.Escape(textOfChapter) + @" A chapter\}", rtf);
        Assert.Contains("\\pard\\plain\\s3\\outlinelevel2\\ql", rtf);
        Assert.Contains("\\pard\\plain\\ql\\li0\\ri0\\fi0\\sb0\\sa120\\widctlpar {\\f0\\fs22\\cf1 Body}", rtf);
        Equal(1, Regex.Matches(rtf, @"\\s13(?![0-9])").Count, "a style that no paragraph uses is in the style sheet only");

        // The style sheet: the seven entries there always were, then the document's own from number 10. Each
        // has the number of the style it is based on and, written as a paragraph in the style writes it, the
        // formatting of the style, so that a word processor shows the style as it looks.
        string sheet = StyleSheetAsItAlwaysWas +
            $"{{\\s10\\sbasedon0{ofLabel}{textOfLabel} Label;}}" +
            $"{{\\s11\\sbasedon10{ofNote}{textOfNote} Note, with \\{{braces\\}} and caf\\u233?;}}" +
            $"{{\\s12\\sbasedon2\\outlinelevel1{ofChapter}{textOfChapter} Chapter;}}" +
            $"{{\\s13\\sbasedon0\\ql\\li0\\ri0\\fi0\\sb0\\sa120\\widctlpar\\tqr\\tx9360\\f1\\fs22\\cf{rust} Unused;}}}}\n";
        Assert.Contains(sheet, rtf);

        True(rtf.All(c => c < 128), "the file is ASCII");
        int depth = 0;
        bool balanced = true;
        for (int i = 0; i < rtf.Length; i++)
        {
            if (rtf[i] == '\\') { i++; continue; }
            if (rtf[i] == '{') depth++;
            if (rtf[i] == '}' && --depth < 0) balanced = false;
        }
        True(balanced && depth == 0, "braces are balanced");

        // A style that is changed is written as it is then, and so is a style whose base changed.
        label.FontSize = 12;
        doc.Styles.Normal.SpaceAfter = 0;
        rtf = doc.ToRtf();
        Assert.Contains($"\\f0\\fs24\\cf{ink}\\b Label;}}", rtf);
        Assert.Contains($"\\f0\\fs24\\cf{ink}\\b\\i Note, with", rtf);
        Assert.Contains("{\\s13\\sbasedon0\\ql\\li0\\ri0\\fi0\\sb0\\sa0\\widctlpar", rtf);
    }

    [Fact]
    public static void NoTwoStylesOfADocumentHaveOneNameInRtf()
    {
        // What was reported: "a;b" and "a,b" were both written as "a,b". A name with a semicolon is refused
        // now, and so are the names RTF has for the heading styles, so every name is written as it is.
        var doc = NewDocument();
        Assert.Throws<ArgumentException>(() => doc.Styles.Add("a;b"));
        Assert.Throws<ArgumentException>(() => doc.Styles.Add("heading 3"));
        string[] names = ["a,b", "a-b", "a b", "a.b", "a:b", "heading  1", "heading 7", "heading one", "Normal 2", "{a}", "\\a", "a\\", "café", "cafe", "à la carte", "漢字"];
        foreach (string name in names) doc.Styles.Add(name);
        doc.AddSection().AddParagraph("Text", "a,b");
        string rtf = doc.ToRtf();
        string sheet = Regex.Match(rtf, @"\{\\stylesheet(.*)\}\n\{\\info").Groups[1].Value;
        // An entry ends with the name and a semicolon. In a name, a brace and a backslash are written with a backslash before them.
        var written = Regex.Matches(sheet, @" ((?:[^\\{};]|\\[\\{}]|\\u-?\d+\?)*);\}").Select(m => m.Groups[1].Value).ToList();
        Equal(7 + names.Length, written.Count, "an entry for each style");
        Equal(written.Count, written.Distinct(StringComparer.Ordinal).Count(), "each under a name of its own");
        Equal("Normal|heading 1|heading 2|heading 3|heading 4|heading 5|heading 6|a,b|a-b", string.Join("|", written.Take(9)), "the names there always were come first");
        Assert.Contains(" \\{a\\};}", sheet);
        Assert.Contains(" \\\\a;}", sheet);
        Assert.Contains(" caf\\u233?;}", sheet);
        Assert.Contains(" \\u28450?\\u23383?;}", sheet);
        True(rtf.All(c => c < 128), "the file is ASCII");
    }

    // ---- documents without styles of their own are what they were ---------------------------------------------

    private static IEnumerable<Paragraph> ParagraphsOf(IEnumerable<Block> blocks)
    {
        foreach (var block in blocks)
        {
            switch (block)
            {
                case Paragraph p: yield return p; break;
                case Table t:
                    foreach (var row in t.Rows) foreach (var cell in row.Cells) foreach (var p in ParagraphsOf(cell.Blocks)) yield return p;
                    break;
                case TextFrame frame:
                    foreach (var p in ParagraphsOf(frame.Content.Blocks)) yield return p;
                    break;
            }
        }
    }

    private static List<Paragraph> ParagraphsOf(Document doc) =>
        doc.Sections.SelectMany(section => ParagraphsOf(section.Header.Blocks).Concat(ParagraphsOf(section.Footer.Blocks)).Concat(ParagraphsOf(section.Blocks))).ToList();

    /// <summary>
    /// The RTF of a document, and its pages when they are asked for. The RTF holds every value of every
    /// paragraph and takes no time; laying a document out and reading its pages back takes long.
    /// </summary>
    private static async Task<(List<string>? Pages, string Rtf)> Made(Document doc, bool withPages, string what)
    {
        // A document of these takes up to half a minute of processor time, and a busy machine takes several times as long on
        // the wall clock. Only one that never ends is given up on: after two minutes of its own processor time.
        return await EndingWork.Run(() => (withPages ? Pages(doc) : null, doc.ToRtf()), $"laying out {what}", processor: TimeSpan.FromSeconds(120));
    }

    private static int SamePages(List<string>? expected, List<string>? actual, string what)
    {
        if (expected is null || actual is null) return 0;
        Equal(expected.Count, actual.Count, $"pages of {what}");
        for (int page = 0; page < expected.Count; page++) Equal(expected[page], actual[page], $"page {page + 1} of {what}");
        return actual.Count;
    }

    /// <summary>
    /// The documents of <see cref="LayoutTests.RandomLayout"/>, each made twice from the same numbers. In the second,
    /// every heading is what AddHeading made before there were styles: a paragraph with its size, its spacing, bold
    /// and keep-with-next set on itself. The RTF of all of them must not differ, and the pages of the first of them.
    /// The classes below it divide the documents.
    /// </summary>
    public abstract class RandomHeadings
    {
        // The RTF of every document is compared in every run; the pages take long, see LongRun.
        private const int All = 120;
        private static readonly int WithPages = LongRun.Cases(16);
        private static readonly PdfImage Image = PdfImage.FromFile(Asset("logo.png"));
        private static readonly Random Numbers = new(424242);
        private static readonly SharedDocuments<(Document ByStyle, Document ByHand)> Documents = new(All, _ => Twice(), AreTheSame, Together);
        private static int s_headings, s_pages, s_withPagesDone;

        [Fact]
        public Task RandomDocumentsAreTheSameWithTheirHeadingsWrittenOutByHand() => Documents.Work();

        private static (Document ByStyle, Document ByHand) Twice()
        {
            int seed = Numbers.Next();
            var byStyle = RandomDocuments.Create(new Random(seed), Image);
            var byHand = RandomDocuments.Create(new Random(seed), Image);
            foreach (var p in ParagraphsOf(byHand))
            {
                if (p.Style is null) continue;
                Equal("Heading" + p.OutlineLevel, p.Style, "the only styles in these documents are those of their headings");
                WriteOut(p, p.OutlineLevel);
                s_headings++;
            }
            return (byStyle, byHand);
        }

        private static async Task AreTheSame(int i, (Document ByStyle, Document ByHand) made)
        {
            var expected = await Made(made.ByHand, i < WithPages, $"document {i}, by hand");
            var actual = await Made(made.ByStyle, i < WithPages, $"document {i}");
            Equal(expected.Rtf, actual.Rtf, $"the RTF of document {i}");
            Interlocked.Add(ref s_pages, SamePages(expected.Pages, actual.Pages, $"document {i}"));
            if (actual.Pages is not null) Interlocked.Increment(ref s_withPagesDone);
        }

        private static void Together(int compared)
        {
            Equal(120, compared, "documents whose RTF was compared");
            // The documents whose pages were laid out and compared are counted as they are; a full run does 16 of them.
            Equal(LongRun.Cases(16), s_withPagesDone, "documents whose pages were compared");
            if (!LongRun.Quick) Equal(16, s_withPagesDone, "documents whose pages were compared in a full run");
            True(s_headings > 200 && s_pages > (LongRun.Quick ? 0 : 100), $"the documents have headings and pages to compare: {s_headings} headings, {s_pages} pages");
        }
    }

    public sealed class RandomHeadings1 : RandomHeadings;
    public sealed class RandomHeadings2 : RandomHeadings;
    public sealed class RandomHeadings3 : RandomHeadings;
    public sealed class RandomHeadings4 : RandomHeadings;

    /// <summary>
    /// Random documents, each made twice from the same numbers, with every paragraph of the second in a style that
    /// sets nothing, or nothing more than its heading. The classes below it divide the documents.
    /// </summary>
    public abstract class RandomStyles
    {
        private const int All = 100;
        private static readonly int WithPages = LongRun.Cases(12);
        private static readonly PdfImage Image = PdfImage.FromFile(Asset("logo.png"));
        private static readonly Random Numbers = new(40);
        private static readonly SharedDocuments<(Document Plain, Document Named)> Documents = new(All, _ => Twice(), AreTheSame, Together);
        private static int s_styled, s_pages, s_withPagesDone;

        [Fact]
        public Task RandomDocumentsAreTheSameWithEveryParagraphInAStyleThatSetsNothing() => Documents.Work();

        private static (Document Plain, Document Named) Twice()
        {
            int seed = Numbers.Next();
            var plain = RandomDocuments.Create(new Random(seed), Image);
            var named = RandomDocuments.Create(new Random(seed), Image);
            // A style that sets nothing, one based on it, and one based on the heading style of each level.
            var empty = named.Styles.Add("Empty");
            var derived = named.Styles.Add("Derived", basedOn: empty);
            var levels = Enumerable.Range(1, 6).Select(level => named.Styles.Add("Like heading " + level, basedOn: "Heading" + level)).ToList();
            foreach (var p in ParagraphsOf(named))
            {
                if (p.Style is { } heading) p.ParagraphStyle = levels[int.Parse(heading[^1..]) - 1];
                else if (s_styled % 3 == 0) p.ParagraphStyle = empty;
                else if (s_styled % 3 == 1) p.Style = "derived";
                else p.ParagraphStyle = named.Styles.Normal;
                s_styled++;
            }
            return (plain, named);
        }

        private static async Task AreTheSame(int i, (Document Plain, Document Named) made)
        {
            var expected = await Made(made.Plain, i < WithPages, $"document {i}, without styles");
            var actual = await Made(made.Named, i < WithPages, $"document {i}");
            // The RTF differs by the entries of the style sheet and by the numbers that name the styles.
            string rtf = Regex.Replace(actual.Rtf, @"\{\\s1\d\\sbasedon\d+[^{}]*;\}", "");
            rtf = Regex.Replace(rtf, @"\\pard\\plain(\\pagebb|\\intbl(?:\\itap\d+)?)?\\s1[0-7]\\outlinelevel(\d)", m => $"\\pard\\plain{m.Groups[1].Value}\\s{int.Parse(m.Groups[2].Value) + 1}\\outlinelevel{m.Groups[2].Value}");
            rtf = Regex.Replace(rtf, @"\\pard\\plain(\\pagebb|\\intbl(?:\\itap\d+)?)?\\s1[0-7](?![0-9])", "\\pard\\plain$1");
            Equal(expected.Rtf, rtf, $"the RTF of document {i}");
            Interlocked.Add(ref s_pages, SamePages(expected.Pages, actual.Pages, $"document {i}"));
            if (actual.Pages is not null) Interlocked.Increment(ref s_withPagesDone);
        }

        private static void Together(int compared)
        {
            Equal(100, compared, "documents whose RTF was compared");
            // The documents whose pages were laid out and compared are counted as they are; a full run does 12 of them.
            Equal(LongRun.Cases(12), s_withPagesDone, "documents whose pages were compared");
            if (!LongRun.Quick) Equal(12, s_withPagesDone, "documents whose pages were compared in a full run");
            True(s_styled > 1000 && s_pages > 50, $"paragraphs were given a style, and there are pages to compare: {s_styled} paragraphs, {s_pages} pages");
        }
    }

    public sealed class RandomStyles1 : RandomStyles;
    public sealed class RandomStyles2 : RandomStyles;
    public sealed class RandomStyles3 : RandomStyles;
    public sealed class RandomStyles4 : RandomStyles;

    // ---- threads -----------------------------------------------------------------------------------------------

    /// <summary>
    /// Runs the work on threads of its own, one for each number from 0, and lets them go at the same moment.
    /// Returns what each made. A thread that throws, or does not come back, fails the test.
    /// </summary>
    private static T[] Together<T>(int threads, Func<int, T> work)
    {
        var results = new T[threads];
        var failures = new Exception?[threads];
        using var start = new Barrier(threads);
        var running = new Thread[threads];
        for (int t = 0; t < threads; t++)
        {
            int number = t;
            running[t] = new Thread(() =>
            {
                try
                {
                    start.SignalAndWait();
                    results[number] = work(number);
                }
                catch (Exception e) { failures[number] = e; }
            })
            { IsBackground = true, Name = "ParagraphStyleTests " + t };
            running[t].Start();
        }
        var limit = DateTime.UtcNow.AddMinutes(5);
        for (int t = 0; t < threads; t++)
        {
            var left = limit - DateTime.UtcNow;
            if (left <= TimeSpan.Zero || !running[t].Join(left)) Assert.Fail($"Thread {t} of {threads} did not finish within five minutes.");
        }
        for (int t = 0; t < threads; t++)
            if (failures[t] is { } failure) Assert.Fail($"Thread {t} of {threads} failed: {failure}");
        return results;
    }

    private const int Threads = 16;

    /// <summary>What an application shares between its requests: fonts, pens, borders and tab stops that nothing changes.</summary>
    private sealed class House
    {
        public PdfFontFamily Serif { get; } = PdfFontFamily.Tinos;
        public PdfFontFamily Loaded { get; } = PdfFontFamily.FromFiles(Asset("DejaVuSans.ttf"), bold: Asset("DejaVuSans-Bold.ttf"));
        public Borders Rule { get; } = new() { Bottom = new PdfPen(PdfColor.Gray, 0.75) };
        public TabStop Amount { get; } = TabStop.RightEdge(TabLeader.Dots);

        /// <summary>Gives a new document the styles of the house. Every document calls it for itself.</summary>
        public void Define(Document doc, int person)
        {
            doc.Styles.Normal.FontSize = 9 + person % 3;
            doc.Styles.Normal.SpaceAfter = 4;
            doc.Styles.Heading1.Font = Serif;
            doc.Styles.Heading1.Borders = Rule;
            doc.Styles.Heading1.Padding = 2;
            doc.Styles.Heading2.Color = PdfColor.FromRgb(0, 70, 140);
            var label = doc.Styles.Add("Label");
            label.Font = Loaded;
            label.Bold = true;
            label.SpaceAfter = 1;
            var amount = doc.Styles.Add("Amount", basedOn: label);
            amount.Bold = false;
            amount.TabStops.Add(Amount);
            amount.LeftIndent = 6 + person % 4 * 3;
            var note = doc.Styles.Add("Note", basedOn: "Amount");
            note.Italic = true;
            note.Alignment = person % 2 == 0 ? TextAlignment.Justify : TextAlignment.Left;
        }
    }

    /// <summary>A document in the styles of the house whose text, sizes and length are its person's own.</summary>
    private static Document Statement(House house, int person)
    {
        var doc = new Document { Title = "Statement " + person, Tagged = person % 3 != 0 };
        house.Define(doc, person);
        var s = doc.AddSection();
        s.Footer.AddParagraph("", "Note").AddText($"P{person:000} page ").AddPageNumber().AddText(" of ").AddPageCount();
        s.AddHeading($"Statement for P{person:000}");
        s.AddTableOfContents();
        for (int part = 0; part < 4 + person % 5; part++)
        {
            s.AddHeading($"Part {part} of P{person:000}", 2);
            s.AddParagraph("Item", "Label");
            for (int line = 0; line < 6 + person % 7; line++)
                s.AddParagraph("", doc.Styles["Amount"]).AddText($"Line {line} of P{person:000}").AddTab().AddText((line * (person + 3) / 7.0).ToString("0.00", CultureInfo.InvariantCulture));
            s.AddParagraph(string.Concat(Enumerable.Repeat($"A note for P{person:000} that runs over more than one line. ", 3 + person % 4)), "Note");
            var row = s.AddTable().AddRow();
            row.AddCell().AddParagraph("In a cell", "Label");
            row.AddCell().AddParagraph("", "Amount").AddText("Sum").AddTab().AddText("1.00");
        }
        return doc;
    }

    private static (List<string> Pages, string Rtf) Made(Document doc) => (Pages(doc), doc.ToRtf());

    private static void Same((List<string> Pages, string Rtf) alone, (List<string> Pages, string Rtf) together, string what)
    {
        Equal(alone.Pages.Count, together.Pages.Count, $"pages of {what}");
        for (int i = 0; i < alone.Pages.Count; i++) True(alone.Pages[i] == together.Pages[i], $"Made at the same time as others, page {i + 1} of {what} is not what it is when made alone.");
        True(alone.Rtf == together.Rtf, $"Made at the same time as others, the RTF of {what} is not what it is when made alone.");
    }

    [Fact]
    public static void DocumentsThatDefineTheSameStylesAtTheSameTimeAreTheDocumentsMadeAlone()
    {
        // Each document has styles of its own, made by the same code from the same fonts, pens and tab stops.
        const int persons = 12;
        var shared = new House();
        var made = Together(Threads, thread => Enumerable.Range(0, 3).Select(turn =>
        {
            int person = (thread + turn * 4) % persons;
            return (Person: person, Made: Made(Statement(shared, person)));
        }).ToArray());
        // Made alone afterwards, on one thread, from fonts loaded for it.
        var own = new House();
        var alone = Enumerable.Range(0, persons).Select(person => Made(Statement(own, person))).ToArray();
        for (int thread = 0; thread < Threads; thread++)
            foreach (var (person, document) in made[thread])
            {
                Same(alone[person], document, $"the statement of person {person} from thread {thread}");
                for (int other = 0; other < persons; other++)
                    if (other != person) True(!document.Rtf.Contains($"P{other:000}"), $"The statement of person {person} holds text of person {other}.");
            }
        Equal(persons, alone.Select(document => document.Rtf).Distinct().Count(), "the persons have different documents");
        True(alone.Select(document => document.Pages.Count).Distinct().Count() >= 2, "of different lengths");
    }

    [Fact]
    public static void OneFinishedDocumentWithStylesIsLaidOutByManyThreadsAtOnce()
    {
        var house = new House();
        var statement = Statement(house, 7);
        // Nothing is written to a style or a paragraph while a document is laid out, so the threads need not
        // wait for one another. Reading the values of its paragraphs meanwhile writes nothing either.
        string Values(Document doc) => string.Join("\n", ParagraphsOf(doc).Select(p => $"{Read(p)} {p.Style} {ReferenceEquals(p.ParagraphStyle, p.Style is { } name ? doc.Styles[name] : null)}"));
        var made = Together(Threads, _ => Enumerable.Range(0, 4).Select(_ => (Document: Made(statement), Values: Values(statement))).ToArray());
        var alone = Made(Statement(new House(), 7));
        string read = Values(Statement(new House(), 7));
        for (int thread = 0; thread < Threads; thread++)
            foreach (var (document, values) in made[thread])
            {
                Same(alone, document, $"the one statement laid out by thread {thread}");
                True(read == values, $"Read while other threads lay the document out, the values of its paragraphs are not what they are when read alone (thread {thread}).");
            }
        True(read.Contains("level 2 H2") && read.Contains(" Label True") && !read.Contains("False\n") && read.Split('\n').Length > 40, "the paragraphs have styles, by name and as headings, and each reads the style of its document");
        True(alone.Pages.Count >= 2 && Regex.IsMatch(alone.Rtf, @"\{\\s12\\sbasedon11\\q[^{}]* Note;\}"), "the statement has pages and styles");
    }

    // ---- from the code review; a test with a KnownDefect trait starts to fail when its ticket is fixed ----

    [Theory]
    [InlineData(7)]
    [InlineData(9)]
    [InlineData(100)]
    [InlineData(-1)]
    public static void AParagraphRefusesAnOutlineLevelThatIsNoneOfZeroToSix(int level)
    {
        var paragraph = NewDocument().AddSection().AddParagraph("Text");
        True(paragraph.OutlineLevel == 0, "0 is the level of a paragraph that is no heading, and stays allowed");

        // As a style refuses it. RTF has no style of such a number either.
        var refused = Assert.Throws<ArgumentOutOfRangeException>(() => paragraph.OutlineLevel = level);
        Assert.Contains("can be 1 to 6", refused.Message);
        Equal(0, paragraph.OutlineLevel, "the level after one that was refused;");
        for (int allowed = 6; allowed >= 0; allowed--)
        {
            paragraph.OutlineLevel = allowed;
            Equal(allowed, paragraph.OutlineLevel, "a level that is allowed;");
        }
    }

    [Theory]
    [InlineData("header")]
    [InlineData("footer")]
    public static void AHeadingInAHeaderOrAFooterIsNotABookmark(string where)
    {
        var doc = NewDocument();
        var s = doc.AddSection();
        (where == "header" ? s.Header : s.Footer).AddHeading("Running title", 2);
        s.AddHeading("Chapter");
        s.AddParagraph("Text");
        var bookmarks = new List<string>();
        void Collect(PdfDictionary? item)
        {
            for (; item != null; item = item.GetDict("Next"))
            {
                bookmarks.Add(item.GetText("Title") ?? "");
                Collect(item.GetDict("First"));
            }
        }
        Collect(RoundTrip(doc.Render()).Catalog.GetDict("Outlines")?.GetDict("First"));
        Assert.Contains("Chapter", bookmarks);

        Assert.DoesNotContain("Running title", bookmarks);
    }
}
