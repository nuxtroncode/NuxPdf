using System.Text;
using NuxPdf;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>NUXPDF-161. What a drawn page takes of the resources of its page, held against what an import takes: the two are walked side by side.</summary>
public static class PlacedPageEntriesTests
{
    private static string S(string entries, string data) => RawPdf.Stream(entries, Encoding.Latin1.GetBytes(data));
    private static string R(int number) => $"{number} 0 R";

    /// <summary>Every entry that an imported page has and the form of the drawn page lacks, with the type of what holds it.</summary>
    private static SortedSet<string> LeftOut(byte[] file)
    {
        var (imported, drawn) = (new PdfDocument(), new PdfDocument());
        imported.ImportPages(PdfDocument.Open(file));
        drawn.AddPage(new PageSize(200, 100)).Graphics.DrawPage(PdfDocument.Open(file).Pages[0], 0, 0, 200);
        var page = RoundTrip(imported).Pages[0].Dictionary;
        var form = RoundTrip(drawn).Pages[0].Dictionary.GetDict("Resources")!.GetDict("XObject")!.Entries.Values.Select(value => value.Resolve()).OfType<PdfStream>().Single().Dictionary;
        var missing = new SortedSet<string>(StringComparer.Ordinal);
        var seen = new HashSet<PdfObject>(ReferenceEqualityComparer.Instance);
        void Walk(PdfObject? a, PdfObject? b, string path)
        {
            (a, b) = (a?.Resolve(), b?.Resolve());
            if (a is null or PdfNull || (a is PdfDictionary or PdfStream or PdfArray && !seen.Add(a))) return;
            if (a.GetType() != b?.GetType()) { missing.Add("something else at " + path); return; }
            if (a is PdfArray list)
            {
                var other = (PdfArray)b;
                if (list.Count != other.Count) missing.Add("the length of " + path);
                for (int i = 0; i < Math.Min(list.Count, other.Count); i++) Walk(list[i], other[i], $"{path}[{i}]");
            }
            else if ((a as PdfDictionary ?? (a as PdfStream)?.Dictionary) is { } dict)
            {
                var other = b as PdfDictionary ?? ((PdfStream)b).Dictionary;
                foreach (var (key, value) in dict.Entries)
                    if (other.Get(key) is { } there) Walk(value, there, path + "/" + key);
                    else if (value.Resolve() is not PdfNull) missing.Add($"{key} of {dict.GetName("Subtype") ?? dict.GetName("Type") ?? path}");
                if (a is PdfStream data && !data.RawData.Span.SequenceEqual(((PdfStream)b).RawData.Span)) missing.Add("the data of " + path);
            }
            else Equal(Encoding.Latin1.GetString(Written(a)), Encoding.Latin1.GetString(Written(b)), path);
        }
        Walk(page["Resources"], form["Resources"], "");
        Walk(page["Group"], form["Group"], "/Group");
        return missing;
    }

    private static byte[] Written(PdfObject value) => Encoding.Latin1.GetBytes(value switch
    {
        PdfName name => "/" + name.Value, PdfNumber number => number.Value.ToString(System.Globalization.CultureInfo.InvariantCulture), PdfString text => Convert.ToHexString(text.Bytes), PdfBool yes => yes.Value.ToString(), _ => "",
    });

