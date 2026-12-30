using System.Text;
using System.Xml.Linq;
using NuxPdf;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>NUXPDF-228. Attaching files to a document, and adding properties to its metadata.</summary>
public static class AttachFileTests
{
    private static readonly PdfFont Arimo = new(PdfFontFamily.Arimo.Regular, 12);
    private static readonly XNamespace Own = "https://example.org/own#";
    private static readonly XNamespace Schema = "http://www.aiim.org/pdfa/ns/schema#", Property = "http://www.aiim.org/pdfa/ns/property#";

    private static PdfDocument Made(PdfALevel level = PdfALevel.None)
    {
        var pdf = new PdfDocument { PdfA = level };
        pdf.AddPage().Graphics.DrawString("With a file", Arimo, PdfColor.Black, 40, 40);
        return pdf;
    }

    /// <summary>The names in the tree of a document with a tree of one part, in the order they are in, with what the files hold.</summary>
    private static List<(string Key, PdfDictionary File, string Holds)> Files(PdfDocument pdf)
    {
        var pairs = pdf.Catalog.GetDict("Names")!.GetDict("EmbeddedFiles")!.GetArray("Names")!;
        return [.. Enumerable.Range(0, pairs.Count / 2).Select(i =>
        {
            var file = (PdfDictionary)pairs.Items[2 * i + 1].Resolve();
            return (((PdfString)pairs.Items[2 * i].Resolve()).ToText(), file, Encoding.Latin1.GetString(((PdfStream)file.GetDict("EF")!.Get("F")!).Decode()));
        })];
    }

    private static string Packet(PdfDocument pdf) => Encoding.UTF8.GetString(((PdfStream)pdf.Catalog.Get("Metadata")!).Decode());
    private static XDocument Xmp(PdfDocument pdf) => XDocument.Parse(Packet(pdf));
    private static string Values(PdfDocument pdf, XNamespace of) =>
        string.Join("|", Xmp(pdf).Descendants().Where(e => e.Name.Namespace == of).Select(e => e.Name.LocalName + "=" + e.Value));

    [Fact]
    public static void TheFileIsInTheDocumentWithAllThatWasSaidOfIt()
    {
        var pdf = Made();
        byte[] data = "<a/>"u8.ToArray();
        pdf.AttachFile("Übersicht.xml", data, "text/xml", PdfAttachmentRelationship.Alternative, "Die Übersicht", new DateTimeOffset(2027, 1, 13, 9, 30, 0, TimeSpan.FromHours(1)));
        data[0] = (byte)'X';
        var saved = RoundTrip(pdf);
        var (key, file, holds) = Files(saved).Single();
        Equal(("Übersicht.xml", "<a/>"), (key, holds));
        Equal("Übersicht.xml|Übersicht.xml|Die Übersicht|Alternative|Filespec", $"{file.GetText("F")}|{file.GetText("UF")}|{file.GetText("Desc")}|{file.GetName("AFRelationship")}|{file.GetName("Type")}");
        var stream = (PdfStream)file.GetDict("EF")!.Get("F")!;
        True(ReferenceEquals(stream, file.GetDict("EF")!.Get("UF")), "both names lead to the one file");
        Equal("text/xml", stream.Dictionary.GetName("Subtype"));
        Equal("D:20270113093000+01'00'", stream.Dictionary.GetDict("Params")!.GetText("ModDate"));
        Equal(4, ((PdfNumber)stream.Dictionary.GetDict("Params")!.Get("Size")!).Value);
        True(ReferenceEquals(file, saved.Catalog.GetArray("AF")!.Items.Single().Resolve()), "it is a file of the document as a whole");
    }

    [Fact]
    public static void WhatIsNotSaidIsNotInTheFile()
    {
        var pdf = Made();
        pdf.AttachFile("a.bin", []);
        var (_, file, holds) = Files(RoundTrip(pdf)).Single();
        Equal("", holds);
        Equal("Unspecified", file.GetName("AFRelationship"));
        True(!file.ContainsKey("Desc"), "no description");
        var stream = (PdfStream)file.GetDict("EF")!.Get("F")!;
        Equal("application/octet-stream", stream.Dictionary.GetName("Subtype"));
        True(!stream.Dictionary.GetDict("Params")!.ContainsKey("ModDate"), "no date");
    }

