using System.IO.Compression;
using System.Text;
using NuxPdf;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// A form that is in the file as an XFA form too (NUXPDF-134). NuxPdf sets the fields and not the XFA form, from which
/// some viewers show it, so the XFA form goes when a field is set, with a warning; and it stays while none is.
/// </summary>
public static class XfaFormTests
{
    private const string Packets = "[(preamble) 7 0 R (template) 8 0 R (datasets) 9 0 R (postamble) 10 0 R]";

    /// <summary>A text field "name" and a check box "agree", on a page each if asked, and the packets of an XFA form with the value OLDVALUE.</summary>
    private static byte[] File(string xfa = "/XFA " + Packets, string catalog = "", string fields = "[4 0 R 5 0 R]", string da = "/Helv 11 Tf 0 g", bool twoPages = false) => RawPdf.Build("/Root 1 0 R",
        $"<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields {fields} /DR <</Font <</Helv 6 0 R>>>> /DA ({da}) {xfa}>> {catalog}>>",
        $"<</Type /Pages /Kids [3 0 R{(twoPages ? " 12 0 R" : "")}] /Count {(twoPages ? 2 : 1)}>>",
        $"<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Resources <<>> /Annots [4 0 R{(twoPages ? "" : " 5 0 R")}]>>",
        "<</Type /Annot /Subtype /Widget /FT /Tx /T (name) /V (OLDVALUE) /F 4 /Rect [10 100 150 120] /P 3 0 R>>",
        $"<</Type /Annot /Subtype /Widget /FT /Btn /T (agree) /V /Off /AS /Off /F 4 /Rect [10 50 30 70] /P {(twoPages ? 12 : 3)} 0 R /AP <</N <</Yes 11 0 R /Off 11 0 R>> >> >>",
        "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding>>",
        Packet("<xdp:xdp xmlns:xdp=\"http://ns.adobe.com/xdp/\">"), Packet("<template PACKET/>"), Packet("<name>PACKET OLDVALUE</name>"), Packet("</xdp:xdp>"),
        RawPdf.Stream("/Type /XObject /Subtype /Form /BBox [0 0 20 20]", []),
        twoPages ? "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Resources <<>> /Annots [5 0 R]>>" : "null");

    private static string Packet(string xml) => RawPdf.Stream("", Encoding.ASCII.GetBytes(xml));

    private static PdfDictionary Acro(PdfDocument doc) => doc.Catalog.GetDict("AcroForm")!;
    private static string Kinds(PdfDocument doc) => string.Join(" ", doc.Warnings.Select(warning => warning.Kind));

    private static readonly PdfOpenOptions Strict = new() { Strict = true };

    /// <summary>
    /// How often the word PACKET, which two packets of the XFA form have, stands in the streams of a saved file. Every
    /// stream in the bytes is looked at, so that one that nothing leads to is found too.
    /// </summary>
    private static int PacketsIn(byte[] pdf)
    {
        string text = Encoding.Latin1.GetString(pdf);
        int count = 0;
        for (int at = 0; (at = text.IndexOf("stream\n", at, StringComparison.Ordinal)) >= 0;)
        {
            int end = text.IndexOf("endstream", at += 7, StringComparison.Ordinal);
            if (end < 0) break;
            string data = text[at..end];
            try
            {
                using var unpacked = new StreamReader(new ZLibStream(new MemoryStream(pdf, at, end - at), CompressionMode.Decompress), Encoding.Latin1);
                data = unpacked.ReadToEnd();
            }
            catch (InvalidDataException) { }   // it is not packed
            if (data.Contains("PACKET", StringComparison.Ordinal)) count++;
            at = end + 9;
        }
        return count;
    }

    private const string Removed = "The form is in the file twice: as the fields that PdfForm.Fields has, and as an XFA form (/XFA), from which some viewers show it. Setting a field does not change the XFA form, which would go on showing the old value. So it was taken out, and every viewer shows the fields. What only the XFA form had is gone, such as its calculations and its checks of what is typed in.";