    /// <summary>A page with every entry of ISO 32000 that something in the resources can have. What does not come along is this list, and nothing else.</summary>
    [Fact]
    public static void WhatStaysBehindIsAShortList()
    {
        string[] onPurpose =
        [
            // The document: files, metadata, and what programs keep for themselves. The numbers of tags stay behind in both.
            "AF of Image", "ID of Image", "LastModified of Form", "PieceInfo of Form",
            // A picture or a page in another file, to put in the place of this one.
            "OPI of Image", "OPI of Form", "Ref of Form",
            // What a map or a drawing is measured with.
            "Measure of Image", "PtData of Image",
            // What a program notes in a mark for itself, and what the mark says of the layout.
            "Attached of Header", "Custom of Header",
            // The number of a tag that does not come along (NUXPDF-211).
            "MCID of Header",
            "Metadata of Form", "Metadata of /XObject/Fm/Group/CS[1]", "Metadata of /Font/F1/FontDescriptor/FontFile",
        ];
        const string Fn0 = "/FunctionType 0 /Domain [0 1] /Range [0 1] /Size [2] /BitsPerSample 8 /Order 1 /Encode [0 1] /Decode [0 1]";
        const string Img = "/Type /XObject /Subtype /Image /Width 1 /Height 1 /BitsPerComponent 8 /ColorSpace /DeviceGray";
        var o = new List<string> { "" }; int Add(string body) { o.Add(body); return o.Count - 1; } string R(int n) => n + " 0 R";
        int fn0 = Add(S(Fn0, "AB")), fn2 = Add("<</FunctionType 2 /Domain [0 1] /Range [0 1] /C0 [0] /C1 [1] /N 1>>"), fn4 = Add(S("/FunctionType 4 /Domain [0 1] /Range [0 1]", "{ }"));
        int fn3 = Add($"<</FunctionType 3 /Domain [0 1] /Functions [{R(fn2)} {R(fn2)}] /Bounds [0.5] /Encode [0 1 0 1]>>");
        int icc = Add(S("/N 3 /Alternate /DeviceRGB /Range [0 1 0 1 0 1] /Metadata " + R(fn4), "ICC"));
        int globals = Add(S("", "G"));
        int smask = Add(S(Img + " /Matte [0] /Decode [0 1] /Interpolate true", "A"));
        int stencil = Add(S("/Type /XObject /Subtype /Image /W 1 /H 1 /IM true /BPC 1 /D [1 0] /I true /F /CCF /DP <</K -1 /Columns 1 /Rows 1 /EndOfLine false /EncodedByteAlign false /EndOfBlock true /BlackIs1 false /DamagedRowsBeforeError 0>>", "A"));
        int alt = Add(S(Img, "B")); int ocg = Add("<</Type /OCG /Name (L) /Intent [/View /Design] /Usage <</CreatorInfo <</Creator (c) /Subtype /Artwork>> /Language <</Lang (en) /Preferred /ON>> /Export <</ExportState /ON>> /Zoom <</min 0 /max 9>> /Print <</Subtype /Watermark /PrintState /ON>> /View <</ViewState /ON>> /User <</Type /Ind /Name (n)>> /PageElement <</Subtype /HF>>>>>>");
        int ocmd = Add($"<</Type /OCMD /OCGs [{R(ocg)}] /P /AnyOn /VE [/Or {R(ocg)}]>>");
        int img = Add(S(Img + $" /Intent /Perceptual /ImageMask false /Mask [0 0] /Decode [0 1] /Interpolate false /Alternates [<</Image {R(alt)} /DefaultForPrinting true /OC {R(ocg)}>>] /SMask {R(smask)} /SMaskInData 0 /Name /Im /StructParent 1 /ID (id) /OPI <</1.3 <</F (f)>>>> /OC {R(ocmd)} /Measure <</Type /Measure>> /PtData <</Type /PtData>> /AF [] /Filter [/JBIG2Decode] /DecodeParms [<</JBIG2Globals {R(globals)}>>] /DL 1", "A"));
        int img2 = Add(S(Img + $" /Mask {R(stencil)} /Filter /LZWDecode /DecodeParms <</Predictor 12 /Colors 1 /BitsPerComponent 8 /Columns 1 /EarlyChange 0>> /FFilter /X /FDecodeParms <<>>", "A"));
        int img3 = Add(S(Img.Replace("/DeviceGray", "/DeviceRGB") + " /Filter /DCTDecode /DecodeParms <</ColorTransform 1>>", "A"));
        int group = Add($"<</Type /Group /S /Transparency /CS [/ICCBased {R(icc)}] /I true /K true>>");
        int inner = Add(S("/Type /XObject /Subtype /Form /BBox [0 0 1 1]", ""));
        int form = Add(S($"/Type /XObject /Subtype /Form /FormType 1 /BBox [0 0 9 9] /Matrix [1 0 0 1 0 0] /Resources <</XObject <</In {R(inner)}>> /ProcSet [/PDF]>> /Group {R(group)} /Ref <</F (x.pdf) /Page 0>> /PieceInfo <</A <<>>>> /LastModified (D:2020) /StructParents 2 /OPI <<>> /OC {R(ocg)} /Name /Fm /Metadata {R(fn4)}", "/In Do"));
        int ps = Add(S("/Type /XObject /Subtype /PS /Level1 " + R(fn4), "%!"));
        int ht1 = Add($"<</Type /Halftone /HalftoneType 1 /HalftoneName (h) /Frequency 60 /Angle 45 /SpotFunction /Round /AccurateScreens true /TransferFunction {R(fn2)}>>");
        int ht6 = Add(S($"/Type /Halftone /HalftoneType 6 /Width 1 /Height 1 /TransferFunction /Identity", "A")); int ht10 = Add(S("/Type /Halftone /HalftoneType 10 /Xsquare 1 /Ysquare 1", "AB")); int ht16 = Add(S("/Type /Halftone /HalftoneType 16 /Width 1 /Height 1 /Width2 1 /Height2 1", "ABCD"));
        int ht5 = Add($"<</Type /Halftone /HalftoneType 5 /HalftoneName (five) /Cyan {R(ht1)} /Magenta {R(ht6)} /Spot#20One {R(ht10)} /Default {R(ht16)}>>");
        int maskForm = Add(S($"/Type /XObject /Subtype /Form /BBox [0 0 9 9] /Group <</S /Transparency /CS /DeviceGray>>", ""));
        int fontFile = Add(S("/Length1 1 /Length2 0 /Length3 0 /Metadata " + R(fn4), "A")); int fontFile3 = Add(S("/Subtype /CIDFontType0C", "A")); int cidset = Add(S("", "A"));
        int desc = Add($"<</Type /FontDescriptor /FontName /F /FontFamily (F) /FontStretch /Normal /FontWeight 400 /Flags 32 /FontBBox [0 0 1 1] /ItalicAngle 0 /Ascent 1 /Descent 0 /Leading 0 /CapHeight 1 /XHeight 1 /StemV 1 /StemH 1 /AvgWidth 1 /MaxWidth 1 /MissingWidth 1 /FontFile {R(fontFile)} /CharSet (/a)>>");
        int cdesc = Add($"<</Type /FontDescriptor /FontName /C /Flags 4 /FontBBox [0 0 1 1] /ItalicAngle 0 /Ascent 1 /Descent 0 /CapHeight 1 /StemV 1 /FontFile3 {R(fontFile3)} /FontFile2 {R(fontFile)} /Style <</Panose (123456789012)>> /Lang /en /FD <</Alphabetic <</Type /FontDescriptor /FontName /C /Flags 4 /StemV 2>>>> /CIDSet {R(cidset)}>>");
        int baseCmap = Add(S("/Type /CMap /CMapName /Base /CIDSystemInfo <</Registry (Adobe) /Ordering (Identity) /Supplement 0>> /WMode 0", "x"));
        int cmap = Add(S($"/Type /CMap /CMapName /Mine /CIDSystemInfo <</Registry (Adobe) /Ordering (Identity) /Supplement 0>> /WMode 1 /UseCMap {R(baseCmap)}", "x"));
        int gidmap = Add(S("", "AB"));
        int cidfont = Add($"<</Type /Font /Subtype /CIDFontType2 /BaseFont /C /CIDSystemInfo <</Registry (Adobe) /Ordering (Identity) /Supplement 0>> /FontDescriptor {R(cdesc)} /DW 1000 /W [0 [500]] /DW2 [880 -1000] /W2 [0 [1 2 3]] /CIDToGIDMap {R(gidmap)}>>");
        int type0 = Add($"<</Type /Font /Subtype /Type0 /BaseFont /C /Encoding {R(cmap)} /DescendantFonts [{R(cidfont)}] /ToUnicode {R(baseCmap)}>>");
        int type1 = Add($"<</Type /Font /Subtype /Type1 /Name /F1 /BaseFont /F /FirstChar 32 /LastChar 32 /Widths [500] /FontDescriptor {R(desc)} /Encoding <</Type /Encoding /BaseEncoding /WinAnsiEncoding /Differences [32 /space]>> /ToUnicode {R(baseCmap)}>>");
        int glyph = Add(S("", "0 0 d0"));
        int type3 = Add($"<</Type /Font /Subtype /Type3 /Name /T3 /FontBBox [0 0 1 1] /FontMatrix [1 0 0 1 0 0] /CharProcs <</a {R(glyph)}>> /Encoding <</Type /Encoding /Differences [97 /a]>> /FirstChar 97 /LastChar 97 /Widths [1] /Resources <</XObject <</In {R(inner)}>>>> /FontDescriptor {R(desc)} /ToUnicode {R(baseCmap)}>>");
        int old = Add("<</Type /Font /Subtype /TrueType /BaseFont /Arial>>"); int noType = Add("<</BaseFont /Helvetica /Subtype /Type1>>");
        string devN = $"[/DeviceN [/Cyan /Spot] /DeviceCMYK {R(fn4)} <</Subtype /NChannel /Colorants <</Spot [/Separation /Spot /DeviceGray {R(fn2)}]>> /Process <</ColorSpace /DeviceCMYK /Components [/Cyan /Magenta /Yellow /Black]>> /MixingHints <</Solidities <</Spot 1>> /PrintingOrder [/Cyan /Spot] /DotGain <</Spot {R(fn2)}>>>>>>]";
        string spaces = $"/C1 [/CalGray <</WhitePoint [1 1 1] /BlackPoint [0 0 0] /Gamma 2>>] /C2 [/CalRGB <</WhitePoint [1 1 1] /BlackPoint [0 0 0] /Gamma [2 2 2] /Matrix [1 0 0 0 1 0 0 0 1]>>] /C3 [/Lab <</WhitePoint [1 1 1] /BlackPoint [0 0 0] /Range [-9 9 -9 9]>>] /C4 [/ICCBased {R(icc)}] /C5 [/Indexed /DeviceRGB 0 <000000>] /C6 [/Separation /Spot /DeviceGray {R(fn0)}] /C7 {devN} /C8 [/Pattern /DeviceRGB] /DefaultGray [/CalGray <</WhitePoint [1 1 1]>>] /DefaultRGB [/ICCBased {R(icc)}] /DefaultCMYK /DeviceCMYK /C9 /DeviceGray";
        string Sh(int t, string more) => $"<</ShadingType {t} /ColorSpace /DeviceGray /Background [0] /BBox [0 0 1 1] /AntiAlias true {more}>>";
        int sh4 = Add(S($"/ShadingType 4 /ColorSpace /DeviceGray /BitsPerCoordinate 8 /BitsPerComponent 8 /BitsPerFlag 8 /Decode [0 1 0 1 0 1] /Function {R(fn2)}", "A")); int sh5 = Add(S("/ShadingType 5 /ColorSpace /DeviceGray /BitsPerCoordinate 8 /BitsPerComponent 8 /VerticesPerRow 2 /Decode [0 1 0 1 0 1]", "A"));
        string shadings = $"/S1 {Sh(1, $"/Domain [0 1 0 1] /Matrix [1 0 0 1 0 0] /Function {R(fn4)}")} /S2 {Sh(2, $"/Coords [0 0 1 1] /Domain [0 1] /Function {R(fn3)} /Extend [true true]")} /S3 {Sh(3, $"/Coords [0 0 0 1 1 1] /Function {R(fn0)} /Extend [false false]")} /S4 {R(sh4)} /S5 {R(sh5)}";
        string gs = $"/Type /ExtGState /LW 1 /LC 1 /LJ 1 /ML 1 /D [[1] 0] /RI /Perceptual /OP true /op true /OPM 1 /Font [{R(type1)} 9] /BG {R(fn2)} /BG2 /Default /UCR {R(fn2)} /UCR2 /Default /TR [{R(fn2)} {R(fn2)} {R(fn2)} {R(fn2)}] /TR2 /Default /HT {R(ht5)} /HTO [0 0] /HTP [0 0] /FL 1 /SM 0.1 /SA true /BM /Multiply /SMask <</Type /Mask /S /Luminosity /G {R(maskForm)} /BC [0] /TR {R(fn2)}>> /CA 1 /ca 1 /AIS false /TK true /UseBlackPtComp /ON";
        int tiling = Add(S($"/Type /Pattern /PatternType 1 /PaintType 1 /TilingType 1 /BBox [0 0 1 1] /XStep 1 /YStep 1 /Resources <</Font <</F {R(type1)}>>>> /Matrix [1 0 0 1 0 0]", ""));
        string patterns = $"/P1 {R(tiling)} /P2 <</Type /Pattern /PatternType 2 /Shading {Sh(2, $"/Coords [0 0 1 1] /Function {R(fn2)}")} /Matrix [1 0 0 1 0 0] /ExtGState <</Type /ExtGState /LW 2>>>>";
        string props = $"/MC0 {R(ocg)} /MC1 {R(ocmd)} /MC2 <</MCID 0 /Lang (en) /ActualText (a) /Alt (b) /E (c) /Type /Pagination /Subtype /Header /Attached [/Top] /BBox [0 0 1 1] /Custom 1>>";
        string res = $"<</ProcSet [/PDF /Text] /Font <</F1 {R(type1)} /F0 {R(type0)} /F3 {R(type3)} /F4 {R(old)} /F5 {R(noType)}>> /XObject <</Im {R(img)} /Im2 {R(img2)} /Im3 {R(img3)} /Fm {R(form)} /Ps {R(ps)}>> /ColorSpace <<{spaces}>> /Pattern <<{patterns}>> /Shading <<{shadings}>> /ExtGState <</G0 <<{gs}>>>> /Properties <<{props}>>>>";
        // Only what the content names comes along, so it names them all, in a comment.
        int content = Add(S("", "BT /F1 9 Tf 1 1 Td ( ) Tj ET % /F0 /F3 /F4 /F5 /Im /Im2 /Im3 /Fm /Ps /P1 /P2 /G0 /MC0 /MC1 /MC2")); int pages = o.Count + 1, page = o.Count, cat = o.Count + 2;
        o.Add($"<</Type /Page /Parent {R(pages)} /MediaBox [0 0 100 100] /Resources {res} /Contents {R(content)} /Group {R(group)}>>"); o.Add($"<</Type /Pages /Count 1 /Kids [{R(page)}]>>"); o.Add($"<</Type /Catalog /Pages {R(pages)} /OCProperties <</OCGs [{R(ocg)}] /D <<>>>>>>");
        Equal(string.Join("\n", onPurpose.Order(StringComparer.Ordinal)), string.Join("\n", LeftOut(RawPdf.Build($"/Root {R(cat)}", [.. o.Skip(1)]))));
    }