    [Fact]
    public static void ManyFilesAreInTheOrderOfTheirNamesAlsoAfterASave()
    {
        var pdf = Made();
        string[] names = [.. Enumerable.Range(0, 300).Select(i => $"file {i * 7919 % 300}.txt")];
        foreach (string name in names.Take(200)) pdf.AttachFile(name, Encoding.ASCII.GetBytes(name));
        RoundTrip(pdf);
        foreach (string name in names.Skip(200)) pdf.AttachFile(name, Encoding.ASCII.GetBytes(name));
        var files = Files(RoundTrip(pdf));
        Equal(string.Join("|", names.Order(StringComparer.Ordinal)), string.Join("|", files.Select(file => file.Key)));
        True(files.All(file => file.Key == file.Holds), "each name leads to its own file");
        Equal(300, pdf.Catalog.GetArray("AF")!.Count);
    }

    [Fact]
    public static void AnOpenedDocumentKeepsTheFilesItHas()
    {
        var first = Made();
        first.AttachFile("b.txt", "b"u8.ToArray());
        first.AttachFile("d.txt", "d"u8.ToArray());
        // A tree with branches, as programs write one for many files, and a file that is on a page only.
        var names = first.Catalog.GetDict("Names")!;
        var pairs = names.GetDict("EmbeddedFiles")!.GetArray("Names")!;
        PdfRef Leaf(int at) => new(new PdfDictionary { ["Limits"] = new PdfArray([pairs.Items[at], pairs.Items[at]]), ["Names"] = new PdfArray([pairs.Items[at], pairs.Items[at + 1]]) });
        names["EmbeddedFiles"] = new PdfRef(new PdfDictionary { ["Kids"] = new PdfArray([Leaf(0), Leaf(2)]) });
        names["Dests"] = new PdfDictionary { ["Names"] = new PdfArray() };

        var opened = PdfDocument.Open(first.ToArray());
        opened.AttachFile("c.txt", "c"u8.ToArray());
        opened.AttachFile("a.txt", "a"u8.ToArray());
        Equal("d.txt", Assert.Throws<ArgumentException>(() => opened.AttachFile("d.txt", [])).Message.Split('"')[1]);
        var saved = RoundTrip(opened);
        Equal("a|b|c|d", string.Join("|", Files(saved).Select(file => file.Holds)));
        Equal(4, saved.Catalog.GetArray("AF")!.Count);
        True(saved.Catalog.GetDict("Names")!.ContainsKey("Dests"), "what else is there by name stays");
    }

    [Fact]
    public static void NamesThatArePossibleStayAsTheyAre()
    {
        string[] names = ["...a", ".hidden", "a: b*.txt", "\u05D0\u200F1.txt", "\u4E2D.txt", "\uD83D\uDE00.txt"];
        var pdf = Made();
        foreach (string name in names) pdf.AttachFile(name, []);
        Assert.Equal(names.Order(StringComparer.Ordinal), Files(RoundTrip(pdf)).Select(file => file.File.GetText("UF")!).Order(StringComparer.Ordinal));
    }

    /// <summary>Two files under one key, a key that is no text, and one file twice: each file is there once, with a key of its own.</summary>
    [Fact]
    public static void AListWithKeysThatCannotBeFoundIsWrittenSound()
    {
        var first = Made();
        foreach (string name in new[] { "a.txt", "b.txt", "c.txt", "d.txt" }) first.AttachFile(name, Encoding.ASCII.GetBytes(name));
        var list = first.Catalog.GetDict("Names")!.GetDict("EmbeddedFiles")!.GetArray("Names")!.Items;
        // a, b under the key of a, c with a number, d, and d again.
        list[2] = PdfString.FromText("a.txt");
        list[4] = new PdfNumber(7);
        list.AddRange([PdfString.FromText("d.txt"), list[7]]);
        // The new name is taken already.
        list.AddRange([PdfString.FromText("b.txt"), new PdfRef((PdfDictionary)list[1].Resolve())]);
        first.Catalog.Remove("AF");
        var opened = PdfDocument.Open(first.ToArray());
        opened.AttachFile("e.txt", "e.txt"u8.ToArray());
        var saved = RoundTrip(opened);
        Equal("a.txt=a.txt|b.txt=a.txt|b.txt (2)=b.txt|c.txt=c.txt|d.txt=d.txt|e.txt=e.txt", string.Join("|", Files(saved).Select(file => $"{file.Key}={file.File.GetText("UF")}")));
    }

