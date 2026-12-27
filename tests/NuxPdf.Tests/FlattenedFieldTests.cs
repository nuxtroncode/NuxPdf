using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// NUXPDF-163: flattening takes the fields out of the file, and not only off the page and out of the form. In a tagged
/// file the tags refer to them, and each was saved with its value, those of password and hidden fields included.
/// </summary>
public static class FlattenedFieldTests
{
    // Objects 1 to 14 are those of File, and a test adds its own from 15.
    private const int First = 15;

    /// <summary>
    /// A tagged form, as another program writes one: "name" (5), "pin" (6), a password field, and "secret" (7), a hidden
    /// one whose values, options and drawing are objects of their own (11 to 14). Every value that must not be saved has "MARK" in it.
    /// </summary>
    private static byte[] File(string catalog = "", string page = "", string form = "", string annots = "", string? tags = null, string root = "", string name = "", string ofPage = "/Mine 1", string fields = "", string trailer = "", params string[] more) => RawPdf.Build("/Root 1 0 R" + trailer,
    [
        $"<</Type /Catalog /Pages 2 0 R /AcroForm 4 0 R /Lang (en) {(tags == "" ? "" : "/StructTreeRoot 9 0 R /MarkInfo <</Marked true>>")} {catalog}>>",
        "<</Type /Pages /Kids [3 0 R] /Count 1>>",
        $"<</Type /Page /Parent 2 0 R /MediaBox [0 0 300 300] /Resources <<>> /Annots [5 0 R 6 0 R 7 0 R {annots}] {ofPage} {page}>>",
        $"<</Fields [5 0 R 6 0 R 7 0 R {fields}] /DR <</Font <</Helv 8 0 R>>>> /DA (/Helv 10 Tf 0 g) {form}>>",
        $"<</Type /Annot /Subtype /Widget /FT /Tx /T (name) /TU (Your name) /Rect [20 200 220 220] /P 3 0 R /F 4 /StructParent 0 {name}>>",
        "<</Type /Annot /Subtype /Widget /FT /Tx /Ff 8192 /T (pin) /TU (Your code) /V (MARK-pin) /Rect [20 160 120 180] /P 3 0 R /F 4 /StructParent 1 /AP <</N 14 0 R>>>>",
        "<</Type /Annot /Subtype /Widget /FT /Ch /T (secret) /TU (For the office) /V 11 0 R /DV 11 0 R /RV 12 0 R /Opt 13 0 R /Rect [20 120 120 140] /P 3 0 R /F 2 /StructParent 2 /AP <</N 10 0 R>>>>",
        "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding>>",
        $"<</Type /StructTreeRoot /ParentTree <</Nums [{root}]>> {(string.IsNullOrEmpty(tags) ? "" : tags)}>>",
        RawPdf.Stream("/Type /XObject /Subtype /Form /BBox [0 0 100 20] /Resources <<>>", "BT (MARK-drawing) Tj ET"u8.ToArray()),
        "(MARK-value)",
        RawPdf.Stream("", "MARK-rich"u8.ToArray()),
        "[(MARK-option) (b)]",
        RawPdf.Stream("/Type /XObject /Subtype /Form /BBox [0 0 100 20] /Resources <<>>", "0 0 100 20 re S"u8.ToArray()),
        .. more,
    ]);

    /// <summary>What a file holds: its bytes, and what each stream packed as NuxPdf packs them unpacks to. The page content of the forms in the repository is packed twice, and stays packed.</summary>
    private static string Unpacked(byte[] file)
    {
        string text = Encoding.Latin1.GetString(file);
        var all = new StringBuilder(text);
        foreach (Match stream in Regex.Matches(text, @"/Filter /FlateDecode[^\n]*?>>\s*stream\r?\n"))
        {
            using var data = new ZLibStream(new MemoryStream(file, stream.Index + stream.Length, file.Length - stream.Index - stream.Length), CompressionMode.Decompress);
            using var plain = new MemoryStream();
            data.CopyTo(plain);
            all.Append('\n').Append(Encoding.Latin1.GetString(plain.ToArray()));
        }
        return all.ToString();
    }

    private static byte[] Saved(PdfDocument doc)
    {
        doc.CompressObjects = false;
        return doc.ToArray();
    }

    private static void HoldsNoField(byte[] file, string how)
    {
        string text = Unpacked(file);
        foreach (string trace in new[] { "MARK", "/Widget", "/FT", "/Opt", "/RV", "/AcroForm", "/XFA", "/K []", "/DR", "/Perms" })
            True(!text.Contains(trace, StringComparison.Ordinal), $"{how}: {trace} is still in the file");
    }

    private const string Element = "<</Type /StructElem /S /Form /P 9 0 R /Pg 3 0 R /K";
    private const string Secret = "<</Type /OBJR /Obj 7 0 R /Pg 3 0 R>>";

