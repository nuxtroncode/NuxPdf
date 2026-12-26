using System.Text;
using NuxPdf;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>What the states of check boxes and radio buttons are called: names that are not UTF-8 (NUXPDF-143), and texts beside the names (NUXPDF-140).</summary>
public static class ButtonStateNameTests
{
    /// <summary>A form with one radio group "f", or a field of another kind, whose buttons have the states given, as the file writes them.</summary>
    internal static PdfDocument Group(string[] states, string more = "", string kind = "/FT /Btn /Ff 32768") => PdfDocument.Open(RawPdf.Build("/Root 1 0 R", [
        "<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [4 0 R]>>>>",
        "<</Type /Pages /Kids [3 0 R] /Count 1>>",
        $"<</Type /Page /Parent 2 0 R /MediaBox [0 0 600 600] /Resources <<>> /Annots [{Kids(states)}]>>",
        $"<</T (f) {kind} /Kids [{Kids(states)}] {more}>>",
        RawPdf.Stream("/Type /XObject /Subtype /Form /BBox [0 0 10 10]", "0 0 10 10 re f"u8.ToArray()),
        .. states.Select((state, i) => $"<</Type /Annot /Subtype /Widget /F 4 /Parent 4 0 R /Rect [20 {20 + 20 * i} 30 {30 + 20 * i}] /AS /Off /AP <</N <<{state} 5 0 R /Off 5 0 R>>>>>>")]));

    private static string Kids(string[] states) => string.Join(' ', states.Select((_, i) => $"{6 + i} 0 R"));

    /// <summary>The buttons that are on, by their places from 0.</summary>
    internal static string On(PdfDocument doc) => string.Join(' ', doc.Pages[0].Dictionary.GetArray("Annots")!.Select((item, i) => ((PdfDictionary)item.Resolve()).GetName("AS") == "Off" ? -1 : i).Where(i => i >= 0));

    /// <summary>As the German form of the ticket has it, a New York one with curly quotes, and one in UTF-16.</summary>
    [Theory]
    [InlineData("/mich#20#28st#E4ndiger#20Wohnsitz#29", "mich (ständiger Wohnsitz)")]
    [InlineData("/#8DTaxis#20Only#8E", "“Taxis Only”")]
    [InlineData("/#FE#FF#01#41#01#05", "Łą")]
    public static void ANameThatIsNotUtf8IsReadAndSetAsText(string written, string text)
    {
        var doc = Group(["/other", written]);
        var field = doc.Form!["f"];
        Equal("other|" + text, string.Join("|", field.States), "the states:");
        // No half of a pair, which a text file does not take.
        new UTF8Encoding(false, throwOnInvalidBytes: true).GetBytes(string.Concat(field.States));
        field.SetValue(text);
        Equal(text, field.Value, "the value:");
        Equal("1", On(doc), "the button that is on:");
        byte[] saved = TestOutput.Record(doc.ToArray());
        var again = PdfDocument.Open(saved);
        Equal(text, again.Form!["f"].Value, "the value of the saved file:");
        Equal("1", On(again), "the button that is on in the saved file:");
        // The file keeps its bytes: another viewer looks for the drawing by them.
        Equal(Drawing(Group(["/other", written])), ((PdfName)again.Form["f"].Dictionary["V"]!).Value, "the name in the file:");
        Equal(Drawing(doc), Drawing(again), "the name of the drawing in the file:");
        field.SetValue("Off");
        field.SetValue(field.States[1]);
        Equal("1", On(doc), "set by what States gives:");

        static string Drawing(PdfDocument of) => of.Form!["f"].Dictionary.GetArray("Kids")![1] is PdfDictionary button ? button.GetDict("AP")!.GetDict("N")!.Entries.Keys.First() : "";
    }

    /// <summary>A program that has the characters which stand for the bytes, as States gave them before, goes on working.</summary>
    [Fact]
    public static void TheNameAsTheObjectModelHasItIsTakenToo()
    {
        var doc = Group(["/a#E4", "/b"]);
        doc.Form!["f"].SetValue("a\uDCE4");
        Equal("0", On(doc));
        Equal("aä", doc.Form["f"].Value);
    }

