using System.Text;
using NuxPdf;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// NUXPDF-158: the options of a drop-down or a list and the greatest length of a text field, and the warning of a value
/// that the form does not allow.
/// </summary>
public static class FieldOptionTests
{
    internal const string NotAllowed = nameof(PdfWarningKind.FieldValueNotAllowed);
    private const string List = "/FT /Ch", DropDown = "/FT /Ch /Ff 131072", Typed = "/FT /Ch /Ff 393216", Pairs = "/Opt [[(DE) (Germany)] [(AT) (Austria)]]";

    /// <summary>A form of the fields given, each its own widget and named "f" unless it says otherwise; objects from 20 on are the others.</summary>
    private static PdfDocument Form(string[] fields, params string[] others)
    {
        string numbers = string.Join(" ", fields.Select((_, i) => $"{5 + i} 0 R"));
        string[] own = [.. fields.Select((field, i) => $"<</Type /Annot /Subtype /Widget /F 4 /Rect [20 {20 + i * 30} 220 {40 + i * 30}] {(field.Contains("/T ") ? "" : "/T (f)")} {field}>>")];
        return PdfDocument.Open(RawPdf.Build("/Root 1 0 R", [
            "<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [" + numbers + "] /DR <</Font <</Helv 4 0 R>>>> /DA (/Helv 10 Tf 0 g)>>>>",
            "<</Type /Pages /Kids [3 0 R] /Count 1>>",
            $"<</Type /Page /Parent 2 0 R /MediaBox [0 0 600 600] /Resources <<>> /Annots [{numbers}]>>",
            "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding>>",
            .. own, .. Enumerable.Repeat("null", 15 - own.Length), .. others]));
    }

    private static PdfFormField Field(string field, params string[] others) => Form([field], others).Form!["f"];

    private static string Options(string field, params string[] others) => string.Join("|", Field(field, others).Options);

    private static string Kinds(PdfDocument doc) => string.Join(' ', doc.Warnings.Select(warning => warning.Kind));

    private static string Drawn(PdfFormField field) => Encoding.Latin1.GetString(((PdfStream)field.Dictionary.GetDict("AP")!.Get("N")!).Decode());

    [Fact]
    public static void TheOptionsAreTheStoredValuesInTheOrderOfTheFile()
    {
        Equal("red|green", Options(DropDown + " /Opt [(red) (green)]"), "texts:");
        Equal("DE|AT", Options(List + Pairs), "pairs:");
        Equal("one|DE|two", Options(List + " /Opt [(one) [(DE) (Germany)] [(two)]]"), "mixed, and an array of one:");
        Equal("Ł|ä", Options(List + " /Opt [<FEFF0141> <E4>]"), "in both encodings:");
        Equal("|a", Options(List + " /Opt [[() (Choose one)] (a)]"), "an empty value:");
        Equal("a|b", Options(List + " /Opt [(a) [(b) (first)] (a) [(b) (second)]]"), "each value once:");
    }

    [Fact]
    public static void TheOptionsAreInheritedAndReadThroughReferences()
    {
        Equal("a|b", Options("/Parent 20 0 R", "<</FT /Ch /Opt 21 0 R>>", "[22 0 R (b)]", "(a)"), "of the parent:");
    }

    [Fact]
    public static void DamagedEntriesAreLeftOutAndOtherFieldsHaveNoOptions()
    {
        Equal("a|b", Options(List + " /Opt [5 (a) null [] [(x) 7] [7 (x)] [null] <<>> 99 0 R /Name (b)]"));
        foreach (string none in new[] { List, List + " /Opt (a)", List + " /Opt []", List + " /Opt 99 0 R", List + " /Opt [5]", "/FT /Tx /Opt [(a)]", "/FT /Btn /Opt [(a)]", "/FT /Btn /Ff 32768 /Opt [(a)]", "/Opt [(a)]" })
            Equal(0, Field(none).Options.Count, none + ":");
        Equal(0, Field(List + " /Opt [(a)]").States.Count, "the states of a list:");
    }

    /// <summary>The list a program gets cannot be made into one that changes it, and is that of the file as it is now.</summary>
    [Fact]
    public static void TheListIsReadOnlyAndMadeAnew()
    {
        var field = Field(List + " /Opt [(a)]");
        var before = field.Options;
        True(before is not List<string> && ((ICollection<string>)before).IsReadOnly, "it is read-only");
        field.Dictionary.GetArray("Opt")!.Add(PdfString.FromText("b"));
        Equal("a", string.Join("|", before));
        Equal("a|b", string.Join("|", field.Options));
    }

