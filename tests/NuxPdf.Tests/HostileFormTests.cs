using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// NUXPDF-170: small files with forms in which many fields share one large thing, such as a name, a value or a list. What
/// is done with such a form costs what the file weighs and not its square, or is refused. The bounds are of the memory
/// allocated, which is the same on every machine.
/// </summary>
public static class HostileFormTests
{
    internal const long MB = 1 << 20;

    /// <summary>
    /// A file of one page with a form. Object 5 is a font, 6 the list of the annotations of the page, 7 that of the fields of
    /// the form, and the objects given are numbered from 8.
    /// </summary>
    private static PdfDocument Form(string fields, string annots, IEnumerable<string> objects, bool strict = false) => PdfDocument.Open(RawPdf.Build("/Root 1 0 R",
    [
        "<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields 7 0 R /DA (/Helv 10 Tf 0 g) /DR <</Font <</Helv 5 0 R>>>>>>>>",
        "<</Type /Pages /Kids [3 0 R] /Count 1>>", "<</Type /Page /Parent 2 0 R /MediaBox [0 0 600 800] /Resources <<>> /Annots 6 0 R>>", "null",
        "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding>>", $"[{annots}]", $"[{fields}]", .. objects,
    ]), new PdfOpenOptions { Strict = strict });

    private static string Refs(int from, int count) => string.Join(' ', Enumerable.Range(from, count).Select(i => i + " 0 R"));

    /// <summary>What the calling thread allocates for some work, which has to stay below a bound.</summary>
    internal static void Costs(long most, string what, Action work)
    {
        long used = ThreadCpu.Cost(work).Bytes;
        True(used < most, $"{what} took {used / MB} MB, and may take {most / MB}");
    }

    // ---- names ------------------------------------------------------------------------------------------

    /// <summary>
    /// One long name above many fields, or shared by many, or above fields that have no name of their own: refused, with
    /// Strict and without, before the names fill the memory. The rest of the document can be used.
    /// </summary>
    [Fact]
    public static void ALongNameThatManyFieldsHaveIsRefused()
    {
        const int count = 600;
        string name = new('N', 100_000);
        (string Fields, string[] Objects)[] files =
        [
            ("8 0 R", [$"<</T ({name}) /Kids [{Refs(9, count)}]>>", .. Enumerable.Range(0, count).Select(i => $"<</T (f{i}) /FT /Tx>>")]),
            (Refs(9, count), [$"({name})", .. Enumerable.Repeat("<</T 8 0 R /FT /Tx>>", count)]),
            ("8 0 R", [$"<</T ({name}) /Kids [{Refs(9, count)}]>>", "<</T (one) /FT /Tx>>", .. Enumerable.Repeat("<</FT /Tx>>", count - 1)]),
        ];
        foreach (var (fields, objects) in files)
            foreach (bool strict in new[] { false, true })
            {
                var doc = Form(fields, "", objects, strict);
                string message = "";
                Costs(250 * MB, "refusing the names", () => message = Assert.Throws<PdfFormatException>(() => doc.Form).Message);
                Assert.StartsWith("The form cannot be read: the full names of its fields, each with the names of its parents, have more than 50,000,000 characters together and 100 for each field.", message);
                Assert.Throws<PdfFormatException>(() => doc.Form);
                Equal(1, PdfDocument.Open(doc.ToArray()).Pages.Count, "pages of the document as it is saved:");
            }
        // Four hundred such fields are within the bound.
        var few = Form("8 0 R", "", [$"<</T ({name}) /Kids [{Refs(9, 400)}]>>", .. Enumerable.Range(0, 400).Select(i => $"<</T (f{i}) /FT /Tx>>")]);
        Equal(name + ".f399", few.Form!.Fields[399].Name);
    }

    /// <summary>Entries that name one list of fields: it is gone through once, and each field is there once, by the first way to it.</summary>
    [Fact]
    public static void AListOfFieldsThatManyEntriesNameIsReadOnce()
    {
        const int count = 20_000;
        var doc = Form(Refs(9, count), "", [$"[{Refs(9 + count, count)}]", .. Enumerable.Range(0, count).Select(i => $"<</T (p{i}) /Kids 8 0 R>>"), .. Enumerable.Range(0, count).Select(i => $"<</T (k{i}) /FT /Tx>>")]);
        double started = ThreadCpu.Seconds();
        Equal(count, doc.Form!.Fields.Count, "fields:");
        Equal("p0.k7", doc.Form.Fields[7].Name);
        InTime(ThreadCpu.Seconds() - started < 3, $"reading them took {ThreadCpu.Seconds() - started:0.0} s"); // 8 seconds before
    }

    // ---- values that are streams ------------------------------------------------------------------------

    private static string Packed(string text) => RawPdf.Stream("/Filter /FlateDecode", PdfStream.Create(Encoding.Latin1.GetBytes(text)).RawData.ToArray());

    /// <summary>A value that is a stream, which many fields have: it is unpacked once, and one too long to be drawn is not drawn.</summary>
    [Fact]
    public static void AValueThatIsAStreamIsUnpackedOnce()
    {
        const int count = 40;
        PdfDocument With(string value) => Form("9 0 R", Refs(10, count), [Packed(value), $"<</T (top) /FT /Tx /V 8 0 R /Kids [{Refs(10, count)}]>>",
            .. Enumerable.Range(0, count).Select(i => $"<</T (f{i}) /Parent 9 0 R /Type /Annot /Subtype /Widget /F 4 /Rect [0 0 100 20]>>")]);
        var doc = With(new string('a', 5_000_000));
        // Once is some 25 MB, for the bytes in blocks and in one piece, and the text.
        Costs(60 * MB, "reading the value of 40 fields", () => { foreach (var field in doc.Form!.Fields) Equal(5_000_000, field.Value!.Length); });
        string message = "";
        Costs(60 * MB, "refusing to draw it", () => message = Assert.Throws<PdfNotSupportedException>(() => doc.Form!.Flatten()).Message);
        Assert.Contains("'top.f0': its text is longer than 1,000,000 characters. ", message);
        Equal(count, doc.Form!.Fields.Count, "fields after the refusal:");

        // A value of a usual length is drawn, as before.
        var usual = With("Ada");
        usual.Form!.Flatten();
        Equal(count, usual.Pages[0].Dictionary.GetDict("Resources")!.GetDict("XObject")!.Entries.Values.Count(drawing => Encoding.Latin1.GetString(((PdfStream)drawing.Resolve()).Decode()).Contains("(Ada) Tj")), "drawings:");
    }

