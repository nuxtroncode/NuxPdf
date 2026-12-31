using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using NuxPdf;
using NuxPdf.Forms;
using NuxPdf.IO;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// NUXPDF-192, the part of signing that NuxPdf has: where a signature goes in a file, what forbids it, and that no file
/// is given out whose signature is not for all of it. The signature here is a hash, which is no secret and shows
/// just as well which bytes it was made of; those of certificates are in PdfSignerTests.
/// </summary>
public static class PreparedSignatureTests
{
    private const string Sig = "<</Type /Sig /Filter /X /SubFilter /X /ByteRange [0 1 2 3] /Contents <30>{0}>>";
    private static readonly SignatureWanted Plain = new("Anna Example", 100);

    private static byte[] Finished(byte[] file, SignatureWanted? wanted = null)
    {
        var prepared = new PreparedSignature(file, wanted ?? Plain);
        return prepared.Finish(SHA256.HashData(prepared.Content), Fits);
    }

    private static void Fits(byte[] content, byte[] value)
    {
        if (!value.AsSpan(0, 32).SequenceEqual(SHA256.HashData(content))) throw new CryptographicException("Another hash.");
    }

    /// <summary>A page and a form with the fields given, numbered from 5. Object 4 is the list of the annotations of the page.</summary>
    private static byte[] Form(string[] fields, string form = "", string catalog = "", string? list = null, string page = "") => RawPdf.Build("/Root 1 0 R",
        [$"<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [{list ?? Refs(5, fields.Length)}]{form}>>{catalog}>>", "<</Type /Pages /Kids [3 0 R] /Count 1>>",
        $"<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 300] /Annots 4 0 R{page}>>", $"[{list ?? Refs(5, fields.Length)}]", .. fields]);

    private static string Refs(int from, int count) => string.Join(' ', Enumerable.Range(from, count).Select(i => i + " 0 R"));
    private static string Field(string name, string more = "", string rect = "0 0 0 0") => $"<</Type /Annot /Subtype /Widget /FT /Sig /T ({name}) /Rect [{rect}]{more}>>";
    private static string Signed(string name, string more = "") => Field(name, " /V " + string.Format(Sig, more));

    private static PdfDictionary Catalog(byte[] file, string password = "") => new PdfReader(file, password, new PdfWarningLog(strict: true)).Trailer.GetDict("Root")!;
    private static List<PdfDictionary> Fields(byte[] file) => Catalog(file).GetDict("AcroForm")!.GetArray("Fields")!.Items.Select(item => (PdfDictionary)item.Resolve()).ToList();

    [Fact]
    public static void ANewFieldCoversTheWholeFile()
    {
        var doc = new PdfDocument();
        doc.AddPage();
        byte[] file = doc.ToArray();
        byte[] signed = TestOutput.Record(Finished(file, Plain with { Reason = "I agree", Location = "Köln" }));
        True(signed.AsSpan().StartsWith(file), "the bytes of the file");
        var field = Assert.Single(Fields(signed));
        Equal("Signature1", ((PdfString)field.Get("T")!).ToText());
        var value = field.GetDict("V")!;
        Equal("ETSI.CAdES.detached", value.GetName("SubFilter"));
        Equal("Anna Example, I agree, Köln", string.Join(", ", new[] { "Name", "Reason", "Location" }.Select(key => ((PdfString)value.Get(key)!).ToText())));
        Assert.Matches("^D:[0-9]{14}Z$", ((PdfString)value.Get("M")!).ToText());
        var range = value.GetArray("ByteRange")!;
        int first = (int)range.Number(1), second = (int)range.Number(2);
        Equal(signed.Length, second + (int)range.Number(3), "the end of what is signed");
        True(range.Number(0) == 0 && signed[first] == '<' && signed[second - 1] == '>', "the gap");
        Equal(3, Catalog(signed).GetDict("AcroForm")!.GetInt("SigFlags"), "flags:");
        // The page shows it, and the document opens as one that is in order.
        var page = PdfDocument.Open(signed, new PdfOpenOptions { Strict = true }).Pages[0].Dictionary;
        Equal(1, page.GetArray("Annots")!.Count, "annotations:");
    }

    /// <summary>ETSI EN 319 142-1, 5.6. Not in a file that is signed: who signed has not allowed a change of the catalog.</summary>
    [Fact]
    public static void TheExtensionIsNamedInAFileThatNobodyHasSigned()
    {
        byte[] once = Finished(Form([Field("a"), Field("b"), "<</ADBE <</BaseVersion /1.7 /ExtensionLevel 3>>>>"], catalog: " /Extensions 7 0 R", list: "5 0 R 6 0 R"), Plain with { FieldName = "a" });
        var extensions = Catalog(once).GetDict("Extensions")!;
        Equal("1.7 2", extensions.GetDict("ESIC")!.GetName("BaseVersion") + " " + extensions.GetDict("ESIC")!.GetInt("ExtensionLevel"));
        Equal(3, extensions.GetDict("ADBE")!.GetInt("ExtensionLevel"), "the extension of the file:");
        byte[] other = Form([Signed("a"), Field("b")], " /SigFlags 3");
        byte[] twice = Finished(other, Plain with { FieldName = "b" });
        True(Catalog(twice).GetDict("Extensions") is null, "a signed file gets no extension");
        // Nothing but the field was written: the catalog and the page are those that were signed.
        string added = Encoding.Latin1.GetString(twice)[other.Length..];
        True(added.Contains("6 0 obj") && !added.Contains("\n1 0 obj") && !added.StartsWith("1 0 obj") && !added.Contains("3 0 obj"), added);
    }

    /// <summary>NUXPDF-254. PDF 2.0 has these signatures itself, and the entry "shall not be used" there (ETSI EN 319 142-1 V1.3.1, 5.6.2).</summary>
    [Fact]
    public static void AFileOfPdf2GetsNoExtension()
    {
        byte[] Of(string header, string catalog)
        {
            byte[] file = Form([Field("a")], catalog: catalog);
            Encoding.ASCII.GetBytes(header).CopyTo(file, 0);
            return Finished(file, Plain with { FieldName = "a" });
        }
        True(Catalog(Of("%PDF-1.7", "")).GetDict("Extensions") is not null, "1.7");
        True(Catalog(Of("%PDF-1.4", " /Version /1.7")).GetDict("Extensions") is not null, "1.7 in the catalog");
        True(Catalog(Of("%PDF-2.0", "")).GetDict("Extensions") is null, "2.0");
        True(Catalog(Of("%PDF-1.7", " /Version /2.0")).GetDict("Extensions") is null, "2.0 in the catalog");
    }

    [Fact]
    public static void ANewFieldGetsANameThatIsFreeAndComesAfterTheOthers()
    {
        byte[] file = Form([Field("Signature1"), "<</T (Signature2) /Kids [7 0 R]>>", "<</T (x) /FT /Tx /Parent 6 0 R>>"], list: "5 0 R 6 0 R");
        byte[] signed = Finished(Finished(file));
        Equal("Signature1, Signature2, Signature3, Signature4", string.Join(", ", Fields(signed).Select(field => ((PdfString)field.Get("T")!).ToText())));
        file = Form([Signed("Signature1"), "<</T (Signature2) /Kids [7 0 R]>>", "<</T (x) /FT /Tx /Parent 6 0 R>>"], list: "5 0 R 6 0 R");
        Equal("mine", ((PdfString)Fields(Finished(file, Plain with { FieldName = "mine" }))[^1].Get("T")!).ToText());
        foreach (string name in new[] { "", "a.b", "Signature2" })
            Assert.Throws<InvalidOperationException>(() => Finished(file, Plain with { FieldName = name }));
    }

