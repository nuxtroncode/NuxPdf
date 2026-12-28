using System.Text;
using NuxPdf;
using NuxPdf.Layout;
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

    /// <summary>
    /// After the file was opened again, nothing says who made the request. It goes with the value that was left, once every other place of a
    /// field is seen to show its value too.
    /// </summary>
    [Theory]
    [InlineData("ok", false)]
    [InlineData("\u0141\u00f3d\u017a", false)] // in a built-in font
    [InlineData(Bad, true)]
    public static void TheRequestGoesInALaterSession(string value, bool stays)
    {
        var doc = PdfDocument.Open(Form());
        doc.Form!["g"].SetValue("plain");
        foreach (string name in new[] { "f", "both" }) doc.Form[name].SetValue(Bad);
        doc = PdfDocument.Open(Encoding.Latin1.GetBytes(Saved(doc)));
        doc.Form!["both"].SetValue("ok");
        True(Asked(doc) is PdfBool { Value: true }, "a value is left still");
        doc.Form["f"].SetValue(value);
        Equal(stays, Asked(doc) is PdfBool { Value: true }, "the request:");
        doc = PdfDocument.Open(Encoding.Latin1.GetBytes(Saved(doc)));
        Equal(stays, Asked(doc) is not null, "and in the file:");
        Equal($"{value}, plain, ok", string.Join(", ", doc.Form!.Fields.Select(field => field.Value)));

        // One that is the only one left.
        doc = PdfDocument.Open(Form());
        doc.Form!["f"].SetValue(Bad);
        doc = PdfDocument.Open(doc.ToArray());
        doc.Form!["f"].SetValue(value);
        Equal(stays, Asked(doc) is PdfBool { Value: true }, "the request for one field:");
    }

    /// <summary>A drawing that may be that of an older value, as after another program, is what a viewer has to draw anew.</summary>
    [Theory]
    [InlineData("stale")]
    [InlineData("gone")]
    [InlineData("box")]
    public static void TheRequestStaysWhereADrawingMayBeOfAnOlderValue(string how)
    {
        var doc = PdfDocument.Open(how != "box" ? Form() : Encoding.Latin1.GetBytes(Encoding.Latin1.GetString(Form()).Replace("/FT /Tx /T (g)", "/FT /Btn /T (g) /V /Yes /AS /Off /AP <</N <</Yes 9 0 R>>>>", StringComparison.Ordinal)));
        if (how != "box") doc.Form!["g"].SetValue("before");
        doc.Form!["f"].SetValue(Bad);
        doc.Form["both"].SetValue("ok");
        if (how == "stale") doc.Form["g"].Dictionary.SetText("V", "after"); else if (how == "gone") doc.Form["g"].Dictionary.Remove("V");
        doc = PdfDocument.Open(doc.ToArray());
        doc.Form!["f"].SetValue("ok");
        True(Asked(doc) is PdfBool { Value: true }, "the request stays");
        if (how == "box") return;
        doc.Form["g"].SetValue("anew");
        Equal(null, Asked(doc), "until that one is set too:");
    }

    /// <summary>An empty field that NuxPdf drew shows its border and an empty string, which is no text.</summary>
    [Theory]
    [InlineData("", false)]
    [InlineData("(\\() Tj", true)]
    [InlineData("<41<> Tj", true)] // viewers show an A
    [InlineData("<20> TL <> Tj () Tj", false)]
    public static void AnEmptyFieldWithADrawingDoesNotKeepTheRequest(string text, bool stays)
    {
        var pdf = new PdfDocument();
        pdf.AddPage().AddField(new PdfRect(50, 50, 200, 18), new TextField("e") { Value = Bad });
        pdf.Pages[0].AddField(new PdfRect(50, 90, 200, 18), new TextField("empty"));
        pdf.Pages[0].AddField(new PdfRect(50, 130, 200, 18), new DropDown("list", ["a"]));
        if (text.Length > 0)
        {
            // One of another program with a text that has the same signs in it.
            var place = pdf.Form!["empty"].Dictionary;
            if (place.GetArray("Kids") is { } kids) place = (PdfDictionary)kids.Items[0].Resolve();
            place["AP"] = new PdfDictionary { ["N"] = new PdfRef(PdfStream.Create(Encoding.Latin1.GetBytes($"/Tx BMC BT /F 9 Tf {text} ET EMC"), compress: true, new PdfDictionary { ["BBox"] = new PdfArray(0, 0, 200, 18) })) };
        }
        var doc = PdfDocument.Open(pdf.ToArray());
        True(Asked(doc) is PdfBool { Value: true }, "a value is left");
        doc.Form!["e"].SetValue("x");
        Equal(stays, Asked(doc) is not null, "the request:");
    }

    /// <summary>The same text in another place, or beside a rich one that a viewer would show, is not what NuxPdf would draw.</summary>
    [Theory]
    [InlineData("", false)]
    [InlineData("BBox", true)]
    [InlineData("Matrix", true)]
    [InlineData("RV", true)]
    [InlineData("RV without its flag", false)]
    public static void TheRequestStaysWhereTheSameDrawingShowsSomethingElse(string what, bool stays)
    {
        var doc = PdfDocument.Open(Form());
        doc.Form!["g"].SetValue("plain");
        doc.Form["f"].SetValue(Bad);
        doc = PdfDocument.Open(doc.ToArray());
        var field = doc.Form!["g"].Dictionary;
        var drawing = ((PdfStream)field.GetDict("AP")!.Get("N")!).Dictionary;
        if (what == "BBox") drawing["BBox"] = new PdfArray(0, 0, 1, 1);
        if (what == "Matrix") drawing["Matrix"] = new PdfArray(-1, 0, 0, -1, 260, 20);
        if (what.StartsWith("RV", StringComparison.Ordinal)) field.SetText("RV", "<body><p>more</p></body>");
        if (what == "RV") field.Set("Ff", 1 << 25);
        doc = PdfDocument.Open(doc.ToArray());
        doc.Form!["f"].SetValue("ok");
        Equal(stays, Asked(doc) is not null, "the request:");
    }

    /// <summary>Fields that came from another file in between are looked at too.</summary>
    [Fact]
    public static void ImportedFieldsAreLookedAtBeforeTheRequestGoes()
    {
        var from = PdfDocument.Open(Form(second: "h"));
        from.Form!["h"].SetValue("before");
        from.Form["h"].Dictionary.SetText("V", "after");
        var doc = PdfDocument.Open(Form());
        doc.Form!["g"].SetValue("before");
        doc.Form["f"].SetValue(Bad);
        doc.Form["g"].Dictionary.SetText("V", "after");
        doc = PdfDocument.Open(doc.ToArray());
        doc.Form!["f"].SetValue("ok");
        // This one is of the form as it was before the import.
        var held = doc.Form["g"];
        doc.ImportPages(PdfDocument.Open(from.ToArray()));
        held.SetValue("ok");
        Equal("ok, after", $"{doc.Form!["g"].Value}, {doc.Form["h"].Value}");
        True(Asked(doc) is PdfBool { Value: true }, "a field that came shows an older value");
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