    /// <summary>What a program does to such a value shows, though its text is kept.</summary>
    [Fact]
    public static void AValueThatIsAStreamIsReadAnewOnceItIsChanged()
    {
        var doc = Form("9 0 R", "9 0 R", [Packed("old"), "<</T (f) /FT /Tx /V 8 0 R /Type /Annot /Subtype /Widget /F 4 /Rect [0 0 100 20]>>"]);
        var field = doc.Form!["f"];
        Equal("old", field.Value);
        var stream = (PdfStream)field.Dictionary.Get("V")!;
        stream.RawData = PdfStream.Create(Encoding.Latin1.GetBytes("new")).RawData;
        Equal("new", field.Value);
        stream.Dictionary.Remove("Filter");
        stream.RawData = "bare"u8.ToArray();
        Equal("bare", field.Value);
        field.SetValue("set");
        Equal("set", field.Value);
    }

    /// <summary>Values that are different streams unpack to the limit of the file together, and not each.</summary>
    [Fact]
    public static void TheValuesThatAreStreamsUnpackToTheLimitTogether()
    {
        string value = new('a', 400_000);
        byte[] file = Form(Refs(12, 4), "", [.. Enumerable.Repeat(Packed(value), 4), .. Enumerable.Range(8, 4).Select(i => $"<</T (f{i}) /FT /Tx /V {i} 0 R>>")]).ToArray();
        var doc = PdfDocument.Open(file, new PdfOpenOptions { MaxDecodedSize = 1_000_000 });
        // In any order, and as often as one likes.
        foreach (int i in new[] { 0, 3, 0, 3, 3 }) Equal(400_000, doc.Form!.Fields[i].Value!.Length);
        string message = Assert.Throws<PdfFormatException>(() => doc.Form!.Fields[1].Value).Message;
        Assert.StartsWith("The values of the fields that are stored as streams unpack to more than 1,000,000 bytes taken together.", message);
        Equal(400_000, doc.Form!.Fields[0].Value!.Length, "one that was read:");
        Equal(4 * 400_000, PdfDocument.Open(file).Form!.Fields.Sum(field => field.Value!.Length));
    }

    // ---- lists that many fields share -------------------------------------------------------------------

    private const string Widget = "/Type /Annot /Subtype /Widget /F 4 /Rect [0 0 100 20]";

    /// <summary>So many fields on the page, each a widget, after the objects they share, which are numbered from 8.</summary>
    private static PdfDocument Many(int count, string each, params string[] shared) =>
        Form(Refs(8 + shared.Length, count), Refs(8 + shared.Length, count), [.. shared, .. Enumerable.Range(0, count).Select(i => $"<</T (f{i}) {Widget} {each}>>")]);

    private static string[] Drawings(PdfDocument doc) =>
        [.. doc.Pages[0].Dictionary.GetDict("Resources")!.GetDict("XObject")!.Entries.Values.Select(drawing => Encoding.Latin1.GetString(((PdfStream)drawing.Resolve()).Decode()))];

    /// <summary>Fields of different names that all name the same places, by one list or by a list each: each would be drawn at each place.</summary>
    [Fact]
    public static void PlacesThatManyFieldsNameAreRefused()
    {
        const int count = 400;
        string places = $"[{Refs(9 + count, count)}]";
        PdfDocument Of(int fields, string kids) => Form(Refs(9, fields), places[1..^1],
            [places, .. Enumerable.Range(0, count).Select(i => $"<</T (f{i}) /FT /Tx /V (v{i}) /Kids {kids}>>"), .. Enumerable.Repeat($"<<{Widget}>>", count)]);
        foreach (string kids in new[] { "8 0 R", places })
        {
            string message = "";
            var doc = Of(count, kids);
            Costs(20 * MB, "refusing the places", () => message = Assert.Throws<PdfFormatException>(() => doc.Form).Message);
            Assert.StartsWith("The form cannot be read: its fields name places on the pages (/Kids) that are named already more than 100,000 times, and 10 times for each field.", message);
        }
        // Two hundred fields with 400 places each are within the bound, and the places show what the last field gives them.
        var few = Of(200, "8 0 R");
        Costs(80 * MB, "flattening 200 fields that share 400 places", () => few.Form!.Flatten());
        var drawings = Drawings(few);
        True(drawings.Length == count && drawings.All(drawing => drawing.Contains("(v199) Tj")), "every place shows the value of the last field");
    }

    /// <summary>Entries of one name that share a list of widgets are flattened by going through it once, as they are set.</summary>
    [Fact]
    public static void AListOfWidgetsThatEntriesOfOneNameShareIsFlattenedOnce()
    {
        const int count = 1000;
        var doc = Form(Refs(9, count), Refs(9 + count, count), [$"[{Refs(9 + count, count)}]", .. Enumerable.Repeat("<</T (same) /FT /Tx /V (Ada) /Kids 8 0 R>>", count), .. Enumerable.Repeat($"<<{Widget}>>", count)]);
        Costs(100 * MB, "flattening 1,000 entries that share 1,000 widgets", () => doc.Form!.Flatten());
        Equal(count, Drawings(doc).Count(drawing => drawing.Contains("(Ada) Tj")), "drawings:");
    }

    /// <summary>A place of two fields whose value is cut off: what does not show is not content of a tag, whichever of the fields drew it.</summary>
    [Fact]
    public static void AValueThatIsCutOffAtAPlaceOfTwoFieldsIsNotReadInItsTag()
    {
        foreach (var (first, last) in new[] { ("Ada", new string('m', 60)), (new string('m', 60), new string('m', 60)) })
        {
            var doc = PdfDocument.Open(RawPdf.Build("/Root 1 0 R",
                "<</Type /Catalog /Pages 2 0 R /MarkInfo <</Marked true>> /StructTreeRoot 9 0 R /AcroForm <</Fields [6 0 R 7 0 R] /DA (/Helv 10 Tf 0 g) /DR <</Font <</Helv 5 0 R>>>>>>>>",
                "<</Type /Pages /Kids [3 0 R] /Count 1>>", "<</Type /Page /Parent 2 0 R /MediaBox [0 0 600 800] /Annots [8 0 R]>>", "[8 0 R]",
                "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding>>",
                $"<</T (a) /FT /Tx /V ({first}) /Kids 4 0 R>>", $"<</T (b) /FT /Tx /V ({last}) /Kids 4 0 R>>", $"<<{Widget}>>",
                "<</Type /StructTreeRoot /K [10 0 R]>>", "<</S /P /P 9 0 R /Pg 3 0 R /K <</Type /OBJR /Obj 8 0 R>>>>"));
            doc.Form!.Flatten();
            Equal(1, doc.Warnings.Count(warning => warning.Kind == PdfWarningKind.FieldValueCut), "warnings of a value that is cut:");
            string content = doc.Pages[0].Dictionary.Get("Contents") is PdfArray parts
                ? string.Concat(parts.Items.Select(part => Encoding.Latin1.GetString(((PdfStream)part.Resolve()).Decode()))) : Encoding.Latin1.GetString(((PdfStream)doc.Pages[0].Dictionary.Get("Contents")!).Decode());
            True(content.Contains("/Artifact BMC") && !content.Contains("MCID"), "the drawing is decoration: " + content);
        }
    }