    [Fact]
    public static void NamesThatWouldReadTheSameStayApart()
    {
        var doc = Group(["/#C3#A4", "/#E4", "/#FE#FF#00O#00f#00f", "/#F6", "/#FE#FF#00#F6"]);
        var field = doc.Form!["f"];
        Equal("ä|\uDCE4|\uDCFE\uDCFF\0O\0f\0f|\uDCF6|\uDCFE\uDCFF\0\uDCF6", string.Join("|", field.States));
        for (int i = 0; i < 5; i++)
        {
            field.SetValue(field.States[i]);
            Equal($"{i}", On(doc), $"state {i}:");
            Equal(field.States[i], field.Value, $"the value of state {i}:");
        }
        Assert.Throws<ArgumentException>(() => field.SetValue("ö"));
        Equal("4", On(doc), "after a value that was refused:");
        field.SetValue("Off");
        Equal("", On(doc), "off:");
    }

    /// <summary>A value that is no state is not given the text of one: no button is on, and a program that compares the two would think so.</summary>
    [Theory]
    [InlineData("/#C3#A4", "/b")]
    [InlineData("/#FE#FF#00#E4", "/b")]
    [InlineData("/#C3#A4", "/#FE#FF#00#E4")]
    public static void AValueThatIsNoStateIsNotReadAsOne(string first, string second)
    {
        var field = Group([first, second], "/V /#E4").Form!["f"];
        Equal("\uDCE4", field.Value);
        Assert.False(field.States.Contains(field.Value!), "it is a state");
    }

    /// <summary>
    /// Short lists of states beside a long one that is shared: before it, after it and between two. Each field is read as if its
    /// list were its own, and thousands of them read the long list once.
    /// </summary>
    [Fact]
    public static void AListOfStatesThatFieldsShareIsReadOnceBesideTheirOwn()
    {
        const int count = 1000, states = 5000;
        string Many(int from, int to) => string.Join(' ', Enumerable.Range(from, to - from).Select(i => $"/n{i}#E4 5 0 R"));
        PdfDocument Fields(int count, params string[] lists) => PdfDocument.Open(RawPdf.Build("/Root 1 0 R", [
            $"<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [{string.Concat(Enumerable.Range(0, count).Select(i => $"<</T (f{i}) /FT /Btn /Ff 32768 /V /q#E4 /Kids [{string.Join(' ', lists.Select(list => $"<</Subtype /Widget /Rect [0 0 9 9] /AP <</N {list}>>>>"))}]>> "))}]>>>>",
            "<</Type /Pages /Kids [3 0 R] /Count 1>>", "<</Type /Page /Parent 2 0 R /MediaBox [0 0 600 600]>>", "null",
            RawPdf.Stream("/Type /XObject /Subtype /Form /BBox [0 0 10 10]", "0 0 10 10 re f"u8.ToArray()), $"<<{Many(0, states)}>>", $"<<{Many(states, states + 150)}>>"]));

        var doc = Fields(count, "6 0 R", "<</own#E4 5 0 R>>");
        HostileFormTests.Costs(20 * HostileFormTests.MB, "reading the values of 1,000 fields", () => { foreach (var field in doc.Form!.Fields) Equal("qä", field.Value); });
        HostileFormTests.Costs(200 * HostileFormTests.MB, "reading the states of 1,000 fields", () => { foreach (var field in doc.Form!.Fields) Equal(states + 1, field.States.Count); });

        // n1 reads as another state does in each of these, so that both keep their bytes; a state in both lists is one.
        foreach (var (lists, first, last) in new[] {
            (new[] { "6 0 R", "<</n1#C3#A4 5 0 R /z#E4 5 0 R /n2#E4 5 0 R>>" }, "n0ä n1\uDCE4 n2ä", "n4999ä n1ä zä"),
            (["<</n1#C3#A4 5 0 R /z#E4 5 0 R>>", "6 0 R"], "n1ä zä n0ä n1\uDCE4 n2ä", "n4998ä n4999ä"),
            (["<</n1#C3#A4 5 0 R /n0#E4 5 0 R>>", "6 0 R"], "n1ä n0ä n1\uDCE4 n2ä n3ä", "n4998ä n4999ä"),
            (["6 0 R", "<</n1#C3#A4 5 0 R /z#E4 5 0 R>>", "7 0 R"], "n0ä n1\uDCE4 n2ä", "n5148ä n5149ä") })
        {
            var field = Fields(1, lists).Form!["f0"];
            string all = string.Join(' ', field.States);
            True(all.StartsWith(first + " ", StringComparison.Ordinal) && all.EndsWith(" " + last, StringComparison.Ordinal), $"the states of {string.Join(' ', lists)}");
            Equal(field.States.Count, field.States.Distinct().Count(), "different states:");
            foreach (string state in new[] { "n1ä", "n1\uDCE4", "n4999ä" })
            {
                field.SetValue(state);
                Equal(state, field.Value, "set by what States gives:");
            }
        }
    }

