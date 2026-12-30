using System.Text;
using NuxPdf;
using NuxPdf.Objects;
using Xunit;
using static FlattenForms;
using static TurnedCombAndSpacedTests;
using static TestSupport;

/// <summary>
/// NUXPDF-69, parts three and four of four: Flatten draws a field that is turned by quarter turns, one with a box for
/// each character, and lines that begin or end with a space. Where the ink is, is asked of the independent reader.
/// </summary>
public static class TurnedCombAndSpacedTests
{
    internal const int FileSelect = 1 << 20, Password = 1 << 13;

    internal static PdfString Text(string text) => PdfString.FromText(text);
    internal static PdfNumber Number(double value) => new(value);
    internal static PdfArray Rect(Area area) => new(area.X0, area.Y0, area.X1, area.Y1);

    /// <summary>What is drawn on the first page of a flattened file, each drawing once, in order.</summary>
    internal static List<string> Drawings(byte[] pdf) => PdfDocument.Open(pdf).Pages[0].Dictionary.GetDict("Resources")!.GetDict("XObject")!.Entries.Values
        .Select(drawn => Encoding.Latin1.GetString(((PdfStream)drawn.Resolve()).Decode())).ToList();

    internal static string Content(byte[] pdf) => Drawings(pdf).Single();

    internal static PdfDocument Filled(string value, params (string, string, PdfObject)[] changes) => Form([.. changes, ("name", "V", Text(value))]);

    // ---- Turned fields ----

    /// <summary>What a turned field is combined with: its value, and what differs from a field of one line, 120 by 40 points.</summary>
    private static readonly Dictionary<string, (string Value, (string, string, PdfObject)[] Changes)> Combined = new()
    {
        ["left"] = ("Turned", []),
        ["centred"] = ("Turned", [("name", "Q", Number(1))]),
        ["right"] = ("Turned", [("name", "Q", Number(2))]),
        ["cut off at the edge"] = ("A value that is far too long for its field and is cut off", []),
        ["auto size"] = ("A value that is made as small as it takes to fit", [("name", "DA", PdfNull.Instance)]),
        ["several lines"] = ("A value that is wrapped\nand  a second line", [("name", "Ff", Number(Multiline))]),
        ["several lines, auto size"] = ("A value that is wrapped at the width of the turned field\nand more", [("name", "Ff", Number(Multiline)), ("name", "DA", PdfNull.Instance)]),
        ["a spaced line"] = ("      indented\nnot", [("name", "Ff", Number(Multiline))]),
        ["drop-down"] = ("XDE", [("name", "FT", new PdfName("Ch")), ("name", "Ff", Number(Combo)), ("name", "Opt", Options("XDE|Germany"))]),
        ["list"] = ("Medium", [("name", "FT", new PdfName("Ch")), ("name", "Opt", Options("Small", "Medium", "Large"))]),
        ["built-in font"] = ("Ωmega", [("name", "Q", Number(2))]),
        ["comb"] = ("1W34", [("name", "Ff", Number(Comb)), ("name", "MaxLen", Number(6))]),
        ["comb in the built-in font, auto size"] = ("ΩΨ", [("name", "Ff", Number(Comb)), ("name", "MaxLen", Number(5)), ("name", "Q", Number(2)), ("name", "DA", PdfNull.Instance)]),
        ["background and border"] = ("Turned", [("name", "MK", new PdfDictionary { ["BG"] = new PdfArray(1, 0.9, 0.6), ["BC"] = new PdfArray(0, 0, 1) })]),
    };

    public static TheoryData<string> CombinedNames() => new(Combined.Keys);

