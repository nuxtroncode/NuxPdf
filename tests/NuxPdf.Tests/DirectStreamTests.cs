using System.Text;
using NuxPdf;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// A stream that a dictionary or an array holds itself, as PdfDictionary.Get gives it, is saved as an object of its
/// own (NUXPDF-136). Before, it was written into the dictionary, which the format does not allow, and the whole object
/// was lost when the file was read.
/// </summary>
public static class DirectStreamTests
{
    private static PdfStream Stream(string text) => PdfStream.Create(Encoding.ASCII.GetBytes(text), compress: false);

    private static string TextOf(PdfObject? stream) => Encoding.ASCII.GetString(Assert.IsType<PdfStream>(stream).Decode());

    private static PdfDocument OnePage()
    {
        var doc = new PdfDocument { Reproducible = true };
        doc.AddPage();
        return doc;
    }

    /// <summary>How many objects of a file that was saved are streams with this text, whether or not anything leads to them.</summary>
    private static int Written(byte[] file, string text) => Encoding.Latin1.GetString(file).Split(text).Length - 1;

    /// <summary>
    /// The file is, byte for byte, the one that comes from putting a reference everywhere. The stream is met first
    /// where it is held itself, or first through its reference.
    /// </summary>
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public static void AStreamUnderTwoKeysIsSavedOnce(bool compress, bool referenceFirst)
    {
        byte[] Saved(bool direct)
        {
            var doc = OnePage();
            doc.CompressObjects = compress;
            var shared = new PdfRef(Stream("THE-STREAM"));
            PdfObject held = direct ? shared.Resolve() : shared;
            var dict = new PdfDictionary();
            if (referenceFirst) dict["A"] = shared;
            dict["B"] = held;
            dict["C"] = new PdfArray([held, new PdfDictionary { ["D"] = held }]);
            dict["E"] = shared;
            // Another reference, in an object that is written later.
            dict["F"] = new PdfRef(new PdfDictionary { ["G"] = held, ["H"] = shared });
            doc.Catalog["X"] = dict;
            byte[] first = doc.ToArray();
            // What the program has is as it was, and saves again as the same file.
            Assert.Same(held, dict["B"]);
            Assert.Same(shared, dict["E"]);
            Assert.Equal(first, doc.ToArray());
            return first;
        }
        byte[] file = Saved(direct: true);
        Assert.Equal(Saved(direct: false), file);
        Assert.Equal(1, Written(file, "THE-STREAM"));
        var back = PdfDocument.Open(TestOutput.Record(file), new PdfOpenOptions { Strict = true });
        var x = back.Catalog.GetDict("X")!;
        Assert.Equal("THE-STREAM", TextOf(x.Get("B")));
        Assert.Same(x["B"], x["E"]);
        Assert.Same(x["B"], x.GetArray("C")!.Items[0]);
        Assert.Empty(back.Warnings);
    }

    /// <summary>The case that was reported: the drawing of one state of a check box is used for another state too.</summary>
    [Fact]
    public static void ACheckBoxKeepsItsFieldWhenOneDrawingIsUsedForTwoStates()
    {
        var doc = OnePage();
        PdfRef Drawing(string content) => new(PdfStream.Create(Encoding.ASCII.GetBytes(content), dict: new PdfDictionary
        {
            ["Type"] = new PdfName("XObject"), ["Subtype"] = new PdfName("Form"), ["BBox"] = new PdfArray(0, 0, 10, 10),
        }));
        var states = new PdfDictionary { ["Yes"] = Drawing("0 0 10 10 re f"), ["Off"] = Drawing("0 0 10 10 re S") };
        var field = new PdfRef(new PdfDictionary
        {
            ["Type"] = new PdfName("Annot"), ["Subtype"] = new PdfName("Widget"), ["FT"] = new PdfName("Btn"), ["T"] = PdfString.FromText("agree"),
            ["Rect"] = new PdfArray(10, 10, 20, 20), ["AS"] = new PdfName("Off"), ["V"] = new PdfName("Off"), ["AP"] = new PdfDictionary { ["N"] = states },
        });
        doc.Pages[0].Dictionary["Annots"] = new PdfArray([field]);
        doc.Catalog["AcroForm"] = new PdfDictionary { ["Fields"] = new PdfArray([field]) };
        // In a file that was opened, as a program does it.
        var opened = RoundTrip(doc);
        var again = opened.Form.FindField("agree")!.Dictionary.GetDict("AP")!.GetDict("N")!;
        again["Too"] = again.Get("Yes")!;
        var back = RoundTrip(opened);
        Assert.Empty(back.Warnings);
        var box = back.Form.FindField("agree")!;
        Assert.Equal(["Yes", "Too"], box.States);
        var n = box.Dictionary.GetDict("AP")!.GetDict("N")!;
        Assert.Same(n["Yes"], n["Too"]);
        Assert.Equal("0 0 10 10 re f", TextOf(n.Get("Too")));
    }