    public static TheoryData<string, byte[]> WaysToAField()
    {
        var data = new TheoryData<string, byte[]>();
        void Way(string name, byte[] file) => data.Add(name, file);
        Way("one tag", File(tags: "/K 15 0 R", root: "2 15 0 R", more: $"{Element} {Secret}>>"));
        Way("a tag with several", File(tags: "/K [15 0 R]", root: "0 15 0 R 1 15 0 R 2 15 0 R", more: $"{Element} [<</Type /OBJR /Obj 5 0 R>> <</Type /OBJR /Obj 6 0 R>> {Secret}]>>"));
        Way("tags within tags", File(tags: "/K [15 0 R]", root: "2 17 0 R",
            more: ["<</S /Document /P 9 0 R /K [16 0 R]>>", "<</S /P /P 15 0 R /K 17 0 R>>", $"{Element} [18 0 R]>>", Secret]));
        Way("a tag written into the one above it", File(tags: $"/K [<</S /Document /K [<</S /Form /K {Secret}>>]>>]"));
        Way("the root of the tags", File(tags: $"/K {Secret}"));
        Way("a list of the tags' root", File(tags: "", catalog: "/StructTreeRoot 9 0 R", root: "2 7 0 R"));
        Way("the names of tags", File(tags: "/K 15 0 R /IDTree <</Names [(a) 15 0 R]>>", root: "2 15 0 R", more: $"{Element} {Secret} /ID (a)>>"));
        Way("the order of calculation", File(tags: "", form: "/CO [7 0 R]", page: "/Mine2 4 0 R"));
        Way("the XFA form", File(tags: "", form: "/XFA 15 0 R", page: "/Mine2 15 0 R", more: RawPdf.Stream("", "MARK-xfa"u8.ToArray())));
        Way("a tree of names", File(tags: "", catalog: "/Names <</Mine <</Kids [<</Limits [(a) (a)] /Names [(a) 7 0 R]>>]>>>>"));
        Way("an action of the document", File(tags: "", catalog: "/OpenAction <</S /Hide /T 7 0 R>> /AA <</WC <</S /Hide /T [7 0 R (name)]>>>>"));
        Way("an action of a link", File(tags: "", annots: "15 0 R", more: "<</Type /Annot /Subtype /Link /Rect [0 0 9 9] /A <</S /ResetForm /Fields [7 0 R] /Next <</S /SubmitForm /F (x) /Fields [7 0 R]>>>>>>"));
        Way("a note that answers it", File(tags: "", annots: "15 0 R 16 0 R", more: ["<</Type /Annot /Subtype /Text /Contents (a) /Rect [0 0 9 9] /IRT 7 0 R /Popup 16 0 R>>", "<</Type /Annot /Subtype /Popup /Rect [0 0 9 9] /Parent 7 0 R>>"]));
        Way("the settings for layers", File(tags: "", catalog: "/OCProperties <</OCGs [15 0 R] /D <</Order [15 0 R]>> /Mine 7 0 R>>", more: "<</Type /OCG /Name (a) /Mine [7 0 R]>>"));
        Way("an article", File(tags: "", catalog: "/Threads [15 0 R]", page: "/B [16 0 R]", more: ["<</Type /Thread /F 16 0 R /I <</Title (a) /Mine 7 0 R>>>>", "<</Type /Bead /T 15 0 R /N 16 0 R /V 16 0 R /P 3 0 R /R [0 0 9 9] /Mine 7 0 R>>"]));
        Way("an entry of the page", File(tags: "", page: "/PieceInfo <</Mine <</Private [[7 0 R]]>>>>"));
        Way("a bookmark", File(tags: "", catalog: "/Outlines 15 0 R", more: ["<</Type /Outlines /First 16 0 R /Last 16 0 R /Count 1>>", "<</Title (a) /Parent 15 0 R /A <</S /Hide /T 7 0 R>>>>"]));
        Way("a bookmark that is read into a copy", File(tags: "", catalog: "/Outlines 15 0 R", more: ["<</Type /Outlines /First 16 0 R /Last 16 0 R /Count 1>>", "<</Title (a) /Parent 15 0 R /S /Mine /Mine 7 0 R>>"]));
        Way("a field listed as a bookmark", File(tags: "", catalog: "/Outlines 15 0 R", annots: "16 0 R", more: ["<</Type /Outlines /First 16 0 R /Last 16 0 R /Count 1>>", "<</Title (a) /Parent 15 0 R /Subtype /Widget /FT /Tx /T (b) /V (MARK-b) /Rect [0 0 9 9]>>"]));
        Way("a field that only the place where it is shown names", File(tags: "", annots: "15 0 R", catalog: "/Mine2 16 0 R", more: ["<</Type /Annot /Subtype /Widget /Parent 16 0 R /Rect [0 0 9 9]>>", "<</T (p) /V (MARK-p)>>"]));
        Way("its value", File(tags: "", page: "/Mine2 11 0 R"));
        Way("its value with its format", File(tags: "", page: "/Mine2 [12 0 R]"));
        Way("its options", File(tags: "", page: "/Mine2 <</A 13 0 R>>"));
        Way("its drawing", File(tags: "", page: "/Mine2 10 0 R"));
        Way("a tree of named drawings", File(tags: "", catalog: "/Names <</AP <</Names [(a) 10 0 R]>>>>"));
        Way("the text of a tag", File(tags: "/K 15 0 R", more: "<</S /P /P 9 0 R /Alt 11 0 R /ActualText 11 0 R>>"));
        Way("a field that only a tag has", File(tags: "/K 15 0 R", more: [$"{Element} <</Type /OBJR /Obj 16 0 R>>>>", "<</Subtype /Widget /Parent 17 0 R /Rect [0 0 9 9]>>", "<</T (lost) /FT /Tx /V (MARK-lost) /Kids [16 0 R]>>"]));
        Way("a page that is in no list", File(tags: "", catalog: "/Names <</Templates <</Names [(a) 15 0 R]>>>>",
            more: ["<</Type /Template /MediaBox [0 0 9 9] /Annots [16 0 R]>>", "<</Type /Annot /Subtype /Widget /FT /Tx /T (t) /V (MARK-template) /Rect [0 0 9 9]>>"]));
        // What a field is does not go by the type it gives, and a damaged file can give any.
        Way("a field of a wrong type", File(tags: "/K 15 0 R", annots: "16 0 R 19 0 R", fields: "17 0 R", catalog: "/OpenAction <</S /ResetForm /Fields [18 0 R] /Next <</S /Hide /T 18 0 R>>>>", more: [$"{Element} [<</Type /OBJR /Obj 16 0 R>> <</Type /OBJR /Obj 17 0 R>> <</Type /OBJR /Obj 19 0 R>>]>>",
            "<</Type /Field /Subtype /Widget /Parent 17 0 R /V (MARK-typed) /F 2 /Rect [0 0 9 9]>>", "<</Type /Field /T (g) /FT /Tx /DV (MARK-group) /Kids [16 0 R 18 0 R]>>", "<</Type /Field /T (k) /Parent 17 0 R /V (MARK-kid)>>", "<</Type /Field /Subtype /Widget /T (u) /V (MARK-alone) /F 2 /Rect [0 0 9 9]>>"]));
        Way("a field without a place that no form lists", File(tags: "/K 15 0 R", more: [$"{Element} <</Type /OBJR /Obj 16 0 R>>>>", "<</FT /Tx /T (lost) /V (MARK-lost)>>"]));
        Way("its value, in the private part of the file and of a page", File(tags: "", catalog: "/PieceInfo <</Mine <</Private 11 0 R>>>>", page: "/PieceInfo <</Mine <</Private 12 0 R>>>>"));
        // Entries the format does not define, in dictionaries it does. The bookmarks are read into copies, or are not.
        const string Values = "/Mine2 [11 0 R 12 0 R 13 0 R 10 0 R]";
        Way("its values, in the information", File(tags: "", trailer: " /Info 15 0 R", more: $"<</Title (a) {Values}>>"));
        Way("its values, in the dictionary of names", File(tags: "", catalog: $"/Names <<{Values} /Dests <</Kids [<</Limits [(a) (a)] /Names [(a) [3 0 R /Fit]] {Values}>>] {Values}>>>>"));
        Way("its values, in the settings for layers", File(tags: "", catalog: $"/OCProperties <</OCGs [15 0 R] {Values} /D <<{Values} /AS [<</Event /View /OCGs [15 0 R 16 0 R] {Values}>>]>> /Configs [<<{Values}>>]>>",
            more: [$"<</Type /OCG /Name (a) {Values}>>", $"<</Type /OCMD /OCGs 15 0 R {Values}>>"]));
        Way("its values, in the settings of the viewer and of the marks", File(tags: "", catalog: $"/ViewerPreferences <<{Values}>> /MarkInfo <<{Values}>>"));
        Way("its values, in the labels of the pages", File(tags: "", catalog: $"/PageLabels <</Kids [<</Limits [0 0] /Nums [0 <</S /D {Values}>>] {Values}>>] {Values}>>"));
        Way("its values, in the bookmarks", File(tags: "", catalog: "/Outlines 15 0 R", more: [$"<</Type /Outlines /First 16 0 R /Last 17 0 R /Count 2 {Values}>>", $"<</Title (a) /Parent 15 0 R /Next 17 0 R {Values}>>", $"<</Title (b) /Parent 15 0 R /Prev 16 0 R /A <</S /URI /URI (x) {Values}>>>>"]));
        Way("its values, in actions", File(tags: "", annots: "15 0 R", catalog: $"/AA <</WC <</S /JavaScript /JS (a) {Values}>> {Values}>>", page: $"/AA <<{Values}>>",
            more: $"<</Type /Annot /Subtype /Link /Rect [0 0 9 9] /AA <<{Values}>> /A <</S /URI /URI (x) {Values} /Next [<</S /Named /N /NextPage {Values}>>]>>>>"));
        Way("its values, where a tag should be", File(tags: "/K 15 0 R", root: "3 12 0 R 4 [11 0 R]", more: "<</S /P /P 11 0 R /K [12 0 R 13 0 R 11 0 R]>>"));
        Way("its drawings, where a tag should be", File(tags: "/K [17 0 R]", annots: "15 0 R", more: ["<</Type /Annot /Subtype /Widget /FT /Tx /T (h) /V (x) /F 2 /Rect [0 0 9 9] /AP 17 0 R>>", RawPdf.Stream("/Type /XObject /Subtype /Form /BBox [0 0 9 9]", "BT (MARK-content) Tj ET"u8.ToArray()), "<</N 16 0 R>>"]));
        // Its drawings are an object of their own, which nothing reads.
        Way("its drawing, as the content of a tag", File(tags: "/K [15 0 R 16 0 R 20 0 R]", annots: "17 0 R", more: [$"{Element} <</Type /MCR /Stm 19 0 R /StmOwn 17 0 R /MCID 0>>>>", $"{Element} [<</Type /MCR /Pg 3 0 R /Stm 19 0 R /MCID 0>> <</Type /OBJR /Obj 19 0 R>> {Secret}]>>",
            "<</Type /Annot /Subtype /Widget /FT /Tx /T (h) /V (x) /F 2 /Rect [0 0 9 9] /AP 18 0 R>>", "<</N 19 0 R>>", RawPdf.Stream("/Type /XObject /Subtype /Form /BBox [0 0 9 9]", "/P <</MCID 0>> BDC BT (MARK-content) Tj ET EMC"u8.ToArray()), "<</S /P /P 9 0 R /ActualText (MARK-text) /K <</Type /MCR /Stm 19 0 R /MCID 0>>>>"]));
        Way("a certification", File(tags: "", catalog: "/Perms <</DocMDP 15 0 R>>", annots: "16 0 R", more: ["<</Type /Sig /Name (MARK-signer) /ByteRange [0 0 0 0] /Contents <00>>>", "<</Type /Annot /Subtype /Widget /FT /Sig /T (sig) /V 15 0 R /Rect [0 0 0 0]>>"]));
        return data;
    }

    [Theory]
    [MemberData(nameof(WaysToAField))]
    public static void NothingOfAFieldIsSavedHoweverItIsReached(string way, byte[] file)
    {
        True(Unpacked(Saved(PdfDocument.Open(file))).Contains("MARK", StringComparison.Ordinal), $"{way}: the file has something to look for");
        foreach (bool more in new[] { false, true })
        {
            var doc = PdfDocument.Open(file);
            if (more) _ = doc.Outline.Items.Count;
            if (more) doc.Form!["name"].SetValue("Ada");
            doc.Form!.Flatten();
            byte[] saved = Saved(doc);
            HoldsNoField(saved, way);
            True(!more || Unpacked(saved).Contains("(Ada) Tj", StringComparison.Ordinal), $"{way}: the value that shows is on the page");
            HoldsNoField(Saved(doc), way + ", saved a second time");
            HoldsNoField(Saved(PdfDocument.Open(saved)), way + ", opened and saved again");
            HoldsNoField(Saved(PdfDocument.Merge(doc)), way + ", merged");
            var other = new PdfDocument();
            other.ImportPages(doc);
            HoldsNoField(Saved(other), way + ", imported");
        }
    }

    [Theory]
    [InlineData("form.pdf")]
    [InlineData("form-multiline.pdf")]
    [InlineData("form-objstm.pdf")]
    public static void NothingOfTheFieldsOfAFormOfAnotherProgramIsSaved(string name)
    {
        var doc = PdfDocument.Open(Asset(name));
        foreach (var field in doc.Form!.Fields.Where(field => field.Type == PdfFieldType.Text)) field.SetValue("Ada");
        doc.Form.Flatten();
        HoldsNoField(Saved(doc), name);
    }

    [Fact]
    public static void AFieldOfAPageThatWasRemovedBeforeIsNotSavedEither()
    {
        var doc = PdfDocument.Open(File(tags: "/K 15 0 R", root: "2 15 0 R", catalog: "/Mine2 7 0 R", more: $"{Element} {Secret}>>"));
        doc.AddPage();
        doc.RemovePage(0);
        doc.Form!.Flatten();
        HoldsNoField(Saved(doc), "flattened after the page went");
    }

    [Fact]
    public static void WhatARemovedPageHasDoesNotKeepTheValueOfAField()
    {
        var doc = PdfDocument.Open(File(tags: "", catalog: "/Mine2 11 0 R"));
        var page = doc.AddPage();
        page.Dictionary["Metadata"] = doc.Catalog["Mine2"]!;
        doc.Catalog["OpenAction"] = new PdfArray([page.Ref, new PdfName("Fit")]);
        doc.RemovePage(1);
        doc.Form!.Flatten();
        HoldsNoField(Saved(doc), "flattened after a page went");
    }