    /// <summary>
    /// A turned field shows what a field that is not turned shows, as wide as the turned one is along its lines, turned
    /// counterclockwise: the same ink at the place where turning it brings it, on pages turned each way. One field has
    /// a widget for each turn, so that the reader draws them all at once.
    /// </summary>
    [Theory]
    [MemberData(nameof(CombinedNames))]
    public static void ATurnedFieldShowsWhatOneThatIsNotTurnedShows(string name)
    {
        var (value, changes) = Combined[name];
        const double Along = 120, Across = 40;
        // -90 is 270, and 450 is 90. The first is not turned, and the others are held to it.
        int[] turns = [0, 90, 180, 270, -90, 450];
        Area[] areas = [new(10, 250, 10 + Along, 250 + Across), new(10, 10, 10 + Across, 10 + Along), new(150, 250, 150 + Along, 250 + Across),
            new(70, 10, 70 + Across, 10 + Along), new(130, 10, 130 + Across, 10 + Along), new(190, 10, 190 + Across, 10 + Along)];
        var kids = new PdfArray(turns.Zip(areas, (turn, area) =>
        {
            var look = One("R", Number(turn));
            foreach (var (key, one) in changes.Where(change => change.Item2 == "MK").SelectMany(change => ((PdfDictionary)change.Item3).Entries)) look[key] = one;
            return (PdfObject)new PdfRef(new PdfDictionary { ["Type"] = new PdfName("Annot"), ["Subtype"] = new PdfName("Widget"), ["F"] = Number(4), ["Rect"] = Rect(area), ["MK"] = look });
        }).ToArray());
        int page = 90 * (Combined.Keys.ToList().IndexOf(name) % 4);
        byte[] pdf = Flattened(Filled(value, [.. changes.Where(change => change.Item2 != "MK"), ("name", "Kids", kids), ("/page", "Annots", new PdfArray(kids.Items)), ("/page", "Rotate", Number(page))]));
        var inks = InkOnlyIn(pdf, areas);
        var b = inks[0].Bounds!.Value;
        double left = b.X0 - areas[0].X0, right = b.X1 - areas[0].X0, low = b.Y0 - areas[0].Y0, high = b.Y1 - areas[0].Y0;
        for (int i = 1; i < turns.Length; i++)
        {
            var (area, ink) = (areas[i], inks[i]);
            var expected = turns[i] switch
            {
                90 or 450 => new Area(area.X1 - high, area.Y0 + left, area.X1 - low, area.Y0 + right),
                180 => new Area(area.X1 - right, area.Y1 - high, area.X1 - left, area.Y1 - low),
                _ => new Area(area.X0 + low, area.Y1 - right, area.X0 + high, area.Y1 - left),
            };
            string what = $"{name}, turned by {turns[i]} on a page turned by {page}: ink at {ink.Bounds}, not {expected}";
            True(ink.Bounds!.Value.Holds(expected, 1.01) && expected.Holds(ink.Bounds.Value, 1.01), what);
            True(Math.Abs(ink.Pixels - inks[0].Pixels) < 0.25 * inks[0].Pixels, $"{what}; {ink.Pixels} pixels of ink, not {inks[0].Pixels}");
            foreach (var (one, other) in new[] { (ink.Mean.R, inks[0].Mean.R), (ink.Mean.G, inks[0].Mean.G), (ink.Mean.B, inks[0].Mean.B) })
                True(Math.Abs(one - other) < 25, $"{what}; its colour {ink.Mean}, not {inks[0].Mean}");
        }
        var drawings = Drawings(pdf);
        Equal(turns.Length, drawings.Count, "drawings:");
        Assert.Single(drawings.Distinct());
        // The reader gives text on its side in pieces, and lines on their side in any order.
        string shown = name == "drop-down" ? "Germany" : name == "list" ? "SmallMediumLarge" : value;
        if (name != "cut off at the edge")
            Equal(string.Concat(Enumerable.Repeat(string.Concat(shown.Where(c => !char.IsWhiteSpace(c))), turns.Length).SelectMany(text => text).Order()), string.Concat(Unspaced(pdf).Order()), name + ", the text:");
    }

    /// <summary>On a page turned by 90, a field with /R 90 reads upright to the person who looks at it, and one without lies on its side.</summary>
    [Fact]
    public static void AFieldTurnedAsItsPageIsReadsUpright()
    {
        var field = new Area(100, 60, 120, 260);
        foreach (int turn in new[] { 0, 90 })
        {
            byte[] pdf = Flattened(Filled("Turned", ("name", "MK", One("R", Number(turn))), ("name", "Rect", Rect(field)), ("/page", "Rotate", Number(90))));
            var picture = IndependentReader.Render(pdf);
            int x0 = int.MaxValue, x1 = 0, y0 = int.MaxValue, y1 = 0;
            for (int row = 0; row < picture.Height; row++)
                for (int column = 0; column < picture.Width; column++)
                    if (picture.Pixel(column, row).R < RenderedPage.White) (x0, x1, y0, y1) = (Math.Min(x0, column), Math.Max(x1, column), Math.Min(y0, row), Math.Max(y1, row));
            if (turn == 90) True(x1 - x0 > 25 && y1 - y0 < 10 && x0 is >= 60 and < 65 && y0 >= 100 && y1 <= 120, $"upright, from the left end of the field: {x0} to {x1}, {y0} to {y1}");
            else True(y1 - y0 > x1 - x0, $"on its side: {x0} to {x1}, {y0} to {y1}");
        }
    }