    [Theory]
    [InlineData("SetValue", false)]
    [InlineData("SetValue", true)]
    [InlineData("SetChecked", false)]
    [InlineData("SetChecked", true)]
    [InlineData("SetValue of a check box", false)]
    public static void TheFirstFieldThatIsSetTakesTheXfaFormOutAndSaysSo(string call, bool strict)
    {
        var doc = PdfDocument.Open(File(), new PdfOpenOptions { Strict = strict });
        var form = doc.Form!;
        Equal("", Kinds(doc), "while the form is only read there is no warning:");
        True(Acro(doc).ContainsKey("XFA"), "and the XFA form is there");

        if (call == "SetValue") form["name"].SetValue("NEWVALUE"); else if (call == "SetChecked") form["agree"].SetChecked(true); else form["agree"].SetValue("Yes");
        True(!Acro(doc).ContainsKey("XFA"), "the XFA form is gone");
        Equal(new PdfWarning(PdfWarningKind.XfaFormRemoved, Removed, null, null), Assert.Single(doc.Warnings), "the warning:");
        form["name"].SetValue("NEWER");
        form["agree"].SetChecked(false);
        Equal(1, doc.Warnings.Count, "warnings after more fields were set:");

        byte[] saved = doc.ToArray();
        Equal(0, PacketsIn(saved), "packets of the XFA form left in the file:");
        var again = RoundTrip(doc);
        Equal("NEWER", again.Form!["name"].Value, "the value in the file:");
        True(!Acro(again).ContainsKey("XFA"), "and no XFA form beside it");
        again.Form["name"].SetValue("last");
        Equal("", Kinds(again), "the file that was saved has nothing left to take out:");
    }

    [Fact]
    public static void AFormThatIsNotSetKeepsItsXfaForm()
    {
        var doc = PdfDocument.Open(File());
        Equal("OLDVALUE", doc.Form!["name"].Value, "the value:");
        doc.Pages[0].Graphics.DrawRectangle(new PdfPen(PdfColor.Black, 1), null, 1, 1, 10, 10);
        byte[] saved = doc.ToArray();
        Equal(2, PacketsIn(saved), "packets in the file that was read, drawn on and saved:");
        var again = PdfDocument.Open(saved, Strict);
        Equal(8, Acro(again).GetArray("XFA")!.Count, "names and packets of the XFA form:");
        Equal("", Kinds(doc) + Kinds(again), "warnings:");
    }

    [Fact]
    public static void ACallThatIsRefusedLeavesTheXfaForm()
    {
        var doc = PdfDocument.Open(File());
        Assert.Throws<ArgumentNullException>(() => doc.Form!["name"].SetValue(null!));
        Assert.Throws<ArgumentException>(() => doc.Form!["agree"].SetValue("Perhaps"));
        Assert.Throws<InvalidOperationException>(() => doc.Form!["name"].SetChecked(true));
        Stays(doc);
        // A default appearance that is not page content, which Strict refuses when the field is set.
        var strict = PdfDocument.Open(File(da: "/Helv NaN Tf 0 g"), Strict);
        Assert.Throws<PdfFormatException>(() => strict.Form!["name"].SetValue("NEWVALUE"));
        Equal("OLDVALUE", strict.Form!["name"].Value, "the value after the refusal:");
        Stays(strict);

        static void Stays(PdfDocument doc)
        {
            True(Acro(doc).ContainsKey("XFA"), "the XFA form is there after a call that was refused");
            Equal("", Kinds(doc), "warnings:");
        }
    }

    [Fact]
    public static void FlattenAndMergeLeaveNoXfaFormAndGiveNoWarning()
    {
        var flat = PdfDocument.Open(File(catalog: "/NeedsRendering true"));
        flat.Form!.Flatten();
        Equal("XfaFormNotRead", Kinds(flat), "Flatten itself gives no warning:");
        True(!flat.Catalog.ContainsKey("AcroForm") && !flat.Catalog.ContainsKey("NeedsRendering"), "nothing asks for the XFA form that is gone");
        Equal(0, PacketsIn(flat.ToArray()), "packets after Flatten:");
        RoundTrip(flat);

        var source = PdfDocument.Open(File());
        var merged = PdfDocument.Merge(source);
        Equal("OLDVALUE", merged.Form!["name"].Value, "the field came along:");
        True(!Acro(merged).ContainsKey("XFA"), "the XFA form did not");
        Equal(0, PacketsIn(merged.ToArray()), "packets after Merge:");
        Equal("", Kinds(source) + Kinds(merged), "warnings:");
        True(Acro(source).ContainsKey("XFA"), "the source is as it was");
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("/NeedsRendering true", false)]
    [InlineData("/NeedsRendering true", true)]
    public static void AFormThatIsThereOnlyAsXfaSaysSoWhenItIsAskedFor(string catalog, bool strict)
    {
        var doc = PdfDocument.Open(File(catalog: catalog, fields: "[]"), new PdfOpenOptions { Strict = strict });
        Equal("", Kinds(doc), "warnings before the form is asked for:");
        Equal(0, doc.Form!.Fields.Count, "fields:");
        _ = doc.Form;
        var warning = Assert.Single(doc.Warnings);
        Equal(PdfWarningKind.XfaFormNotRead, warning.Kind);
        Assert.Contains("It has no ordinary fields, so PdfForm.Fields is empty and nothing can be filled in.", warning.Message);
        Equal(2, PacketsIn(doc.ToArray()), "packets in the file that is saved:");
        Equal(catalog.Length > 0, PdfDocument.Open(doc.ToArray()).Catalog.ContainsKey("NeedsRendering"), "the request to make the pages stays:");
    }

