using System.Text;
using NuxPdf;
using NuxPdf.Objects;
using Xunit;
using static FlattenForms;
using static TestSupport;

/// <summary>
/// NUXPDF-69, part one of four: what the later parts are proven with. Every refusal of <see cref="PdfForm.Flatten"/>
/// that they lift, and those that stay, refused today by reason and field name; the forms that flatten today saved to
/// pinned bytes, so that drawing more fields cannot change one of them unnoticed; and the drawing of a page by the
/// independent reader, which shows where ink is and in what colour, and that the helpers notice what is wrong.
/// </summary>
public static class FlattenSupportTests
{
    public static TheoryData<string> RefusedNames() => new(Refused.Select(form => form.Name));
    public static TheoryData<string> TodayNames() => new(Today.Select(form => form.Name));

    /// <summary>
    /// Each form is refused for its field, with today's reason, whether another program stored the value or it was
    /// set here (but for one that SetValue draws), and nothing is changed. A part that lifts a refusal sets its reason to null in <see cref="Refused"/>:
    /// the form is then flattened, and another reader finds the value.
    /// </summary>
    [Theory]
    [MemberData(nameof(RefusedNames))]
    public static void EachRefusalThatTheTicketLiftsOrKeepsIsMadeAndRefusedToday(string name)
    {
        var form = Refused.Single(refused => refused.Name == name);
        if (form.Sound) TestOutput.Record(form.Make().ToArray());
        if (form.Reason is null)
        {
            var setHere = FlattenForms.Form(form.Changes);
            setHere.Form[form.Field].SetValue(form.Value);
            foreach (var made in new[] { form.Make(), setHere })
                Assert.Contains(string.Concat(form.Shown.Where(c => !char.IsWhiteSpace(c))), Unspaced(Flattened(made)));
            return;
        }
        Refuses(form.Make(), form.Field, form.Reason, form.Value);
        var set = FlattenForms.Form(form.Changes);
        set.Form[form.Field].SetValue(form.Value);
        // SetValue draws in a built-in font where the form lacks the font (NUXPDF-141), and Flatten keeps its drawing. The
        // value another program stored is refused as above.
        if (name == "A font missing from /DR") Assert.Contains(form.Value, Unspaced(Flattened(set)));
        else Refuses(set, form.Field, form.Reason, form.Value);
    }

    /// <summary>Every refusal of the table in the design of NUXPDF-69 that its first release lifts has a form here, and every one that stays.</summary>
    [Fact]
    public static void EachPartHasFormsForWhatItLifts()
    {
        Equal(9, Refused.Count(form => form.Lifted == LiftedBy.FontTakeOver), "forms for the font take-over:");
        Equal(4, Refused.Count(form => form.Lifted == LiftedBy.TurnedFields), "turned fields:");
        Equal(4, Refused.Count(form => form.Lifted == LiftedBy.CombsAndSpacedLines), "combs and spaced lines:");
        Equal(8, Refused.Count(form => form.Lifted == LiftedBy.Never), "refusals that stay:");
        Equal(Refused.Length, Refused.Select(form => form.Name).Distinct().Count(), "names:");
    }
}

/// <summary>
/// NUXPDF-69: the pinned bytes and the drawing helpers of <see cref="FlattenSupportTests"/>, a class of its own so that
/// they run beside the refusals and not after them.
/// </summary>
public static class FlattenPinnedTests
{
    /// <summary>
    /// The SHA-256 of each form that flattens today, flattened and saved with <see cref="PdfDocument.Reproducible"/>.
    /// A change that draws fields NuxPdf refused before must leave every one of these as it is. Where a change to the
    /// library is meant to change one, the test says the new hash, and the pull request says why it changed.
    /// The first four are those of NUXPDF-140: their fields have a sunken border, as the drawings they came with show it.
    /// </summary>
    private static readonly Dictionary<string, string> Pinned = new()
    {
        ["form.pdf"] = "f36133d5531a0835b0e6f08cc21b0b0698a13dcced454d66faae60c36b31b14d",
        ["form.pdf with accents"] = "20a9db61a5cf6a830ded4c4306feaefc0a2090877e3d525aa6495c16557bf9c6",
        ["form-multiline.pdf"] = "a489e83519fe0b3b35ca0187b7c14604654558cdde0c517cdd80381c5c897305",
        ["form-objstm.pdf"] = "cea4f1813948d0abd769480d9d391623a825d07aca66b15cd2cf2cf278383b65",
        ["left"] = "5d70f64aa640519f59bb35e5ada5a094888b3acbe9a78dcf43f5beae04a2df4e",
        ["centred"] = "ab928a229e12e3ad91397b66d98d5f215b40f38588b7f8ed8405f812b9984be1",
        ["right"] = "bc9241a5ecdf6f5b0921a3bd763fa524854f1ef30ce92cf1ee11e1c076e230fa",
        ["auto size"] = "30c1c415949f5aa949d491e905f482f7e0d8cf3a531da1c3742013618f0cfef5",
        ["several lines"] = "711e70d0361296da8e51e6ec1dc9cb5dcf4b9654c69c66c66a755909b4242c2f",
        ["drop-down and list"] = "b3c16bf30451bf006ab58322b434489e13f4d8bbd9347239e3478879e6a8cc0a",
        ["CMYK"] = "6cf22c6464c30e92f8dace11eb56abeffc6fab9d6a27a5fbc585ffb3975807df",
        ["background and border"] = "fdb9c4c8893c3cc3edc38ab786fd915c2fbafa8dd6af48e3417e19ae75cb4f6e",
        ["Courier"] = "8a93a30b05d128cd288fc17843a33da7f8efaa706fa8dbe20907d2f3ed04b583",
    };