    /// <summary>
    /// A turn that is not one of quarter turns is refused, however far from a number of degrees it is. One that is no
    /// number, and one that is a whole turn when it is rounded, are none, as they were before.
    /// </summary>
    [Fact]
    public static void ATurnThatIsNoQuarterTurnIsRefused()
    {
        foreach (double turn in new[] { 1, 45, -45, 89, 90.4, 179.9, 1e9 + 1, int.MaxValue, 1e300, -1e300, double.PositiveInfinity })
            Refuses(Filled("Turned", ("name", "MK", One("R", PdfNumberOf(turn)))), "name", "its widget is turned by something other than a quarter turn", "Turned");
        string straight = Content(Flattened(Filled("Turned")));
        foreach (PdfObject none in new PdfObject[] { Number(0), Number(-360), Number(720), Number(0.3), new PdfName("N90"), Text("90"), new PdfArray(90) })
        {
            byte[] pdf = Flattened(Filled("Turned", ("name", "MK", One("R", none))));
            Equal(straight, Content(pdf), $"{none}:");
            InkOnlyIn(pdf, Name);
        }
        static PdfObject PdfNumberOf(double turn) => double.IsFinite(turn) ? Number(turn) : Number(1e308);
    }
}

/// <summary>
/// NUXPDF-69: the combs and the spaced lines of <see cref="TurnedCombAndSpacedTests"/>, a class of its own so that they
/// run beside the turned fields and not after them; the helpers are there.
/// </summary>
public static class CombAndSpacedTests
{
    // ---- Combs ----

    private static (string, string, PdfObject)[] CombOf(double boxes, params (string, string, PdfObject)[] more) =>
        [("name", "Ff", Number(Comb)), ("name", "MaxLen", Number(boxes)), .. more];