    [Fact]
    public static void ThePagesAreNoLongerMadeFromAnXfaFormThatWasTakenOut()
    {
        var doc = PdfDocument.Open(File(catalog: "/NeedsRendering true"));
        var name = doc.Form!["name"];
        Assert.Contains("PdfForm.Fields has the ordinary fields that stand beside it", Assert.Single(doc.Warnings).Message);
        name.SetValue("NEWVALUE");
        Equal("XfaFormNotRead XfaFormRemoved", Kinds(doc), "warnings:");
        Equal(Removed + " The file also asked viewers to make its pages from the XFA form (/NeedsRendering). That was taken out too, so the pages are shown as they are in the file. Look at them: they may only say that the viewer cannot show the form.",
            doc.Warnings[1].Message, "the message:");
        True(!RoundTrip(doc).Catalog.ContainsKey("NeedsRendering"), "the request is not in the file");
    }

    /// <summary>A field that goes with its page must not stay in the file with its value, in the XFA form.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void AFieldThatGoesWithItsPageTakesTheXfaFormAlong(bool rendered)
    {
        var doc = PdfDocument.Open(File(catalog: rendered ? "/NeedsRendering true" : "", twoPages: true), Strict);
        doc.RemovePage(1);
        byte[] saved = doc.ToArray();
        Equal(0, PacketsIn(saved), "packets of the XFA form left in the file:");
        var warning = Assert.Single(doc.Warnings, warning => warning.Kind == PdfWarningKind.XfaFormRemoved);
        Assert.Contains("A field went with a page that was removed, and the XFA form would have kept it with its value. So it was taken out", warning.Message);
        Equal(rendered, warning.Message.Contains("/NeedsRendering", StringComparison.Ordinal), "the message names the request to make the pages:");
        var again = RoundTrip(doc);
        Equal("name", Assert.Single(again.Form!.Fields).Name, "the field that stays:");
        True(!Acro(again).ContainsKey("XFA") && !again.Catalog.ContainsKey("NeedsRendering"), "nothing asks for the XFA form");
    }

    /// <summary>A field that stands on two pages keeps its value when one of them goes, and so may the XFA form.</summary>
    [Fact]
    public static void APlaceOfAFieldThatGoesWithItsPageLeavesTheXfaForm()
    {
        var doc = PdfDocument.Open(RawPdf.Build("/Root 1 0 R",
            "<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [5 0 R] /XFA 8 0 R>>>>",
            "<</Type /Pages /Kids [3 0 R 4 0 R] /Count 2 /MediaBox [0 0 200 200]>>",
            "<</Type /Page /Parent 2 0 R /Resources <<>> /Annots [6 0 R]>>",
            "<</Type /Page /Parent 2 0 R /Resources <<>> /Annots [7 0 R]>>",
            "<</FT /Tx /T (name) /V (OLDVALUE) /Kids [6 0 R 7 0 R]>>",
            "<</Type /Annot /Subtype /Widget /Parent 5 0 R /F 4 /Rect [10 100 150 120] /P 3 0 R>>",
            "<</Type /Annot /Subtype /Widget /Parent 5 0 R /F 4 /Rect [10 100 150 120] /P 4 0 R>>",
            Packet("<name>PACKET OLDVALUE</name>")), Strict);
        doc.RemovePage(1);
        Equal(1, PacketsIn(doc.ToArray()), "packets of the XFA form:");
        Equal("", Kinds(doc), "warnings:");
        doc.RemovePage(0);
        doc.AddPage();
        Equal(0, PacketsIn(doc.ToArray()), "packets after the last place went:");
        Assert.Contains("The last field went with a page that was removed", Assert.Single(doc.Warnings).Message);
    }