    [Fact]
    public static void TheFieldsOfARemovedPageGoWithWhatOnlyTheyHad()
    {
        foreach (string way in new[] { "/Mine2 7 0 R", "/Mine2 11 0 R", "/Mine2 [12 0 R]", "/Mine2 13 0 R", "/Mine2 10 0 R", "/OpenAction <</S /Hide /T 7 0 R>>", "/Names <</Mine 11 0 R>>", "/MarkInfo <</Mine [12 0 R 13 0 R 10 0 R]>>" })
        {
            var doc = PdfDocument.Open(File(tags: "/K 15 0 R", root: "2 15 0 R", catalog: way, more: $"{Element} {Secret}>>"));
            doc.AddPage();
            doc.RemovePage(0);
            HoldsNoField(Saved(doc), way);
        }
    }

    [Fact]
    public static void TheXfaFormThatSettingAFieldTookOutGoesWithTheFieldsOfARemovedPage()
    {
        var doc = PdfDocument.Open(File(tags: "", form: "/XFA 15 0 R", catalog: "/Mine2 15 0 R", more: RawPdf.Stream("", "MARK-xfa"u8.ToArray())));
        doc.Form!["name"].SetValue("Ada");
        doc.AddPage();
        doc.RemovePage(0);
        HoldsNoField(Saved(doc), "the XFA form");
    }

    [Fact]
    public static void WhatAFieldThatStaysSharesWithOneOfARemovedPageStays()
    {
        var doc = PdfDocument.Open(RawPdf.Build("/Root 1 0 R",
            "<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [5 0 R 6 0 R]>>>>", "<</Type /Pages /Kids [3 0 R 4 0 R] /Count 2>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 99 99] /Annots [5 0 R]>>", "<</Type /Page /Parent 2 0 R /MediaBox [0 0 99 99] /Annots [6 0 R]>>",
            "<</Type /Annot /Subtype /Widget /FT /Ch /T (a) /V 7 0 R /Opt 8 0 R /Rect [0 0 9 9] /P 3 0 R /AP <</N 9 0 R>>>>",
            "<</Type /Annot /Subtype /Widget /FT /Ch /T (b) /V 7 0 R /Opt 8 0 R /Rect [0 0 9 9] /P 4 0 R /AP <</N 9 0 R>>>>",
            "(x)", "[(x) (y)]", RawPdf.Stream("/Type /XObject /Subtype /Form /BBox [0 0 9 9]", "0 0 9 9 re S"u8.ToArray())));
        doc.RemovePage(0);
        var saved = PdfDocument.Open(Saved(doc));
        var field = Assert.Single(saved.Form!.Fields);
        Equal("b x 2", $"{field.Name} {field.Value} {field.Options.Count}", "the field that stays:");
        True(field.Dictionary.GetDict("AP")?.Get("N") is PdfStream, "with its drawing");
    }

    /// <summary>What only a removed page has is not saved, so damage in it does not refuse a file that is read strictly.</summary>
    [Fact]
    public static void ARemovedPageIsNotReadForTheFieldsItMayLeadTo()
    {
        string file = Encoding.Latin1.GetString(RawPdf.Build("/Root 1 0 R",
            "<</Type /Catalog /Pages 2 0 R /OpenAction [4 0 R /Fit] /AcroForm <</Fields [5 0 R]>>>>", "<</Type /Pages /Kids [3 0 R 4 0 R] /Count 2 /Mine 6 0 R>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 99 99] /Annots [5 0 R]>>", "<</Type /Page /Parent 2 0 R /MediaBox [0 0 99 99] /Mine 6 0 R>>",
            "<</Type /Annot /Subtype /Widget /FT /Tx /T (a) /Rect [0 0 9 9] /P 3 0 R>>", "[(MARK)]"));
        // The table gives a place for the object where it is not.
        string place = file.IndexOf("6 0 obj", StringComparison.Ordinal).ToString("D10");
        var doc = PdfDocument.Open(Encoding.Latin1.GetBytes(file.Replace(place, (long.Parse(place) + 7).ToString("D10"), StringComparison.Ordinal)), new PdfOpenOptions { Strict = true });
        doc.RemovePage(1);
        doc.Form!.Flatten();
        HoldsNoField(Saved(doc), "flattened");
    }

    [Fact]
    public static void TheDrawingOfAHiddenFieldOfARemovedPageIsNotKeptByATag()
    {
        // Its drawings are an object of their own, and the tag does not say which page it is on.
        var doc = PdfDocument.Open(File(tags: "/K [15 0 R 19 0 R]", annots: "16 0 R", more:
        [
            "<</S /P /P 9 0 R /K <</Type /MCR /Stm 18 0 R /MCID 0>>>>", "<</Type /Annot /Subtype /Widget /FT /Tx /T (h) /V (x) /F 2 /Rect [0 0 9 9] /AP 17 0 R>>", "<</N 18 0 R>>",
            RawPdf.Stream("/Type /XObject /Subtype /Form /BBox [0 0 9 9]", "BT (MARK-content) Tj ET"u8.ToArray()),
            "<</S /P /P 9 0 R /K [<</Type /MCR /Stm 20 0 R /MCID 0>> <</Type /MCR /Stm 18 0 R /MCID 0>>]>>", RawPdf.Stream("/Type /XObject /Subtype /Form /BBox [0 0 9 9]", "BT (stays) Tj ET"u8.ToArray()),
        ]));
        doc.AddPage().Dictionary["Resources"] = new PdfDictionary { ["XObject"] = new PdfDictionary { ["X"] = ((PdfDictionary)doc.Catalog.GetDict("StructTreeRoot")!.GetArray("K")![1]).GetArray("K")![0] is PdfDictionary kid ? kid["Stm"]! : PdfNull.Instance } };
        doc.RemovePage(0);
        byte[] saved = Saved(doc);
        HoldsNoField(saved, "the page is removed");
        var tag = (PdfDictionary)Assert.Single(PdfDocument.Open(saved).Catalog.GetDict("StructTreeRoot")!.GetArray("K")!.Items).Resolve();
        True(((PdfDictionary)Assert.Single(tag.GetArray("K")!.Items).Resolve()).Get("Stm") is PdfStream, "the drawing that is shown keeps its tag");
    }

    [Fact]
    public static void AFieldOfAWrongTypeGoesWithItsPage()
    {
        var doc = PdfDocument.Open(File(tags: "/K 15 0 R", annots: "16 0 R", catalog: "/Mine2 16 0 R", more: ["<</S /P /P 9 0 R /K <</Type /OBJR /Obj 16 0 R>>>>", "<</Type /Field /Subtype /Widget /FT /Tx /T (t) /V (MARK-typed) /Rect [0 0 9 9]>>"]));
        doc.AddPage();
        doc.RemovePage(0);
        HoldsNoField(Saved(doc), "the page is removed");
    }

    // ---- what stays ---------------------------------------------------------------------------------

