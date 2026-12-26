using System.Text;
using NuxPdf;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>What the states of check boxes and radio buttons are called: names that are not UTF-8 (NUXPDF-143).</summary>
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
}