    [Theory]
    [MemberData(nameof(FlattenSupportTests.TodayNames), MemberType = typeof(FlattenSupportTests))]
    public static void EachFormThatFlattensTodayIsSavedToThePinnedBytesAndShowsItsValues(string name)
    {
        var (_, make, text, drawn) = Today.Single(form => form.Name == name);
        byte[] pdf = Flattened(make());
        Equal(Hash(pdf), Hash(Flattened(make())), name + ": a second flattening;");
        Assert.Empty(PdfDocument.Open(pdf).Form.Fields);
        string found = Unspaced(pdf, page: 1);
        foreach (string piece in text) Assert.Contains(piece, found);
        if (drawn.Length > 0) InkOnlyIn(pdf, drawn);
        PinnedCompression.Require();
        Equal(Pinned[name], Hash(pdf), name + ": the SHA-256 of the flattened file;");
    }

    private static bool Red((double R, double G, double B) mean) => mean.R > 200 && mean.R - mean.G > 80 && mean.R - mean.B > 80;

    /// <summary>Where the ink of a field is, and its colour, as the drawing of the independent reader shows them.</summary>
    [Fact]
    public static void TheDrawingShowsWhereAFieldsTextIsAndInWhatColour()
    {
        Area Text(string name) => InkOnlyIn(Flattened(Today.Single(form => form.Name == name).Make()), Name)[0].Bounds!.Value;
        Area left = Text("left"), centred = Text("centred"), right = Text("right");
        True(left.X0 < Name.X0 + 4 && right.X1 > Name.X1 - 4, $"left begins at the left edge, {left}, and right ends at the right edge, {right}");
        Near((Name.X0 + Name.X1) / 2, Math.Round((centred.X0 + centred.X1) / 2), "the middle of the centred text, to a point:");
        True(Math.Abs(left.Width - right.Width) < 1 && left.Height < 10, $"the same text, of the same size: {left}, {right}");

        var red = InkOnlyIn(Flattened(Today.Single(form => form.Name == "CMYK").Make()), Name)[0].Mean;
        // Mean over the edges of the letters too, which anti-aliasing makes lighter: red is well above green and blue.
        True(Red(red), $"0 1 1 0 k is red: {red}");
        var framed = InkOnlyIn(Flattened(Today.Single(form => form.Name == "background and border").Make()), Name)[0];
        True(framed.Bounds!.Value.Holds(Name, slack: 0.5) && Name.Holds(framed.Bounds.Value, slack: 0.5), $"the background fills the field: {framed.Bounds}");
    }

    /// <summary>A place on a turned page is asked about in the page's own points, at each of the four angles.</summary>
    [Fact]
    public static void APlaceOnATurnedPageIsFoundInThePagesOwnPoints()
    {
        var mark = new Area(10, 20, 40, 60);
        foreach (int angle in new[] { 0, 90, 180, 270 })
        {
            var doc = new PdfDocument();
            var page = doc.AddPage(new PageSize(300, 200));
            page.Dictionary["Rotate"] = new PdfNumber(angle);
            page.Dictionary["Contents"] = new PdfRef(PdfStream.Create(Encoding.ASCII.GetBytes("0 0 1 rg 10 20 30 40 re f"), compress: false));
            var drawn = IndependentReader.Render(TestOutput.Record(doc.ToArray()));
            Equal(angle % 180 == 0 ? (300, 200) : (200, 300), (drawn.Width, drawn.Height), angle + ": the size of the picture;");
            var ink = drawn.InkIn();
            True(ink.Bounds is { } found && found.Holds(mark, 0.5) && mark.Holds(found, 0.5), $"{angle}: the mark is at {ink.Bounds}");
            True(ink.Mean.B > 200 && ink.Mean.R < 50, $"{angle}: the mark is blue: {ink.Mean}");
            // Read as if the page were turned otherwise, the mark is somewhere else: the angle counts.
            foreach (int other in new[] { 0, 90, 180, 270 }.Where(other => other != angle))
                True(drawn.ReadAsTurned(other).InkIn().Bounds is { } elsewhere && !(elsewhere.Holds(mark, 0.5) && mark.Holds(elsewhere, 0.5)), $"{angle} read as {other}");
        }
    }