    /// <summary>Strings and streams are encrypted by the number of their object in RC4 and AES-128.</summary>
    [Theory]
    [InlineData("new")]
    [InlineData("enc-rc4.pdf")]
    [InlineData("enc-aes128.pdf")]
    [InlineData("enc-aes256.pdf")]
    public static void AProtectedFileHoldsItToo(string file)
    {
        PdfDocument doc;
        if (file == "new") { doc = new PdfDocument(); doc.AddPage(); doc.Security.Encrypt("user", "owner"); }
        else doc = PdfDocument.Open(Asset(file), "owner");
        var stream = Stream("THE-STREAM");
        stream.Dictionary["Note"] = PdfString.FromText("a note");
        doc.Catalog["X"] = new PdfDictionary { ["A"] = stream, ["B"] = new PdfRef(stream), ["Text"] = PdfString.FromText("beside it") };
        for (int save = 1; save <= 2; save++)
        {
            byte[] saved = TestOutput.Record(doc.ToArray(), "owner");
            Assert.Equal(0, Written(saved, "THE-STREAM"));
            var back = PdfDocument.Open(saved, new PdfOpenOptions { Password = "owner", Strict = true });
            Assert.True(back.Security.WasEncrypted);
            var x = back.Catalog.GetDict("X")!;
            Assert.Equal("THE-STREAM", TextOf(x.Get("A")));
            Assert.Equal("a note", x.GetDict("A")!.GetText("Note"));
            Assert.Equal("beside it", x.GetText("Text"));
            Assert.Same(x["A"], x["B"]);
        }
    }

    [Theory, InlineData(true), InlineData(false)]
    public static void TheTrailerKeepsWhatItHoldsDirectly(bool compress)
    {
        var doc = OnePage();
        doc.CompressObjects = compress;
        var stream = Stream("THE-STREAM");
        doc.Trailer["X"] = stream;
        // A reference deeper in the trailer led to nothing in the file: it got its number after all objects were written.
        doc.Trailer["Y"] = new PdfDictionary { ["S"] = stream, ["Deep"] = new PdfArray([new PdfRef(new PdfDictionary { ["Text"] = PdfString.FromText("deep") })]) };
        doc.Info.Title = "title";
        doc.Trailer.GetDict("Info")!["Z"] = stream;
        byte[] file = TestOutput.Record(doc.ToArray());
        Assert.Equal(file, doc.ToArray());
        Assert.Equal(1, Written(file, "THE-STREAM"));
        // An opened document has only /Root and /Info of its trailer, so the reader is asked.
        var trailer = new NuxPdf.IO.PdfReader(file, "").Trailer;
        Assert.Equal("THE-STREAM", TextOf(trailer.Get("X")));
        Assert.Equal("deep", ((PdfDictionary)trailer.GetDict("Y")!.GetArray("Deep")![0]).GetText("Text"));
        Assert.Same(trailer["X"], trailer.GetDict("Y")!["S"]);
        Assert.Same(trailer["X"], trailer.GetDict("Info")!["Z"]);
    }