    [Fact]
    public static void ATreeThatLeadsBackToItselfIsReadOnce()
    {
        var first = Made();
        first.AttachFile("a.txt", "a"u8.ToArray());
        var tree = first.Catalog.GetDict("Names")!.GetDict("EmbeddedFiles")!;
        var reference = new PdfRef(tree);
        first.Catalog.GetDict("Names")!["EmbeddedFiles"] = reference;
        tree["Kids"] = new PdfArray([reference, reference, new PdfNumber(3)]);
        tree.GetArray("Names")!.Items.InsertRange(0, [new PdfNumber(7), tree.GetArray("Names")!.Items[1]]);
        // A single file in place of the list.
        first.Catalog["AF"] = first.Catalog.GetArray("AF")!.Items[0];
        var opened = PdfDocument.Open(first.ToArray());
        opened.AttachFile("b.txt", "b"u8.ToArray());
        var saved = RoundTrip(opened);
        Equal("a.txt|b.txt", string.Join("|", Files(saved).Select(file => file.Key)));
        Equal(2, saved.Catalog.GetArray("AF")!.Count);
    }

    [Fact]
    public static void AProtectedDocumentProtectsItsFiles()
    {
        var pdf = Made();
        pdf.AttachFile("a.txt", "a secret"u8.ToArray());
        pdf.Security.Encrypt("open-me", "change-me");
        byte[] saved = pdf.ToArray();
        Equal("a secret", Files(PdfDocument.Open(saved, "open-me")).Single().Holds);
        var again = PdfDocument.Open(saved, "change-me");
        again.AttachFile("b.txt", "b"u8.ToArray());
        Equal("a secret|b", string.Join("|", Files(PdfDocument.Open(again.ToArray(), "open-me")).Select(file => file.Holds)));
    }

    [Fact]
    public static void WhatCannotBeAFileIsRefusedAndNothingIsAttached()
    {
        var pdf = Made();
        void Is(string parameter, string says, Action attach)
        {
            var e = Assert.ThrowsAny<ArgumentException>(attach);
            Equal(parameter, e.ParamName);
            Assert.Contains(says, e.Message);
        }
        Is("name", "", () => pdf.AttachFile("", []));
        Is("name", "", () => pdf.AttachFile(null!, []));
        Is("name", "\"in/a.txt\" is a path", () => pdf.AttachFile("in/a.txt", []));
        Is("name", "is a path", () => pdf.AttachFile("in\\a.txt", []));
        foreach (string dots in new[] { ".", "..", "...", ". ", " ." }) Is("name", $"\"{dots}\" has only dots and spaces", () => pdf.AttachFile(dots, []));
        foreach (string within in new[] { "\0", "\n", "\r", "\t", "\u0085", "\u2028", "\u2029", "\u202A", "\u202E", "\u2066", "\u2069", "\uFFFE", "\uFFFF", "\uD83D", "\uDE00", "\uDE00\uD83D" })
            Is("name", "that no name is meant to have", () => pdf.AttachFile("a" + within + "fdp.exe", []));
        Is("data", "", () => pdf.AttachFile("a.txt", null!));
        Is("mediaType", "", () => pdf.AttachFile("a.txt", [], null!));
        foreach (string wrong in new[] { "", "xml", "text/", "/xml", "text/xml; charset=utf-8", "a/b/c" })
            Is("mediaType", $"\"{wrong}\" is no media type.", () => pdf.AttachFile("a.txt", [], wrong));
        True(!pdf.Catalog.ContainsKey("Names") && !pdf.Catalog.ContainsKey("AF"), "nothing is attached");
        pdf.AttachFile("a.txt", []);
        Is("name", "A file named \"a.txt\" is attached to the document already.", () => pdf.AttachFile("a.txt", []));
        Equal(1, Files(pdf).Count);
    }