    /// <summary>
    /// A list of names can have any name in it, those too that say what a tag, an annotation, a field, a page or a file is. A
    /// list was taken for a tag because it had an S and a P: the text of a Type 3 font was lost, and a hidden layer shown.
    /// </summary>
    [Theory, InlineData(false), InlineData(true), InlineData(false, false), InlineData(true, false)]
    public static void AListIsNotJudgedByTheNamesInIt(bool apart, bool named = true)
    {
        string[] names = ("S P K Pg Alt Type Subtype Kids Parent Prev Next First Last Count Title Dest D A AA F UF EF JS N AP AS T V FT Ff DA DV Rect Annots Contents Length Filter DecodeParms MediaBox Resources " +
            "Font XObject Pattern Shading ExtGState ColorSpace Properties ProcSet CharProcs Colorants Encoding HalftoneType Default Pages Names Fields XFA OCGs Metadata Widths W BBox ByteRange UbF1 UbP1").Split(' ');
        var o = new List<string>
        {
            "<</Type /Catalog /Pages 2 0 R /OCProperties <</OCGs [8 0 R] /D <</OFF [8 0 R]>>>>>>", "<</Type /Pages /Count 1 /Kids [3 0 R]>>", "",
            // Only what the content names comes along, so it names them all, in a comment.
            S("", $"BT /T3 20 Tf 0 0 Td (AB) Tj ET /OC /S BDC 100 0 100 100 re f EMC % /C0 /Fm /{string.Join(" /", names)}"),
            "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica>>", S("/Type /XObject /Subtype /Form /BBox [0 0 9 9]", ""),
            S("/PatternType 1 /PaintType 1 /TilingType 1 /BBox [0 0 9 9] /XStep 9 /YStep 9 /Resources <<>>", ""), "<</Type /OCG /Name (Hidden)>>",
            "<</FunctionType 2 /Domain [0 1] /C0 [0] /C1 [1] /N 1>>", "<</ShadingType 2 /ColorSpace /DeviceGray /Coords [0 0 1 0] /Function 9 0 R>>", S("", "1 0 0 0 1 1 d1 0 0 1 1 re f"),
            "<</Type /Halftone /HalftoneType 1 /Frequency 60 /Angle 45 /SpotFunction /Round>>", "<</Type /FontDescriptor /FontName /C /Flags 4 /StemV 2>>",
        };
        string List(string value, params string[] without)
        {
            string list = $"<<{string.Join(" ", names.Except(without).Select(name => $"/{name} {value}"))}>>";
            if (!apart) return list;
            o.Add(list);
            return R(o.Count);
        }
        string glyphs = List("11 0 R"), halftone = List("12 0 R", "Type", "HalftoneType").Replace("<<", "<</Type /Halftone /HalftoneType 5 ");
        if (apart) o[^1] = o[^1].Replace("<<", "<</Type /Halftone /HalftoneType 5 ");
        string type3 = $"<</Type /Font /Subtype /Type3 /FontBBox [0 0 1 1] /FontMatrix [1 0 0 1 0 0] /CharProcs {glyphs} /Encoding <</Type /Encoding /Differences [65 /S /P]>> /FirstChar 65 /LastChar 66 /Widths [1 1]>>";
        string descriptor = $"<</Type /FontDescriptor /FontName /C /Flags 4 /FD {List("13 0 R")}>>";
        string cid = $"<</Type /Font /Subtype /Type0 /BaseFont /C /Encoding /Identity-H /DescendantFonts [<</Type /Font /Subtype /CIDFontType2 /BaseFont /C /CIDSystemInfo <</Registry (Adobe) /Ordering (Identity) /Supplement 0>> /FontDescriptor {descriptor}>>]>>";
        string inks = $"[/DeviceN [/S /P] /DeviceGray 9 0 R <</Subtype /DeviceN /Colorants {List("[/Separation /S /DeviceGray 9 0 R]")} /MixingHints <</Solidities {List("1")} /DotGain {List("9 0 R")}>>>>]";
        string kinds = $"/Pattern {List("7 0 R")} /Shading {List("10 0 R")} /Properties {List("8 0 R")} /ExtGState {List($"<</LW 1 /HT {halftone}>>")}";
        o.Add($"<</Font {List("5 0 R")} /XObject {List("6 0 R")} /ColorSpace {List("/DeviceGray")} {kinds}>>");
        string inner = R(o.Count);
        // The form names them all too: of a list of its own, what its content does not name and the page has as well would stay behind (NUXPDF-174).
        o.Add(S($"/Type /XObject /Subtype /Form /BBox [0 0 9 9] /Resources {inner}", named ? $"% /{string.Join(" /", names)}" : ""));
        // The page has them all by way of a form, and itself those that show and those in a font or a color space.
        o[2] = $"<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 100] /Contents 4 0 R /Resources <</Font <</T3 {type3} /C0 {cid}>> {kinds} /ColorSpace <</Inks {inks}>> /XObject <</Fm {R(o.Count)}>>>>>>";
        byte[] file = RawPdf.Build("/Root 1 0 R", [.. o]);
        // A form that names none of them, drawn with its page: the patterns that the list of its own has and the page has too stay behind, and nothing else.
        string[] behind = named || apart ? [] : [.. names.Select(name => $"{name} of /XObject/Fm/Resources/Pattern").Order(StringComparer.Ordinal)];
        Equal(string.Join(", ", behind), string.Join(", ", LeftOut(file)), "what is left out:");
        var target = new PdfDocument();
        target.AddPage(new PageSize(200, 100)).Graphics.DrawPage(PdfDocument.Open(file).Pages[0], 0, 0, 200);
        var drawn = IndependentReader.Render(TestOutput.Record(target.ToArray()));
        Equal(((byte)0, (byte)0, (byte)0), drawn.Pixel(10, 90), "the first letter;");
        Equal(((byte)0, (byte)0, (byte)0), drawn.Pixel(30, 90), "the second;");
        Equal(((byte)255, (byte)255, (byte)255), drawn.Pixel(150, 50), "what is in the hidden layer;");
    }