    /// <summary>
    /// Each character of a comb is in the middle of its own box, and the other boxes are empty: from the first box, up
    /// to the last, or in the middle, as the field's quadding says. A '.' stands for an empty box; a space is one too.
    /// </summary>
    [Fact]
    public static void EachCharacterOfACombIsInTheMiddleOfItsBox()
    {
        foreach (var (value, boxes, more) in new (string, string, (string, string, PdfObject)[])[]
        {
            ("12345", "12345", []),
            ("123", "123.....", []),
            ("123", ".....123", [("name", "Q", Number(2))]),
            ("1234", "..1234..", [("name", "Q", Number(1))]),
            ("12345", "12345", [("name", "Q", Number(1))]),
            ("1 3", "1.3.", []),
            ("A\nB", "A.B.", []),
            ("ΩW", "ΩW.....", [("name", "Q", Number(0))]),
            ("ΩΨ", "...ΩΨ", [("name", "Q", Number(2)), ("name", "DA", Operators("/Helv 14 Tf 1 0 0 rg"))]),
            ("MWMWMWMWMWMW", "MWMWMWMWMWMW........", [("name", "DA", PdfNull.Instance)]),
        })
        {
            byte[] pdf = Flattened(Filled(value, CombOf(boxes.Length, more)));
            string what = $"\"{value}\" in {boxes}";
            Equal(string.Concat(value.Where(c => !char.IsWhiteSpace(c))), Unspaced(pdf), what + ":");
            // Four pixels to a point, so that a box is told from its neighbour to a quarter of a point.
            var page = IndependentReader.Render(pdf, dpi: 288);
            Equal(0, page.InkOutside(Name).Pixels, what + ": ink outside the field;");
            double box = Name.Width / boxes.Length;
            for (int i = 0; i < boxes.Length; i++)
            {
                var ink = page.InkIn(new Area(Name.X0 + i * box, Name.Y0, Name.X0 + (i + 1) * box, Name.Y1));
                Equal(boxes[i] != '.', ink.Pixels > 0, $"{what}, box {i}: there is ink;");
                // By the character's width in the font, which leaves a little more room on one side of some of them.
                if (ink.Bounds is { } at) True(Math.Abs((at.X0 + at.X1) / 2 - Name.X0 - (i + 0.5) * box) < 0.7, $"{what}, box {i}: the middle of {at}");
                if (what.Contains('Ψ') && ink.Pixels > 0) True(ink.Mean.R > 200 && ink.Mean.R - ink.Mean.B > 80, $"{what}, box {i}: it is red, {ink.Mean}");
            }
        }
        // They stand as high in the field as they do without the boxes.
        var (inBoxes, without) = (Ink(CombOf(5)), Ink());
        True(Math.Abs(inBoxes.Y0 - without.Y0) < 0.3 && Math.Abs(inBoxes.Y1 - without.Y1) < 0.3, $"the height of the text: {inBoxes} in boxes, {without} without");
        Area Ink(params (string, string, PdfObject)[] more) => IndependentReader.Render(Flattened(Filled("12345", more)), dpi: 288).InkIn(Name).Bounds!.Value;

        // A character may be as wide as its box, also at the edge of the field, where other text is cut off a point before.
        var narrow = new Area(20, 250, 30, 270);
        var wide = IndependentReader.Render(Flattened(Filled("W", CombOf(1, ("name", "Rect", Rect(narrow)), ("name", "DA", PdfNull.Instance)))), dpi: 288);
        True(wide.InkOutside(narrow).Pixels == 0 && wide.InkIn().Bounds!.Value.Width > 9.4, $"a W as wide as its box is whole: {wide.InkIn().Bounds}");
    }

    /// <summary>The number of boxes can come from a field's parent, as the flag that divides it can.</summary>
    [Fact]
    public static void TheBoxesOfACombCanComeFromTheParentOfTheField()
    {
        var parent = new PdfDictionary { ["Ff"] = Number(Comb), ["MaxLen"] = Number(8) };
        Equal(Content(Flattened(Filled("123", CombOf(8)))), Content(Flattened(Filled("123", ("name", "Ff", PdfNull.Instance), ("name", "Parent", new PdfRef(parent))))), "drawn:");
    }

    /// <summary>
    /// The flag of a comb counts only beside /MaxLen and without the flags of several lines and of a file's name (ISO
    /// 32000-1, table 228): there the field is drawn as one without it. A password is not drawn with it either.
    /// </summary>
    [Fact]
    public static void TheFlagOfACombCountsOnlyWhereTheSpecificationSaysSo()
    {
        const string Value = "one two";
        foreach (int flags in new[] { Multiline, FileSelect, Multiline | FileSelect })
            Equal(Content(Flattened(Filled(Value, ("name", "Ff", Number(flags))))), Content(Flattened(Filled(Value, CombOf(3, ("name", "Ff", Number(flags | Comb)))))), $"the flags {flags}:");
        Equal(Content(Flattened(Filled(Value))), Content(Flattened(Filled(Value, ("name", "Ff", Number(Comb))))), "without /MaxLen:");
        Assert.DoesNotContain("(o) Tj", Content(Flattened(Filled(Value))));
        Assert.Contains("(o) Tj", Content(Flattened(Filled(Value, CombOf(7)))));

        foreach (int turn in new[] { 0, 90 })
        {
            byte[] pdf = Flattened(Filled("Secret", CombOf(6, ("name", "Ff", Number(Comb | Password)), ("name", "MK", new PdfDictionary { ["BG"] = new PdfArray(0.9), ["R"] = Number(turn) }))));
            Equal("0.9 g 0 0 200 20 re f ", Content(pdf), "a password:");
            Equal("", Unspaced(pdf), "a password is not read:");
        }
    }