    [Fact]
    public static void StreamsInTheDictionariesOfStreamsAndInARingAreSaved()
    {
        var doc = OnePage();
        var (one, two) = (Stream("STREAM-ONE"), Stream("STREAM-TWO"));
        one.Dictionary["Next"] = two;
        two.Dictionary["Next"] = new PdfArray([one]);
        two.Dictionary["Me"] = two;
        doc.Catalog["X"] = one;
        var back = RoundTrip(doc);
        Assert.Empty(back.Warnings);
        var x = Assert.IsType<PdfStream>(back.Catalog.Get("X"));
        var next = Assert.IsType<PdfStream>(x.Dictionary.Get("Next"));
        Assert.Equal("STREAM-TWO", TextOf(next));
        Assert.Same(next, next.Dictionary.Get("Me"));
        Assert.Same(x, next.Dictionary.GetArray("Next")![0]);
    }

    /// <summary>A stream starts anew, so what is in it is not deeper for what it is in, however many there are.</summary>
    [Fact]
    public static void AStreamStartsAnewInDepth()
    {
        var doc = OnePage();
        PdfObject at = Stream("INNERMOST");
        for (int i = 0; i < 20_000; i++)
        {
            var next = Stream("");
            next.Dictionary["In"] = new PdfArray([at]);
            at = next;
        }
        doc.Catalog["X"] = at;
        var inside = RoundTrip(doc).Catalog.Get("X");
        while (((PdfStream)inside!).Dictionary.GetArray("In") is { } list) inside = list[0];
        Assert.Equal("INNERMOST", TextOf(inside));

        // Too deep without a stream between is still refused. A ring that goes through a stream is not named as the reason.
        var ring = Stream("");
        PdfObject deep = new PdfArray(1);
        for (int i = 0; i < 250; i++) deep = new PdfArray([deep]);
        doc.Catalog["X"] = new PdfDictionary { ["Ring"] = ring, ["Deep"] = deep };
        ring.Dictionary["Back"] = doc.Catalog["X"];
        Assert.StartsWith("A value is inside 200 or more", Assert.Throws<InvalidOperationException>(() => doc.ToArray()).Message);
    }

    [Theory, InlineData(false), InlineData(true)]
    public static void AStreamOfAnotherOpenedFileIsRefusedAsAReferenceToItIs(bool opened)
    {
        var source = OnePage();
        source.Pages[0].Dictionary["X"] = new PdfRef(Stream("THE-STREAM"));
        var other = RoundTrip(source);
        var doc = opened ? RoundTrip(OnePage()) : OnePage();
        doc.Catalog["X"] = other.Pages[0].Dictionary["X"];
        string message = Assert.Throws<InvalidOperationException>(() => doc.ToArray()).Message;
        Assert.Contains("of another opened file, in the document catalog", message);
        doc.Catalog["X"] = other.Pages[0].Dictionary.Get("X");
        Assert.Equal(message, Assert.Throws<InvalidOperationException>(() => doc.ToArray()).Message);
        doc.Catalog.Remove("X");
        doc.Trailer["X"] = new PdfArray([other.Pages[0].Dictionary.Get("X")!]);
        Assert.Contains("of another opened file, in the trailer", Assert.Throws<InvalidOperationException>(() => doc.ToArray()).Message);
        doc.Trailer.Remove("X");

        // As the message says: what ImportPages copied belongs to this document, and is used in it as often as wanted.
        var page = doc.ImportPages(other)[0].Dictionary;
        page["Y"] = page.Get("X")!;
        doc.Catalog["Y"] = page.Get("X")!;
        byte[] file = doc.ToArray();
        Assert.Equal(1, Written(file, "THE-STREAM"));
        Assert.Equal("THE-STREAM", TextOf(PdfDocument.Open(file).Catalog.Get("Y")));
    }