    /// <summary>
    /// What a page is drawn with can say that it is something of a document, an annotation for one, or have the two entries that a tag
    /// has. Such a picture, form, pattern or profile is drawn all the same, so it comes along. Only what says that it is an attached
    /// file or metadata stays behind when a page is drawn. No kind of it ends in an exception.
    /// </summary>
    [Theory]
    [InlineData("/Type /Annot"), InlineData("/Type /Catalog"), InlineData("/Type /StructTreeRoot"), InlineData("/Type /StructElem"), InlineData("/Type /Outlines"), InlineData("/Type /Filespec")]
    [InlineData("/Type /EmbeddedFile"), InlineData("/Type /Metadata"), InlineData("/Type /Page"), InlineData("/Type /Pages"), InlineData("/S /P /P 2 0 R"), InlineData("/Type 7")]
    public static void WhatSaysThatItIsNoResource(string says)
    {
        string T(string entries) => entries + " " + says;
        const string image = "/Subtype /Image /Width 1 /Height 1 /BitsPerComponent 8 /ColorSpace /DeviceGray";
        byte[] file = RawPdf.Build("/Root 1 0 R", "<</Type /Catalog /Pages 2 0 R>>", "<</Type /Pages /Kids [3 0 R 4 0 R] /Count 2>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 100] /Resources 5 0 R /Contents 6 0 R /Group 16 0 R>>", "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 100] /Resources 5 0 R /Contents 6 0 R>>",
            "<</XObject <</Im 7 0 R /Fm 8 0 R>> /Pattern <</Pa 9 0 R>> /Font <</Ty 10 0 R /Od 17 0 R>> /ExtGState <</Gs 12 0 R /Og 18 0 R>> /ColorSpace <</Cs [/ICCBased 14 0 R]>>>>",
            S("", "/Im Do /Fm Do /Pattern cs /Pa scn 0 0 9 9 re f /Gs gs /Og gs /Cs cs BT /Ty 9 Tf (a) Tj /Od 9 Tf (a) Tj ET"),
            S(T(image + " /SMask 15 0 R"), "1"), S(T("/Subtype /Form /BBox [0 0 9 9]"), "% MARK-2"), S(T("/PatternType 1 /PaintType 1 /TilingType 1 /BBox [0 0 9 9] /XStep 9 /YStep 9 /Resources <<>>"), "% MARK-3"),
            "<</Type /Font /Subtype /Type3 /FontBBox [0 0 1 1] /FontMatrix [1 0 0 1 0 0] /FirstChar 97 /LastChar 97 /Widths [1] /Encoding <</Differences [97 /a]>> /CharProcs <</a 11 0 R>>>>", S(T(""), "1 0 d0 % MARK-4"),
            "<</SMask <</S /Luminosity /G 13 0 R>>>>", S(T("/Subtype /Form /BBox [0 0 9 9] /Group <</S /Transparency>>"), "% MARK-5"), S(T("/N 1"), "MARK-6"), S(T(image), "2"),
            $"<<{T(says[1] == 'S' ? "" : "/S /Transparency")}>>", $"<<{T("/Subtype /Type1 /BaseFont /Helvetica")}>>", $"<<{T("/LW 1")}>>");
        foreach (bool import in new[] { false, true })
        {
            var source = PdfDocument.Open(file);
            var target = new PdfDocument();
            if (import) for (int i = 0; i < 2; i++) target.ImportPages(source, i, 1);
            else foreach (var page in source.Pages) target.AddPage(new PageSize(200, 100)).Graphics.DrawPage(page, 0, 0, 200);
            byte[] saved = target.ToArray();
            bool comes = import || says is not ("/Type /EmbeddedFile" or "/Type /Metadata");
            string text = PageTests.Reachable(saved).Text;
            for (int mark = 2; mark < 7; mark++) Equal(comes, text.Contains("MARK-" + mark), $"{(import ? "imported" : "drawn")}, MARK-{mark}:");
            Equal(comes ? 2 : 0, Pictures(saved), "pictures:");
        }

        static int Pictures(byte[] pdf)
        {
            var (seen, todo) = (new HashSet<PdfObject>(ReferenceEqualityComparer.Instance), new Stack<PdfObject>([PdfDocument.Open(pdf).Trailer]));
            int found = 0;
            while (todo.TryPop(out var next))
            {
                if (next.Resolve() is not (PdfArray or PdfDictionary or PdfStream) || !seen.Add(next = next.Resolve())) continue;
                if (next is PdfArray array) foreach (var item in array.Items) todo.Push(item);
                else foreach (var value in (next as PdfDictionary ?? ((PdfStream)next).Dictionary).Entries.Values) todo.Push(value);
                if (next is PdfStream { Dictionary: var picture } && picture.GetName("Subtype") == "Image") found++;
            }
            return found;
        }
    }