    /// <summary>Fields of one name that share their buttons and the texts of them are looked at once.</summary>
    [Fact]
    public static void TextsThatFieldsOfOneNameShareAreLookedAtOnce()
    {
        const int count = 2000;
        string buttons = string.Concat(Enumerable.Range(0, count).Select(i => $"<</Subtype /Widget /Rect [0 0 9 9] /AS /Off /AP <</N <</{i} 5 0 R>>>>>> "));
        var doc = PdfDocument.Open(RawPdf.Build("/Root 1 0 R", [
            $"<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [{string.Concat(Enumerable.Repeat("<</T (f) /FT /Btn /Ff 32768 /Kids 4 0 R /Opt 6 0 R>> ", count))}]>>>>",
            "<</Type /Pages /Kids [3 0 R] /Count 1>>", "<</Type /Page /Parent 2 0 R /MediaBox [0 0 600 600]>>", $"[{buttons}]",
            RawPdf.Stream("/Type /XObject /Subtype /Form /BBox [0 0 10 10]", "0 0 10 10 re f"u8.ToArray()), $"[{string.Concat(Enumerable.Range(0, count).Select(i => $"(t{i}) "))}]"]));
        var field = doc.Form!["f"];
        HostileFormTests.Costs(50 * HostileFormTests.MB, "setting 2,000 fields by one text", () => field.SetValue("t1999"));
        Equal("1999", field.Value);
    }

    [Fact]
    public static void ACheckBoxAndAMessageHaveTheText()
    {
        var doc = Group(["/j#E4"], kind: "/FT /Btn");
        var field = doc.Form!["f"];
        field.SetChecked(true);
        True(field.IsChecked && field.Value == "jä", $"the value of the box is '{field.Value}'");
        Assert.Contains("Available: jä.", Assert.Throws<ArgumentException>(() => field.SetValue("no")).Message);
        // An emoji is a pair of halves, of which the second looks like a byte that was kept.
        Equal("🂠", string.Concat(Group(["/#F0#9F#82#A0"]).Form!["f"].States));
        // A value that no button has.
        Equal("ü", Group(["/a"], "/V /#FC").Form!["f"].Value);
    }

    /// <summary>A list of more than 100 states is known by itself: what its names say is, too.</summary>
    [Fact]
    public static void ALongListOfStatesIsReadTheSame()
    {
        string many = string.Join(' ', Enumerable.Range(0, 150).Select(i => $"/n{i}#E4 5 0 R"));
        var doc = Group([many + " /last"]);
        var field = doc.Form!["f"];
        Equal(151, field.States.Count);
        Equal("n149ä", field.States[149]);
        True(ReferenceEquals(field.States, field.States), "the list is made once");
        field.SetValue("n70ä");
        Equal("n70ä", field.Value);
    }