    [Fact]
    public static void PagesThatHoldAStreamDirectlyAreMerged()
    {
        PdfDocument Source(string text)
        {
            var doc = OnePage();
            var page = doc.Pages[0].Dictionary;
            page["XA"] = new PdfRef(Stream(text));
            page["XB"] = page.Get("XA")!;
            return doc;
        }
        var merged = PdfDocument.Merge(Source("STREAM-ONE"), RoundTrip(Source("STREAM-TWO")));
        var back = RoundTrip(merged);
        Assert.Empty(back.Warnings);
        Assert.Equal(2, back.Pages.Count);
        for (int i = 0; i < 2; i++)
            foreach (string key in new[] { "XA", "XB" })
                Assert.Equal(i == 0 ? "STREAM-ONE" : "STREAM-TWO", TextOf(back.Pages[i].Dictionary.Get(key)));
    }

    /// <summary>
    /// NUXPDF-144. ImportPages and Merge make one copy of a stream that several places hold themselves, as a save writes it once.
    /// Before, each place got a copy: eighteen streams that each hold the next one twice came as 262,144 streams.
    /// </summary>
    [Theory, InlineData(false), InlineData(true)]
    public static void AStreamInSeveralPlacesIsCopiedOnce(bool merge)
    {
        const int Count = 18;
        var source = OnePage();
        PdfStream? next = null;
        for (int i = Count - 1; i >= 0; i--)
        {
            var stream = Stream($"STREAM-{i:00}.");
            if (next is not null) (stream.Dictionary["A"], stream.Dictionary["B"]) = (next, new PdfArray([next]));
            next = stream;
        }
        source.Pages[0].Dictionary["X"] = next!;
        PdfDocument? target = null;
        var (_, bytes) = ThreadCpu.Cost(() =>
        {
            if (merge) target = PdfDocument.Merge(source);
            else (target = new PdfDocument()).ImportPages(source);
        });
        target!.Reproducible = true;
        target.CompressObjects = false;
        byte[] file = target.ToArray();
        for (int i = 0; i < Count; i++) Equal(1, Written(file, $"STREAM-{i:00}."), $"stream {i}:");
        True(bytes < 4 << 20, $"{bytes >> 10} KB for the copy");
        var back = PdfDocument.Open(file);
        Assert.Empty(back.Warnings);
        var first = Assert.IsType<PdfStream>(back.Pages[0].Dictionary.Get("X"));
        Assert.Same(first.Dictionary.Get("A"), first.Dictionary.GetArray("B")![0]);
        // A second copy of the page has the same one.
        if (!merge)
        {
            target.ImportPages(source);
            Equal(1, Written(target.ToArray(), "STREAM-00."), "after the page came again:");
        }
    }

    /// <summary>
    /// NUXPDF-200. The same where a place has the stream by a reference and another holds it itself, in either order: the reference
    /// is met first, and its copy is not made until the page is through, so the place that holds the stream made a second one. In
    /// a document that a program made, and in a file whose stream the program put into a second place.
    /// </summary>
    [Theory, InlineData(true, false), InlineData(false, false), InlineData(true, true), InlineData(false, true)]
    public static void AStreamByItsReferenceAndHeldItselfIsCopiedOnce(bool referenceFirst, bool opened)
    {
        var source = OnePage();
        var shared = new PdfRef(Stream("THE-STREAM"));
        source.Pages[0].Dictionary["XA"] = shared;
        if (opened) source = PdfDocument.Open(source.ToArray());
        var page = source.Pages[0].Dictionary;
        var held = page.Get("XA")!;
        if (!referenceFirst) { var reference = page["XA"]!; page.Remove("XA"); page["XB"] = held; page["XA"] = reference; }
        else page["XB"] = held;
        page["XC"] = new PdfArray([held, page["XA"]!]);
        var target = new PdfDocument { Reproducible = true, CompressObjects = false };
        target.ImportPages(source);
        byte[] file = target.ToArray();
        Equal(1, Written(file, "THE-STREAM"), "copies of the stream:");
        var back = PdfDocument.Open(file);
        Assert.Empty(back.Warnings);
        var copy = back.Pages[0].Dictionary;
        Assert.Equal("THE-STREAM", TextOf(copy.Get("XA")));
        Assert.Same(copy.Get("XA"), copy.Get("XB"));
        Assert.Same(copy.Get("XA"), copy.GetArray("XC")![0]);
        Assert.Same(copy.Get("XA"), copy.GetArray("XC")![1]);
        // A second copy of the page has the same one.
        target.ImportPages(source);
        Equal(1, Written(target.ToArray(), "THE-STREAM"), "after the page came again:");
    }