    /// <summary>What the property is for: every option can be set, is the value then, and the page shows its text.</summary>
    [Fact]
    public static void EveryOptionCanBeSetAndShowsItsText()
    {
        foreach (string kind in new[] { List, DropDown, Typed })
        {
            var doc = Form([kind + " /Opt [[(DE) (Germany)] [(Germany) (Austria)] (Other) [<FEFF0141> (Poland)]]"]);
            var field = doc.Form!["f"];
            string[] shown = ["Germany", "Austria", "Other", "Poland"];
            for (int i = 0; i < field.Options.Count; i++)
            {
                field.SetValue(field.Options[i]);
                Equal(field.Options[i], field.Value);
                Assert.Contains($"({shown[i]}) Tj", Drawn(field));
                Equal("", Kinds(doc), "warnings:");
            }
            Equal(3, PdfDocument.Open(doc.ToArray()).Form!["f"] is var again ? again.Options.ToList().IndexOf(again.Value!) : -1, "the value of the saved file is an option:");
        }
    }

    /// <summary>NUXPDF-140: null for several is what programs look for, and the value of a list is its one value also in an array.</summary>
    [Fact]
    public static void TheValueOfAListWithSeveralChosenOptionsIsNull()
    {
        foreach (var (stored, value) in new[] { ("(a)", "a"), ("[(a)]", "a"), ("[20 0 R]", "b"), ("[(a) (b)]", null), ("[]", null), ("[5]", null), ("[/a]", null), ("null", null) })
            Equal(value, Field(List + " /Ff 2097152 /Opt [(a) (b)] /V " + stored, "(b)").Value, stored + ":");
        Equal(null, Field("/FT /Tx /V [(a)]").Value, "a text field:");
    }

    [Fact]
    public static void TheGreatestLengthIsAWholeNumberFromOne()
    {
        foreach (var (entry, length) in new (string, int?)[] { ("5", 5), ("1", 1), ("8.0", 8), ("2147483647", int.MaxValue), ("20 0 R", 12),
            ("0", null), ("-3", null), ("2.5", null), ("2147483648", null), ("99999999999999999999", null), ("(5)", null), ("/Five", null), ("null", null), ("[5]", null), ("99 0 R", null) })
            Equal(length, Field($"/FT /Tx /MaxLen {entry}", "12").MaxLength, $"/MaxLen {entry}:");
        Equal(null, Field("/FT /Tx").MaxLength, "none:");
        Equal(7, Field("/Parent 20 0 R", "<</FT /Tx /Parent 21 0 R>>", "<</MaxLen 7>>").MaxLength, "of a parent:");
        foreach (string other in new[] { List, "/FT /Btn", "/FT /Sig", "" }) Equal(null, Field(other + " /MaxLen 5").MaxLength, other + ":");
    }

    private static void Warns(bool warned, string field, string value)
    {
        foreach (bool strict in new[] { false, true })
        {
            var doc = PdfDocument.Open(Form([field]).ToArray(), new PdfOpenOptions { Strict = strict });
            doc.Form!["f"].SetValue(value);
            Equal(value, doc.Form["f"].Value, "the value is stored as it was given:");
            Equal(warned ? NotAllowed : "", Kinds(doc), $"'{value}' in {field}:");
        }
    }

    [Fact]
    public static void AValueThatIsNoneOfTheOptionsIsWarnedOf()
    {
        foreach (string kind in new[] { List, DropDown })
        {
            Warns(false, kind + Pairs, "DE");
            Warns(true, kind + Pairs, "Germany");      // the text, not the value
            Warns(true, kind + Pairs, "de");
            Warns(true, kind + Pairs, "DE ");
            Warns(false, kind + Pairs, "");
            // Nothing to go by: a script of the form may fill the list, and an option that cannot be read may be the value.
            foreach (string none in new[] { "", " /Opt []", " /Opt [5 null]", " /Opt [(AT) 5]", " /Opt [(AT) [(DE) 5]]" }) Warns(false, kind + none, "DE");
        }
        Warns(false, Typed + Pairs, "Anything");
        // The flag counts for a drop-down alone.
        Warns(true, "/FT /Ch /Ff 262144" + Pairs, "Anything");
    }