    [Fact]
    public static void ANameThatNoFieldHasIsRefusedWhereTheFileHasEmptySignatureFields()
    {
        string Refused(byte[] file, string name) => Assert.Throws<ArgumentException>(() => Finished(file, Plain with { FieldName = name })).Message;
        byte[] two = Form([Field("landlord"), Field("tenant"), Signed("witness"), "<</T (start) /FT /Tx>>"], list: "5 0 R 6 0 R 7 0 R 8 0 R");
        Equal("The file has no signature field \"Tenant\". The empty ones that it has: \"landlord\", \"tenant\". Set FieldName to one of them, or to null for a new field.", Refused(two, "Tenant"));
        Assert.Contains("\"landlord\", \"tenant\"", Refused(two, "office.tenant"));
        // Many are counted.
        string many = Refused(Form([.. Enumerable.Range(0, 12).Select(i => Field("f" + i))], list: string.Join(' ', Enumerable.Range(5, 12).Select(i => i + " 0 R"))), "g");
        Assert.Contains("\"f9\" and 2 more.", many);
        // The right name signs the field, no name makes a new one, and once none is empty a name makes a new one too.
        byte[] both = Finished(Finished(two, Plain with { FieldName = "tenant" }), Plain with { FieldName = "landlord" });
        Equal(5, Fields(Finished(two)).Count, "with the new one:");
        Equal(5, Fields(Finished(both, Plain with { FieldName = "Tenant" })).Count, "with the new one, where none is empty:");
    }

    [Fact]
    public static void AFormWithoutAListOfFieldsGetsOne()
    {
        byte[] file = RawPdf.Build("/Root 1 0 R", "<</Type /Catalog /Pages 2 0 R /AcroForm 4 0 R>>", "<</Type /Pages /Kids [3 0 R] /Count 1>>", "<</Type /Page /Parent 2 0 R /MediaBox [0 0 99 99]>>", "<</SigFlags 3>>");
        Equal(1, Fields(Finished(file)).Count, "fields:");
    }

    [Fact]
    public static void ABoxLiesWhereThePageIsSeen()
    {
        foreach (int turned in new[] { 0, 90, 180, 270 })
        {
            var doc = new PdfDocument();
            doc.AddPage(new PageSize(200, 300)).Rotation = turned;
            byte[] signed = TestOutput.Record(Finished(doc.ToArray(), Plain with { Area = new PdfRect(20, 30, 100, 40), Reason = "I agree" }));
            var page = PdfDocument.Open(signed, new PdfOpenOptions { Strict = true }).Pages[0];
            var field = Fields(signed)[0];
            var expected = page.AnnotationRect(new PdfRect(20, 30, 100, 40));
            for (int i = 0; i < 4; i++) Near(expected.Number(i), field.GetArray("Rect")!.Number(i), $"turned {turned}, edge {i}");
            var look = (PdfStream)field.GetDict("AP")!.Get("N")!;
            Equal(turned == 0 ? 0 : 6, look.Dictionary.GetArray("Matrix")?.Count ?? 0, $"the matrix of a page turned by {turned}:");
            True(look.Dictionary.GetDict("Resources")?.GetDict("Font") is not null, "the box has its font");
        }
    }

    [Fact]
    public static void TheProgramCanDrawTheBox()
    {
        var doc = new PdfDocument();
        doc.AddPage();
        PdfSize given = default;
        byte[] signed = Finished(doc.ToArray(), Plain with { Area = new PdfRect(20, 30, 100, 40), Draw = (graphics, size) => { given = size; graphics.DrawRectangle(null, PdfColor.Black, 0, 0, 10, 10); } });
        Equal(new PdfSize(100, 40), given);
        Assert.Contains(" re", Encoding.ASCII.GetString(((PdfStream)Fields(signed)[0].GetDict("AP")!.Get("N")!).Decode()));
    }

    [Fact]
    public static void WhatDoesNotFitTheFileIsRefused()
    {
        byte[] file = Form([Field("empty"), Signed("signed"), "<</T (text) /FT /Tx>>"]);
        void Refused(string says, SignatureWanted wanted) => Assert.Contains(says, Assert.Throws<InvalidOperationException>(() => Finished(file, wanted)).Message);
        Refused("is signed already", Plain with { FieldName = "signed" });
        Refused("is no signature field", Plain with { FieldName = "text" });
        Refused("has its place in the file", Plain with { FieldName = "empty", Area = new PdfRect(0, 0, 10, 10) });
        Refused("has 1 pages", Plain with { PageIndex = 1 });
        Refused("has 1 pages", Plain with { PageIndex = -1 });
        foreach (var area in new[] { new PdfRect(150, 10, 60, 20), new PdfRect(10, 290, 60, 20), new PdfRect(-1, 10, 60, 20), new PdfRect(10, -1, 60, 20), new PdfRect(10, 10, 0, 20), new PdfRect(10, 10, 20, 0), new PdfRect(10, 10, 20, double.NaN) })
            Refused("to lie on the page", Plain with { Area = area });
        // A name that the font of the box does not have.
        Refused("would not show what it should", new SignatureWanted("漢字", 100) { Area = new PdfRect(10, 10, 100, 40) });
    }

    // ---- what the file forbids --------------------------------------------------------------------------------

    private static string NotSupported(byte[] file, SignatureWanted? wanted = null) => Assert.Throws<PdfNotSupportedException>(() => Finished(file, wanted)).Message;

    [Fact]
    public static void AFormThatViewersShowInAnotherWayIsRefused()
    {
        Assert.Contains("XFA", NotSupported(Form([Field("a")], " /XFA (x)")));
        Assert.Contains("NeedAppearances", NotSupported(Form([Field("a")], " /NeedAppearances true")));
        Assert.Contains("usage rights", NotSupported(Form([Field("a")], catalog: $" /Perms <</UR3 {string.Format(Sig, "")}>>")));
        Finished(Form([Field("a")], " /NeedAppearances false"));
    }