    /// <summary>
    /// A damaged file can name any object as what a field has: the catalog as its value, and the file was written without
    /// one. Each such object is in its place after the form is flattened, and after the page of the field is removed.
    /// </summary>
    [Theory]
    [InlineData("the catalog", "1 0 R")]
    [InlineData("the tree of the pages", "2 0 R")]
    [InlineData("a page", "3 0 R")]
    [InlineData("the document information", "15 0 R")]
    [InlineData("the root of the tags", "9 0 R")]
    [InlineData("a tag", "16 0 R")]
    [InlineData("the attributes of a tag", "17 0 R")]
    [InlineData("the list of the tags", "18 0 R")]
    [InlineData("the notes of a page", "19 0 R")]
    [InlineData("a note", "20 0 R")]
    [InlineData("the text of a note", "21 0 R")]
    [InlineData("the rich text of a note", "22 0 R")]
    [InlineData("the title of the document", "23 0 R")]
    [InlineData("the metadata", "24 0 R")]
    [InlineData("a bookmark", "26 0 R")]
    [InlineData("the content of a page", "27 0 R")]
    [InlineData("a field of the page that stays", "29 0 R")]
    [InlineData("the value of a field that stays", "30 0 R")]
    [InlineData("the names of the tags", "31 0 R")]
    [InlineData("the private part of the file", "32 0 R")]
    [InlineData("a tree of names", "35 0 R")]
    [InlineData("a part of a tree of names", "36 0 R")]
    [InlineData("a place that has a name", "37 0 R")]
    [InlineData("the layers", "38 0 R")]
    [InlineData("the settings for the layers", "39 0 R")]
    [InlineData("a layer", "40 0 R")]
    [InlineData("the labels of the pages", "41 0 R")]
    [InlineData("a label", "42 0 R")]
    [InlineData("the events of the document", "43 0 R")]
    [InlineData("an action", "44 0 R")]
    [InlineData("a script", "45 0 R")]
    public static void WhatTheDocumentNeedsStaysWhateverAFieldNames(string what, string named)
    {
        foreach (string entry in new[] { "/V", "/DV", "/RV", "/Opt", "/AP", "/AP <</N", "/AP <</N <</a", "/Kids", "/Parent" })
        {
            string text = Encoding.Latin1.GetString(RawPdf.Build("/Root 1 0 R /Info 15 0 R",
                "<</Type /Catalog /Pages 2 0 R /AcroForm 4 0 R /StructTreeRoot 9 0 R /MarkInfo <</Marked true>> /Metadata 24 0 R /Outlines 25 0 R /PieceInfo 32 0 R /Mine 34 0 R /Names <</Dests 35 0 R>> /OCProperties 38 0 R /PageLabels 41 0 R /AA 43 0 R>>",
                "<</Type /Pages /Kids [3 0 R 28 0 R] /Count 2>>", "<</Type /Page /Parent 2 0 R /MediaBox [0 0 99 99] /Contents 27 0 R /Annots 19 0 R /StructParents 0>>",
                "<</Fields [5 0 R 29 0 R]>>",
                $"<</Type /Annot /Subtype /Widget /FT /Tx /T (a) /Rect [0 0 9 9] /P 28 0 R /F 2 {entry} {(entry == "/Kids" ? $"[{named}]" : named)}{(entry.EndsWith("/N") ? ">>" : entry.EndsWith("/a") ? ">> >>" : "")}>>",
                "null", "null", "null", "<</Type /StructTreeRoot /K [16 0 R] /ParentTree 18 0 R /IDTree 31 0 R>>", "null", "null", "null", "null", "null",
                "<</Title 23 0 R>>", "<</S /P /P 9 0 R /Pg 3 0 R /K 0 /A 17 0 R /ID (a)>>", "<</O /Layout /Placement /Block>>", "<</Nums [0 [16 0 R]]>>",
                "[20 0 R 29 0 R]", "<</Type /Annot /Subtype /FreeText /Rect [0 0 9 9] /Contents 21 0 R /RC 22 0 R /OC 40 0 R>>", "(note)", RawPdf.Stream("", "<p>rich</p>"u8.ToArray()), "(title)",
                RawPdf.Stream("/Type /Metadata /Subtype /XML", "<x/>"u8.ToArray()), "<</Type /Outlines /First 26 0 R /Last 26 0 R /Count 1>>", "<</Title (mark) /Parent 25 0 R /Dest [3 0 R /Fit]>>",
                RawPdf.Stream("", "/P <</MCID 0>> BDC EMC"u8.ToArray()), "<</Type /Page /Parent 2 0 R /MediaBox [0 0 99 99] /Annots [5 0 R]>>",
                "<</Type /Annot /Subtype /Widget /FT /Tx /T (b) /V 30 0 R /Rect [0 0 9 9] /P 3 0 R /AP <</N 33 0 R>>>>", "(value)", "<</Names [(a) 16 0 R]>>", "<</Mine <</Private (x)>>>>",
                RawPdf.Stream("/Type /XObject /Subtype /Form /BBox [0 0 9 9]", "0 0 9 9 re S"u8.ToArray()), "<</A (own)>>",
                "<</Kids [36 0 R]>>", "<</Limits [(a) (a)] /Names [(a) 37 0 R]>>", "[3 0 R /Fit]", "<</OCGs [40 0 R] /D 39 0 R>>", "<</Order [40 0 R]>>", "<</Type /OCG /Name (layer)>>",
                "<</Nums [0 42 0 R]>>", "<</S /D /P (A)>>", "<</WC 44 0 R>>", "<</S /JavaScript /JS 45 0 R>>", "(script)"));
            foreach (bool flatten in new[] { true, false })
            {
                var doc = PdfDocument.Open(Encoding.Latin1.GetBytes(text));
                string how = $"{what} as {entry}, {(flatten ? "flattened" : "the page is removed")}";
                if (flatten) doc.Form!.Flatten(); else doc.RemovePage(1);
                var saved = PdfDocument.Open(Saved(doc));
                Equal(flatten ? 2 : 1, saved.Pages.Count, how + ", pages:");
                Equal("title", saved.Info.Title, how + ", title:");
                True(saved.Catalog.Get("Metadata") is PdfStream && saved.Catalog.ContainsKey("PieceInfo") && saved.Catalog.ContainsKey("Mine"), how + ", metadata");
                Equal("mark", Assert.Single(saved.Outline.Items).Title, how + ", bookmark:");
                True(saved.Pages[0].Dictionary.Get("Contents") is PdfStream or PdfArray, how + ", content");
                True(((PdfDictionary?)saved.Catalog.GetDict("Names")?.GetDict("Dests")?.GetArray("Kids")?[0])?.GetArray("Names")?[1] is PdfArray { Count: 2 }, how + ", name");
                Equal("layer", (saved.Catalog.GetDict("OCProperties")?.GetDict("D")?.GetArray("Order")?[0] as PdfDictionary)?.GetText("Name"), how + ", layer:");
                Equal("A", (saved.Catalog.GetDict("PageLabels")?.GetArray("Nums")?[1] as PdfDictionary)?.GetText("P"), how + ", label:");
                Equal("script", saved.Catalog.GetDict("AA")?.GetDict("WC")?.GetText("JS"), how + ", action:");
                var annotations = saved.Pages[0].Dictionary.GetArray("Annots")!;
                Equal(flatten ? 1 : 2, annotations.Count, how + ", annotations:");
                var note = (PdfDictionary)annotations[0];
                True(note.GetText("Contents") == "note" && note.Get("RC") is PdfStream, how + ", note");
                if (!flatten) Equal("value", saved.Form!.FindField("b")?.Value, how + ", value:");
                var root = saved.Catalog.GetDict("StructTreeRoot")!;
                var tag = (PdfDictionary)Assert.Single(root.GetArray("K")!.Items).Resolve();
                Equal("P 0 Layout", $"{tag.GetName("S")} {tag.GetInt("K", -1)} {tag.GetDict("A")?.GetName("O")}", how + ", tag:");
                True(ReferenceEquals(root.GetDict("ParentTree")!.GetArray("Nums")![1] is PdfArray list ? list[0] : null, tag) && ReferenceEquals(root.GetDict("IDTree")?.GetArray("Names")?[1], tag), how + ", what leads to the tag");
            }
        }
    }

    [Fact]
    public static void ADrawingThatSomethingElseShowsStays()
    {
        string stamp = "<</Type /Annot /Subtype /Stamp /Rect [0 0 9 9] /AP <</N 14 0 R>>>>";
        var doc = PdfDocument.Open(File(tags: "", annots: "15 0 R", page: "/Mine2 14 0 R", more: stamp));
        doc.Form!.Flatten();
        var saved = PdfDocument.Open(Saved(doc));
        var kept = (PdfDictionary)Assert.Single(saved.Pages[0].Dictionary.GetArray("Annots")!.Items).Resolve();
        True(kept.GetDict("AP")?.Get("N") is PdfStream, "the stamp has its drawing");
        // The drawing of a field that is hidden, which a page shows as a picture of its own.
        doc = PdfDocument.Open(File(tags: "", ofPage: "/Mine <</Resources <</XObject <</X 10 0 R>>>>>>"));
        doc.Form!.Flatten();
        True(Unpacked(Saved(doc)).Contains("MARK-drawing", StringComparison.Ordinal), "what is drawn elsewhere stays");
    }

    [Fact]
    public static void WhatADamagedFileNamesAsAFieldAndCannotDoWithoutStays()
    {
        var doc = PdfDocument.Open(File(tags: "/K 15 0 R", form: "/Mine 1", name: "/Parent 1 0 R /Kids [3 0 R 9 0 R 15 0 R]", more: "<</Type /StructElem /S /P /P 9 0 R>>"));
        doc.Form!.Flatten();
        var saved = PdfDocument.Open(Saved(doc));
        Assert.Single(saved.Pages);
        Equal("P", saved.Catalog.GetDict("StructTreeRoot")!.GetDict("K")!.GetName("S"), "the tag:");
        // A note that the page keeps, listed as a field.
        doc = PdfDocument.Open(File(tags: "", catalog: "/Mine2 15 0 R", annots: "15 0 R", fields: "15 0 R", more: "<</Subtype /Text /Contents (a) /Rect [0 0 9 9]>>"));
        doc.Form!.Flatten();
        saved = PdfDocument.Open(Saved(doc));
        True(ReferenceEquals(saved.Catalog.Get("Mine2"), Assert.Single(saved.Pages[0].Dictionary.GetArray("Annots")!.Items).Resolve()), "what leads to the note leads to it still");
    }

    [Fact]
    public static void TheRootOfTheTagsStaysThatIsTheFormToo()
    {
        var doc = PdfDocument.Open(RawPdf.Build("/Root 1 0 R", "<</Type /Catalog /Pages 2 0 R /StructTreeRoot 4 0 R /AcroForm 4 0 R>>", "<</Type /Pages /Kids [3 0 R] /Count 1>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 99 99] /Annots [5 0 R]>>", "<</Fields [5 0 R] /K <</S /P /K 0 /Pg 3 0 R>>>>", "<</Type /Annot /Subtype /Widget /FT /Tx /T (a) /V (MARK) /F 2 /Rect [0 0 9 9]>>"));
        doc.Form!.Flatten();
        byte[] saved = Saved(doc);
        HoldsNoField(saved, "flattened");
        Equal("P", PdfDocument.Open(saved).Catalog.GetDict("StructTreeRoot")?.GetDict("K")?.GetName("S"), "the tag:");
    }

    [Fact]
    public static void WhatARemovedPageListsAmongItsNotesAndIsNoneStays()
    {
        var doc = PdfDocument.Open(RawPdf.Build("/Root 1 0 R /Info 5 0 R", "<</Type /Catalog /Pages 2 0 R /StructTreeRoot 6 0 R>>", "<</Type /Pages /Kids [3 0 R 4 0 R] /Count 2>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 99 99] /StructParents 0>>", "<</Type /Page /Parent 2 0 R /MediaBox [0 0 99 99] /Annots [5 0 R 6 0 R 7 0 R]>>",
            "<</Title (title)>>", "<</K 7 0 R /ParentTree <</Nums [0 [7 0 R]]>>>>", "<</S /P /P 6 0 R /Pg 3 0 R /K 0>>"));
        doc.RemovePage(1);
        var saved = PdfDocument.Open(Saved(doc));
        Equal("title P", $"{saved.Info.Title} {saved.Catalog.GetDict("StructTreeRoot")?.GetDict("K")?.GetName("S")}", "the title and the tag:");
    }