    // ---- with PDF/A ----

    [Fact]
    public static void OnlyLevel3TakesFiles()
    {
        var pdf = Made(PdfALevel.A2u);
        pdf.AttachFile("a.txt", []);
        Assert.EndsWith("This is in the way:\n1. The document has 1 attached file, and PDF/A-2 takes only files that are PDF/A themselves, which NuxPdf does not check. Use PdfALevel.A3u, which takes any, or import without PdfImportOptions.AttachedFiles where they came with pages.",
            Assert.Throws<InvalidOperationException>(() => pdf.ToArray()).Message);
        pdf.AttachFile("b.txt", []);
        Assert.Contains(" has 2 attached files,", Assert.Throws<InvalidOperationException>(() => pdf.ToArray()).Message);
        pdf.PdfA = PdfALevel.A3u;
        Equal(2, Files(RoundTrip(pdf)).Count);
    }

    // ---- properties of the metadata ----

    [Fact]
    public static void ThePropertiesAreInTheMetadataBesideThoseOfTheDocument()
    {
        var pdf = Made();
        pdf.Info.Title = "A title";
        pdf.AddMetadata(Own.NamespaceName, "own", new Dictionary<string, string> { ["First"] = "a < b & \"c\"", ["Second"] = "2" });
        var saved = RoundTrip(pdf);
        Equal("First=a < b & \"c\"|Second=2", Values(saved, Own));
        Assert.Contains("A title", Packet(saved));
        Assert.DoesNotContain("pdfaSchema", Packet(saved));
        pdf.AddMetadata(Own.NamespaceName, "o", new Dictionary<string, string> { ["Third"] = "3" });
        Equal("Third=3", Values(RoundTrip(pdf), Own));
    }

    [Fact]
    public static void PdfADescribesEachProperty()
    {
        var pdf = Made(PdfALevel.A3u);
        XNamespace other = "urn:other&\"";
        pdf.AddMetadata(Own.NamespaceName, "own", new Dictionary<string, string> { ["First"] = "1", ["Second"] = "2" });
        pdf.AddMetadata(other.NamespaceName, "other", new Dictionary<string, string> { ["Third"] = "3" });
        var saved = RoundTrip(pdf);
        Equal("Third=3", Values(saved, other));
        var described = Xmp(saved).Descendants(Schema + "namespaceURI").Select(uri => uri.Value + ":" + string.Join(",", uri.Parent!.Descendants(Property + "name").Select(name => name.Value)));
        Equal("https://example.org/own#:First,Second|urn:other&\":Third", string.Join("|", described));
    }

    [Fact]
    public static void AnOpenedDocumentGetsThePropertiesAndKeepsWhatItSays()
    {
        var first = Made();
        first.Info.Title = "A title";
        first.AddMetadata(Own.NamespaceName, "own", new Dictionary<string, string> { ["First"] = "1", ["Second"] = "2" });
        first.AddMetadata("urn:other", "other", new Dictionary<string, string> { ["Kept"] = "yes" });
        byte[] file = first.ToArray();
        foreach (bool reproducible in new[] { false, true })
        {
            var opened = PdfDocument.Open(file);
            opened.Reproducible = reproducible;
            opened.AddMetadata(Own.NamespaceName, "mine", new Dictionary<string, string> { ["Second"] = "<two>", ["Third"] = "3" });
            opened.AddMetadata("urn:new&\"", "n", new Dictionary<string, string> { ["Fourth"] = "4" });
            for (int save = 0; save < 2; save++)
            {
                var saved = RoundTrip(opened);
                Equal("First=1|Second=<two>|Third=3", Values(saved, Own));
                Equal("Kept=yes", Values(saved, "urn:other"));
                Equal("Fourth=4", Values(saved, "urn:new&\""));
                Assert.Contains("A title", Packet(saved));
            }
        }
    }