    /// <summary>What a certification and the locks of an earlier signature leave open: whether the empty field b can be signed, and a new one.</summary>
    [Theory]
    [InlineData("/TransformMethod /Identity", true, true, false)]
    [InlineData("/TransformParams <</P 2>>", true, true, false)]
    [InlineData("/TransformMethod /DocMDP /TransformParams (x)", false, false)]
    [InlineData("/TransformMethod /DocMDP /TransformParams <</P 1>>", false, false)]
    [InlineData("/TransformMethod /DocMDP /TransformParams <</P 0>>", false, false)]
    [InlineData("/TransformMethod /DocMDP /TransformParams <</P (x)>>", false, false)]
    [InlineData("/TransformMethod /DocMDP /TransformParams <</P 2>>", true, false)]
    [InlineData("/TransformMethod /DocMDP /TransformParams <</P 3>>", true, false)]
    [InlineData("/TransformMethod /DocMDP", true, false)]
    [InlineData("/TransformMethod /FieldMDP /TransformParams <</Action /All>>", false, false, false)]
    [InlineData("/TransformMethod /FieldMDP", false, false, false)]
    [InlineData("/TransformMethod /FieldMDP /TransformParams <</Action /Include /Fields [(group.b)]>>", false, true, false)]
    [InlineData("/TransformMethod /FieldMDP /TransformParams <</Action /Include /Fields [(group)]>>", false, true, false)]
    [InlineData("/TransformMethod /FieldMDP /TransformParams <</Action /Include /Fields [(gro) (group.bc) ()]>>", true, true, false)]
    [InlineData("/TransformMethod /FieldMDP /TransformParams <</Action /Exclude /Fields [(group.b)]>>", true, false, false)]
    [InlineData("/TransformMethod /FieldMDP /TransformParams <</Action /Exclude /Fields [(other)]>>", false, false, false)]
    [InlineData("/TransformMethod /FieldMDP /TransformParams <</Action /Include /Fields [(other)] /P 1>>", false, false, false)]
    public static void AnEarlierSignatureSaysWhatMayBeSigned(string reference, bool inTheField, bool inANewOne, bool certifies = true)
    {
        byte[] Of(string more, bool alone) => alone
            // The same as a certification that no field has.
            ? Form([Field("a"), "<</T (group) /Kids [7 0 R]>>", Field("b", " /Parent 6 0 R")], catalog: $" /Perms <</DocMDP {string.Format(Sig, more)}>>", list: "5 0 R 6 0 R")
            : Form([Signed("a", more), "<</T (group) /Kids [7 0 R]>>", Field("b", " /Parent 6 0 R")], list: "5 0 R 6 0 R");
        // A single one is no list in some files.
        foreach (string more in new[] { $" /Reference [<</Type /SigRef {reference}>>]", $" /Reference <</Type /SigRef {reference}>>" })
            foreach (bool alone in new[] { false, true })
            {
                byte[] one = Of(more, alone);
                bool known = certifies || !alone;
                if (inTheField && known) Finished(one, Plain with { FieldName = "group.b" }); else NotSupported(one, Plain with { FieldName = "group.b" });
                if (inANewOne && known) Finished(one, Plain); else { NotSupported(one, Plain); NotSupported(one, Plain with { FieldName = "new" }); }
            }
    }

    [Fact]
    public static void ACertificationThatDoesNotSayWhatItAllowsIsRefused()
    {
        // It has a field, which has no type or is not in the form, and says nothing of what it is for.
        foreach (string more in new[] { "", " /Reference []", " /Reference (x)", " /Reference [null 5]", " /Reference [<<>>]" })
        {
            Finished(Form([Signed("a", more), Field("b")]), Plain with { FieldName = "b" });
            foreach (string list in new[] { "5 0 R 6 0 R", "6 0 R" })
                Assert.Contains("what it allows", NotSupported(Form(["<</T (a) /V 7 0 R>>", Field("b"), string.Format(Sig, more)], catalog: " /Perms <</DocMDP 7 0 R>>", list: list), Plain with { FieldName = "b" }));
        }
        // A signature whose field does not say that it is one counts as any other.
        string locks = string.Format(Sig, " /Reference [<</TransformMethod /FieldMDP /TransformParams <</Action /All>>>>]");
        Assert.Contains("locks the field \"b\"", NotSupported(Form([$"<</T (a) /V {locks}>>", Field("b")]), Plain with { FieldName = "b" }));
    }

    /// <summary>A page can show a signature that the form does not list, and some viewers show it as one: what it forbids holds.</summary>
    [Fact]
    public static void ASignatureThatOnlyAPageShowsCounts()
    {
        const string All = " /Reference [<</TransformMethod /FieldMDP /TransformParams <</Action /All>>>>]", Level1 = " /Reference [<</TransformMethod /DocMDP /TransformParams <</P 1>>>>]";
        // The fields of the form are named, and the annotations of the page are all of them.
        static byte[] Shown(string stray, string more = "null", string above = "null") => RawPdf.Build("/Root 1 0 R", "<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [6 0 R]>>>>", "<</Type /Pages /Kids [4 0 R 3 0 R] /Count 2>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 300] /Annots [5 0 R 6 0 R]>>", "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 300]>>", stray, Field("b"), more, above);
        foreach (string? name in new[] { "b", null })
        {
            Assert.Contains("which a page shows and the form does not list, locks", NotSupported(Shown(Signed("a", All)), Plain with { FieldName = name }));
            Assert.Contains("\"a\", which a page shows and the form does not list, allows no change", NotSupported(Shown(Signed("a", Level1)), Plain with { FieldName = name }));
            // The value is that of the field above, which has the name.
            Assert.Contains("\"up\", which a page shows", NotSupported(Shown("<</Subtype /Widget /Parent 7 0 R>>", $"<</T (up) /FT /Sig /V {string.Format(Sig, All)} /Kids [5 0 R]>>"), Plain with { FieldName = name }));
            Finished(Shown(Signed("a")), Plain with { FieldName = name });
            // Neither a text field nor another annotation is a signature.
            Finished(Shown("<</Subtype /Widget /FT /Tx /T (a) /V (x)>>"), Plain with { FieldName = name });
            Finished(Shown($"<</Subtype /Link /V {string.Format(Sig, All)}>>"), Plain with { FieldName = name });
        }
        // A page that says it is a list of pages too is a page all the same.
        Assert.Contains("which a page shows", NotSupported(Encoding.Latin1.GetBytes(Encoding.Latin1.GetString(Shown(Signed("a", All))).Replace("/Annots [5 0 R 6 0 R]", "/Annots [5 0 R]/Kids[]"))));
        Assert.Contains("A form field that a page shows has the entry /X twice", NotSupported(Shown("<</Subtype /Widget /Parent 7 0 R>>", "<</T (up) /FT /Sig /X 1 /X 2>>")));
        Assert.Contains("An annotation that a page shows has the entry /Subtype twice", NotSupported(Shown("<</Subtype /Widget /Subtype /Link /FT /Sig /T (a)>>")));
        // The value is at the place where it shows, and the names are those of the fields above.
        Assert.Contains("\"group.up\", which a page shows", NotSupported(Shown($"<</Subtype /Widget /Parent 7 0 R /V {string.Format(Sig, All)}>>", "<</T (up) /FT /Sig /Parent 8 0 R>>", "<</T (group)>>")));
        Assert.Contains("An annotation that a page shows has the entry /V twice", NotSupported(Shown(Field("a", " /V " + string.Format(Sig, All) + " /V null"))));
    }