    [Fact]
    public static void TheContentOfADrawingThatIsShownStaysInItsTag()
    {
        var doc = PdfDocument.Open(File(tags: "/K 15 0 R", more: "<</S /P /P 9 0 R /K <</Type /MCR /Pg 3 0 R /Stm 14 0 R /MCID 0>>>>"));
        doc.Form!.Flatten();
        True(doc.Catalog.GetDict("StructTreeRoot")!.GetDict("K")!.GetDict("K")?.Get("Stm") is PdfStream, "the tag leads to the drawing");
    }

    [Fact]
    public static void ARefusedFlattenLeavesTheTagsAsTheyAre()
    {
        byte[] file = File(tags: "/K 15 0 R", root: "0 15 0 R", name: "/V <FEFF6F22>", more: $"{Element} <</Type /OBJR /Obj 5 0 R>>>>");
        byte[] Bytes(bool flatten)
        {
            var doc = PdfDocument.Open(file);
            doc.Reproducible = true;
            _ = doc.Form;
            if (flatten) Assert.Throws<PdfNotSupportedException>(doc.Form!.Flatten);
            return doc.ToArray();
        }
        Assert.Equal(Bytes(false), Bytes(true));
    }

    [Fact]
    public static void AnActionThatNamedAFieldHasNoGapInItsList()
    {
        var doc = PdfDocument.Open(File(tags: "", catalog: "/OpenAction <</S /Hide /T [7 0 R (name)]>>"));
        doc.Form!.Flatten();
        Equal("name", ((PdfString)Assert.Single(doc.Catalog.GetDict("OpenAction")!.GetArray("T")!.Items)).ToText(), "what the action names:");
    }

    // ---- the tags -----------------------------------------------------------------------------------

    private static PdfDocument Flattened(byte[] file, string? name = "Ada")
    {
        var doc = PdfDocument.Open(file);
        if (name is not null) doc.Form!["name"].SetValue(name);
        doc.Form!.Flatten();
        byte[] saved = Saved(doc);
        HoldsNoField(saved, "flattened");
        TestOutput.Record(saved);
        return PdfDocument.Open(saved);
    }

    /// <summary>The page's operators, on one line.</summary>
    private static string Content(PdfDocument doc)
    {
        var content = doc.Pages[0].Dictionary.Get("Contents");
        var parts = content is PdfArray several ? several.Items.Select(item => (PdfStream)item.Resolve()) : [(PdfStream)content!];
        return Regex.Replace(string.Join(' ', parts.Select(part => Encoding.Latin1.GetString(part.Decode()))), @"\s+", " ");
    }

    /// <summary>What the page's own list has for a number of marked content.</summary>
    private static PdfObject TagOf(PdfDocument doc, int mcid)
    {
        var root = doc.Catalog.GetDict("StructTreeRoot")!;
        int key = doc.Pages[0].Dictionary.GetInt("StructParents", -1);
        var nodes = new List<PdfDictionary> { root.GetDict("ParentTree")! };
        for (int i = 0; i < nodes.Count; i++)
        {
            nodes.AddRange(nodes[i].GetArray("Kids")?.Items.Select(kid => (PdfDictionary)kid.Resolve()) ?? []);
            if (nodes[i].GetArray("Nums") is not { } nums) continue;
            if (nodes[i].GetArray("Limits") is { } limits) True(limits.Number(0) == nums.Number(0) && limits.Number(1) == nums.Number(nums.Count - 2), "the limits are those of the list");
            for (int at = 0; at < nums.Count; at += 2) if (nums.Number(at) == key) return ((PdfArray)nums[at + 1])[mcid];
        }
        throw new InvalidOperationException("The page is not in the list.");
    }

    private const string Name = "<</Type /OBJR /Obj 5 0 R /Pg 3 0 R>>";

    [Fact]
    public static void TheValueIsReadInTheTagOfItsField()
    {
        var doc = Flattened(File(tags: "/K 15 0 R", root: "0 15 0 R", more: $"{Element} {Name} /Alt (Your name) /ActualText (MARK-old)>>"));
        var tag = doc.Catalog.GetDict("StructTreeRoot")!.GetDict("K")!;
        Equal("Form", tag.GetName("S"), "its type:");
        Equal(0, tag.GetInt("K", -1), "its content:");
        True(ReferenceEquals(tag, TagOf(doc, 0)), "the list leads back to it");
        // Read in place of the value, it would hide it.
        True(!tag.ContainsKey("Alt"), "no text stands for the value");
        var print = tag.GetDict("A")!;
        Equal("PrintField tv Your name", $"{print.GetName("O")} {print.GetName("Role")} {print.GetText("Desc")}", "what it says of the field:");
        Assert.Matches(@"/Form <</MCID 0>> BDC q [^/]+ cm /UbX1 Do Q EMC", Content(doc));
        // The password field has no tag, and draws its border.
        Assert.Matches(@"/Artifact BMC q [^/]+ cm /UbX2 Do Q EMC", Content(doc));
    }

    [Fact]
    public static void WhatIsNotShownIsNotInTheTags()
    {
        string tags = "/K [15 0 R 16 0 R 17 0 R 18 0 R]";
        var doc = Flattened(File(tags: tags, root: "0 15 0 R 1 16 0 R 2 17 0 R", more:
        [
            $"{Element} {Name}>>", $"{Element} <</Type /OBJR /Obj 6 0 R>> /Lang (de)>>", $"{Element} {Secret} /Alt (For the office)>>",
            "<</Type /StructElem /S /TD /P 9 0 R /K <</Type /OBJR /Obj 7 0 R>>>>",
        ]), name: "Ada Lovelace, Countess of Lovelace, 12 St James's Square, London");
        var kids = doc.Catalog.GetDict("StructTreeRoot")!.GetArray("K")!.Items.Select(kid => (PdfDictionary)kid.Resolve()).ToList();
        // The hidden field's tag went. The cell of a table stays, empty.
        Equal("Form Form TD", string.Join(' ', kids.Select(kid => kid.GetName("S"))), "the tags:");
        True(!kids[2].ContainsKey("K"), "the cell is empty");
        // The drawing holds what is cut off on the page too, so the tooltip is read in its place.
        Equal("Your name", kids[0].GetText("Alt"), "in place of a value that is cut off:");
        Equal("Your code", kids[1].GetText("Alt"), "in place of a password:");
        True(!Unpacked(Saved(doc)).Contains("For the office", StringComparison.Ordinal), "the hidden field's description went");
    }

    /// <summary>
    /// NUXPDF-167: a tag that names the drawing of a hidden field as its content, by a number in the drawing, goes with the
    /// field. Left without the drawing, the reference would name the content of the page that has the number.
    /// </summary>
    [Theory]
    [InlineData("<</Type /MCR /Pg 3 0 R /Stm 10 0 R /MCID 0>>")]
    [InlineData("<</Type /MCR /Pg 3 0 R /Stm 10 0 R /StmOwn 7 0 R /MCID 0>>")]
    [InlineData("[<</Type /OBJR /Obj 7 0 R>> <</Type /MCR /Pg 3 0 R /Stm 10 0 R /MCID 0>>]")]
    public static void ATagOfTheDrawingOfAHiddenFieldNamesNoContentOfThePage(string content)
    {
        var doc = Flattened(File(tags: "/K [15 0 R 16 0 R]", root: "0 [15 0 R]", ofPage: "/Contents 17 0 R /StructParents 0", more:
        [
            "<</Type /StructElem /S /P /P 9 0 R /Pg 3 0 R /K 0>>", $"{Element} {content} /Alt (For the office)>>",
            RawPdf.Stream("", "/P <</MCID 0>> BDC 0 0 9 9 re f EMC"u8.ToArray()),
        ]));
        var kids = doc.Catalog.GetDict("StructTreeRoot")!.Get("K");
        var left = (kids as PdfArray)?.Items.Select(kid => (PdfDictionary)kid.Resolve()).ToList() ?? [(PdfDictionary)kids!];
        Equal("P", string.Join(' ', left.Select(kid => kid.GetName("S"))), "the tags:");
        True(!Unpacked(Saved(doc)).Contains("/MCR", StringComparison.Ordinal), "nothing refers to the drawing");
    }

    [Fact]
    public static void TheNameOfATagThatWentIsNotListed()
    {
        var doc = Flattened(File(tags: "/K [15 0 R 16 0 R] /IDTree <</Names [(a) 15 0 R (b) 16 0 R]>>", more: [$"{Element} {Secret} /ID (a)>>", $"{Element} {Name} /ID (b)>>"]));
        Equal(2, doc.Catalog.GetDict("StructTreeRoot")!.GetDict("IDTree")!.GetArray("Names")!.Count, "entries of one name and its tag:");
    }

    /// <summary>The tag of a field can name the content in its drawing too. The drawing is content of the page afterwards, and is read once.</summary>
    [Fact]
    public static void ADrawingWithATagInItIsReadOnce()
    {
        const string InIt = "<</Type /MCR /Pg 3 0 R /Stm 16 0 R /MCID 0>>", Other = "<</Type /MCR /Pg 3 0 R /Stm 17 0 R /MCID 0>>";
        const string Form = "/Type /XObject /Subtype /Form /BBox [0 0 200 20]";
        var doc = PdfDocument.Open(File(tags: "/K 15 0 R", root: "0 15 0 R 1 [15 0 R]", name: "/V (Eva) /AP <</N 16 0 R>>", ofPage: "/Mine 1 /Resources <</XObject <</Other 17 0 R>>>>",
            more: [$"{Element} [{InIt} {Name} {Other}]>>", RawPdf.Stream(Form + " /StructParents 1", "/Span <</MCID 0>> BDC 0 0 9 9 re f EMC"u8.ToArray()), RawPdf.Stream(Form, "/Span <</MCID 0>> BDC 0 0 9 9 re f EMC"u8.ToArray())]));
        doc.Form!.Flatten();
        doc = PdfDocument.Open(Saved(doc));
        var kids = doc.Catalog.GetDict("StructTreeRoot")!.GetDict("K")!.GetArray("K")!;
        Equal("page stream", string.Join(' ', kids.Items.Select(kid => kid.Resolve() is PdfNumber ? "page" : "stream")), "the drawing and the other content:");
    }