    /// <summary>The last field goes with its page, and the form with it. That is told where an XFA form went too.</summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public static void TheLastFieldThatGoesWithItsPageTakesTheXfaFormAlongWithAWarning(bool xfa, bool rendered)
    {
        var doc = PdfDocument.Open(File(xfa ? "/XFA " + Packets : "", rendered ? "/NeedsRendering true" : ""), Strict);
        doc.AddPage();
        doc.RemovePage(0);
        byte[] saved = doc.ToArray();
        Equal(0, PacketsIn(saved), "packets of the XFA form left in the file:");
        True(!PdfDocument.Open(saved).Catalog.ContainsKey("AcroForm"), "the form is gone");
        if (!xfa) { Equal("", Kinds(doc), "a form that was no XFA form goes without a word:"); return; }
        var warning = Assert.Single(doc.Warnings);
        Equal(PdfWarningKind.XfaFormRemoved, warning.Kind);
        Assert.StartsWith("The form was in the file twice: as fields, and as an XFA form (/XFA), from which some viewers show it. The last field went with a page that was removed, and the XFA form would have kept it with its value. So the whole form was taken out.", warning.Message);
        Assert.DoesNotContain("every viewer shows the fields", warning.Message);
        Equal(rendered, warning.Message.Contains("/NeedsRendering", StringComparison.Ordinal), "the message names the request to make the pages:");
    }