    [Fact]
    public static void ATextLongerThanTheFieldTakesIsWarnedOf()
    {
        const string five = "/FT /Tx /MaxLen 5";
        Warns(false, five, "12345");
        Warns(true, five, "123456");
        Warns(true, five, "12345 ");
        Warns(false, five, "");
        Warns(false, "/FT /Tx /MaxLen 0", "123456");
        Warns(false, "/FT /Tx /Ff 4096 /DA (/Helv 0 Tf 0 g) /MaxLen 5", "1\r\n34\n");    // a line end is one character
        Warns(true, "/FT /Tx /Ff 4096 /DA (/Helv 0 Tf 0 g) /MaxLen 5", "1\r\n34\n6");
        Warns(true, "/FT /Tx /Ff 8192 /MaxLen 5", "123456");        // a password too, whose length is not told
        // Five characters of two char each cannot be drawn, which is another warning, and are not too many.
        var doc = Form([five]);
        doc.Form!["f"].SetValue(string.Concat(Enumerable.Repeat("😀", 5)));
        Equal("FieldNotDrawn", Kinds(doc));
        // One with a box for each character is not drawn, and is told of both.
        doc = Form(["/FT /Tx /Ff 16777216 /MaxLen 5"]);
        doc.Form!["f"].SetValue("123456");
        Equal("FieldNotDrawn " + NotAllowed, Kinds(doc));
    }

    [Fact]
    public static void TheMessageNamesTheFieldAndNotTheValue()
    {
        var doc = Form(["/T (code) /FT /Tx /Ff 8192 /MaxLen 1234", "/T (land) " + List + Pairs]);
        doc.Form!["code"].SetValue(new string('q', 1235));
        doc.Form["land"].SetValue("Xanadu");
        Equal("The value of the field 'code' is longer than the field allows: 1234 characters at most (/MaxLen, PdfFormField.MaxLength). It is stored whole. A viewer, or a program that reads the form, may cut it or refuse it. Set a shorter value.", doc.Warnings[0].Message);
        Equal("The value of the field 'land' is none of its options, and the field takes no other. It is stored as it was given. A viewer may show nothing chosen, and a program that reads the form may refuse it. Set one of PdfFormField.Options: where an option shows a text that is not its value, that is the value and not the text.", doc.Warnings[1].Message);
        Equal(2, doc.Warnings.Count);
    }

    [Fact]
    public static void TheWarningGoesOnceTheValueIsAllowed()
    {
        string name = new('n', 70);
        var doc = Form([$"/T ({name}1) /FT /Tx /MaxLen 3", $"/T ({name}2) /FT /Tx /MaxLen 3", "/T (land) " + List + Pairs]);
        var form = doc.Form!;
        form["land"].SetValue("x");
        form["land"].SetValue("y");
        var before = doc.Warnings;
        Equal(1, before.Count, "once for the field:");
        form["land"].SetValue("AT");
        Equal("", Kinds(doc), "allowed:");
        Equal(1, before.Count, "a list that was read before stays:");
        form["land"].SetValue("x");
        form["land"].SetValue("");
        Equal("", Kinds(doc), "emptied:");
        // Two fields whose long names are cut to one message.
        form[name + "1"].SetValue("1234");
        form[name + "2"].SetValue("1234");
        Equal(NotAllowed, Kinds(doc), "both:");
        form[name + "1"].SetValue("123");
        Equal(NotAllowed, Kinds(doc), "one of them:");
        // The form is made anew when pages come in, and the warning goes all the same.
        doc.ImportPages(PdfDocument.Open(Asset("form.pdf")));
        doc.Form![name + "2"].SetValue("123");
        Equal("", Kinds(doc), "none:");
    }

    /// <summary>The value of another program is not looked at, and a value that was set keeps its warning when the form is flattened.</summary>
    [Fact]
    public static void OnlyAValueThatIsSetIsWarnedOf()
    {
        var doc = Form([DropDown + Pairs + " /V (Xanadu)", "/T (code) /FT /Tx /MaxLen 2 /V (12345)"]);
        True(doc.Form!["f"].Value == "Xanadu" && doc.Form["f"].Options.Count == 2 && doc.Form["code"].MaxLength == 2, "it is read");
        doc.Form["code"].SetValue("123");
        doc.Form.Flatten();
        Equal(NotAllowed, Kinds(doc));
        Assert.Contains("'code'", doc.Warnings[0].Message);
        Equal("", Kinds(PdfDocument.Open(doc.ToArray())), "opened again:");
    }