    /// <summary>A private entry names a drawing of a field, and the field has the list of its drawings as an object of its own.</summary>
    [Fact]
    public static void ADrawingInAListOfItsOwnGoesWithTheField()
    {
        foreach (bool flatten in new[] { true, false })
        {
            var doc = PdfDocument.Open(File(tags: "", catalog: "/Mine [1 16 0 R]", annots: "17 0 R", fields: "17 0 R", more:
            [
                "<</N 16 0 R>>", RawPdf.Stream("/Type /XObject /Subtype /Form /BBox [0 0 9 9]", "BT (MARK-ap) Tj ET"u8.ToArray()),
                "<</Type /Annot /Subtype /Widget /FT /Tx /T (h) /F 2 /Rect [0 0 9 9] /AP 15 0 R>>",
            ]));
            if (flatten) doc.Form!.Flatten();
            else
            {
                doc.AddPage();
                doc.RemovePage(0);
            }
            HoldsNoField(Saved(doc), flatten ? "flattened" : "removed");
        }
    }

    /// <summary>A damaged file can give a field what an attachment has for its files. The attachment keeps them.</summary>
    [Fact]
    public static void AnAttachmentIsNoDrawingOfAField()
    {
        var doc = PdfDocument.Open(File(tags: "", catalog: "/Names <</EmbeddedFiles <</Names [(a.txt) <</Type /Filespec /F (a.txt) /EF 15 0 R>>]>>>>", annots: "17 0 R", fields: "17 0 R", more:
            ["<</F 16 0 R>>", RawPdf.Stream("/Type /EmbeddedFile", "attached"u8.ToArray()), "<</Type /Annot /Subtype /Widget /FT /Tx /T (h) /F 2 /Rect [0 0 9 9] /AP 15 0 R>>"]));
        doc.Form!.Flatten();
        True(Unpacked(Saved(doc)).Contains("attached", StringComparison.Ordinal), "the attachment is still in the file");
    }

    [Fact]
    public static void AFieldInNoTagButTheRootIsDecoration()
    {
        var doc = Flattened(File(tags: $"/K {Name}"));
        True(!doc.Catalog.GetDict("StructTreeRoot")!.ContainsKey("K"), "the root holds nothing");
        Assert.Matches(@"/Artifact BMC q [^/]+ cm /UbX1 Do Q EMC", Content(doc));
    }

    [Fact]
    public static void AValueThatIsCutOffIsNotReadWhereNoTextStandsForIt()
    {
        var doc = Flattened(File(tags: "/K 15 0 R", root: "0 15 0 R", more: $"<</S /P /P 9 0 R /Pg 3 0 R /K {Name}>>"), name: new string('m', 60));
        True(!doc.Catalog.GetDict("StructTreeRoot")!.GetDict("K")!.ContainsKey("K"), "the paragraph has no content");
        True(!Content(doc).Contains("MCID", StringComparison.Ordinal), "nothing is content of a tag");
    }

    [Fact]
    public static void AValueInAHiddenLayerIsNotInTheTags()
    {
        foreach (bool hidden in new[] { true, false })
        {
            var doc = Flattened(File(tags: "/K 15 0 R", root: "0 15 0 R", name: "/OC 16 0 R",
                catalog: $"/OCProperties <</OCGs [16 0 R] /D <</{(hidden ? "OFF" : "ON")} [16 0 R]>>>>", more: [$"{Element} {Name}>>", "<</Type /OCG /Name (a)>>"]));
            Equal(!hidden, doc.Catalog.GetDict("StructTreeRoot")!.ContainsKey("K") && doc.Catalog.GetDict("StructTreeRoot")!.GetDict("K") is not null, "the tag is there:");
            Assert.Matches((hidden ? "/Artifact BMC" : "/Form <</MCID 0>> BDC") + " /OC /UbL1 BDC q [^/]+ cm /UbX1 Do Q EMC EMC", Content(doc));
        }
    }

    /// <summary>A layer can be hidden by the state all layers begin with, by what is said of its use, or as a group; a value in one that may be is not read out.</summary>
    [Theory]
    [InlineData("/BaseState /OFF", "", false)]
    [InlineData("/BaseState /OFF /ON [16 0 R]", "", true)]
    [InlineData("", "/Usage <</View <</ViewState /OFF>>>>", true)]
    [InlineData("/AS [<</Event /View /OCGs [16 0 R] /Category [/View]>>]", "/Usage <</View <</ViewState /OFF>>>>", false)]
    [InlineData("/AS [<</Event /Export /OCGs [16 0 R] /Category [/Export]>>]", "/Usage <</Export <</ExportState /OFF>>>>", true)]
    [InlineData("", "/Usage <</View <</ViewState /ON>> /Print <</PrintState /OFF>>>>", true)]
    [InlineData("/AS [<</Event /View /OCGs [16 0 R] /Category [/Zoom]>>]", "/Usage <</Zoom <</min 4>>>>", false)]
    [InlineData("/AS [<</Event /View /OCGs [16 0 R] /Category [/Language]>>]", "/Usage <</Language <</Lang (de)>>>>", false)]
    [InlineData("/AS [<</Event /View /OCGs [16 0 R] /Category [/User]>>]", "/Usage <</User <</Type /Ind /Name (a)>>>>", false)]
    [InlineData("/AS [<</Event /View /OCGs [16 0 R] /Category [/Print]>>]", "/Usage <</Print <</PrintState /OFF>>>>", false)]
    [InlineData("/AS [<</Event /View /OCGs [16 0 R] /Category [/Export]>>]", "/Usage <</Export <</ExportState /OFF>>>>", false)]
    [InlineData("/AS [<</Event /Print /OCGs [16 0 R] /Category [/Print]>>]", "/Usage <</Print <</PrintState /OFF>>>>", true)]
    [InlineData("/AS [<</Event /View /OCGs [16 0 R] /Category [/View]>>]", "/Usage <</View <</ViewState /ON>>>>", true)]
    // Only the categories that the settings name count.
    [InlineData("/AS [<</Event /View /OCGs [16 0 R] /Category [/View]>>]", "/Usage <</View <</ViewState /ON>> /Print <</PrintState /OFF>> /Export <</ExportState /OFF>>>>", true)]
    [InlineData("/AS [<</Event /View /OCGs [16 0 R] /Category [/View]>>]", "/Usage <</Zoom <</min 4>> /Language <</Lang (de)>> /User <</Type /Ind /Name (a)>>>>", true)]
    [InlineData("/AS [<</Event /View /OCGs [16 0 R] /Category [/View]>> <</Event /View /OCGs [16 0 R] /Category [/Print]>>]", "/Usage <</Print <</PrintState /OFF>>>>", false)]
    [InlineData("/AS [<</Event /View /OCGs [16 0 R]>>]", "/Usage <</Print <</PrintState /OFF>>>>", false)]
    [InlineData("", "/Usage <</Zoom <</min 4>>>>", true)]
    [InlineData("", "group", true)]
    [InlineData("/OFF [16 0 R]", "group", false)]
    [InlineData("", "group /P /AllOff", false)]
    [InlineData("", "group /P /AnyOff", false)]
    [InlineData("", "group /P /AllOn", true)]
    [InlineData("", "group /VE [/Not 16 0 R]", false)]
    public static void AValueIsReadOnlyWhereItsLayerIsShown(string settings, string layer, bool read)
    {
        bool group = layer.StartsWith("group", StringComparison.Ordinal);
        foreach (string groups in group ? new[] { "16 0 R", "[16 0 R]" } : [""])
        {
            var doc = Flattened(File(tags: "/K 15 0 R", root: "0 15 0 R", name: $"/OC {(group ? 17 : 16)} 0 R", catalog: $"/OCProperties <</OCGs [16 0 R] /D <<{settings}>>>>",
                more: [$"{Element} {Name}>>", $"<</Type /OCG /Name (a) {(group ? "" : layer)}>>", group ? $"<</Type /OCMD /OCGs {groups} {layer[5..]}>>" : "null"]));
            Equal(read, Content(doc).Contains("/Form <</MCID 0>> BDC /OC /UbL1", StringComparison.Ordinal), $"{settings} {layer}: the value is in the tag:");
        }
    }

    [Fact]
    public static void NewContentIsNumberedAfterThatOfThePage()
    {
        // The page has two pieces of content, and the tree has its list in a node below, with keys up to 7.
        string paragraph = "<</Type /StructElem /S /P /P 9 0 R /Pg 3 0 R /K [0 1 16 0 R]>>";
        var doc = Flattened(File(tags: "/K 15 0 R /ParentTree <</Kids [<</Limits [0 0] /Nums [0 16 0 R]>> <</Limits [7 7] /Nums [7 [15 0 R 15 0 R]]>>]>> /ParentTreeNextKey 8",
            page: "/StructParents 7", more: [paragraph, $"<</S /Form /P 15 0 R /K {Name}>>"]));
        var root = doc.Catalog.GetDict("StructTreeRoot")!;
        var form = (PdfDictionary)root.GetDict("K")!.GetArray("K")![2];
        Equal(2, form.GetDict("K")!.GetInt("MCID", -1), "the number:");
        True(ReferenceEquals(form.GetDict("K")!.Get("Pg"), doc.Pages[0].Dictionary), "the content says which page it is on");
        True(ReferenceEquals(form, TagOf(doc, 2)), "the list leads to the tag");
        Equal(1, root.GetDict("ParentTree")!.GetArray("Kids")!.Count, "the node of the field alone went:");
    }