    /// <summary>
    /// The first page of a flattened file with a change to what it draws: every content stream of the page, and of
    /// what it draws, decoded, changed and stored again as it is. A scratch copy, for the tests below.
    /// </summary>
    private static byte[] Broken(byte[] pdf, string from, string to)
    {
        var doc = PdfDocument.Open(pdf);
        var page = doc.Pages[0].Dictionary;
        PdfObject contents = page.Get("Contents")!;
        var streams = new[] { contents }.Concat(page.GetDict("Resources")?.GetDict("XObject")?.Entries.Values.AsEnumerable() ?? [])
            .SelectMany(item => item.Resolve() is PdfArray array ? array.Items.Select(one => one.Resolve()) : [item.Resolve()]).OfType<PdfStream>();
        int changed = 0;
        foreach (var stream in streams)
        {
            string content = Encoding.Latin1.GetString(stream.Decode());
            if (!content.Contains(from, StringComparison.Ordinal)) continue;
            stream.Dictionary.Remove("Filter");
            stream.Dictionary.Remove("DecodeParms");
            stream.RawData = Encoding.Latin1.GetBytes(content.Replace(from, to, StringComparison.Ordinal));
            changed++;
        }
        True(changed > 0, $"the page draws \"{from}\"");
        return doc.ToArray();
    }

    /// <summary>Each helper fails when what it checks is wrong: thirteen breaks, each made in a scratch copy, and each noticed.</summary>
    [Fact]
    public static void TheHelpersNoticeWhatIsWrong()
    {
        PdfDocument Make(string name) => Today.Single(form => form.Name == name).Make();
        var arabic = Refused.Single(form => form.Name == "Arabic");
        byte[] left = Flattened(Make("left"));
        InkOnlyIn(left, Name);
        Assert.Contains("Ada", Unspaced(left));
        var breaks = new List<(string What, Action Check)>
        {
            ("the field drawn 100 points lower", () => InkOnlyIn(Broken(left, " cm /", " cm 1 0 0 1 0 -100 cm /"), Name)),
            ("the field drawn twice as large", () => InkOnlyIn(Broken(left, " cm /", " cm 2 0 0 2 0 0 cm /"), Name)),
            ("the field drawn 30 points to the left", () => InkOnlyIn(Broken(left, " cm /", " cm 1 0 0 1 -30 0 cm /"), Name)),
            ("no text drawn", () => InkOnlyIn(Broken(left, "(Ada) Tj", ""), Name)),
            ("the text drawn in white", () => InkOnlyIn(Broken(left, "0 g", "1 g"), Name)),
            ("another letter", () => Assert.Contains("Ada", Unspaced(Broken(left, "(Ada)", "(Adb)")))),
            ("the colour of the CMYK field", () =>
            {
                var cyan = InkOnlyIn(Broken(Flattened(Make("CMYK")), "0 1 1 0 k", "1 0 0 0 k"), Name)[0].Mean;
                True(Red(cyan), $"0 1 1 0 k is red: {cyan}");
            }),
            ("one byte of the saved file", () => { byte[] copy = (byte[])left.Clone(); copy[copy.Length / 2] ^= 1; Equal(Hash(left), Hash(copy)); }),
            ("saved without Reproducible", () => { var doc = Make("left"); doc.Form.Flatten(); Equal(Hash(left), Hash(doc.ToArray())); }),
            ("another reason", () => Refuses(arabic.Make(), "name", "its widget is turned", arabic.Value)),
            ("another field", () => Refuses(arabic.Make(), "country", arabic.Reason!, arabic.Value)),
            ("a form that flattens", () => Refuses(Make("left"), "name", arabic.Reason!, "Ada")),
            ("the value in the message", () => Refuses(arabic.Make(), "name", arabic.Reason!, "U+0633")),
        };
        var missed = breaks.Where(b => { try { b.Check(); return true; } catch (Exception e) when (e is not Xunit.Sdk.SkipException) { return false; } }).Select(b => b.What).ToList();
        Assert.Empty(missed);
        Equal(13, breaks.Count, "breaks:");
    }
}
