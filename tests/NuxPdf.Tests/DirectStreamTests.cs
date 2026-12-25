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
        var again = opened.Form!.FindField("agree")!.Dictionary.GetDict("AP")!.GetDict("N")!;
        again["Too"] = again.Get("Yes")!;
        var back = RoundTrip(opened);
        Assert.Empty(back.Warnings);
        var box = back.Form!.FindField("agree")!;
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