    /// <summary>Streams that hold each other in a ring, without a reference between them, are imported as they are saved.</summary>
    [Fact]
    public static void StreamsInARingAreImported()
    {
        var source = OnePage();
        var (one, two) = (Stream("STREAM-ONE"), Stream("STREAM-TWO"));
        one.Dictionary["Next"] = two;
        two.Dictionary["Next"] = new PdfArray([one]);
        two.Dictionary["Me"] = two;
        source.Pages[0].Dictionary["X"] = one;
        var target = new PdfDocument();
        target.ImportPages(source);
        var back = RoundTrip(target);
        Assert.Empty(back.Warnings);
        var x = Assert.IsType<PdfStream>(back.Pages[0].Dictionary.Get("X"));
        var next = Assert.IsType<PdfStream>(x.Dictionary.Get("Next"));
        Assert.Equal("STREAM-TWO", TextOf(next));
        Assert.Same(next, next.Dictionary.Get("Me"));
        Assert.Same(x, next.Dictionary.GetArray("Next")![0]);
    }

    /// <summary>
    /// NUXPDF-144. A check box whose drawings a program put into the widget itself is flattened as one whose drawings are
    /// objects of their own. Before, Flatten said that it had no appearance.
    /// </summary>
    [Theory, InlineData(true), InlineData(false)]
    public static void ACheckBoxWithDrawingsHeldDirectlyIsFlattened(bool states)
    {
        var doc = OnePage();
        PdfStream Drawing(string content) => PdfStream.Create(Encoding.ASCII.GetBytes(content), compress: false, dict: new PdfDictionary
        {
            ["Type"] = new PdfName("XObject"), ["Subtype"] = new PdfName("Form"), ["BBox"] = new PdfArray(0, 0, 10, 10),
        });
        PdfObject normal = states ? new PdfDictionary { ["Yes"] = Drawing("0 0 10 10 re f % DRAWN-YES"), ["Off"] = Drawing("0 0 10 10 re S % DRAWN-OFF") } : Drawing("0 0 10 10 re f % DRAWN-YES");
        var field = new PdfRef(new PdfDictionary
        {
            ["Type"] = new PdfName("Annot"), ["Subtype"] = new PdfName("Widget"), ["FT"] = new PdfName("Btn"), ["T"] = PdfString.FromText("agree"),
            ["Rect"] = new PdfArray(10, 10, 20, 20), ["AS"] = new PdfName("Yes"), ["V"] = new PdfName("Yes"), ["AP"] = new PdfDictionary { ["N"] = normal },
        });
        doc.Pages[0].Dictionary["Annots"] = new PdfArray([field]);
        doc.Catalog["AcroForm"] = new PdfDictionary { ["Fields"] = new PdfArray([field]) };
        doc.Form.Flatten();
        doc.CompressObjects = false;
        byte[] file = doc.ToArray();
        Equal(1, Written(file, "DRAWN-YES"), "the drawing that showed:");
        Equal(0, Written(file, "DRAWN-OFF"), "the other drawing:");
        var back = PdfDocument.Open(file);
        Assert.Empty(back.Warnings);
        Assert.Empty(back.Form.Fields);
        var drawn = Assert.Single(back.Pages[0].Dictionary.GetDict("Resources")!.GetDict("XObject")!.Entries);
        Assert.Equal("0 0 10 10 re f % DRAWN-YES", TextOf(drawn.Value.Resolve()));
        Assert.Contains($"/{drawn.Key} Do", ContentOf(back.Pages[0]));
    }

