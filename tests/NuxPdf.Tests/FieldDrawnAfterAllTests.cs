using System.Text;
using NuxPdf;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// A value that cannot be drawn gives a warning and has the file ask viewers to draw its fields. Both go again when the
/// field is set to one that can be drawn (NUXPDF-206), and what the file asked for itself stays.
/// </summary>
public static class FieldDrawnAfterAllTests
{
    private const string Bad = "山田";

    /// <summary>A form with a field "f" and a field "g" on one page, and the field "both" that stands there twice.</summary>
    private static byte[] Form(string form = "", string second = "g") => RawPdf.Build("/Root 1 0 R", [
        $"<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [4 0 R 5 0 R 6 0 R] /DR <</Font <</F 9 0 R>>>> /DA (/F 10 Tf 0 g) {form}>>>>",
        "<</Type /Pages /Kids [3 0 R] /Count 1>>",
        "<</Type /Page /Parent 2 0 R /MediaBox [0 0 300 200] /Resources <<>> /Annots [4 0 R 5 0 R 7 0 R 8 0 R]>>",
        "<</Type /Annot /Subtype /Widget /FT /Tx /T (f) /F 4 /Rect [20 100 280 120] /P 3 0 R>>",
        $"<</Type /Annot /Subtype /Widget /FT /Tx /T ({second}) /F 4 /Rect [20 70 280 90] /P 3 0 R>>",
        "<</FT /Tx /T (both) /Kids [7 0 R 8 0 R]>>",
        "<</Type /Annot /Subtype /Widget /Parent 6 0 R /F 4 /Rect [20 40 280 60] /P 3 0 R>>",
        "<</Type /Annot /Subtype /Widget /Parent 6 0 R /F 4 /Rect [20 10 280 30] /P 3 0 R>>",
        "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding>>"]);

    private static PdfObject? Asked(PdfDocument doc) => doc.Catalog.GetDict("AcroForm")!.Get("NeedAppearances");
    private static int Told(PdfDocument doc) => doc.Warnings.Count(warning => warning.Kind == PdfWarningKind.FieldNotDrawn);
    private static string Saved(PdfDocument doc)
    {
        doc.Reproducible = true;
        return Encoding.Latin1.GetString(TestOutput.Record(doc.ToArray()));
    }

    [Theory]
    [InlineData("")]
    [InlineData("/NeedAppearances false")]
    public static void TheWarningAndTheRequestGoWithTheLastValueThatIsNotDrawn(string form)
    {
        var doc = PdfDocument.Open(Form(form));
        foreach (string name in new[] { "f", "g", "both" }) doc.Form![name].SetValue(Bad);
        Equal(3, Told(doc), "warnings:");
        foreach (var (name, left) in new[] { ("f", 2), ("both", 1) })
        {
            doc.Form![name].SetValue("ok");
            Equal(left, Told(doc), "warnings after " + name + ":");
            True(Asked(doc) is PdfBool { Value: true }, "a field is left to the viewer still");
        }
        // A save in between changes nothing of it.
        True(Asked(PdfDocument.Open(doc.ToArray())) is PdfBool { Value: true }, "the first save asks");
        doc.Form!["g"].SetValue("ok");
        Equal(0, doc.Warnings.Count, "warnings at the end:");

        // The file is that of a program that never set the other value.
        var plain = PdfDocument.Open(Form(form));
        foreach (string name in new[] { "f", "g", "both" }) plain.Form![name].SetValue("ok");
        Equal(form.Length == 0, Asked(PdfDocument.Open(Encoding.Latin1.GetBytes(Saved(doc)))) is null, "no request is in the file:");
        Equal(Saved(plain), Saved(doc));
    }

    [Fact]
    public static void WhatTheFileAskedForStays()
    {
        var doc = PdfDocument.Open(Form("/NeedAppearances true"));
        doc.Form!["f"].SetValue(Bad);
        doc.Form["f"].SetValue("ok");
        Equal(0, doc.Warnings.Count, "warnings:");
        True(Asked(doc) is PdfBool { Value: true }, "the file came with the request");

        // So does what an imported form asked for, whose request cannot be told from that of NuxPdf.
        doc = PdfDocument.Open(Form());
        doc.Form!["f"].SetValue(Bad);
        doc.ImportPages(PdfDocument.Open(Form("/NeedAppearances true")));
        doc.Form!["f"].SetValue("ok");
        Equal(0, Told(doc), "warnings after an import:");
        True(Asked(doc) is PdfBool { Value: true }, "the imported form came with the request");
    }

    /// <summary>Two entries of one name are one field: the warning goes when it is set, and not before.</summary>
    [Fact]
    public static void FieldsThatShareANameAreSetTogether()
    {
        var doc = PdfDocument.Open(Form(second: "f"));
        doc.Form!["f"].SetValue(Bad);
        Equal(1, Told(doc), "warnings:");
        doc.Form["f"].SetValue("ok");
        Equal((0, null), (Told(doc), Asked(doc)));
    }

    /// <summary>Two long names are cut to one message, which stays while either field is left to the viewer.</summary>
    [Fact]
    public static void AMessageOfTwoFieldsStaysForTheSecond()
    {
        string name = new('n', 70);
        var doc = PdfDocument.Open(Encoding.Latin1.GetBytes(Encoding.Latin1.GetString(Form()).Replace("/T (f)", $"/T ({name}1)", StringComparison.Ordinal).Replace("/T (g)", $"/T ({name}2)", StringComparison.Ordinal)));
        doc.Form![name + "1"].SetValue(Bad);
        doc.Form[name + "2"].SetValue(Bad);
        Equal(1, Told(doc), "warnings:");
        doc.Form[name + "1"].SetValue("ok");
        Equal(1, Told(doc), "warnings while the second is not drawn:");
        doc.Form[name + "2"].SetValue("ok");
        Equal((0, null), (Told(doc), Asked(doc)));
    }

    /// <summary>A form that is flattened has no field left for a viewer to draw.</summary>
    [Fact]
    public static void FlattenLeavesNoSuchWarning()
    {
        var doc = PdfDocument.Open(Form());
        doc.Form!["f"].SetValue(Bad);
        Assert.Throws<PdfNotSupportedException>(doc.Form.Flatten);
        Equal(1, Told(doc), "warnings after a refusal:");
        // A hidden field shows nothing and stands in nobody's way.
        doc.Form["f"].Dictionary.Set("F", 2);
        doc.Form.Flatten();
        Equal(0, Told(doc), "warnings of the flattened document:");
    }
}