    /// <summary>A list of numbers that is no colour is not written out for each field that has it.</summary>
    [Fact]
    public static void AColourOfTensOfThousandsOfNumbersIsNoColour()
    {
        var doc = Many(400, "/FT /Tx /MK <</BG 8 0 R /BC 8 0 R>>", $"[{string.Join(' ', Enumerable.Repeat("1", 20_000))}]");
        Costs(40 * MB, "setting 400 fields", () => { foreach (var field in doc.Form!.Fields) field.SetValue("Ada"); });
        True(doc.Warnings.Count == 0, "each is drawn");
        // One of three numbers is one.
        var red = Many(1, "/FT /Tx /MK <</BG 8 0 R>>", "[1 0 0]");
        red.Form!["f0"].SetValue("Ada");
        red.Form.Flatten();
        Assert.StartsWith("1 0 0 rg 0 0 100 20 re f ", Drawings(red).Single());
    }

    /// <summary>Fields that share their options, their values or the positions of the chosen ones: each list is read once.</summary>
    [Fact]
    public static void ListsThatChoiceFieldsShareAreReadOnceByFlatten()
    {
        const int count = 1000, long_ = 5000;
        string numbered = $"[{string.Concat(Enumerable.Range(0, long_).Select(i => $"(o{i})"))}]", same = $"[{string.Concat(Enumerable.Repeat("(o1)", long_))}]", all = $"[{string.Join(' ', Enumerable.Range(0, long_))}]";
        (string Each, string[] Shared, bool Drawn)[] forms =
        [
            ("/FT /Ch /Ff 131072 /V (o1) /Opt 8 0 R", [numbered], true),
            ("/FT /Ch /V (o1) /Opt 8 0 R", [numbered], true),
            ("/FT /Ch /V 8 0 R /Opt [(o1)]", [same], true),
            ("/FT /Ch /V 8 0 R /Opt [] /I [0]", [numbered], false),
            ("/FT /Ch /V (o1) /Opt 8 0 R /I 9 0 R", [same, all], false),
            ("/FT /Ch /V (o1) /Opt 8 0 R /I [9999]", [same], false),
        ];
        foreach (var (each, shared, drawn) in forms)
        {
            var doc = Many(count, each, shared);
            Costs(60 * MB, $"flattening 1,000 fields with '{each}'", () =>
            {
                if (drawn) doc.Form!.Flatten(); else Assert.Contains("'f0': its chosen options do not all show in the list at once", Assert.Throws<PdfNotSupportedException>(doc.Form!.Flatten).Message);
            });
            if (drawn) Equal(count, Drawings(doc).Count(drawing => drawing.Contains("(o1) Tj")), "drawings that show the value:");
        }
    }

    /// <summary>
    /// Positions of chosen options that .NET keeps in one bucket of a table of 36,353: a list of them that fields share took
    /// 0.7 s for each field. They are read once, and never kept in such a table.
    /// </summary>
    [Fact]
    public static void PositionsThatFallTogetherInATableCostNoMoreThanOthers()
    {
        string together = $"[{string.Join(' ', Enumerable.Range(0, 34_000).Select(k => 10 + k * 36_353L))}]";
        var doc = Many(100, "/FT /Ch /V (o1) /Opt [(o0) (o1)] /I 8 0 R", together);
        var cost = ThreadCpu.Cost(() => doc.Form!.Flatten());
        InTime(cost.Seconds < 2, $"flattening them took {cost.Seconds:0.00} s");
        Equal(100, Drawings(doc).Count(drawing => drawing.Contains("(o1) Tj")), "drawings that show the value:");

        // Positions of its own in each field, and one long text that all of them choose: it is compared once.
        doc = Many(5000, "/FT /Ch /V 8 0 R /Opt 9 0 R /I [0]", $"({new string('a', 400_000)})", "[8 0 R]");
        cost = ThreadCpu.Cost(() => Assert.Throws<PdfNotSupportedException>(doc.Form!.Flatten));
        InTime(cost.Seconds < 6, $"refusing them took {cost.Seconds:0.00} s");
    }

    /// <summary>The positions of a list count when they agree with its value in full, and else its value does.</summary>
    [Theory]
    [InlineData("[(a) (b)]", "[0 2]", "0 2")]        // agrees: the first of two options with the value a
    [InlineData("[(a) (b)]", "[2 0 2]", "0 2")]
    [InlineData("[(a) (b)]", "[0 1]", "0 1 2")]      // b is missing
    [InlineData("[(a) (b)]", "[0 2 3]", "0 1 2")]    // c is no value
    [InlineData("(a)", "[1]", "1")]
    [InlineData("(a)", "[9]", "0 1")]
    [InlineData("(a)", "[-1 0]", "0 1")]
    [InlineData("(a)", "[/x]", "0 1")]
    [InlineData("(a)", "[]", "0 1")]
    public static void PositionsCountWhenTheyAgreeWithTheValue(string value, string positions, string chosen)
    {
        var doc = Form("8 0 R", "8 0 R", [$"<</T (f) /Type /Annot /Subtype /Widget /F 4 /Rect [0 0 100 200] /FT /Ch /Ff 2097152 /V {value} /I {positions} /Opt [[(a) (r0)] [(a) (r1)] [(b) (r2)] [(c) (r3)]]>>"]);
        doc.Form!.Flatten();
        // A chosen row has a bar behind it, one row of the list high.
        var bars = Regex.Matches(Drawings(doc).Single(), @"rg 1 ([\d.]+) [\d.]+ ([\d.]+) re f").Select(bar => (Bottom: Number(bar, 1), Height: Number(bar, 2))).ToList();
        Equal(chosen, string.Join(' ', bars.Select(bar => Math.Round((200 - bar.Bottom) / bar.Height) - 1)));
        static double Number(Match bar, int at) => double.Parse(bar.Groups[at].Value, CultureInfo.InvariantCulture);
    }