    /// <summary>
    /// NUXPDF-144. A reference that a program makes to a reference is written as the object at the end: nothing that the
    /// program made is an object that is only a reference to another, which other programs warn of. What a file that was
    /// opened has as such an object stays one: see the next test but one.
    /// </summary>
    [Theory, InlineData(true), InlineData(false)]
    public static void AReferenceToAReferenceIsWrittenAsTheObjectItLeadsTo(bool compress)
    {
        var doc = OnePage();
        doc.CompressObjects = compress;
        var inner = new PdfRef(Stream("THE-STREAM"));
        var outer = new PdfRef(new PdfRef(inner));
        doc.Catalog["X"] = outer;
        doc.Catalog["Y"] = inner;
        doc.Catalog["Z"] = new PdfRef(new PdfRef(new PdfDictionary { ["Mine"] = new PdfName("Yes") }));
        // A ring of references leads to no object, and is written as it was.
        var ring = new PdfRef(PdfNull.Instance);
        ring.Value = new PdfRef(ring);
        doc.Catalog["Ring"] = ring;
        byte[] file = doc.ToArray();
        Assert.Equal(file, doc.ToArray());
        Assert.Same(outer, doc.Catalog["X"]);
        var back = PdfDocument.Open(file);
        Assert.DoesNotContain(back.Warnings, warning => !warning.Message.Contains("Ring"));
        Assert.Equal("THE-STREAM", TextOf(back.Catalog.Get("X")));
        Assert.Same(back.Catalog.Get("X"), back.Catalog.Get("Y"));
        Assert.Equal("Yes", back.Catalog.GetDict("Z")!.GetName("Mine"));
        // X and Y name one object, and Z names the dictionary itself.
        var (x, y, z) = (Assert.IsType<PdfRef>(back.Catalog["X"]), Assert.IsType<PdfRef>(back.Catalog["Y"]), Assert.IsType<PdfRef>(back.Catalog["Z"]));
        Assert.Equal(x.Number, y.Number);
        Assert.IsType<PdfStream>(x.Value);
        Assert.IsType<PdfDictionary>(z.Value);
    }