    /// <summary>
    /// What cannot be put in boxes for certain is refused with its reason, and a number of boxes without end, or one
    /// that is no number of boxes, costs nothing.
    /// </summary>
    [Fact]
    public static void ACombThatCannotBeDrawnForCertainIsRefused()
    {
        const string Many = "its text has more characters than the field has boxes", None = "the number of its boxes (/MaxLen) is not a whole number from 1 to 2147483647",
            Wide = "its characters are too wide for its boxes at the size of its text", Small = "its text does not fit in the field at 4 points";
        static string Middle(int empty, int boxes) => $"its text is centred and leaves {empty} of its {boxes} boxes empty, an odd number, so it cannot stand in the middle";
        (string, string, PdfObject) auto = ("name", "DA", PdfNull.Instance), centred = ("name", "Q", Number(1));
        foreach (var (value, reason, changes) in new (string, string, (string, string, PdfObject)[])[]
        {
            ("123456", Many, CombOf(5)), ("12345\n", Many, CombOf(5)), ("ΩΩΩ", Many, CombOf(2)), ("123456", Many, CombOf(5, auto)), (new string('1', 100_000), Many, CombOf(5)),
            ("123", None, CombOf(0)), ("123", None, CombOf(-5)), ("123", None, CombOf(5.5)), ("123", None, CombOf(2147483648)), ("123", None, CombOf(1e300)),
            ("123", None, [("name", "Ff", Number(Comb)), ("name", "MaxLen", new PdfName("Five"))]),
            ("123", Wide, CombOf(int.MaxValue)), ("123", Wide, CombOf(2_000_000_000, ("name", "Q", Number(2)))), ("123", Small, CombOf(2_000_000_000, auto)),
            ("123", Middle(5, 8), CombOf(8, centred)), ("1234", Middle(1, 5), CombOf(5, centred)),
            // 9.44 points wide each at 10 points, in boxes of 9.09: side by side they run into one another, and one alone out of the field.
            ("WW", Wide, CombOf(22)), ("W", Wide, CombOf(22)), ("W", Wide, CombOf(22, ("name", "Q", Number(2)))), ("1WW1", Wide, CombOf(22)), ("WW", Small, CombOf(60, auto)),
            // A character that shows nothing has no box for certain. The last two have a glyph in the built-in font.
            ("Ω\u00AD", "its text has the character U+00AD, which shows nothing", CombOf(5)), ("Ω\u200B1", "its text has the character U+200B, which shows nothing", CombOf(5)),
            ("Ω\u200D1", "its text has the character U+200D, which shows nothing", CombOf(5)), ("Ω\u200E1", "its text has the character U+200E, which shows nothing", CombOf(5)),
            ("Ωس", "its text is in a script from right to left whose letters NuxPdf does not join (U+0633)", CombOf(5)), ("e\u0301", "its text has a mark that is placed on the character before it (U+0301)", CombOf(5)),
            // One character, though UTF-16 writes it in two units: it is refused for its glyph, not for its length.
            ("😀", "the built-in font Arimo has no character U+1F600", CombOf(1)),
        })
        {
            Refuses(Filled(value, changes), "name", reason, value);
            var doc = Filled(value, changes);
            var cost = ThreadCpu.Cost(() => Assert.Throws<PdfNotSupportedException>(doc.Form!.Flatten));
            True(cost.Bytes < 8 << 20, $"{reason}: {cost.Bytes >> 10} KB");
        }
        // Beside narrow characters a W stands over the lines of its box, and nothing runs into anything.
        Equal("iWi", Unspaced(Flattened(Filled("iWi", CombOf(22)))), "a W between two narrow characters:");
    }

    // ---- Lines that begin or end with a space ----