    /// <summary>Setting fields one by one that share a long list of options, and entries of one name that do.</summary>
    [Fact]
    public static void OptionsThatManyFieldsShareAreNotReadAnewWithoutEnd()
    {
        string options = $"[{string.Concat(Enumerable.Range(0, 1000).Select(i => $"[(o{i}) ({new string('d', 1000)}{i})]"))}]";
        var doc = Many(1000, "/FT /Ch /Ff 131072 /Opt 8 0 R", options);
        // 2.2 MB each time without a bound.
        Costs(900 * MB, "setting 1,000 fields", () => { foreach (var field in doc.Form!.Fields) field.SetValue("o7"); });
        True(doc.Form!.Fields.All(field => field.Value == "o7"), "every field has its value");
        var read = Many(1000, "/FT /Ch /Ff 131072 /Opt 8 0 R", options);
        Costs(900 * MB, "reading the options of 1,000 fields", () => { foreach (var field in read.Form!.Fields) Equal(1000, field.Options.Count); });
        Assert.DoesNotContain(doc.Warnings, warning => warning.Kind == PdfWarningKind.FieldValueNotAllowed);
        doc.Form["f3"].SetValue("none");
        Equal(1, doc.Warnings.Count(warning => warning.Kind == PdfWarningKind.FieldValueNotAllowed), "warnings of a value that is no option:");

        // What a program changes in the list counts at once, also when it is no longer read anew: the text of an option, its
        // value, an option, and what a reference leads to.
        var list = (PdfArray)doc.Form.Fields[0].Dictionary.Get("Opt")!;
        string Drawn(int field) => Encoding.Latin1.GetString(((PdfStream)doc.Form!.Fields[field].Dictionary.GetDict("AP")!.Get("N")!).Decode());
        ((PdfArray)list.Items[1]).Items[1] = PdfString.FromText("Changed");
        doc.Form["f4"].SetValue("o1");
        Assert.Contains("(Changed) Tj", Drawn(4));
        ((PdfArray)list.Items[2]).Items[0] = PdfString.FromText("w2");
        True(doc.Form["f5"].Options.Contains("w2") && !doc.Form["f5"].Options.Contains("o2"), "the options have the new value");
        var led = new PdfRef(PdfString.FromText("led"));
        list.Items[3] = led;
        True(doc.Form["f5"].Options.Contains("led"), "the options have the new option");
        led.Value = PdfString.FromText("elsewhere");
        True(doc.Form["f5"].Options.Contains("elsewhere"), "the options have what the reference leads to now");
        ((PdfArray)list.Items[4]).Items.RemoveAt(1);
        doc.Form["f6"].SetValue("o4");
        Assert.Contains("(o4) Tj", Drawn(6));

        // So does it in a list that was read only once.
        var one = Many(1, "/FT /Ch /Ff 131072 /Opt 8 0 R", options).Form!["f0"];
        one.SetValue("o7");
        ((PdfArray)one.Dictionary.Get("Opt")!).Items[7] = new PdfArray([PdfString.FromText("o7"), PdfString.FromText("Seven")]);
        one.SetValue("o7");
        Assert.Contains("(Seven) Tj", Encoding.Latin1.GetString(((PdfStream)one.Dictionary.GetDict("AP")!.Get("N")!).Decode()));
    }

    /// <summary>A long text at thousands of places: it is drawn at so many, and then no more. A text of a usual length is drawn at each.</summary>
    [Fact]
    public static void ALongValueIsNotDrawnAtPlacesWithoutEnd()
    {
        const int count = 1200;
        const string Why = "its text is long and shown in so many places that they come to more than 20,000,000 characters, and 100 for each field";
        PdfDocument Places(string value) => Form("8 0 R", Refs(9, count), [$"<</T (f) /FT /Tx /V ({value}) /Kids [{Refs(9, count)}]>>", .. Enumerable.Repeat($"<<{Widget}>>", count)]);
        string text = new('a', 100_000);

        var doc = Places(text);
        string message = "";
        Costs(600 * MB, "refusing it at 1,200 places", () => message = Assert.Throws<PdfNotSupportedException>(doc.Form!.Flatten).Message);
        Assert.Contains($"'f': {Why}. ", message);
        Costs(600 * MB, "setting it at 1,200 places", () => doc.Form!["f"].SetValue(text));
        Assert.Contains(Why, doc.Warnings.Single(warning => warning.Kind == PdfWarningKind.FieldNotDrawn).Message);

        // Many fields can have it from one object, and as the text of an option.
        var shared = Many(count, "/FT /Tx /V 8 0 R", $"({text})");
        Costs(600 * MB, "refusing it in 1,200 fields", () => message = Assert.Throws<PdfNotSupportedException>(shared.Form!.Flatten).Message);
        Assert.Contains(Why, message);
        var option = Many(count, "/FT /Ch /Ff 131072 /Opt 8 0 R", $"[[(a) ({text})]]");
        Costs(900 * MB, "choosing it in 1,200 fields", () => { foreach (var field in option.Form!.Fields) field.SetValue("a"); });
        Assert.Contains(option.Warnings, warning => warning.Kind == PdfWarningKind.FieldNotDrawn && warning.Message.Contains(Why));

        // Fields that are nothing but a name, which cost a packed file next to nothing, do not buy much more of it.
        var empty = Form("8 0 R" + $" {Refs(9 + count, 20_000)}", Refs(9, count),
            [$"<</T (f) /FT /Tx /V ({new string('a', 20_000)}) /Kids [{Refs(9, count)}]>>", .. Enumerable.Repeat($"<<{Widget}>>", count), .. Enumerable.Repeat("<</T (a)>>", 20_000)]);
        Assert.Contains(Why, Assert.Throws<PdfNotSupportedException>(empty.Form!.Flatten).Message);

        // Every field with a text of its own of 3,000 characters, and 1,200 places with one of 3,000 are drawn.
        var own = Form(Refs(8, count), Refs(8, count), Enumerable.Range(0, count).Select(i => $"<</T (f{i}) {Widget} /FT /Tx /Ff 4096 /V ({new string('b', 3000)})>>"));
        own.Form!.Flatten();
        Equal(count, Drawings(own).Length, "drawings:");
        var usual = Places(new string('c', 3000));
        usual.Form!["f"].SetValue(new string('d', 3000));
        usual.Form.Flatten();
        Equal(count, Drawings(usual).Length, "drawings:");
        Assert.DoesNotContain(usual.Warnings, warning => warning.Kind == PdfWarningKind.FieldNotDrawn);
    }