    [Fact]
    public static void AFileWithoutMetadataGetsSome()
    {
        var first = PdfDocument.Open(Asset("form.pdf"));
        first.Catalog.Remove("Metadata");
        first.Info.Title = "A title";
        foreach (bool reproducible in new[] { false, true })
        {
            var opened = PdfDocument.Open(first.ToArray());
            True(!opened.Catalog.ContainsKey("Metadata"), "the file has none");
            opened.Reproducible = reproducible;
            RoundTrip(opened);
            True(!opened.Catalog.ContainsKey("Metadata"), "a save alone adds none");
            opened.AddMetadata(Own.NamespaceName, "own", new Dictionary<string, string> { ["First"] = "1" });
            for (int save = 0; save < 2; save++)
            {
                var saved = RoundTrip(opened);
                Equal("First=1", Values(saved, Own));
                Assert.Contains("A title", Packet(saved));
            }
        }
    }

    [Fact]
    public static void MetadataThatCannotBeReadStaysAndTheWarningNamesTheProperties()
    {
        var first = Made();
        first.Catalog["Metadata"] = new PdfRef(PdfStream.Create("no xml"u8.ToArray(), compress: false));
        var opened = PdfDocument.Open(first.ToArray());
        opened.AddMetadata(Own.NamespaceName, "own", new Dictionary<string, string> { ["First"] = "1", ["Second"] = "2" });
        Equal("no xml", Packet(RoundTrip(opened)));
        var warning = opened.Warnings.Single(w => w.Kind == PdfWarningKind.MetadataNotUpdated);
        Assert.EndsWith(" These properties were not added: own:First, own:Second.", warning.Message);
    }

    [Fact]
    public static void WhatCannotBeAPropertyIsRefused()
    {
        var pdf = Made();
        KeyValuePair<string, string>[] one = [new("First", "1")];
        void Is(string parameter, string says, Action add)
        {
            var e = Assert.ThrowsAny<ArgumentException>(add);
            Equal(parameter, e.ParamName);
            Assert.Contains(says, e.Message);
        }
        Is("namespaceUri", "", () => pdf.AddMetadata("", "a", one));
        Is("namespaceUri", "a space, a control character", () => pdf.AddMetadata("urn:a b", "a", one));
        foreach (string within in new[] { "\u0001", "\uFFFE", "\uFFFF", "\uD83D", "\uDE00" }) Is("namespaceUri", "that XML cannot hold", () => pdf.AddMetadata("urn:a" + within + "b", "a", one));
        Is("namespaceUri", "Set Info.", () => pdf.AddMetadata("http://purl.org/dc/elements/1.1/", "dc", one));
        Is("namespaceUri", "Set PdfA.", () => pdf.AddMetadata("http://www.aiim.org/pdfa/ns/id/", "pdfaid", one));
        Is("prefix", "", () => pdf.AddMetadata("urn:a", null!, one));
        foreach (string wrong in new[] { "", "1a", "a:b", "a b", "rdf", "xml", "XMLa" }) Is("prefix", $"\"{wrong}\" cannot be the prefix", () => pdf.AddMetadata("urn:a", wrong, one));
        Is("values", "", () => pdf.AddMetadata("urn:a", "a", null!));
        Is("values", "There is no property in it.", () => pdf.AddMetadata("urn:a", "a", []));
        Is("values", "\"a b\" cannot be the name of a property", () => pdf.AddMetadata("urn:a", "a", [new("a b", "1")]));
        Is("values", "\"First\" is there twice", () => pdf.AddMetadata("urn:a", "a", [.. one, .. one]));
        Is("values", "The value of the property \"First\" is null", () => pdf.AddMetadata("urn:a", "a", [new("First", null!)]));
        Equal("", Values(RoundTrip(pdf), "urn:a"));
    }
}