    /// <summary>Forms that number their buttons and have a text for each beside them (/Opt).</summary>
    [Fact]
    public static void AButtonIsSetByTheTextTheFormHasForIt()
    {
        var doc = Group(["/0", "/1", "/2"], "/Opt [(ja) <6EE4> (vielleicht)]");
        var field = doc.Form!["f"];
        Equal("0|1|2", string.Join("|", field.States), "the states stay what they were:");
        Equal(0, field.Options.Count, "options:");
        field.SetValue("nä");
        Equal("1", field.Value, "the value stays the name of the state:");
        Equal("1", On(doc));
        field.SetValue("2");
        Equal("2", On(doc), "by its number:");
        Assert.Contains("Available: 0 (ja), 1 (nä), 2 (vielleicht).", Assert.Throws<ArgumentException>(() => field.SetValue("nein")).Message);
        Equal("2", On(doc), "after a value that was refused:");
    }

    /// <summary>The Canadian forms call their first button 0 and give it the text 1: the name of a state goes before a text, as it always did.</summary>
    [Fact]
    public static void TheNameOfAStateGoesBeforeAText()
    {
        var doc = Group(["/0", "/1"], "/Opt [(1) (2)]");
        doc.Form!["f"].SetValue("1");
        Equal("1", On(doc));
        doc.Form["f"].SetValue("2");
        Equal("1", On(doc));
        // Buttons with one text that are switched on together have one state.
        doc = Group(["/0", "/0", "/2"], "/Opt [(a) (a) (b)]");
        doc.Form!["f"].SetValue("a");
        Equal("0 1", On(doc));
    }

    [Theory]
    [InlineData("/Opt [(a) (a)]", "a")]           // two buttons, which are not one
    [InlineData("/Opt [(a) (b) (c)]", "c")]       // no button
    [InlineData("/Opt [() (b)]", "")]
    [InlineData("/Opt [/a (b)]", "a")]
    [InlineData("/Opt (a)", "a")]
    [InlineData("", "a")]
    public static void ATextThatIsNotCertainlyThatOfOneStateIsRefused(string opt, string text)
    {
        var doc = Group(["/0", "/1"], opt);
        Assert.Throws<ArgumentException>(() => doc.Form!["f"].SetValue(text));
        Equal("", On(doc));
    }

    /// <summary>A button was taken out of the file, and the texts were not: by its place the second button would be "b", and by its number it is "c".</summary>
    [Fact]
    public static void ATextIsNotTakenWherePlaceAndNumberDisagree()
    {
        var doc = Group(["/0", "/2"], "/Opt [(a) (b) (c)]");
        Assert.Throws<ArgumentException>(() => doc.Form!["f"].SetValue("b"));
        doc.Form!["f"].SetValue("a");
        Equal("0", On(doc));
    }

    /// <summary>Of several fields of one name, the text has to be that of one state in all.</summary>
    [Fact]
    public static void FieldsOfOneNameHaveToAgreeOnTheText()
    {
        foreach (var (second, taken) in new[] { ("/Opt [(a) (b)]", true), ("/Opt [(b) (a)]", false), ("", false) })
        {
            string Button(int parent, int state) => $"<</Type /Annot /Subtype /Widget /F 4 /Parent {parent} 0 R /Rect [20 20 30 30] /AS /Off /AP <</N <</{state} 6 0 R>>>>>>";
            var doc = PdfDocument.Open(RawPdf.Build("/Root 1 0 R", [
                "<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [4 0 R 5 0 R]>>>>", "<</Type /Pages /Kids [3 0 R] /Count 1>>",
                "<</Type /Page /Parent 2 0 R /MediaBox [0 0 600 600] /Resources <<>> /Annots [7 0 R 8 0 R 9 0 R 10 0 R]>>",
                "<</T (f) /FT /Btn /Ff 32768 /Kids [7 0 R 8 0 R] /Opt [(a) (b)]>>", $"<</T (f) /FT /Btn /Ff 32768 /Kids [9 0 R 10 0 R] {second}>>",
                RawPdf.Stream("/Type /XObject /Subtype /Form /BBox [0 0 10 10]", "0 0 10 10 re f"u8.ToArray()),
                Button(4, 0), Button(4, 1), Button(5, 0), Button(5, 1)]));
            if (taken) doc.Form!["f"].SetValue("b"); else Assert.Throws<ArgumentException>(() => doc.Form!["f"].SetValue("b"));
            Equal(taken ? "1 3" : "", On(doc), second + ":");
        }
    }
}