    /// <summary>Pages that share one list of annotations: every page shows every field of it, up to a million times.</summary>
    [Fact]
    public static void PagesThatListTheSameFieldsOverAndOverAreRefused()
    {
        const int count = 1100;
        byte[] file = RawPdf.Build("/Root 1 0 R",
        [
            "<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields 3 0 R>>>>", $"<</Type /Pages /Kids [{Refs(5, count)}] /Count {count}>>", $"[{Refs(5 + count, count)}]", RawPdf.Stream("/Type /XObject /Subtype /Form /BBox [0 0 9 9]", "0 0 5 5 re f"u8.ToArray()),
            .. Enumerable.Repeat("<</Type /Page /Parent 2 0 R /MediaBox [0 0 99 99] /Annots 3 0 R>>", count), .. Enumerable.Range(0, count).Select(i => $"<</T (f{i}) {Widget} /FT /Tx /AP <</N 4 0 R>>>>"),
        ]);
        var doc = PdfDocument.Open(file);
        string message = "";
        Costs(50 * MB, "refusing the lists", () => message = Assert.Throws<PdfNotSupportedException>(doc.Form!.Flatten).Message);
        Assert.StartsWith("The form cannot be flattened, because the pages list fields and annotations that other pages list already more than 1,000,000 times.", message);
        Equal(count, doc.Form!.Fields.Count, "fields after the refusal:");
    }

    /// <summary>Check boxes that share the drawings of thousands of states, or one with a name without end.</summary>
    [Fact]
    public static void StatesThatManyBoxesShareAreLookedUp()
    {
        const int count = 500;
        const string Drawing = "<</Type /XObject /Subtype /Form /BBox [0 0 9 9] /Length 0>>\nstream\n\nendstream";
        var doc = Many(count, "/FT /Btn /AP <</N 8 0 R>>", $"<<{string.Concat(Enumerable.Range(0, 10_000).Select(i => $"/s{i} 9 0 R "))}>>", Drawing);
        Costs(20 * MB, "checking 500 boxes", () => { foreach (var field in doc.Form!.Fields) field.SetChecked(true); });
        True(doc.Form!.Fields.All(field => field.Value == "s0" && field.Dictionary.GetName("AS") == "s0"), "each has the first state");
        doc.Form["f1"].SetValue("s9999");
        Equal("s9999", doc.Form["f1"].Value);
        Assert.Contains("Available: s0, s1, s2, s3, s4, s5, s6, s7, s8, s9, and 9990 more.", Assert.Throws<ArgumentException>(() => doc.Form["f1"].SetValue("no")).Message);

        // The name of a state is written with every box that has it.
        var endless = Many(count, "/FT /Btn /AP <</N 8 0 R>>", $"<</{new string('s', 100_000)} 9 0 R>>", Drawing);
        Costs(40 * MB, "checking and saving 500 boxes with a name without end", () =>
        {
            foreach (var field in endless.Form!.Fields) field.SetChecked(true);
            endless.ToArray();
        });
        Equal(0, endless.Form!.Fields[0].States.Count, "states:");
    }

    /// <summary>What a tag says of a field goes into the tag of its drawing. A text or a type without end that all share is not written for each.</summary>
    [Fact]
    public static void TheTextsAndTypesOfTagsAreNotWrittenForEachField()
    {
        const int count = 400;
        const string Drawing = "<</Type /XObject /Subtype /Form /BBox [0 0 9 9] /Length 0>>\nstream\n\nendstream";
        foreach (var (tip, type) in new[] { (new string('t', 100_000), "Form"), ("tip", new string('S', 100_000)) })
        {
            var doc = PdfDocument.Open(RawPdf.Build("/Root 1 0 R",
            [
                "<</Type /Catalog /Pages 2 0 R /MarkInfo <</Marked true>> /StructTreeRoot 4 0 R /AcroForm <</Fields 8 0 R>>>>", "<</Type /Pages /Kids [3 0 R] /Count 1>>", "<</Type /Page /Parent 2 0 R /MediaBox [0 0 600 800] /Annots 8 0 R>>",
                $"<</Type /StructTreeRoot /K [{Refs(9 + count, count)}]>>", $"({tip})", $"/{type}", Drawing, $"[{Refs(9, count)}]",
                .. Enumerable.Range(0, count).Select(i => $"<</T (f{i}) {Widget} /FT /Btn /TU 5 0 R /AP <</N 7 0 R>>>>"),
                .. Enumerable.Range(0, count).Select(i => $"<</S 6 0 R /P 4 0 R /Pg 3 0 R /K <</Type /OBJR /Obj {9 + i} 0 R>>>>"),
            ]));
            byte[] saved = [];
            Costs(60 * MB, "flattening and saving 400 tagged fields", () =>
            {
                doc.Form!.Flatten();
                saved = doc.ToArray();
            });
            if (type != "Form") continue;
            var tag = (PdfDictionary)PdfDocument.Open(saved).Catalog.GetDict("StructTreeRoot")!.GetArray("K")![count - 1];
            True(tag.GetText("Alt") == tip && tag.GetDict("A")!.GetText("Desc") == tip, "the tag says what the field is for");
        }
    }