    /// <summary>
    /// A line is drawn with the spaces it begins with, and without those it ends with, at each alignment. A line of
    /// spaces alone is an empty line, and a value of them shows nothing.
    /// </summary>
    [Fact]
    public static void SpacesAtTheEndsOfALineAreDrawnAsTheLineIsWrapped()
    {
        // Three fields of several lines, one below the other, with a value each.
        Area[] fields = [new(20, 200, 220, 270), new(20, 110, 220, 180), new(20, 20, 220, 90)];
        byte[] Pdf(int quadding, params string[] values) => Flattened(Form([.. new[] { "name", "country", "size" }.Zip(fields).Zip(values).SelectMany(one => new (string, string, PdfObject)[]
        {
            (one.First.First, "FT", new PdfName("Tx")), (one.First.First, "Ff", Number(Multiline)), (one.First.First, "Rect", Rect(one.First.Second)), (one.First.First, "Q", Number(quadding)), (one.First.First, "V", Text(one.Second)),
        })]));
        // Ten spaces of Helvetica, and of Arimo, at 10 points are 27.8 points.
        const string Spaces = "          ";
        foreach (var (quadding, moved) in new[] { (0, 27.8), (1, 13.9), (2, 0.0) })
            foreach (string text in new[] { "line", "Ωmega" })
            {
                byte[] pdf = Pdf(quadding, text, Spaces + text, text + Spaces);
                Area[] at = InkOnlyIn(pdf, fields).Select((ink, i) => ink.Bounds!.Value is var b ? new Area(b.X0, b.Y0 - fields[i].Y0, b.X1, b.Y1 - fields[i].Y0) : default).ToArray();
                True(Math.Abs(at[1].X0 - at[0].X0 - moved) <= 1 && at[1].Y0 == at[0].Y0, $"/Q {quadding}: ten spaces move '{text}' by {moved}: {at[0]}, {at[1]}");
                Equal(at[0], at[2], $"/Q {quadding}: spaces at the end move nothing:");
                Equal(Drawings(pdf)[0], Drawings(pdf)[2], $"/Q {quadding}: nor are they drawn:");
            }
        // A line of spaces alone is an empty one, before, between and after lines of text; spaces alone show nothing.
        var lines = Drawings(Pdf(1, "\none\n\ntwo\n", Spaces + "\none\n \ntwo\n" + Spaces, "\none\n\ntwo\n"));
        Equal(lines[0], lines[1], "lines of spaces:");
        Equal(0, IndependentReader.Render(Pdf(0, " ", Spaces + "\n ", new string(' ', 300))).InkIn().Pixels, "ink of spaces alone:");

        // Where the size is left to whoever draws, all the lines have room.
        byte[] small = Flattened(Filled(string.Join("\n", Enumerable.Repeat("  item ", 6)), ("name", "Ff", Number(Multiline)), ("name", "Rect", new PdfArray(20, 230, 220, 270)), ("name", "DA", PdfNull.Instance), ("name", "Q", Number(1))));
        InkOnlyIn(small, new Area(20, 230, 220, 270));
        Equal(string.Concat(Enumerable.Repeat("item", 6)), Unspaced(small), "six lines, all of them shown:");
    }

    // ---- All of them ----

    /// <summary>
    /// A form with a turned field and a comb that are drawn in a built-in font, and a comb that is refused: the document
    /// saves as if Flatten had not been called, though its page draws text in the same font. Once the value is one that
    /// has a box for each character, the form flattens as one that was never refused.
    /// </summary>
    [Fact]
    public static void ARefusedFlattenOfTurnedFieldsAndCombsChangesNothing()
    {
        PdfObject text = new PdfName("Tx");
        PdfDocument Make()
        {
            var doc = Filled("Ωmega", ("name", "MK", One("R", Number(180))), ("country", "FT", text), ("country", "Ff", Number(Comb)), ("country", "MaxLen", Number(6)), ("country", "V", Text("Ψυχή")),
                ("size", "FT", text), ("size", "Ff", Number(Comb)), ("size", "MaxLen", Number(3)), ("size", "V", Text("Жук4")));
            doc.Pages[0].Graphics.DrawString("Page", new PdfFont(PdfFontFamily.Arimo.Regular, 12), PdfColor.Black, 20, 20);
            doc.Reproducible = true;
            return doc;
        }
        var refused = Make();
        Refuses(refused, "size", "its text has more characters than the field has boxes", "Жук4");
        var never = Make();
        never.ToArray();
        Equal(Hash(never.ToArray()), Hash(refused.ToArray()), "the saved bytes after the refusal:");
        foreach (var doc in new[] { never, refused }) doc.Form!["size"].SetValue("Жук");
        byte[] flattened = Flattened(refused);
        Equal(Hash(Flattened(never)), Hash(flattened), "flattened after the refusal:");
        foreach (string shown in new[] { "Ψυχή", "Жук", "Page" }) Assert.Contains(shown, Unspaced(flattened));
    }
}