    /// <summary>The value of a listed signature field can be at the place where it shows, on a page or not: the field is signed.</summary>
    [Fact]
    public static void AValueAtThePlaceOfAFieldIsItsValue()
    {
        const string All = " /Reference [<</TransformMethod /FieldMDP /TransformParams <</Action /All>>>>]";
        static byte[] File(string place, string field = "", string second = "null") => RawPdf.Build("/Root 1 0 R", "<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [4 0 R]>>>>", "<</Type /Pages /Kids [3 0 R] /Count 1>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 300]>>", $"<</FT /Sig /T (a) /Kids [5 0 R 6 0 R]{field}>>", $"<</Subtype /Widget /Parent 4 0 R {place}>>", second, string.Format(Sig, ""));
        Assert.Contains("The signature \"a\" locks", NotSupported(File($"/V {string.Format(Sig, All)}")));
        Finished(File("/V 7 0 R"));
        Assert.Contains("is signed already", Assert.Throws<InvalidOperationException>(() => Finished(File("/V 7 0 R"), Plain with { FieldName = "a" })).Message);
        Finished(File("/V 7 0 R", " /V 7 0 R", "<</Subtype /Widget /Parent 4 0 R /V 7 0 R>>"));
        Assert.Contains("\"a\" has more than one value", NotSupported(File($"/V {string.Format(Sig, "")}", " /V 7 0 R")));
        Assert.Contains("\"a\" has more than one value", NotSupported(File("/V 7 0 R", second: $"<</Subtype /Widget /V {string.Format(Sig, "")}>>")));
        // Fields beneath one without a name are not looked through, so a signature there must not be passed over.
        Assert.Contains("Beneath the field \"a\"", NotSupported(File($"/Kids [<</T (b) /FT /Sig /V {string.Format(Sig, All)}>>]")));
        Finished(File("/Kids []"));
    }

    /// <summary>Signing writes some objects again, with one value for each key. Where the file has two, another program may have shown the other.</summary>
    [Fact]
    public static void AKeyThatIsThereTwiceIsNotDroppedSilently()
    {
        string Twice(byte[] file, string? field = null, PdfRect? box = null) => NotSupported(file, Plain with { FieldName = field, Area = box });
        byte[] Page(string more) => Form([Field("a")], page: more);
        Assert.Contains("A page, or the list of the pages, has the entry /Rotate twice", Twice(Page(" /Rotate 0 /Rotate 90")));
        Assert.Contains("A page, or the list of the pages, has the entry /Rotate twice", Twice(Page(" /Rotate 0 /Rot#61te 0")));
        Assert.Contains("Object 3 has the entry /Font twice", Twice(Page(" /Resources <</X [<</Font <<>> /Font <<>>>>]>>")));
        Assert.Contains("The catalog has the entry /Lang twice", Twice(Form([Field("a")], catalog: " /Lang (a) /Lang (b)"), "a"));
        Assert.Contains("The form has the entry /DA twice", Twice(Form([Field("a")], " /DA (a) /DA (b)"), "a"));
        Assert.Contains("A field of the form has the entry /F twice", Twice(Form([Field("a", " /F 4 /F 2")]), "a"));
        Assert.Contains("(/Lock) has the entry /Action twice", Twice(Form([Field("a", " /Lock 6 0 R"), "<</Action /All /Action /Include /Fields [(b)]>>"], list: "5 0 R"), "a"));
        Assert.Contains("(/Extensions) has the entry /X twice", Twice(Form([Field("a"), "<</X 1 /X 2>>"], catalog: " /Extensions 6 0 R", list: "5 0 R"), "a"));
        Assert.Contains("Object 1 has the entry /X twice", Twice(Form([Field("a")], catalog: " /Other <</X 1 /X 2>>"), "a"));
        // What only decides whether the file can be signed is not written again, and has to be as clear.
        string other = " /V " + string.Format(Sig, "");
        Assert.Contains("A field of the form has the entry /V twice", Twice(Form([Field("a", other + " /V null"), Field("b")])));
        Assert.Contains("A field of the form has the entry /X twice", Twice(Form(["<</T (group) /Kids [6 0 R] /X 1 /X 2>>", Field("b")], list: "5 0 R")));
        Assert.Contains("A field of the form has the entry /X twice", Twice(Form(["<</T (a) /FT /Tx /Kids [6 0 R]>>", "<</Subtype /Widget /X 1 /X 2>>"], list: "5 0 R")));
        Assert.Contains("(/Perms) has the entry /DocMDP twice", Twice(Form([Field("a")], catalog: " /Perms <</DocMDP 5 0 R /DocMDP null>>")));
        Assert.Contains("(/SV) has the entry /Ff twice", Twice(Form([Field("a", " /SV 6 0 R"), "<</Ff 1 /Ff 0>>"], list: "5 0 R"), "a"));
        // An indirect form, which is not written again where the file is signed already.
        Assert.Contains("The form has the entry /NeedAppearances twice", Twice(RawPdf.Build("/Root 1 0 R", "<</Type /Catalog /Pages 2 0 R /AcroForm 4 0 R>>", "<</Type /Pages /Kids [3 0 R] /Count 1>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 99 99]>>", "<</Fields [5 0 R] /SigFlags 3 /NeedAppearances true /NeedAppearances false>>", Field("a")), "a"));
        Assert.Contains("the list of the pages, has the entry /Kids twice", Twice(RawPdf.Build("/Root 1 0 R", "<</Type /Catalog /Pages 2 0 R>>", "<</Type /Pages /Kids [4 0 R] /Kids [3 0 R] /Count 1>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 99 99]>>", "<</Type /Page /Parent 2 0 R /MediaBox [0 0 99 99]>>")));
        // What an earlier signature allows is read, so it has to say it once.
        Assert.Contains("has the entry /P twice", Twice(Form([Signed("a", " /Reference [<</TransformMethod /DocMDP /TransformParams <</P 1 /P 2>>>>]"), Field("b")]), "b"));
        string root = Encoding.Latin1.GetString(Page(""));
        Assert.Contains("The trailer has the entry /Root twice", Twice(Encoding.Latin1.GetBytes(root.Replace("/Root 1 0 R", "/Root 2 0 R /Root 1 0 R"))));
        // In an object that is not written again it stays as it is.
        byte[] kept = Form([Field("a"), "<</X 1 /X 2>>"], page: " /Other 6 0 R", list: "5 0 R");
        Assert.Contains("<</X 1 /X 2>>", Encoding.Latin1.GetString(Finished(kept)));
    }

    [Fact]
    public static void ASignatureThatAFieldHasFromTheOneAboveItCounts()
    {
        byte[] file = Form([$"<</T (a) /FT /Sig /V {string.Format(Sig, " /Reference [<</TransformMethod /DocMDP /TransformParams <</P 1>>>>]")} /Kids [6 0 R]>>", "<</T (b) /Parent 5 0 R>>"], list: "5 0 R");
        NotSupported(file, Plain with { FieldName = "new" });
    }

    [Fact]
    public static void TheLockOfTheFieldGoesIntoItsSignature()
    {
        byte[] file = Form([Field("a", " /Lock <</Type /SigFieldLock /Action /Include /Fields [(b)] /Other 1>>"), Field("b"), Field("c")]);
        byte[] signed = Finished(file, Plain with { FieldName = "a" });
        var reference = (PdfDictionary)Fields(signed)[0].GetDict("V")!.GetArray("Reference")![0].Resolve();
        Equal("FieldMDP Include b", $"{reference.GetName("TransformMethod")} {reference.GetDict("TransformParams")!.GetName("Action")} {((PdfString)reference.GetDict("TransformParams")!.GetArray("Fields")![0]).ToText()}");
        True(!reference.GetDict("TransformParams")!.ContainsKey("Other"), "nothing else of the lock is taken over");
        Assert.Contains("locks the field \"b\"", NotSupported(signed, Plain with { FieldName = "b" }));
        Finished(signed, Plain with { FieldName = "c" });
        Assert.Contains("/Lock", NotSupported(Form([Field("a", " /Lock <</Action /Other>>")]), Plain with { FieldName = "a" }));
    }