    /// <summary>
    /// A list that names one text over and over. It is made into text once, and is neither compared, joined nor
    /// drawn once for each entry of the list. The options of a field, for each of the ways to name them, and the values of a list.
    /// </summary>
    [Fact]
    public static void AListThatNamesOneTextOverAndOverReadsItOnce()
    {
        const int count = 20_000;
        string text = new('a', count), names = Refs(8, 1);
        string Repeated(string one) => $"[{string.Join(' ', Enumerable.Repeat(one, count))}]";
        foreach (string option in new[] { names, $"[{names}]", $"[{names} {names}]", $"[(b) {names}]" })
            foreach (int flags in new[] { 1 << 17, 0 })
            {
                bool same = !option.StartsWith("[(b)", StringComparison.Ordinal);
                var doc = Many(1, $"/FT /Ch /Ff {flags} /V {(same ? "8 0 R" : "(b)")} /Opt 9 0 R", $"({text})", Repeated(option));
                string what = $"a list of 20,000 options {option}";
                Costs(40 * MB, "flattening " + what, () => Record.Exception(doc.Form!.Flatten));
                doc = Many(1, $"/FT /Ch /Ff {flags} /Opt 9 0 R", $"({text})", Repeated(option));
                var field = doc.Form!["f0"];
                Costs(20 * MB, "reading " + what, () => Equal(same ? text : "b", field.Options.Single()));
                Costs(40 * MB, "setting " + what, () => field.SetValue(same ? text : "b"));
                Assert.DoesNotContain(doc.Warnings, warning => warning.Kind == PdfWarningKind.FieldValueNotAllowed);
            }

        foreach (string more in new[] { "/Opt [(a) (b)]", "", "/Opt 9 0 R /I [0 1 2]" })
        {
            var doc = Many(1, $"/FT /Ch /Ff 2097152 /V 9 0 R {more}", $"({text})", Repeated(names));
            Costs(40 * MB, $"flattening 20,000 values {more}", () => Record.Exception(doc.Form!.Flatten));
        }

        // A list high enough for all of them would draw the text in each row.
        var high = Form("10 0 R", "10 0 R", [$"({text})", Repeated(names), "<</T (f) /Type /Annot /Subtype /Widget /F 4 /Rect [0 0 100 300000] /FT /Ch /V (a) /Opt 9 0 R>>"]);
        string message = "";
        Costs(40 * MB, "refusing the high list", () => message = Assert.Throws<PdfNotSupportedException>(high.Form!.Flatten).Message);
        Assert.Contains("'f': it shows more than 10,000 options at once. ", message);
        high = Form("10 0 R", "10 0 R", [$"({text})", Repeated(names), "<</T (f) /Type /Annot /Subtype /Widget /F 4 /Rect [0 0 100 1200] /FT /Ch /V (a) /Opt 9 0 R>>"]);
        Costs(40 * MB, "refusing the lower list", () => message = Assert.Throws<PdfNotSupportedException>(high.Form!.Flatten).Message);
        Assert.Contains("'f': its text is longer than 1,000,000 characters. ", message);
        high.Form!["f"].SetValue("a");
        Equal(1, high.Warnings.Count(warning => warning.Kind == PdfWarningKind.FieldNotDrawn), "warnings of a list that is not drawn:");
    }

    /// <summary>
    /// The resources of a form that are part of the form are in the file once for all drawings that name them, and not once in
    /// each. A drawing keeps all it had: the font, and what else the resources say.
    /// </summary>
    [Fact]
    public static void TheResourcesOfTheFormAreNotWrittenWithEachDrawing()
    {
        const int count = 1000;
        byte[] File() => RawPdf.Build("/Root 1 0 R",
        [
            $"<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields 4 0 R /DR <</ColorSpace <</DefaultRGB [/CalRGB <</WhitePoint [0.9505 1 1.089]>>]>> /Font <<{string.Concat(Enumerable.Range(0, count).Select(i => $"/F{i} {6 + count + i} 0 R "))}>>>>>>>>",
            "<</Type /Pages /Kids [3 0 R] /Count 1>>", "<</Type /Page /Parent 2 0 R /MediaBox [0 0 600 800] /Annots 4 0 R>>", $"[{Refs(6, count)}]", $"[{string.Join(' ', Enumerable.Repeat("500", 256))}]",
            .. Enumerable.Range(0, count).Select(i => $"<</T (f{i}) {Widget} /FT /Tx /V (b) /DA (/F{i} 9 Tf)>>"),
            .. Enumerable.Range(0, count).Select(i => $"<</Type /Font /Subtype /TrueType /BaseFont /Arial{i} /FirstChar 0 /LastChar 255 /Widths 5 0 R /Encoding /WinAnsiEncoding>>"),
        ]);
        foreach (bool set in new[] { true, false })
        {
            var doc = PdfDocument.Open(File());
            byte[] saved = [];
            // 25 MB and more for the resources alone, when each drawing has them.
            Costs(80 * MB, set ? "setting 1,000 fields" : "flattening 1,000 fields", () =>
            {
                if (set) foreach (var field in doc.Form!.Fields) field.SetValue("c"); else doc.Form!.Flatten();
                saved = doc.ToArray();
            });
            True(saved.Length < 1 * MB, $"{saved.Length} bytes were saved");
            var again = PdfDocument.Open(saved);
            var drawings = set ? again.Form!.Fields.Select(field => (PdfStream)field.Dictionary.GetDict("AP")!.Get("N")!).ToList()
                : again.Pages[0].Dictionary.GetDict("Resources")!.GetDict("XObject")!.Entries.Values.Select(drawing => (PdfStream)drawing.Resolve()).ToList();
            Equal(count, drawings.Count, "drawings:");
            foreach (var drawing in drawings)
            {
                string name = Regex.Match(Encoding.Latin1.GetString(drawing.Decode()), @"/F(\d+) 9 Tf").Groups[1].Value;
                var resources = drawing.Dictionary.GetDict("Resources")!;
                Equal("Arial" + name, resources.GetDict("Font")!.GetDict("F" + name)!.GetName("BaseFont"));
                True(resources.GetDict("ColorSpace")!.ContainsKey("DefaultRGB"), "the colours are those of the form");
            }
        }
        // Two forms that have other fonts under one name: each drawing of the merged file has its own.
        var (one, two) = (PdfDocument.Open(File()), PdfDocument.Open(Encoding.Latin1.GetBytes(Encoding.Latin1.GetString(File()).Replace("/BaseFont /Arial", "/BaseFont /Times"))));
        foreach (var form in new[] { one, two }) form.Form!["f7"].SetValue("c");
        var merged = PdfDocument.Open(PdfDocument.Merge(one, two).ToArray());
        foreach (var (field, font) in new[] { ("f7", "Arial7"), ("f7_2", "Times7") })
        {
            var drawing = (PdfStream)merged.Form![field].Dictionary.GetDict("AP")!.Get("N")!;
            string name = Regex.Match(Encoding.Latin1.GetString(drawing.Decode()), @"/(\S+) 9 Tf").Groups[1].Value;
            Equal(font, drawing.Dictionary.GetDict("Resources")!.GetDict("Font")!.GetDict(name)!.GetName("BaseFont"));
        }
    }