    /// <summary>
    /// An object of a file can be only a reference to another ("5 0 R" between obj and endobj). Viewers do not all follow it, so a
    /// page shows what they find without it. Imported or merged, it stays such an object, as a save of the file writes it: written
    /// as the object it leads to, a page would show a picture that it did not show, or lose what a hidden layer or a soft mask
    /// now takes away. Only what a program makes itself is written as the object at the end.
    /// </summary>
    [Theory]
    [InlineData("picture"), InlineData("layer-off"), InlineData("soft-mask"), InlineData("font"), InlineData("kind"), InlineData("entry"), InlineData("contents")]
    public static void AnObjectOfAFileThatIsOnlyAReferenceStaysOneWhenItIsImported(string where)
    {
        const string form = "/Type /XObject /Subtype /Form /BBox [0 0 100 100]", image = "/Type /XObject /Subtype /Image /Width 1 /Height 1 /BitsPerComponent 8 /ColorSpace /DeviceRGB";
        string red = RawPdf.Stream(image, [255, 0, 0]);
        // Object 5 is only a reference to object 6. What the page has there: its list, a kind of it, an entry of it, or its content.
        var (page, catalog, six, seven, content) = where switch
        {
            "picture" => ("/Resources 5 0 R", "", "<</XObject <</Red 7 0 R>>>>", red, "q 50 0 0 50 10 10 cm /Red Do Q"),
            "layer-off" => ("/Resources 5 0 R", "/OCProperties <</OCGs [7 0 R] /D <</OFF [7 0 R]>>>>", "<</Properties <</L 7 0 R>>>>", "<</Type /OCG /Name (Hidden)>>", "/OC /L BDC 1 0 0 rg 10 10 50 50 re f EMC"),
            "soft-mask" => ("/Resources 5 0 R", "", "<</ExtGState <</G <</Type /ExtGState /SMask <</S /Luminosity /G 7 0 R>>>>>>>>", RawPdf.Stream(form + " /Group <</S /Transparency /CS /DeviceGray>>", Encoding.ASCII.GetBytes("1 g 10 10 25 50 re f")), "/G gs 1 0 0 rg 10 10 50 50 re f"),
            "font" => ("/Resources 5 0 R", "", "<</Font <</F <</Type /Font /Subtype /Type1 /BaseFont /Courier-Bold>>>>>>", "null", "BT /F 30 Tf 5 40 Td (Ag) Tj ET"),
            "kind" => ("/Resources <</XObject 5 0 R>>", "", "<</Red 7 0 R>>", red, "q 50 0 0 50 10 10 cm /Red Do Q"),
            "entry" => ("/Resources <</XObject <</Red 5 0 R>>>>", "", red, "null", "q 50 0 0 50 10 10 cm /Red Do Q"),
            _ => ("", "", RawPdf.Stream("", Encoding.ASCII.GetBytes("1 0 0 rg 10 10 50 50 re f")), "null", ""),
        };
        byte[] file = RawPdf.Build("/Root 1 0 R", $"<</Type /Catalog /Pages 2 0 R {catalog}>>", "<</Type /Pages /Count 1 /Kids [3 0 R]>>",
            $"<</Type /Page /Parent 2 0 R /MediaBox [0 0 100 100] {page} /Contents {(where == "contents" ? "5 0 R" : "4 0 R")}>>", RawPdf.Stream("", Encoding.ASCII.GetBytes(content)), "6 0 R", six, seven);
        static PdfObject? Place(PdfDocument doc, string where)
        {
            var page = doc.Pages[0].Dictionary;
            return where switch { "contents" => page["Contents"], "kind" => ((PdfDictionary)page["Resources"]!)["XObject"], "entry" => ((PdfDictionary)((PdfDictionary)page["Resources"]!)["XObject"]!)["Red"], _ => page["Resources"] };
        }
        static void IsOnlyAReference(byte[] saved, string where, string how)
        {
            var back = PdfDocument.Open(saved);
            Assert.True(Assert.IsType<PdfRef>(Place(back, where)).Value is PdfRef, $"{how}: what the page has there is an object that is only a reference");
            Assert.Empty(back.Warnings);
        }
        IsOnlyAReference(file, where, "the file");
        IsOnlyAReference(PdfDocument.Open(file).ToArray(), where, "saved");
        var imported = new PdfDocument();
        imported.ImportPages(PdfDocument.Open(file), 0, 1);
        IsOnlyAReference(imported.ToArray(), where, "imported");
        IsOnlyAReference(PdfDocument.Merge(PdfDocument.Open(file), PdfDocument.Open(file)).ToArray(), where, "merged");
        var strict = new PdfDocument();
        strict.ImportPages(PdfDocument.Open(file, new PdfOpenOptions { Strict = true }));
        IsOnlyAReference(strict.ToArray(), where, "imported in strict mode");
        Assert.Empty(imported.Warnings);
    }

    /// <summary>A dictionary has no need to be an object of its own: it is written in each place, and the guide says so.</summary>
    [Fact]
    public static void ADictionaryInTwoPlacesIsWrittenInBoth()
    {
        var doc = OnePage();
        var shared = new PdfDictionary { ["Text"] = PdfString.FromText("shared"), ["S"] = Stream("THE-STREAM") };
        doc.Catalog["X"] = new PdfArray([shared, shared]);
        var x = RoundTrip(doc).Catalog.GetArray("X")!;
        Assert.NotSame(x[0], x[1]);
        Assert.All(x.Items, one => Assert.Equal("shared", Assert.IsType<PdfDictionary>(one).GetText("Text")));
        Assert.Same(((PdfDictionary)x[0])["S"], ((PdfDictionary)x[1])["S"]);
    }
}