    [Fact]
    public static void AFieldThatIsThereTwiceTakesWhatBothTake()
    {
        var doc = Form([List + " /Opt [(a) (b) (c)]", List + " /Opt [(c) (b) (d)]", List, "/T (code) /FT /Tx /MaxLen 8", "/T (code) /FT /Tx /MaxLen 5", "/T (code) /FT /Tx"]);
        int faults = doc.Form is null ? 0 : doc.Warnings.Count;
        Equal("b|c", string.Join("|", doc.Form!["f"].Options));
        Equal(5, doc.Form["code"].MaxLength);
        doc.Form["f"].SetValue("b");
        doc.Form["code"].SetValue("12345");
        Equal(faults, doc.Warnings.Count, "warnings of values that all take:");
        doc.Form["f"].SetValue("a");
        doc.Form["code"].SetValue("123456");
        Equal(faults + 2, doc.Warnings.Count, "warnings of values that one does not take:");
    }

    /// <summary>
    /// 20,000 options are read at each call, and nothing is kept. Fields of one name that share a list read it once.
    /// </summary>
    [Fact]
    public static void ALongListIsReadInTimeAndOnceForFieldsThatShareIt()
    {
        string all = "[" + string.Concat(Enumerable.Range(0, 20_000).Select(i => $"[(v{i}) (Text {i})]")) + "]";
        var field = Field(DropDown + " /Opt 20 0 R", all);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 5; i++) Equal(20_000, field.Options.Count);
        InTime(clock.ElapsedMilliseconds < 3000, $"5 readings of 20,000 options took {clock.ElapsedMilliseconds} ms");
        clock.Restart();
        for (int i = 0; i < 5; i++) field.SetValue("v19999");
        InTime(clock.ElapsedMilliseconds < 3000, $"5 values set among 20,000 options took {clock.ElapsedMilliseconds} ms");

        // Fifteen fields of one name that share a list: it is read once.
        long one = Taken(field, 20_000), many = Taken(Form([.. Enumerable.Repeat(DropDown + " /Opt 20 0 R", 15)], all).Form!["f"], 20_000);
        True(many < one * 2, $"reading the options of 15 fields took {many:N0} bytes, and those of one {one:N0}");

        static long Taken(PdfFormField field, int options)
        {
            // Read once before, so that the objects of the file are there.
            Equal(options, field.Options.Count);
            long before = GC.GetAllocatedBytesForCurrentThread();
            Equal(options, field.Options.Count);
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }
    }

    /// <summary>
    /// An option whose text is a stream keeps its place in the list and has no value. It is not unpacked: 60 of 20 MB each
    /// took 8.3 GB, and a damaged one is no reason to refuse the file or to call it repaired.
    /// </summary>
    [Fact]
    public static void AnOptionThatIsAStreamIsLeftOutAndNotUnpacked()
    {
        byte[] zeros = Deflated(new byte[20 << 20]);
        foreach (string kind in new[] { List, DropDown })
        {
            var doc = Form([kind + " /Opt [(a) " + string.Concat(Enumerable.Repeat("20 0 R [20 0 R (x)] [(y) 20 0 R] ", 20)) + "(b)]"], RawPdf.Stream("/Filter /FlateDecode", zeros));
            var field = doc.Form!["f"];
            // Once before, for the fonts and whatever else is read on the way.
            field.SetValue("a");
            long before = GC.GetAllocatedBytesForCurrentThread();
            Equal("a|b", string.Join("|", field.Options));
            field.SetValue("b");
            field.SetValue("perhaps the one in the stream");
            long taken = GC.GetAllocatedBytesForCurrentThread() - before;
            True(taken < 1 << 20, $"{kind}: {taken:N0} bytes, where unpacking one takes over 20 million");
            Equal("", Kinds(doc), "it may be the value, so there is no warning:");
        }
        foreach (string filter in new[] { "/FlateDecode", "/DCTDecode" })
        {
            var file = Form([DropDown + " /Opt [(a) 20 0 R]"], RawPdf.Stream("/Filter " + filter, zeros[..50])).ToArray();
            var strict = PdfDocument.Open(file, new PdfOpenOptions { Strict = true });
            Equal("a", string.Join("|", strict.Form!["f"].Options));
            strict.Form["f"].SetValue("a");
            strict.Form["f"].SetValue("c");
            Equal("", Kinds(strict), filter + ":");
        }
    }

    internal static byte[] Deflated(byte[] data)
    {
        using var packed = new MemoryStream();
        using (var z = new System.IO.Compression.ZLibStream(packed, System.IO.Compression.CompressionLevel.SmallestSize, leaveOpen: true)) z.Write(data);
        return packed.ToArray();
    }
}