    /// <summary>Fields that name one long text, each through a list of its own: of values, or of options. The text is counted and not the lists.</summary>
    [Fact]
    public static void ALongTextIsCountedAlsoWhenEachFieldHasAListOfItsOwn()
    {
        const int count = 2000;
        string text = $"({new string('a', 40_000)})";
        foreach (string each in new[] { "/Ff 2097152 /V [8 0 R]", "/Ff 131072 /V [8 0 R]", "/Ff 2097152 /V [8 0 R (b)] /Rect [0 0 100 100]", "/Ff 131072 /V (b) /Opt [[(b) 8 0 R]]", "/V (b) /Opt [[(b) 8 0 R]]" })
        {
            var doc = Many(count, "/FT /Ch " + each, text);
            string message = "";
            Costs(700 * MB, "refusing " + each, () => message = Assert.Throws<PdfNotSupportedException>(doc.Form!.Flatten).Message);
            Assert.Contains("its text is long and shown in so many places", message);
        }
        // Each with a text of its own is drawn.
        var own = Many(1000, "/FT /Ch /Ff 131072 /V [(" + new string('b', 30_000) + ")]");
        own.Form!.Flatten();
        Equal(1000, Drawings(own).Length, "drawings:");
    }

    /// <summary>The states of buttons that share a long list of drawings are made once, and anew when the drawings change.</summary>
    [Fact]
    public static void TheStatesThatManyButtonsShareAreListedOnce()
    {
        const int count = 1000;
        const string Drawing = "<</Type /XObject /Subtype /Form /BBox [0 0 9 9] /Length 0>>\nstream\n\nendstream";
        var doc = Many(count, "/FT /Btn /Ff 32768 /AP <</N 8 0 R>>", $"<</Off 9 0 R {string.Concat(Enumerable.Range(0, 5000).Select(i => $"/s{i} 9 0 R "))}>>", Drawing);
        Costs(20 * MB, "reading the states of 1,000 fields", () => { foreach (var field in doc.Form!.Fields) Equal(5000, field.States.Count); });

        var before = doc.Form!["f1"].States;
        var drawings = doc.Form["f0"].Dictionary.GetDict("AP")!.GetDict("N")!;
        drawings.Entries.Remove("s1");
        drawings["new"] = drawings["s2"]!;
        True(doc.Form["f1"].States.Contains("new") && !doc.Form["f1"].States.Contains("s1") && doc.Form["f1"].States.Count == 5000, "the states are those of now");
        True(before.Contains("s1") && !before.Contains("new"), "a list that was given stays as it was");
        doc.Form["f2"].Dictionary["AP"] = new PdfDictionary { ["N"] = new PdfDictionary { ["other"] = drawings["s2"]! } };
        Equal("other", doc.Form["f2"].States.Single());
        Equal(5000, doc.Form["f3"].States.Count);

        // Groups whose buttons have short lists of their own before and after the one they share: the states are in the order of the buttons.
        string N(string list) => $"<</Subtype /Widget /Rect [0 0 9 9] /AP <</N {list}>>>>";
        doc = Many(count, $"/FT /Btn /Ff 32768 /Kids [{N("<</a 9 0 R /s1 9 0 R>>")} {N("8 0 R")} {N("<</a 9 0 R /s2 9 0 R /z 9 0 R>>")}]", $"<<{string.Concat(Enumerable.Range(0, 5000).Select(i => $"/s{i} 9 0 R "))}>>", Drawing);
        Costs(80 * MB, "reading the states of 1,000 groups", () => { foreach (var field in doc.Form!.Fields) Equal(5002, field.States.Count); });
        string all = string.Join(' ', doc.Form!["f1"].States);
        True(all.StartsWith("a s1 s0 s2 s3 ", StringComparison.Ordinal) && all.EndsWith(" s4999 z", StringComparison.Ordinal), "the order of the states");
        // A short list between two long ones.
        string Numbers(int from) => $"<<{string.Concat(Enumerable.Range(from, 150).Select(i => $"/s{i} 9 0 R "))}>>";
        doc = Many(2, $"/FT /Btn /Ff 32768 /Kids [{N("8 0 R")} {N("<</a 9 0 R>>")} {N("10 0 R")}]", Numbers(0), Drawing, Numbers(100));
        Equal(string.Join(' ', Enumerable.Range(0, 150).Select(i => "s" + i)) + " a " + string.Join(' ', Enumerable.Range(150, 100).Select(i => "s" + i)), string.Join(' ', doc.Form!["f1"].States));
    }

    /// <summary>A long value that many fields share is made into text once when each of them is set to another, and stays as it is where it is set anew.</summary>
    [Fact]
    public static void ALongValueThatFieldsShareIsReadOnceWhenEachIsSet()
    {
        const int count = 1000;
        string text = new('a', 100_000);
        // As one byte for each character, and in UTF-16, of which the number of bytes does not say how long the text is.
        foreach (string old in new[] { $"({text})", $"<FEFF{string.Concat(Enumerable.Repeat("0061", text.Length))}>" })
        {
            var doc = Many(count, "/FT /Tx /V 8 0 R", old);
            // 400 MB when the text is made for each field.
            Costs(60 * MB, "setting 1,000 fields", () => { foreach (var field in doc.Form!.Fields) field.SetValue("Ada"); });
            True(doc.Form!.Fields.All(field => field.Value == "Ada"), "every field has its value");
        }

        // The same text: the bytes of the file stay, here in hexadecimal and in UTF-16.
        var same = Many(2, "/FT /Tx /V 8 0 R", $"<FEFF{string.Concat(Enumerable.Repeat("0061", 2000))}>");
        var held = same.Form!["f0"].Dictionary.Get("V");
        same.Form["f0"].SetValue(new string('a', 2000));
        True(ReferenceEquals(held, same.Form["f0"].Dictionary.Get("V")), "the value is the string of the file");
        // One that a program changed in place after it was read is set to what it said before.
        Equal(2000, same.Form["f1"].Value!.Length);
        ((PdfString)held!).Bytes[3] = (byte)'b';
        same.Form["f1"].SetValue(new string('a', 2000));
        Equal(new string('a', 2000), same.Form["f1"].Value);
    }