    /// <summary>A picture that says it is an annotation or a tag is drawn, but what it names as one does not come along with it.</summary>
    [Theory]
    [InlineData("/Type /Annot /Contents (SECRET-1) /P 3 0 R /Popup 6 0 R /Parent 6 0 R /A 6 0 R"), InlineData("/S /P /P 6 0 R /K 6 0 R /T (SECRET-2)")]
    [InlineData("/Type /StructElem /S /P /P 6 0 R /K [6 0 R]"), InlineData("/Type /Catalog /Pages 2 0 R /AcroForm 6 0 R /Names 6 0 R"), InlineData("/Type /Filespec /F (SECRET-3) /EF <</F 7 0 R>>")]
    public static void WhatSuchAPictureNamesStaysBehind(string says)
    {
        byte[] file = RawPdf.Build("/Root 1 0 R", "<</Type /Catalog /Pages 2 0 R>>", "<</Type /Pages /Kids [3 0 R] /Count 1>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 100] /Resources <</XObject <</Im 5 0 R>>>> /Contents 4 0 R /Annots [6 0 R]>>", S("", "/Im Do"),
            S("/Subtype /Image /Width 6 /Height 1 /BitsPerComponent 8 /ColorSpace /DeviceGray " + says, "MARK-1"),
            "<</Type /StructElem /S /P /P 2 0 R /Subtype /Popup /Contents (SECRET-4) /T (SECRET-5) /ActualText (SECRET-6)>>", S("/Type /EmbeddedFile", "SECRET-7"));
        var target = new PdfDocument();
        target.AddPage(new PageSize(200, 100)).Graphics.DrawPage(PdfDocument.Open(file).Pages[0], 0, 0, 200);
        var (pages, text) = PageTests.Reachable(target.ToArray());
        Equal("1 page, picture: True, secret: False", $"{pages} page, picture: {text.Contains("MARK-1")}, secret: {text.Contains("SECRET")}");
    }
}