    /// <summary>The numbers of the objects that signing wrote again, and the flags of the fields with a name, those of the group where a field has none.</summary>
    private static (int[] Written, string Flags) Locked(byte[] file, string sign = "a")
    {
        byte[] signed = Finished(file, Plain with { FieldName = sign });
        var reader = new PdfReader(signed, "", new PdfWarningLog(strict: true));
        var flags = new List<string>();
        void Walk(PdfArray list, string prefix, int inherited)
        {
            foreach (var field in list.Items.Select(item => (PdfDictionary)item.Resolve()).Where(field => field.ContainsKey("T")))
            {
                string name = prefix + field.GetText("T");
                int own = field.GetInt("Ff", inherited);
                if (field.GetArray("Kids") is { } kids && kids.Items.Any(kid => ((PdfDictionary)kid.Resolve()).ContainsKey("T"))) Walk(kids, name + ".", own);
                else if (name != sign) flags.Add($"{name}:{own}");
            }
        }
        Walk(reader.Trailer.GetDict("Root")!.GetDict("AcroForm")!.GetArray("Fields")!, "", 0);
        return ([.. reader.WrittenFrom(file.Length).Where(number => number <= new PdfReader(file).HighestNumber).Order()], string.Join(' ', flags));
    }

    /// <summary>NUXPDF-192. A lock that is only written into the signature lets people type in some viewers, and tells them afterwards that they broke it.</summary>
    [Fact]
    public static void TheFieldsThatTheSignatureLocksAreReadOnly()
    {
        static string Text(string name, string more = "", string type = "Tx") => $"<</Subtype /Widget /FT /{type} /T ({name}) /Rect [0 0 9 9] /V (x){more}>>";
        // 5 the signature field; 6 text; 7 a group with inherited flags and type, with 8 and 9; 10 a choice that is read-only; 11 the field for the next person; 12 a push button; 13 a check box; 14 a name that only begins alike
        static byte[] File(string lockOfField, string form = "", string sixth = "") => Form([Field("a", $" /Lock {lockOfField}"), Text("b", " /Ff 4096" + sixth), "<</T (g) /FT /Tx /Ff 2 /Kids [8 0 R 9 0 R]>>",
            "<</T (x) /Parent 7 0 R /Subtype /Widget>>", "<</T (y) /Parent 7 0 R /Ff 0 /Subtype /Widget>>", Text("c", " /Ff 131073", "Ch"), Field("next"), "<</Subtype /Widget /FT /Btn /T (send) /Ff 65536>>",
            "<</Subtype /Widget /FT /Btn /T (box)>>", Text("gx")], form + " /SigFlags 3", list: "5 0 R 6 0 R 7 0 R 10 0 R 11 0 R 12 0 R 13 0 R 14 0 R");
        // Written again: what changes, with the catalog, which says that the file has a signature of this kind.
        void Is(int[] written, string flags, byte[] file)
        {
            var (now, all) = Locked(file);
            Equal(flags, all);
            Equal(string.Join(' ', written), string.Join(' ', now));
        }
        Is([1, 5, 6, 8, 9, 13, 14], "b:4097 g.x:3 g.y:1 c:131073 next:0 send:65536 box:1 gx:1", File("<</Action /All>>"));
        Is([1, 5, 6], "b:4097 g.x:2 g.y:0 c:131073 next:0 send:65536 box:0 gx:0", File("<</Action /Include /Fields [(b) (c) (next) (send) (nobody)]>>"));
        // The name of a group stands for all that is in it, and not for a name that only begins alike.
        Is([1, 5, 8, 9], "b:4096 g.x:3 g.y:1 c:131073 next:0 send:65536 box:0 gx:0", File("<</Action /Include /Fields [(g)]>>"));
        Is([1, 5, 9], "b:4096 g.x:2 g.y:1 c:131073 next:0 send:65536 box:0 gx:0", File("<</Action /Include /Fields [(g.y)]>>"));
        Is([1, 5, 6, 13, 14], "b:4097 g.x:2 g.y:0 c:131073 next:0 send:65536 box:1 gx:1", File("<</Action /Exclude /Fields [(g) (g.x)]>>"));
        Is([1, 5, 6, 8, 13], "b:4097 g.x:3 g.y:0 c:131073 next:0 send:65536 box:1 gx:0", File("<</Action /Exclude /Fields [(g.y) (gx)]>>"));
        Is([1, 5], "b:4096 g.x:2 g.y:0 c:131073 next:0 send:65536 box:0 gx:0", File("<</Action /Include /Fields []>>"));
        Is([1, 5], "b:4096 g.x:2 g.y:0 c:131073 next:0 send:65536 box:0 gx:0", File("null"));

        // The flag is at the field, not at the places where it shows, unless one has flags of its own.
        byte[] places = Form([Field("a", " /Lock <</Action /All>>"), "<</T (b) /FT /Btn /Ff 32768 /Kids [7 0 R 8 0 R 9 0 R]>>", "<</Subtype /Widget /Parent 6 0 R>>", "<</Subtype /Widget /Parent 6 0 R /Ff 32768>>", "<</Subtype /Widget /Parent 6 0 R /Ff 32769>>"], list: "5 0 R 6 0 R");
        Is([1, 5, 6, 8], "b:32769", places);
        // What is written in another way and says the same.
        Equal("b:4097 g.x:2 g.y:0 c:131073 next:0 send:65536 box:0 gx:0", Locked(File("<</Action /Include /Fields [(b)]>>", sixth: " /Q null /Z 0.12345678901234567 /D 99 0 R /H <41> /K [true [null -0.0 /N#41 (\\101)]]")).Flags);
        // A key that is twice in a field that would be written again.
        Assert.Contains("Object 6 has the entry /A twice", NotSupported(File("<</Action /All>>", sixth: " /MK <</A 1 /A 2>>"), Plain with { FieldName = "a" }));
    }