    /// <summary>A file of pages with one field each. Their resources stand in the group above them, and are no object of their own.</summary>
    private static PdfDocument UnderOneGroup(int count, string resources) => PdfDocument.Open(RawPdf.Build("/Root 1 0 R",
    [
        $"<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [{Refs(4 + count, count)}]>>>>",
        $"<</Type /Pages /Kids [{Refs(4, count)}] /Count {count} /MediaBox [0 0 600 800] /Resources <<{resources}>>>>", "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica>>",
        .. Enumerable.Range(0, count).Select(i => $"<</Type /Page /Parent 2 0 R /Annots [{4 + count + i} 0 R]>>"),
        .. Enumerable.Range(0, count).Select(i => $"<</Type /Annot /Subtype /Widget /Rect [10 10 90 30] /FT /Tx /T (f{i}) /AP <</N {4 + 2 * count + i} 0 R>>>>"),
        .. Enumerable.Range(0, count).Select(i => RawPdf.Stream($"/Type /XObject /Subtype /Form /BBox [0 0 80 20] /Mark (drawing{i}.)", "0 0 9 9 re f"u8.ToArray())),
    ]));

    /// <summary>
    /// What is drawn on pages that have their resources from the group above them is named in one object that they share: written with each page,
    /// the names were the square of the pages, and 10,000 pages of 281 KB were saved as 404 MB.
    /// </summary>
    [Fact]
    public static void ResourcesFromAGroupOfPagesAreWrittenOnceWhenPagesAreDrawnOn()
    {
        const int count = 2000;
        void Small(string what, Action<PdfDocument> change)
        {
            var doc = UnderOneGroup(count, "/Font <</F1 3 0 R>>");
            change(doc);
            // 16 MB when each page has them.
            int size = doc.ToArray().Length;
            True(size < 2 * MB, $"{what}: {size} bytes");
        }
        Small("flattened", doc => doc.Form!.Flatten());
        Small("drawn on", doc =>
        {
            for (int i = 0; i < count; i++)
            {
                var other = new PdfDocument();
                other.AddPage(new PageSize(50, 50 + i));
                using var g = doc.Pages[i].CreateGraphics();
                g.DrawPage(other.Pages[0], 0, 0, 20, 20);
            }
        });
        // Long ones are written once also where nothing is drawn. Some 5 MB when each page has them.
        int length = UnderOneGroup(500, $"/Font <<{string.Concat(Enumerable.Range(0, 5000).Select(i => $"/F{i} 3 0 R "))}>>").ToArray().Length;
        True(length < MB, $"saved as it is: {length} bytes");
    }

    /// <summary>A page that a program gave other resources keeps them, a name that is taken is not given again, and nothing of a page that is removed or not imported stays.</summary>
    [Fact]
    public static void PagesThatShareResourcesFromAGroupStayApart()
    {
        static string Marks(PdfDocument doc)
        {
            doc.CompressObjects = false;
            string file = Encoding.Latin1.GetString(doc.ToArray());
            return string.Join(' ', Enumerable.Range(0, 4).Where(i => file.Contains($"drawing{i}.", StringComparison.Ordinal)));
        }
        static PdfDocument Flat()
        {
            var doc = UnderOneGroup(4, "/Font <</F1 3 0 R>> /XObject <</UbX1 3 0 R>>");
            doc.Pages[3].Dictionary["Resources"] = new PdfDictionary();
            doc.Form!.Flatten();
            return doc;
        }
        var flat = Flat();
        var shared = flat.Pages[0].Dictionary["Resources"];
        True(shared is PdfRef && ReferenceEquals(shared, flat.Pages[1].Dictionary["Resources"]) && ReferenceEquals(shared, flat.Pages[2].Dictionary["Resources"]), "the pages name one object");
        var names = ((PdfDictionary)shared!.Resolve()).GetDict("XObject")!;
        Equal("UbX1 UbX2 UbX3 UbX4", string.Join(' ', names.Entries.Keys));
        True(names.Get("UbX1") is PdfDictionary, "the name of the file still leads to what it did");
        Equal("UbX1", string.Join(' ', flat.Pages[3].Dictionary.GetDict("Resources")!.GetDict("XObject")!.Entries.Keys));
        True(flat.Pages[3].Dictionary.GetDict("Resources")!.GetDict("Font") is null, "the page of its own has nothing of the group");
        Equal("0 1 2 3", Marks(flat));

        var less = Flat();
        less.RemovePage(1);
        Equal("0 2 3", Marks(less));
        less = PdfDocument.Open(Flat().ToArray());
        less.RemovePage(1);
        Equal("0 2 3", Marks(less));
        var one = new PdfDocument();
        one.ImportPages(Flat(), 2, 1);
        Equal("2", Marks(one));
        // Removed first.
        less = UnderOneGroup(4, "/Font <</F1 3 0 R>>");
        less.RemovePage(0);
        less.Form!.Flatten();
        Equal("1 2 3", Marks(less));
    }

    // ---- merging ----------------------------------------------------------------------------------------

    /// <summary>
    /// A form of 8,000 fonts, each under a name of its own and all with one list of 90,000 widths, is merged with one that has others under
    /// the names. The fonts are compared to a bound, and what is not compared counts as another font.
    /// </summary>
    [Fact]
    public static void FontsOfTwoFormsAreComparedToABound()
    {
        const int count = 8000;
        byte[] File(string font) => RawPdf.Build("/Root 1 0 R",
        [
            $"<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields 4 0 R /DR <</Font <<{string.Concat(Enumerable.Range(0, count).Select(i => $"/F{i} {6 + i} 0 R "))}>>>>>>>>",
            "<</Type /Pages /Kids [3 0 R] /Count 1>>", "<</Type /Page /Parent 2 0 R /MediaBox [0 0 600 800] /Annots 4 0 R>>", $"[{Refs(6 + count, count)}]", $"[{string.Join(' ', Enumerable.Repeat("500", 90_000))}]",
            .. Enumerable.Range(0, count).Select(i => $"<</Type /Font /Subtype /Type1 /BaseFont /{font}{i} /Widths 5 0 R>>"),
            .. Enumerable.Range(0, count).Select(i => $"<</T ({font}{i}) {Widget} /FT /Tx /DA (/F{i} 10 Tf 0 g)>>"),
        ]);
        var (one, two) = (PdfDocument.Open(File("A")), PdfDocument.Open(File("A")));
        var cost = ThreadCpu.Cost(() => PdfDocument.Merge(one, two));
        True(cost.Bytes < 1500 * MB, $"merging them took {cost.Bytes / MB} MB");
        // 2 s, and 15 s when every font is gone through to tell it from others.
        InTime(cost.Seconds < 8, $"merging them took {cost.Seconds:0.0} s");
    }
}
