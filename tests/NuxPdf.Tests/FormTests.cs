using System.Text;
using NuxPdf;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

public static class FormTests
{
    /// <summary>What Fields gives shows the fields, and a program that casts it cannot take one out.</summary>
    [Fact]
    public static void TheListOfFieldsCannotBeChangedFromOutside()
    {
        var pdf = PdfDocument.Open(Asset("form.pdf"));
        var form = pdf.Form!;
        var fields = form.Fields;
        int count = fields.Count;
        True(count > 0 && fields is not List<PdfFormField> && ReferenceEquals(fields, form.Fields), "one list each time, and not the form's own");
        Assert.Throws<NotSupportedException>(((ICollection<PdfFormField>)fields).Clear);
        Assert.Throws<NotSupportedException>(() => ((IList<PdfFormField>)fields).RemoveAt(0));
        Equal(count, form.Fields.Count, "fields after that;");
        form.Flatten();
        Equal(0, fields.Count, "fields that the same list shows after Flatten;");
    }

    [Fact]
    public static void FormsCanBeReadAndFilled()
    {
        foreach (var name in new[] { "form.pdf", "form-objstm.pdf" }) // classic xref and compressed object streams
        {
            var doc = PdfDocument.Open(Asset(name));
            Equal(2, doc.Pages.Count);
            var form = doc.Form!;
            Equal(3, form.Fields.Count);
            Equal(PdfFieldType.Text, form["name"].Type);
            Equal(PdfFieldType.CheckBox, form["agree"].Type);
            Equal(PdfFieldType.RadioGroup, form["color"].Type);
            form["name"].SetValue("Ada Lovelace");
            form["agree"].SetChecked(true);
            form["color"].SetValue("blue");
            Throws<ArgumentException>(() => form["color"].SetValue("purple"));
            var back = RoundTrip(doc).Form!;
            Equal("Ada Lovelace", back["name"].Value);
            True(back["agree"].IsChecked, "checked");
            Equal("blue", back["color"].Value);
            Throws<KeyNotFoundException>(() => _ = back["missing"]);
        }
    }

    [Fact]
    public static void FormsFlattenAndMultilineFields()
    {
        var doc = PdfDocument.Open(Asset("form.pdf"));
        doc.Form!["name"].SetValue("Flat");
        doc.Form["agree"].SetChecked(true);
        doc.Form.Flatten();
        var back = RoundTrip(doc);
        True(back.Form is null, "form removed");
        True(back.Pages[0].Dictionary.Get("Annots") is null, "widgets removed");
        var content = ContentOf(back.Pages[0]);
        Equal(4, System.Text.RegularExpressions.Regex.Matches(content, @"/UbX\d+ Do").Count, "each widget's appearance is drawn on the page");
        var drawn = back.Pages[0].Dictionary.GetDict("Resources")!.GetDict("XObject")!.Entries.Values.Select(v => (PdfStream)v.Resolve()).ToList();
        True(drawn.Any(x => Encoding.Latin1.GetString(x.Decode()).Contains("(Flat) Tj")), "the text value is part of the page");

        var multi = PdfDocument.Open(Asset("form-multiline.pdf"));
        multi.Form!["comments"].SetValue("First line of a long comment that has to wrap inside the box because it is far too wide.\nSecond paragraph.");
        var widget = RoundTrip(multi).Form!["comments"].Dictionary;
        var ap = Encoding.Latin1.GetString(((PdfStream)widget.GetDict("AP")!.Get("N")!).Decode());
        True(System.Text.RegularExpressions.Regex.Matches(ap, @" Tj").Count >= 3, "multi-line value is wrapped into several lines");
        True(ap.Contains("(Second paragraph.) Tj"), "explicit line breaks are kept");
    }

    /// <summary>The lines a multi-line field draws for its value, each as the text of its <c>Tj</c>; null where it draws none.</summary>
    private static string? DrawnLines(PdfDocument doc, string field)
    {
        if (doc.Form![field].Dictionary.GetDict("AP")?.Get("N")?.Resolve() is not PdfStream stream) return null;
        var ap = Encoding.Latin1.GetString(stream.Decode());
        return string.Join("|", System.Text.RegularExpressions.Regex.Matches(ap, @"\((.*?)\) Tj").Select(match => match.Groups[1].Value));
    }

    [Fact]
    public static void AMultiLineFieldWrapsItsValueWhereTheLinesOfAParagraphBreak()
    {
        // A box 300 points wide in Helvetica at 12 points: 296 points of text. The value is wrapped by the lines of a
        // paragraph (NUXPDF-30): spaces between words are kept as they were typed, the three spaces where the line is
        // broken are on neither line, and they are why "twelve" has no room after "ten": the line would be 294.8
        // points wide without them.
        var doc = PdfDocument.Open(Asset("form-multiline.pdf"));
        doc.Form!["comments"].SetValue("one  two   three four  five six seven eight nine ten   twelve eleven\nlast");
        Equal("one  two   three four  five six seven eight nine ten|twelve eleven|last", DrawnLines(RoundTrip(doc), "comments"));
    }

    [Fact]
    public static void AMultiLineFieldDrawsALineThatStartsWithSpaces()
    {
        // The lines of a paragraph keep the spaces a line starts with after a line end, but not where its first word
        // has no room after them. Until NUXPDF-141 SetValue left such a value to the viewer (NUXPDF-62).
        var doc = PdfDocument.Open(Asset("form-multiline.pdf"));
        doc.Form!["comments"].SetValue("Name:\n   indented");
        Equal("Name:|   indented", DrawnLines(doc, "comments"), "the lines drawn:");
        True(doc.Catalog.GetDict("AcroForm")!.Get("NeedAppearances") is null, "nothing is left to the viewer");
        Equal("Name:\n   indented", RoundTrip(doc).Form!["comments"].Value, "the value:");
    }
}