    [Fact]
    public static void APageWithoutAListGetsOneWithTheNextKey()
    {
        var doc = Flattened(File(tags: "/K 15 0 R /ParentTree <</Kids [<</Limits [0 9] /Nums [0 15 0 R 9 15 0 R]>>]>>", more: $"<</S /Document /K [<</S /Form /K {Name}>>]>>"));
        Equal(10, doc.Pages[0].Dictionary.GetInt("StructParents", -1), "the key:");
        var form = doc.Catalog.GetDict("StructTreeRoot")!.GetDict("K")!.Get("K") as PdfDictionary;
        True(form is not null && ReferenceEquals(form, TagOf(doc, 0)), "a tag that was written into another is an object now, and the list leads to it");
    }

    /// <summary>The number is one that a list without a limit would be filled up to at once, so the test fails then, and does not hang.</summary>
    [Fact]
    public static void ANumberFarBeyondTheListIsNotFilledUpTo()
    {
        var doc = Flattened(File(tags: "/K 15 0 R", root: "0 15 0 R", more: $"{Element} [200000 {Name}]>>"));
        Equal(200000, doc.Catalog.GetDict("StructTreeRoot")!.GetDict("K")!.GetInt("K"), "what is left of the tag:");
        Assert.Matches(@"/Artifact BMC q [^/]+ cm /UbX1 Do", Content(doc));
    }

    /// <summary>The limit is one for all pages: each of many could have a list up to it, 1.3 GB for 10,000 pages.</summary>
    [Fact]
    public static void NumbersFarBeyondTheListsOfManyPagesAreNotFilledUpTo()
    {
        const int n = 40;
        var doc = PdfDocument.Open(RawPdf.Build("/Root 1 0 R",
        [
            "<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [4 0 R] /DA (/Helv 10 Tf 0 g)>> /StructTreeRoot 3 0 R>>", $"<</Type /Pages /Count {n} /Kids [{string.Join(' ', Enumerable.Range(0, n).Select(i => $"{6 + i} 0 R"))}]>>",
            $"<</Type /StructTreeRoot /K <</S /Form /K [<</Type /OBJR /Obj 4 0 R>> {string.Join(' ', Enumerable.Range(0, n).Select(i => $"<</Type /MCR /Pg {6 + i} 0 R /MCID 9999>>"))}]>>>>",
            "<</Type /Annot /Subtype /Widget /FT /Tx /T (a) /V (b) /Rect [0 0 9 9] /AP <</N 5 0 R>>>>", RawPdf.Stream("/Type /XObject /Subtype /Form /BBox [0 0 9 9]", "0 0 9 9 re S"u8.ToArray()),
            .. Enumerable.Repeat("<</Type /Page /Parent 2 0 R /MediaBox [0 0 99 99] /Annots [4 0 R]>>", n),
        ]));
        doc.Form!.Flatten();
        int filled = doc.Catalog.GetDict("StructTreeRoot")!.GetDict("ParentTree")!.GetArray("Nums")!.Items.Select(item => item.Resolve()).OfType<PdfArray>().Sum(slots => slots.Count);
        True(filled is > 9_999 and <= 51_000, $"the lists have {filled} entries");
    }

    [Fact]
    public static void ContentThatTheListLacksIsNotNumberedAgain()
    {
        // The page has content 0 to 5, and its list knows of the first alone.
        var doc = Flattened(File(tags: "/K [15 0 R 16 0 R]", page: "/StructParents 7", root: "7 [15 0 R]", more: ["<</S /P /P 9 0 R /Pg 3 0 R /K [0 5]>>", $"{Element} {Name}>>"]));
        Equal(6, ((PdfDictionary)doc.Catalog.GetDict("StructTreeRoot")!.GetArray("K")![1]).GetInt("K", -1), "the number:");
        True(((PdfDictionary)TagOf(doc, 6)).GetName("S") == "Form", "the list leads to the tag");
    }

    /// <summary>A damaged file can give a note the number of a field that goes.</summary>
    [Fact]
    public static void ANoteWithTheNumberOfAFieldKeepsItsTag()
    {
        var doc = Flattened(File(tags: "/K [15 0 R]", root: "2 15 0 R", annots: "16 0 R", more: ["<</S /Annot /P 9 0 R /Pg 3 0 R /K <</Type /OBJR /Obj 16 0 R>>>>", "<</Type /Annot /Subtype /Text /Contents (a) /Rect [0 0 9 9] /StructParent 2>>"]));
        var nums = doc.Catalog.GetDict("StructTreeRoot")!.GetDict("ParentTree")!.GetArray("Nums")!;
        True(nums.Number(0) == 2 && nums[1] is PdfDictionary tag && tag.GetName("S") == "Annot", "the number leads to the tag of the note");
    }

    /// <summary>A file can have a field twice, and what is cut off is noted of the first.</summary>
    [Fact]
    public static void AValueThatIsCutOffIsNotReadInTheTagOfASecondEntryOfItsField()
    {
        var doc = Flattened(File(tags: "/K 15 0 R", annots: "16 0 R", fields: "16 0 R", more: ["<</S /P /P 9 0 R /Pg 3 0 R /K <</Type /OBJR /Obj 16 0 R>>>>", "<</Type /Annot /Subtype /Widget /FT /Tx /T (name) /Rect [20 80 220 100] /F 4>>"]), name: new string('m', 60));
        True(!Content(doc).Contains("MCID", StringComparison.Ordinal), "nothing is content of a tag");
    }

    /// <summary>Each of these took the square of the number of its fields, tags or layers: 5 to 13 seconds for 40,000.</summary>
    [Fact]
    public static void ManyPlacesTagsAndLayersAreFlattenedAtOnce()
    {
        const int n = 40000;
        string Each(Func<int, string> of) => string.Join(' ', Enumerable.Range(0, n).Select(of));
        byte[][] files =
        [
            // As many as show the fault, and no more: each tag would be given each drawing.
            File(tags: $"/K [{string.Join(' ', Enumerable.Repeat($"<</S /Form /K {Name}>>", 2000))}]", annots: string.Join(' ', Enumerable.Repeat("5 0 R", 2000))),
            // A value that is cut off and has no text to stand for it is asked for by each tag, and put into none.
            File(tags: $"/K [{Each(_ => $"<</S /P /K {Name}>>")}]", annots: Each(_ => "5 0 R")),
            File(tags: "/K 15 0 R", annots: Each(i => $"{16 + i} 0 R"), catalog: $"/OCProperties <</OCGs [] /D <</OFF [{Each(i => $"{16 + n + i} 0 R")}]>>>>",
                more: ["<</S /P>>", .. Enumerable.Range(0, n).Select(i => $"<</Type /Annot /Subtype /Widget /FT /Tx /Rect [0 0 9 9] /OC {16 + n + i} 0 R /AP <</N 14 0 R>>>>"), .. Enumerable.Repeat("<</Type /OCG /Name (a)>>", n)]),
        ];
        for (int i = 0; i < files.Length; i++)
        {
            var doc = PdfDocument.Open(files[i]);
            doc.Form!["name"].SetValue(i == 1 ? new string('m', 60) : "Ada");
            var watch = Stopwatch.StartNew();
            doc.Form.Flatten();
            InTime(watch.ElapsedMilliseconds < 5000, $"flattening file {i} took {watch.ElapsedMilliseconds} ms");
            // The page has the field in its own list too.
            if (i == 0) Equal(2001, ((PdfArray)doc.Catalog.GetDict("StructTreeRoot")!.GetDict("ParentTree")!.GetArray("Nums")![1]).Count, "each drawing is in one tag:");
        }
    }

    [Fact]
    public static void ATickedBoxSaysThatItIsAndASignatureIsNoForm()
    {
        const string Box = "<</Type /Annot /Subtype /Widget /FT /Btn /T (box) /TU (Yes) /AS /On /Rect [0 0 9 9] /F 4 /AP <</N <</On 14 0 R>>>>>>";
        const string Signature = "<</Type /Annot /Subtype /Widget /FT /Sig /T (sig) /Rect [0 0 9 9] /F 4 /AP <</N 14 0 R>>>>";
        var doc = Flattened(File(tags: "/K [15 0 R 16 0 R] /RoleMap <</Mine /Form>>", annots: "17 0 R 18 0 R", more:
        [
            "<</S /Mine /P 9 0 R /Pg 3 0 R /K <</Type /OBJR /Obj 17 0 R>> /A <</O /Layout /Placement /Block>>>>", $"{Element} <</Type /OBJR /Obj 18 0 R>>>>", Box, Signature,
        ]));
        var kids = doc.Catalog.GetDict("StructTreeRoot")!.GetArray("K")!;
        var box = (PdfDictionary)kids[0];
        Equal("Mine", box.GetName("S"), "the type of the box:");
        Equal("Layout, PrintField cb on Yes", string.Join(", ", box.GetArray("A")!.Items.Select(item => (PdfDictionary)item.Resolve())
            .Select(a => string.Join(' ', new[] { a.GetName("O"), a.GetName("Role"), a.GetName("checked"), a.GetText("Desc") }.Where(text => text is not null)))), "what it says:");
        Equal("Yes", box.GetText("Alt"), "in place of the tick:");
        Equal("Span", ((PdfDictionary)kids[1]).GetName("S"), "the type of the signature:");
    }