    /// <summary>A field that an earlier signature locks is not written again: that would be a change which it forbids.</summary>
    [Fact]
    public static void WhatAnEarlierSignatureLocksIsNotTouched()
    {
        const string All = " /Lock <</Action /All>>";
        static string Text(string name) => $"<</Subtype /Widget /FT /Tx /T ({name}) /Rect [0 0 9 9]>>";
        static string Lock(string how) => $"<</TransformMethod /FieldMDP /TransformParams <<{how}>>>>";
        static string Flags(string earlier, string mine = All)
        {
            var (written, flags) = Locked(Form([Field("a", mine), Signed("s", $" /Reference [{earlier}]"), Text("b"), Text("c"), Text("g.x"), Text("g.y")]));
            Equal(flags.Split(' ').Count(one => one.EndsWith(":1", StringComparison.Ordinal)), written.Count(number => number > 6));
            True(!written.Contains(6), "the field of the earlier signature is not written again");
            return flags.Replace("s:0 ", "");
        }
        Equal("b:0 c:1 g.x:1 g.y:1", Flags(Lock("/Action /Include /Fields [(b)]")));
        Equal("b:1 c:1 g.x:0 g.y:0", Flags(Lock("/Action /Include /Fields [(g)]")));
        Equal("b:0 c:1 g.x:0 g.y:1", Flags(Lock("/Action /Include /Fields [(b)]") + Lock("/Action /Include /Fields [(g.x)]")));
        Equal("b:1 c:0 g.x:0 g.y:0", Flags(Lock("/Action /Exclude /Fields [(a) (b)]")));
        // Each leaves out fields that the other one locks. A name that is in one list twice, by itself and by its group, counts once.
        Equal("b:0 c:0 g.x:1 g.y:0", Flags(Lock("/Action /Exclude /Fields [(a) (b) (g.x) (g)]") + Lock("/Action /Exclude /Fields [(a) (c) (g.x)]")));
        Equal("b:0 c:0 g.x:0 g.y:0", Flags(Lock("/Action /Exclude /Fields [(a) (b) (g.x) (g)]") + Lock("/Action /Exclude /Fields [(a) (c)]")));
        Equal("b:0 c:1 g.x:0 g.y:0", Flags(Lock("/Action /Include /Fields [(b)]"), " /Lock <</Action /Include /Fields [(b) (c)]>>"));
        // A certification that lets fields be filled in, and one that does not.
        static byte[] Certified(int level) => Form([Field("a", All), Signed("s", $" /Reference [<</TransformMethod /DocMDP /TransformParams <</P {level}>>>>]"), Text("b")]);
        Equal("s:0 b:1", Locked(Certified(2)).Flags);
        Equal("s:0 b:1", Locked(Certified(3)).Flags);
        Assert.Contains("allows no change", NotSupported(Certified(1), Plain with { FieldName = "a" }));
    }

    [Fact]
    public static void AFieldThatAsksForACertainSignatureIsRefused()
    {
        foreach (string asks in new[] { "/Ff 2", "/MDP <</P 1>>", "/Cert <</Ff 1>>" })
            Assert.Contains("/SV", NotSupported(Form([Field("a", $" /SV <</Type /SV {asks}>>")]), Plain with { FieldName = "a" }));
        Finished(Form([Field("a", " /SV <</Type /SV /Reasons [(x)]>>")]), Plain with { FieldName = "a" });
        Assert.Contains("2 places", NotSupported(Form(["<</T (a) /FT /Sig /Kids [6 0 R 7 0 R]>>", "<</Subtype /Widget /Parent 5 0 R>>", "<</Subtype /Widget /Parent 5 0 R>>"], list: "5 0 R"), Plain with { FieldName = "a" }));
    }

    [Fact]
    public static void AFieldOfTheFileShowsTheSignatureWhereItLies()
    {
        byte[] together = Finished(Form([Field("a", rect: "10 10 110 50")]), Plain with { FieldName = "a" });
        True(Fields(together)[0].GetDict("AP")?.Get("N") is PdfStream, "a field that is its own place");
        byte[] apart = Finished(Form(["<</T (a) /FT /Sig /Kids [6 0 R]>>", "<</Subtype /Widget /Rect [10 10 50 110] /MK <</R -270>> /Parent 5 0 R>>"], list: "5 0 R"), Plain with { FieldName = "a" });
        var look = (PdfStream)((PdfDictionary)Fields(apart)[0].GetArray("Kids")![0]).GetDict("AP")!.Get("N")!;
        Near(100, look.Dictionary.GetArray("BBox")!.Number(2), "the width of a box that is turned");
        True(look.Dictionary.ContainsKey("Matrix"), "it is turned");
        True(!Fields(Finished(Form([Field("a")]), Plain with { FieldName = "a" }))[0].ContainsKey("AP"), "one without a size shows nothing");
    }

    // ---- protected files ----------------------------------------------------------------------------------------

    /// <summary>What the file permits, and whether the field that is there can be signed with the user password, and a new one.</summary>
    [Theory]
    [InlineData(PdfPermissions.None, false, false)]
    [InlineData(PdfPermissions.Print | PdfPermissions.Modify | PdfPermissions.Assemble, false, false)]
    [InlineData(PdfPermissions.FillForms, true, false)]
    [InlineData(PdfPermissions.Annotate, true, false)]
    [InlineData(PdfPermissions.Annotate | PdfPermissions.Modify, true, true)]
    public static void AProtectedFileIsAskedForTheRightToSign(PdfPermissions permits, bool inTheField, bool inANewOne)
    {
        foreach (string user in new[] { "", "user" })
        {
            var doc = PdfDocument.Open(Form([Field("a")]));
            doc.Security.Encrypt(user, "owner", permits);
            byte[] file = doc.ToArray();
            foreach (string? field in new[] { "a", null })
            {
                bool may = field == "a" ? inTheField : inANewOne;
                var wanted = Plain with { FieldName = field, Password = user, Reason = "secret" };
                if (!may) Assert.Contains("owner password", Assert.Throws<PdfPasswordException>(() => Finished(file, wanted)).Message);
                foreach (var one in may ? new[] { wanted, wanted with { Password = "owner" } } : [wanted with { Password = "owner" }])
                {
                    byte[] signed = Finished(file, one);
                    string added = Encoding.Latin1.GetString(signed)[file.Length..];
                    True(!added.Contains("secret") && !added.Contains("Anna"), "a text of the signature is readable without the password");
                    var fields = Catalog(signed, "owner").GetDict("AcroForm")!.GetArray("Fields")!;
                    var value = ((PdfDictionary)fields[field == "a" ? 0 : 1].Resolve()).GetDict("V")!;
                    Equal("secret", ((PdfString)value.Get("Reason")!).ToText());
                }
            }
        }
    }

    [Fact]
    public static void TheMissingAndTheWrongPasswordAreTold()
    {
        var doc = PdfDocument.Open(Form([Field("a")]));
        doc.Security.Encrypt("user", "owner");
        byte[] file = doc.ToArray();
        Assert.Contains("Give the signer its Password", Assert.Throws<PdfPasswordException>(() => Finished(file)).Message);
        Assert.Contains("not correct", Assert.Throws<PdfPasswordException>(() => Finished(file, Plain with { Password = "wrong" })).Message);
    }

    // ---- the check before the file is given out ------------------------------------------------------------------