    /// <summary>What the removed pages showed may be in an XFA form that has no fields beside it. It stays, and that is told.</summary>
    [Theory]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("[null 42]")]
    public static void PagesRemovedFromAFormThatIsThereOnlyAsXfaGiveAWarning(string fields)
    {
        var doc = PdfDocument.Open(File(fields: fields, twoPages: true), Strict);
        Equal(2, PacketsIn(doc.ToArray()), "packets while every page is there:");
        Equal("", Kinds(doc), "warnings while every page is there:");
        doc.RemovePage(1);
        Equal(2, PacketsIn(doc.ToArray()), "packets of the XFA form:");
        var warning = Assert.Single(doc.Warnings);
        Equal(PdfWarningKind.XfaFormNotRead, warning.Kind);
        Assert.Contains("Pages were removed, and what they showed may still be in the XFA form, with what was filled in", warning.Message);
    }

    [Fact]
    public static void APageWithoutFieldsThatIsRemovedLeavesTheXfaForm()
    {
        var doc = PdfDocument.Open(File(twoPages: true));
        doc.AddPage();
        doc = PdfDocument.Open(doc.ToArray());
        doc.RemovePage(2);
        Equal(2, PacketsIn(doc.ToArray()), "packets of the XFA form:");
        Equal("", Kinds(doc), "warnings:");
    }

    [Fact]
    public static void FieldsThatAreImportedTakeTheXfaFormOut()
    {
        var target = PdfDocument.Open(File());
        var plain = new PdfDocument();
        plain.AddPage();
        target.ImportPages(plain);
        True(Acro(target).ContainsKey("XFA"), "a page without fields leaves the XFA form");
        Equal("", Kinds(target), "and gives no warning:");

        target.ImportPages(PdfDocument.Open(File("")));
        Assert.Contains("Fields came with pages that were imported, and the XFA form does not have them, so they would not be shown. So it was taken out", Assert.Single(target.Warnings).Message);
        Equal(PdfWarningKind.XfaFormRemoved, target.Warnings[0].Kind);
        Equal(0, PacketsIn(target.ToArray()), "packets of the XFA form left in the file:");
        Equal("name agree name_2 agree_2", string.Join(" ", RoundTrip(target).Form!.Fields.Select(field => field.Name)), "the fields:");
    }

    /// <summary>
    /// A form that is there only as XFA has what was filled in, and stays when fields are imported beside it: after the
    /// first import and after others, when one of the fields is set, when they go again with their page, and at Flatten.
    /// </summary>
    [Theory]
    [InlineData("[]")]
    [InlineData("null")]
    public static void FieldsThatAreImportedLeaveAFormThatIsThereOnlyAsXfa(string fields)
    {
        var target = PdfDocument.Open(File(fields: fields), Strict);
        for (int time = 1; time <= 2; time++)
        {
            target.ImportPages(PdfDocument.Open(File("")));
            Equal(2, PacketsIn(target.ToArray()), $"packets after import {time}:");
            var warning = Assert.Single(target.Warnings);
            Equal(PdfWarningKind.XfaFormNotRead, warning.Kind);
            Assert.Contains("The XFA form was kept, as what was filled in is in it alone", warning.Message);
        }
        Equal("name agree name_2 agree_2", string.Join(" ", target.Form!.Fields.Select(field => field.Name)), "the fields that came:");
        target.Form["name"].SetValue("NEWVALUE");
        Assert.Throws<PdfNotSupportedException>(() => target.Form.Flatten());
        Equal(2, PacketsIn(target.ToArray()), "packets after a field was set:");
        target.RemovePage(2);
        target.RemovePage(1);
        Equal(2, PacketsIn(target.ToArray()), "packets after the fields went with their pages:");
        // The removed pages came by import: the XFA form of the file never showed them, so nothing is said about them.
        Equal("XfaFormNotRead", Kinds(target), "no warning about the removed pages:");
        // Not recorded for the checker: the page of this form lists widgets that its fields do not have, as the file came.
        True(!PdfDocument.Open(target.ToArray(), Strict).Form!.Fields.Any(), "no field is left");

        // Merge makes a new document, which never has an XFA form.
        var merged = PdfDocument.Merge(PdfDocument.Open(File(fields: fields)), PdfDocument.Open(File("")), PdfDocument.Open(File("")));
        Equal(0, PacketsIn(merged.ToArray()), "packets after Merge:");
        Equal("", Kinds(merged), "warnings of Merge:");
        Equal(4, merged.Form!.Fields.Count, "fields after Merge:");
    }

    /// <summary>What was filled in is in the XFA form alone: a form without fields is not flattened then.</summary>
    [Fact]
    public static void FlattenRefusesAFormThatIsThereOnlyAsXfa()
    {
        var doc = PdfDocument.Open(File(fields: "[]"));
        Assert.StartsWith("The form cannot be flattened, because it is in the file only as an XFA form (/XFA), which NuxPdf does not read", Assert.Throws<PdfNotSupportedException>(() => doc.Form!.Flatten()).Message);
        True(Acro(doc).ContainsKey("XFA") && doc.Pages[0].Dictionary.ContainsKey("Annots"), "nothing has been changed");
        Equal(2, PacketsIn(doc.ToArray()), "packets of the XFA form:");

        var empty = PdfDocument.Open(File("", fields: "[]"));
        empty.Form!.Flatten();
        True(!empty.Catalog.ContainsKey("AcroForm"), "an empty form without an XFA form is flattened");
    }

    /// <summary>What is no XFA form is left as it is, says nothing and stands in no one's way.</summary>
    [Theory]
    [InlineData("null", false)]
    [InlineData("true", false)]
    [InlineData("42", false)]
    [InlineData("/Name", false)]
    [InlineData("(text)", false)]
    [InlineData("<</A 1>>", false)]
    [InlineData("[]", false)]
    [InlineData("99 0 R", false)]
    [InlineData("4 0 R", false)]
    [InlineData("9 0 R", true)]                          // one stream: the whole of the XFA form
    [InlineData("[(preamble) 7 0 R (template)]", true)]   // a name without its packet
    [InlineData("[(datasets) 99 0 R]", true)]
    [InlineData("[1 2 3]", true)]
    [InlineData("[[[[9 0 R]]]]", true)]
    public static void AnXfaEntryOfAnyKindIsNoReasonToThrow(string xfa, bool taken)
    {
        foreach (bool strict in new[] { false, true })
        {
            var doc = PdfDocument.Open(File("/XFA " + xfa, "/NeedsRendering 1"), new PdfOpenOptions { Strict = strict });
            doc.Form!["name"].SetValue("NEWVALUE");
            Equal(taken ? "XfaFormRemoved" : "", string.Join(" ", doc.Warnings.Select(warning => warning.Kind).Where(kind => kind == PdfWarningKind.XfaFormRemoved)), $"/XFA {xfa}, warnings:");
            if (taken) True(!Acro(doc).ContainsKey("XFA"), "it is taken out");
            Equal("NEWVALUE", PdfDocument.Open(doc.ToArray()).Form!["name"].Value, $"/XFA {xfa}, the value:");
        }
    }

    /// <summary>Strict refuses an object it cannot read when it is needed. Setting a field does not need the XFA form.</summary>
    [Fact]
    public static void AnXfaFormThatCannotBeReadIsNoReasonToRefuseAField()
    {
        byte[] file = Encoding.Latin1.GetBytes(Encoding.Latin1.GetString(File("/XFA 9 0 R", "/NeedsRendering true")).Replace("9 0 obj\n<<", "9 0 obj\n>>", StringComparison.Ordinal));
        var doc = PdfDocument.Open(file, Strict);
        doc.Form!["name"].SetValue("NEWVALUE");
        Equal("NEWVALUE", doc.Form["name"].Value);
    }

    [Fact]
    public static void AFormWithoutAnXfaFormIsSetWithoutAWord()
    {
        var doc = PdfDocument.Open(File("", "/NeedsRendering true"), Strict);
        doc.Form!["name"].SetValue("NEWVALUE");
        doc.Form["agree"].SetChecked(true);
        Equal("", Kinds(doc), "warnings:");
        True(doc.Catalog.ContainsKey("NeedsRendering"), "what the catalog says without an XFA form is not looked at");
    }
}