    /// <summary>The guide says so: what has no room is not seen, and is in the page all the same.</summary>
    [Fact]
    public static void AValueThatIsCutOffIsInThePageAndNowhereElse()
    {
        string value = "Ada Lovelace, Countess of Lovelace, 12 St James's Square, London";
        var doc = PdfDocument.Open(File(tags: "/K 15 0 R", more: $"{Element} {Name}>>"));
        doc.Form!["name"].SetValue(value);
        doc.Form.Flatten();
        byte[] saved = Saved(doc);
        True(!Encoding.Latin1.GetString(saved).Contains("London", StringComparison.Ordinal), "no object of the file has it");
        Assert.Single(Regex.Matches(Unpacked(saved), "London"));
    }

    [Fact]
    public static void AFileWithoutTagsIsWrittenAsBefore()
    {
        var doc = PdfDocument.Open(File(tags: ""));
        doc.Form!["name"].SetValue("Ada");
        doc.Form.Flatten();
        True(!Content(doc).Contains("BMC", StringComparison.Ordinal) && !Content(doc).Contains("BDC", StringComparison.Ordinal), "nothing is marked");
        True(!doc.Pages[0].Dictionary.ContainsKey("StructParents"), "the page has no key");
    }

    [Fact]
    public static void AFormOfFiveThousandTaggedFieldsIsFlattenedAtOnce()
    {
        const int n = 5000;
        string Each(Func<int, string> of) => string.Join(' ', Enumerable.Range(0, n).Select(of));
        var more = new List<string> { $"<</S /Document /P 9 0 R /K [{Each(i => $"{First + 1 + n + i} 0 R")}]>>" };
        for (int i = 0; i < n; i++) more.Add($"<</Type /Annot /Subtype /Widget /FT /Tx /T (f{i}) /V (v{i}) /Rect [0 0 90 20] /F 4 /StructParent {i + 3}>>");
        for (int i = 0; i < n; i++) more.Add($"<</S /Form /P 15 0 R /Pg 3 0 R /K <</Type /OBJR /Obj {First + 1 + i} 0 R>>>>");
        var doc = PdfDocument.Open(File(tags: "/K 15 0 R", root: Each(i => $"{i + 3} {First + 1 + n + i} 0 R"), annots: Each(i => $"{First + 1 + i} 0 R"), fields: Each(i => $"{First + 1 + i} 0 R"), more: [.. more]));
        _ = doc.Form!.Fields.Count;
        var watch = Stopwatch.StartNew();
        doc.Form.Flatten();
        long took = watch.ElapsedMilliseconds;
        byte[] saved = Saved(doc);
        HoldsNoField(saved, "flattened");
        True(TagOf(PdfDocument.Open(saved), n - 1) is PdfDictionary, "each has its place in the list");
        InTime(took < 2000, $"flattening took {took} ms");
    }

    /// <summary>
    /// NUXPDF-168: viewers show the drawing of a field without asking what it says it is, but page content draws a form alone.
    /// The fields: a drawing that says nothing, one that says it is an image and is a stamp's too, one of a wrong type that two
    /// fields show, one as it should be, and one without a box, which viewers do not show.
    /// </summary>
    private static byte[] OddDrawings()
    {
        static string Widget(string name, int y, int drawing) => $"<</Type /Annot /Subtype /Widget /FT /Tx /T ({name}) /V ({name}) /F 4 /Rect [20 {y} 120 {y + 20}] /AP <</N {drawing} 0 R>>>>";
        static string Drawing(string entries, string color, string text) => RawPdf.Stream(entries + " /Resources <</Font <</F 4 0 R>>>>",
            Encoding.ASCII.GetBytes($"{color} rg 0 0 100 20 re f BT 0 g /F 10 Tf 5 5 Td ({text}) Tj ET"));
        return RawPdf.Build("/Root 1 0 R",
            "<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [5 0 R 6 0 R 7 0 R 8 0 R 9 0 R 10 0 R]>>>>",
            "<</Type /Pages /Kids [3 0 R] /Count 1>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 300 300] /Annots [5 0 R 6 0 R 7 0 R 8 0 R 9 0 R 10 0 R 11 0 R]>>",
            "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica>>",
            Widget("none", 260, 12), Widget("image", 220, 13), Widget("one", 180, 14), Widget("two", 140, 14), Widget("good", 100, 15), Widget("boxless", 60, 16),
            "<</Type /Annot /Subtype /Stamp /F 4 /Rect [150 220 250 240] /AP <</N 13 0 R>>>>",
            Drawing("/BBox [0 0 100 20]", "1 0 0", "Untyped"), Drawing("/Subtype /Image /BBox [0 0 100 20]", "0 1 0", "Imagelike"),
            Drawing("/Type /Odd /Subtype /Form /BBox [0 0 100 20] /Matrix [2 0 0 2 7 7]", "0 0 1", "Twice"), Drawing("/Type /XObject /Subtype /Form /BBox [0 0 100 20]", "1 1 0", "Proper"),
            Drawing("/Type /XObject /Subtype /Form", "0 1 1", "Boxless"));
    }

    [Fact]
    public static void ADrawingThatDoesNotSayItIsAFormIsShownAfterFlattening()
    {
        var doc = PdfDocument.Open(OddDrawings());
        doc.Form!.Flatten();
        byte[] saved = Saved(doc);
        var before = IndependentReader.Render(OddDrawings());
        var after = IndependentReader.Render(saved);
        // The left edge of each field, where there is no text.
        foreach (var (name, y, color) in new (string, int, (byte, byte, byte))[] { ("none", 260, (255, 0, 0)), ("image", 220, (0, 255, 0)), ("one", 180, (0, 0, 255)), ("two", 140, (0, 0, 255)), ("good", 100, (255, 255, 0)), ("boxless", 60, (255, 255, 255)) })
        {
            Equal(color, before.Pixel(22, 300 - y - 10), name + ", as a field");
            Equal(color, after.Pixel(22, 300 - y - 10), name + ", flattened");
        }
        Equal(((byte)0, (byte)255, (byte)0), after.Pixel(152, 70), "the stamp");
        string text = IndependentReader.TextOf(saved);
        foreach (string shown in new[] { "Untyped", "Imagelike", "Twice", "Proper" }) True(text.Contains(shown), shown);
    }

    [Fact]
    public static void OnlyADrawingThatDoesNotSayItIsAFormIsCopied()
    {
        var doc = PdfDocument.Open(OddDrawings());
        var proper = doc.Pages[0].Dictionary.GetArray("Annots")!.Items.Select(item => (PdfDictionary)item.Resolve()).Single(a => a.GetDict("AP")!.Get("N") is PdfStream { Dictionary: var d } && d.GetArray("BBox") is not null && d.GetName("Type") == "XObject").GetDict("AP")!["N"];
        doc.Form!.Flatten();
        var placed = doc.Pages[0].Dictionary.GetDict("Resources")!.GetDict("XObject")!.Entries.Values.ToList();
        Equal(4, placed.Count, "two fields with one drawing have one still");
        True(placed.Contains(proper!), "the drawing that is a form is used as it is");
        True(placed.All(one => ((PdfStream)one.Resolve()).Dictionary is var d && d.GetName("Type") == "XObject" && d.GetName("Subtype") == "Form"), "each is a form");
        var stamp = (PdfStream)((PdfDictionary)Assert.Single(doc.Pages[0].Dictionary.GetArray("Annots")!.Items).Resolve()).GetDict("AP")!.Get("N")!;
        Equal("Image", stamp.Dictionary.GetName("Subtype"), "the drawing of the stamp is left as it is");
        True(!stamp.Dictionary.ContainsKey("Type"), "nothing is added to it");
        // The drawings as the fields had them are not in the file any more.
        string saved = Unpacked(Saved(doc));
        Equal(1, Regex.Count(saved, "Untyped"), "one copy of the drawing");
        True(!saved.Contains("/Odd"), "the drawing of a wrong type is gone");
        True(!saved.Contains("Boxless"), "what is not shown is gone");
    }

    [Fact]
    public static void TheTagOfAFieldHasTheDrawingThatWasMadeAForm()
    {
        // The drawing has a tag for what is in it, and a key that leads to that tag.
        var doc = PdfDocument.Open(File(tags: "/K [15 0 R 16 0 R]", root: "0 15 0 R 5 [16 0 R]", name: "/V (Ann) /AP <</N 17 0 R>>", more:
        [
            "<</S /Form /P 9 0 R /K <</Type /OBJR /Pg 3 0 R /Obj 5 0 R>>>>", "<</S /Span /P 9 0 R /K <</Type /MCR /Pg 3 0 R /Stm 17 0 R /MCID 0>>>>",
            RawPdf.Stream("/BBox [0 0 200 20] /StructParents 5 /StructParent 6 /Resources <</Font <</F 8 0 R>>>>", "/Span <</MCID 0>> BDC BT /F 10 Tf 5 5 Td (Ann) Tj ET EMC"u8.ToArray()),
        ]));
        doc.Form!.Flatten();
        byte[] saved = Saved(doc);
        HoldsNoField(saved, "flattened");
        Equal(1, Regex.Count(Unpacked(saved), @"\(Ann\) Tj"), "the drawing is there once");
        var again = PdfDocument.Open(saved);
        var tags = again.Catalog.GetDict("StructTreeRoot")!.GetArray("K")!.Items.Select(tag => (PdfDictionary)tag.Resolve()).ToDictionary(tag => tag.GetName("S")!);
        True(tags["Form"].Get("K") is PdfNumber or PdfDictionary, "the tag of the field has its content");
        True(!tags["Span"].ContainsKey("K"), "the tag in the drawing the field had has none");
        True(again.Pages[0].Dictionary.GetDict("Resources")!.GetDict("XObject")!.Entries.Values.All(one => !((PdfStream)one.Resolve()).Dictionary.Entries.Keys.Any(key => key.StartsWith("StructParent"))), "the drawing leads to no tag");
        True(IndependentReader.TextOf(saved).Contains("Ann"), "the value shows");
    }
}