    /// <summary>Changes the file between its making and its check, as a fault in NuxPdf would.</summary>
    private static string Caught(Action<PreparedSignature, byte[]>? change = null, byte[]? original = null, string? field = null, Action<byte[], byte[]>? verify = null)
    {
        byte[] file = original ?? Form([Field("a")]);
        var prepared = new PreparedSignature(file, Plain with { Location = "00", FieldName = field });
        byte[] whole = (byte[])typeof(PreparedSignature).GetField("_whole", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(prepared)!;
        byte[] message = SHA256.HashData(prepared.Content);
        change?.Invoke(prepared, whole);
        return Assert.Throws<InvalidOperationException>(() => prepared.Finish(message, verify ?? ((_, _) => { }))).Message;
    }

    private static void Put(byte[] whole, string from, string to)
    {
        int at = Encoding.Latin1.GetString(whole).LastIndexOf(from, StringComparison.Ordinal);
        True(at > 0 && from.Length == to.Length, "nothing to change: " + from);
        Encoding.Latin1.GetBytes(to).CopyTo(whole, at);
    }

    private static void Range(byte[] whole, Func<long, long, string> to)
    {
        string text = Encoding.Latin1.GetString(whole);
        int at = text.LastIndexOf("/ByteRange [0 ", StringComparison.Ordinal) + 11;
        var old = text[(at + 1)..text.IndexOf(']', at)].Split(' ').Select(long.Parse).ToArray();
        string now = to(old[1], old[2]);
        True(now.Length <= 40, now);
        Encoding.ASCII.GetBytes(now.PadRight(40)).CopyTo(whole, at);
    }

    [Fact]
    public static void AFileThatIsNotRightIsNotGivenOut()
    {
        // The array of the caller is another one by the end: what was signed is not what was given.
        byte[] own = Form([Field("a")]);
        Assert.Contains("the file that was given", Caught((_, _) => own[^10] ^= 1, own));
        Assert.Contains("the field has no signature", Caught((_, whole) => Put(whole, "/FT /Sig", "/FT /Sag")));
        // An earlier signature that is no longer in the form.
        Assert.Contains("another number of signatures", Caught((_, whole) => Put(whole, "/Fields [5 0 R ", "/Fields [null  "), Form([Signed("a")])));
        Assert.Contains("the field has no signature", Caught((_, whole) => Put(whole, "(Signature1)", "(Signature7)")));
        Assert.Contains("which bytes it is for", Caught((_, whole) => Range(whole, (a, b) => $"[0 {a} {b}]")));
        foreach (Func<long, long, long, string> wrong in new Func<long, long, long, string>[]
        {
            (a, b, end) => $"[1 {a} {b} {end - b}]", (a, b, end) => $"[0 {a} {b} {end - b - 1}]", (a, b, end) => $"[0 {a} {b - 1} {end - b}]",
            (a, b, end) => $"[0 5 {b} {end - b}]", (a, b, end) => $"[0 {a} {a} {end - a}]", (a, b, end) => $"[0 {a} {end + 5} -5]",
        })
            Assert.Contains("not for all of the file", Caught((_, whole) => Range(whole, (a, b) => wrong(a, b, whole.Length))));
        foreach (Func<long, long, long, string> wrong in new Func<long, long, long, string>[]
        {
            (a, b, end) => $"[0 {a + 1} {b} {end - b}]", (a, b, end) => $"[0 {a} {b + 1} {end - b - 1}]", (a, b, end) => $"[0 {a} {b - 1} {end - b + 1}]",
        })
            Assert.Contains("something else is where", Caught((_, whole) => Range(whole, (a, b) => wrong(a, b, whole.Length))));
        // A gap from the brackets of the dictionary on would leave out what the signature says.
        Assert.Contains("something else is where", Caught((_, whole) => Range(whole, (a, b) => $"[0 {Encoding.Latin1.GetString(whole).LastIndexOf("<</Type /Sig ", StringComparison.Ordinal)} {b} {whole.Length - b}]")));
        Assert.Contains("is not the one that was left out", Caught((_, whole) => Put(whole, "/Contents", "/Contentz")));
        Assert.Contains("is not the one that was left out", Caught((_, whole) => { Put(whole, "/Contents", "/Contentz"); Put(whole, "/Location", "/Contents"); }));
        Assert.Contains("not those that were signed", Caught((prepared, _) => prepared.Content[5] ^= 1));
        Assert.Contains("not those that were signed", Caught((_, whole) => Put(whole, "(Anna Example)", "(Anne Example)")));
        Assert.Contains("not those that were signed", Caught((prepared, _) => prepared.Content[^3] ^= 1));
        // A field that the signature locks becomes read-only, and nothing else of it changes; nor does anything else of the file.
        byte[] locking = Form([Field("a", " /Lock <</Action /All>>"), "<</Subtype /Widget /FT /Tx /T (b) /V (x) /Ff 2 /Rect [0 0 9 9]>>", "<</Subtype /Widget /FT /Tx /T (c) /V (x) /Ff 1 /Rect [0 0 9 9]>>"]);
        Assert.Contains("more was changed of a field", Caught((_, whole) => Put(whole, "/V (x) /Ff 3", "/V (y) /Ff 3"), locking, "a"));
        Assert.Contains("more was changed of a field", Caught((_, whole) => Put(whole, "/V (x) /Ff 3", "/V (x) /Ff 7"), locking, "a"));
        Assert.Contains("more was changed of a field", Caught((_, whole) => Put(whole, "/V (x) /Ff 3", "/V (x) /Ff 2"), locking, "a"));
        // A number that is as good as the same, and an entry that was not there.
        byte[] number = Form([Field("a", " /Lock <</Action /All>>"), "<</Subtype /Widget /FT /Tx /T (b) /Z 1.000000000001>>"]);
        Assert.Contains("more was changed of a field", Caught((_, whole) => Put(whole, "/Z 1.000000000001", "/Z 1 /Aaaaaaaaa 1"), number, "a"));
        byte[] spare = Form([Field("a", " /Lock <</Action /All>>"), "<</Spare 1>>", "<</Subtype /Widget /FT /Tx /T (b)>>", "<</Spare 2>>"], list: "5 0 R 7 0 R");
        Assert.Contains("nothing to do with the signature", Caught((_, whole) => { Put(whole, "\n7 0 obj", "\n6 0 obj"); Put(whole, "\n7 1\n", "\n6 1\n"); }, spare, "a"));
        Assert.Contains("does not fit the file", Caught(verify: (_, _) => throw new CryptographicException("no")));
        Assert.Contains("did not pass the check", Caught((_, whole) => Put(whole, "startxref", "startxxxx")));
    }

    [Fact]
    public static void ASignatureThatIsTooLongForItsRoomIsNotCut()
    {
        var prepared = new PreparedSignature(Form([Field("a")]), Plain);
        Assert.Contains("takes 101 bytes, and 100 were kept", Assert.Throws<InvalidOperationException>(() => prepared.Finish(new byte[101], (_, _) => { })).Message);
        True(prepared.Finish([.. Enumerable.Repeat((byte)1, 100)], (_, _) => { }).Length > 0, "one that just fits");
    }

    // ---- damaged and hostile files ---------------------------------------------------------------------------------

    [Fact]
    public static void ADamagedFileIsRefusedWithWhatToDo()
    {
        byte[] file = Form([Field("a")]);
        string message = Assert.Throws<PdfFormatException>(() => Finished(file[..^30])).Message;
        True(message.StartsWith("The file is damaged, and a signature can be added only to one that is in order.") && message.EndsWith("sign the saved file."), message);
        // The damage is in an object that signing reads.
        Assert.Throws<PdfFormatException>(() => Finished(Form([Field("a").Replace("/T (a)", "/T a)")]), Plain with { FieldName = "a" }));
        Assert.Throws<PdfFormatException>(() => Finished(Form([], list: Field("a"))));
        Assert.Throws<PdfFormatException>(() => Finished(Form([Field("a")], catalog: " /Perms <</DocMDP 5>>")));
        Assert.Throws<PdfFormatException>(() => Finished(RawPdf.Build("/Root 1 0 R", "<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields 7>>>>", "<</Type /Pages /Kids [3 0 R] /Count 1>>", "<</Type /Page /Parent 2 0 R /MediaBox [0 0 99 99]>>")));
        // A field at two places, or a place that two fields have: which of them is signed is a guess.
        Assert.Contains("at two places", Assert.Throws<PdfFormatException>(() => Finished(Form([Field("a"), "<</T (b) /Kids [5 0 R]>>"]))).Message);
        Assert.Contains("at two places", Assert.Throws<PdfFormatException>(() => Finished(Form(["<</T (a) /FT /Sig /Kids [7 0 R]>>", "<</T (b) /FT /Sig /Kids [7 0 R]>>", "<</Subtype /Widget>>"], list: "5 0 R 6 0 R"))).Message);
        // The list of pages: which one is the first is a guess.
        Assert.Throws<PdfFormatException>(() => Finished(RawPdf.Build("/Root 1 0 R", "<</Type /Catalog /Pages 2 0 R>>", "<</Type /Pages /Kids [(x) 3 0 R] /Count 2>>", "<</Type /Page /Parent 2 0 R /MediaBox [0 0 99 99]>>")));
    }

    /// <summary>Small files whose forms stand for billions of fields, or for a name of gigabytes, end in time and in little memory.</summary>
    [Fact]
    public static void AHostileFormIsRefusedInTimeAndMemory()
    {
        const int levels = 24, wide = 20_000;
        var files = new Dictionary<string, byte[]>
        {
            // Each field beneath the one above it many times over: 40 to the power of 24 ways to the last.
            ["a field beneath many"] = Form([.. Enumerable.Range(0, levels).Select(i => i == levels - 1 ? "<</T (x) /FT /Tx>>" : $"<</T (n) /Kids [{string.Join(' ', Enumerable.Repeat($"{i + 6} 0 R", 40))}]>>")], list: "5 0 R"),
            ["a field beneath itself"] = Form(["<</T (x) /Kids [5 0 R]>>"], list: "5 0 R"),
            ["fields that share their places"] = Form(["[" + Refs(8, wide) + "]", "[" + Refs(8 + wide, wide) + "]", "null", .. Enumerable.Repeat("<</T (x) /FT /Tx /Kids 6 0 R>>", wide), .. Enumerable.Repeat("<</Subtype /Widget>>", wide)], list: Refs(8, wide)),
            ["fields that share a list of nothing"] = Form(["null", $"[{string.Join(' ', Enumerable.Repeat("null", wide))}]", "null", .. Enumerable.Repeat("<</T (x) /FT /Tx /Kids 6 0 R>>", wide)], list: Refs(8, wide)),
            ["a long name above many"] = Form([$"<</T ({new string('N', 1_000_000)}) /Kids 6 0 R>>", $"[{Refs(8, 2000)}]", "null", .. Enumerable.Repeat("<</T (x) /FT /Tx>>", 2000)], list: "5 0 R"),
            ["more annotations than are looked at"] = RawPdf.Build("/Root 1 0 R", "<</Type /Catalog /Pages 2 0 R>>", "<</Type /Pages /Kids [3 0 R] /Count 1>>", $"<</Type /Page /Parent 2 0 R /MediaBox [0 0 99 99] /Annots [{string.Join(' ', Enumerable.Repeat("4 0 R", 150_001))}]>>", "<</Subtype /Link>>"),
            ["more fields than are looked at"] = Form([$"[{string.Join(' ', Enumerable.Repeat("null", 150_001))}]", "<</T (a) /Kids 5 0 R>>"], list: "6 0 R"),
            // Beneath as many groups as it has full stops, each of which a lock could name.
            ["a name of full stops that is locked"] = Form([Field("Signature", " /Lock <</Action /Include /Fields [(x)]>>"), $"<</T ({new string('.', 1_000_000)}) /FT /Tx>>"]),
            ["a lock that names full stops"] = Form([Signed("s", $" /Reference [<</TransformMethod /FieldMDP /TransformParams <</Action /Exclude /Fields [({new string('.', 1_000_000)})]>>>>]")]),
            // Language escapes, which are not part of a text: a megabyte that says nothing.
            ["fields that share a long name of nothing"] = Form(["<FEFF" + string.Concat(Enumerable.Repeat("001B0065006E001B", 125_000)) + ">", .. Enumerable.Repeat("<</T 5 0 R /FT /Tx>>", 200)], list: Refs(6, 200)),
            ["fields nested deep"] = Form([.. Enumerable.Range(0, 200).Select(i => $"<</T (n) /Kids [{i + 6} 0 R]>>"), "<</T (x) /FT /Tx>>"], list: "5 0 R"),
            ["signatures that share a long list of what they are for"] = Form(["null", $"[{string.Join(' ', Enumerable.Repeat("<<>>", wide))}]", "null", .. Enumerable.Repeat("<</T (x) /FT /Sig /V <</Reference 6 0 R>>>>", wide)], list: Refs(8, wide)),
            ["a lock that names one long text many times"] = Form([$"({new string('N', 1_000_000)})", Signed("s", $" /Reference [<</TransformMethod /FieldMDP /TransformParams <</Action /Include /Fields [{string.Join(' ', Enumerable.Repeat("5 0 R", 200))}]>>>>]")], list: "6 0 R"),
            ["signatures that share a long list of locks"] = Form(["<</Type /Sig /Reference 6 0 R>>", $"[{string.Join(' ', Enumerable.Repeat("8 0 R", 1000))}]", $"[{string.Join(' ', Enumerable.Repeat("(x)", wide))}]", "<</TransformMethod /FieldMDP /TransformParams <</Action /Include /Fields 7 0 R>>>>", "<</T (s) /FT /Sig /V 5 0 R>>"], list: "9 0 R"),
        };
        // As many fields as are looked at, and a signature that locks them all. It is signed.
        byte[] locked = Form([Field("a", " /Lock <</Action /All>>"), .. Enumerable.Range(0, 100_000).Select(i => $"<</T (f{i}) /FT /Tx /Rect [0 0 9 9]>>")]);
        double before = ThreadCpu.Seconds();
        Finished(locked, Plain with { FieldName = "a" });
        InTime(ThreadCpu.Seconds() - before < 8, $"100,000 fields that are locked: {ThreadCpu.Seconds() - before:0.0} s");
        foreach (var (what, file) in files)
        {
            double started = ThreadCpu.Seconds();
            HostileFormTests.Costs(400 * HostileFormTests.MB, what, () => Assert.ThrowsAny<PdfException>(() => Finished(file, Plain with { FieldName = what.StartsWith("a name of", StringComparison.Ordinal) ? "Signature" : null })));
            InTime(ThreadCpu.Seconds() - started < 5, $"{what}: {ThreadCpu.Seconds() - started:0.0} s");
        }
    }
}
