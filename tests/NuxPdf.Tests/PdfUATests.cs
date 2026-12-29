using System.Text;
using NuxPdf;
using NuxPdf.IO;
using NuxPdf.Layout;
using NuxPdf.Objects;
using NuxPdf.Signing;
using Xunit;
using static TestSupport;

/// <summary>
/// NUXPDF-252. Saving as PDF/UA-1. Whether a file meets the standard is for veraPDF to say, which CI has look at the sample 17-accessible.pdf. These tests hold
/// what NuxPdf refuses and what it says then, also where a validator would not notice, and what a signature adds to such a file.
/// </summary>
public static class PdfUATests
{
    private static readonly PdfFont Arimo = new(PdfFontFamily.Arimo.Regular, 12);

    private static Document Accessible() => new() { Title = "Title", Language = "en-GB", PdfUA = PdfUALevel.UA1 };

    private static PdfDocument Drawn()
    {
        var pdf = new PdfDocument { Language = "en-GB", PdfUA = PdfUALevel.UA1 };
        pdf.Info.Title = "Title";
        pdf.AddPage();
        return pdf;
    }

    /// <summary>Draws a word for a new tag.</summary>
    private static PdfStructureElement Word(PdfDocument pdf, string type, PdfStructureElement? within = null)
    {
        var tag = (within ?? pdf.Structure.Root).AddChild(type);
        var g = pdf.Pages[^1].Graphics;
        g.BeginMarkedContent(tag);
        g.DrawString("Word", Arimo, PdfColor.Black, 40, 40);
        g.EndMarkedContent();
        return tag;
    }

    private static bool SaysPdfUA(byte[] file) => Encoding.UTF8.GetString(((PdfStream)new PdfReader(file).Trailer.GetDict("Root")!.Get("Metadata")!).Decode()).Contains("<pdfuaid:part>1</pdfuaid:part>");

    /// <summary>What is in the way, each without its number. Nothing may have been written by then.</summary>
    private static string[] Obstacles(PdfDocument pdf, string standard = "PDF/UA-1")
    {
        using var stream = new MemoryStream();
        string message = Assert.Throws<InvalidOperationException>(() => pdf.Save(stream)).Message;
        Equal(0L, stream.Length, "bytes written before the refusal");
        Assert.StartsWith($"The document cannot be saved as {standard}, and nothing was saved. ", message);
        return message.Split('\n')[1..].Select(line => line[(line.IndexOf(". ") + 2)..]).ToArray();
    }

    private static void OnlyObstacle(string starts, PdfDocument pdf) => Assert.StartsWith(starts, Assert.Single(Obstacles(pdf)));

    [Fact]
    public static void AFileSaysItOnlyWhenAsked()
    {
        foreach (var level in new[] { PdfUALevel.None, PdfUALevel.UA1 })
        {
            var doc = Accessible();
            doc.PdfUA = level;
            doc.AddSection().AddHeading("Title");
            Equal(level == PdfUALevel.UA1, SaysPdfUA(TestOutput.Record(doc.ToArray())), level.ToString());
        }
    }

    [Fact]
    public static void OneMessageNamesAllThatIsInTheWayOfBothStandards()
    {
        var doc = new Document { PdfUA = PdfUALevel.UA1, PdfA = PdfALevel.A2u };
        var section = doc.AddSection();
        section.AddImage(PdfImage.FromFile(Asset("logo.png")), 50);
        section.AddPageBreak();
        section.AddHeading("Second", level: 2);
        section.Add(new TextField("first"));
        section.Add(new TextField("second"));
        section.AddParagraph("Helvetica").TextStyle.Font = PdfFontFamily.Helvetica;
        var found = Obstacles(doc.Render(), "PDF/A-2u and PDF/UA-1");
        string[] expected = ["The document has no title", "Nobody named the language", "Page 1 has a picture without a description", "Page 2 has the form field \"first\", and nothing says what it is for",
            "Page 2 has a heading of level 2 as the first of the document", "Page 2 has text in Helvetica"];
        Equal(expected.Length, found.Length, string.Join("\n", found));
        foreach (var (start, line) in expected.Zip(found)) Assert.StartsWith(start, line);
    }

    [Fact]
    public static void TheLanguageHasToBeNamedAlsoWhereItIsTheOneADocumentStartsWith()
    {
        var doc = new Document { Title = "Title", PdfUA = PdfUALevel.UA1 };
        doc.AddSection().AddParagraph("Text");
        OnlyObstacle("Nobody named the language", doc.Render());
        // Named on what was rendered, or on the document.
        var pdf = doc.Render();
        pdf.Language = "en-US";
        True(SaysPdfUA(pdf.ToArray()), "named afterwards");
        doc.Language = doc.Language;
        True(SaysPdfUA(doc.ToArray()), "named before");
        doc.Language = " ";
        OnlyObstacle("The document has no language", doc.Render());
    }

    [Fact]
    public static void AnEmptyDescriptionSaysThatAPictureIsDecoration()
    {
        var doc = Accessible();
        var section = doc.AddSection();
        // In a header everything is decoration.
        section.Header.AddImage(PdfImage.FromFile(Asset("logo.png")), 50);
        var picture = section.AddTable().AddRow().AddCell().AddImage(PdfImage.FromFile(Asset("logo.png")), 100);
        OnlyObstacle("Page 1 has a picture without a description", doc.Render());
        picture.AltText = "";
        True(SaysPdfUA(doc.ToArray()), "decoration");
    }

    [Fact]
    public static void AFieldNeedsWordsAndATagOnADrawnPageToo()
    {
        foreach (bool radio in new[] { false, true })
        {
            FormField Field(string? label) => radio ? new RadioButton("name", "yes") { Label = label } : new TextField("name") { Label = label };
            var pdf = Drawn();
            pdf.Pages[0].AddField(new PdfRect(40, 40, 100, 20), Field(null));
            OnlyObstacle("Page 1 has the form field \"name\", and nothing says what it is for", pdf);
            pdf = Drawn();
            pdf.Pages[0].AddField(new PdfRect(40, 40, 100, 20), Field("Your name"));
            True(SaysPdfUA(TestOutput.Record(pdf.ToArray())), "with words");
            // Added before anybody asked for PDF/UA or used tags.
            pdf = Drawn();
            pdf.PdfUA = PdfUALevel.None;
            pdf.Pages[0].AddField(new PdfRect(40, 40, 100, 20), Field("Your name"));
            pdf.PdfUA = PdfUALevel.UA1;
            OnlyObstacle("The document has no tags", pdf);
            _ = pdf.Structure;
            var found = Obstacles(pdf);
            Equal(radio ? 2 : 1, found.Length);
            Assert.StartsWith("Page 1 has a form field without a tag. Set PdfUA before you add it.", found[^1]);
        }
    }

    public static readonly TheoryData<string> Drawings = ["line", "rectangle", "string", "text", "picture", "code", "page"];

    [Theory]
    [MemberData(nameof(Drawings))]
    public static void WhatIsDrawnNeedsATagOrIsDecoration(string what)
    {
        void Draw(PdfGraphics g)
        {
            if (what == "line") g.DrawLine(PdfPen.Black(), 0, 0, 10, 10);
            else if (what == "rectangle") g.DrawRectangle(null, PdfColor.Red, 0, 0, 10, 10);
            else if (what == "string") g.DrawString("Text", Arimo, PdfColor.Black, 10, 20);
            else if (what == "text") g.DrawText("Some text that takes two lines", Arimo, PdfColor.Black, new PdfRect(0, 0, 80, 90), TextAlignment.Justify);
            else if (what == "picture") g.DrawImage(PdfImage.FromFile(Asset("logo.png")), 0, 0, 50);
            else if (what == "code") g.DrawQrCode("Code", 0, 0, 80);
            else g.DrawPage(Drawn().Pages[0], 0, 0, 100, 100);
        }
        foreach (string how in new[] { "alone", "decoration", "tag" })
        {
            var pdf = Drawn();
            Word(pdf, "P");
            pdf.AddPage();
            var g = pdf.Pages[1].Graphics;
            if (how == "decoration") g.BeginArtifact();
            if (how == "tag")
            {
                var figure = pdf.Structure.Root.AddChild("Figure");
                figure.AltText = "What it shows";
                g.BeginMarkedContent(figure);
            }
            Draw(g);
            if (how == "alone") OnlyObstacle("Page 2 has something drawn that a screen reader is told nothing of", pdf);
            else { g.EndMarkedContent(); True(SaysPdfUA(pdf.ToArray()), how); }
        }
    }

    public static readonly Dictionary<string, (string Starts, Action<PdfDocument> Make)> Wrong = new()
    {
        ["title"] = ("The document has no title", pdf => { Word(pdf, "P"); pdf.Info.Title = " "; }),
        ["tags"] = ("The document has no tags", _ => { }),
        ["protection"] = ("The document is protected without PdfPermissions.ExtractForAccessibility", pdf => { Word(pdf, "P"); pdf.Security.Encrypt("", "owner", PdfPermissions.Print); }),
        ["font"] = ("Page 1 has text in Helvetica", pdf => { pdf.Pages[0].Graphics.BeginMarkedContent(pdf.Structure.Root.AddChild("P")); pdf.Pages[0].Graphics.DrawString("Text", new PdfFont(PdfFontFace.Helvetica, 12), PdfColor.Black, 9, 9); }),
        ["character"] = ("Page 1 has a character that its font lacks", pdf => { pdf.Pages[0].Graphics.BeginMarkedContent(pdf.Structure.Root.AddChild("P")); pdf.Pages[0].Graphics.DrawString("\u4E00", Arimo, PdfColor.Black, 9, 9); }),
        ["low level"] = ("A low-level object of the document was asked for", pdf => { Word(pdf, "P"); _ = pdf.Catalog; }),
        ["level left out"] = ("Page 2 has a heading of level 3 beneath one of level 1. Leave out no level.", pdf => { Word(pdf, "H1"); Word(pdf, "H2"); Word(pdf, "H1"); pdf.AddPage(); Word(pdf, "H3"); }),
        ["first level"] = ("Page 1 has a heading of level 2 as the first of the document. Begin with level 1.", pdf => { Word(pdf, "H2"); Word(pdf, "H4"); }),
        ["unknown tag"] = ("Page 1 has a tag of the type \"Paragraph\" where PDF/UA has none, in one of the type \"Document\"", pdf => Word(pdf, "Paragraph")),
        ["tag in the wrong place"] = ("Page 1 has a tag of the type \"TD\" where PDF/UA has none, in one of the type \"P\"", pdf => Word(pdf, "TD", Word(pdf, "P"))),
        ["nothing but rows in a table"] = ("Page 1 has a tag of the type \"P\" where PDF/UA has none, in one of the type \"Table\"", pdf => Word(pdf, "P", pdf.Structure.Root.AddChild("Table"))),
        ["nothing but cells in a row"] = ("Page 1 has a tag of the type \"P\" where PDF/UA has none, in one of the type \"TR\"", pdf => Word(pdf, "P", pdf.Structure.Root.AddChild("Table").AddChild("TR"))),
        ["header cell"] = ("Page 1 has a header cell of a table that does not say", pdf => Word(pdf, "TH", pdf.Structure.Root.AddChild("Table").AddChild("TR"))),
        ["uneven rows"] = ("Page 1 has a table whose rows do not have the same number of cells", pdf =>
        {
            var table = pdf.Structure.Root.AddChild("Table");
            Word(pdf, "TD", table.AddChild("TR"));
            var second = table.AddChild("TR");
            Word(pdf, "TD", second);
            Word(pdf, "TD", second);
        }),
        ["note"] = ("Page 1 has a tag of the type Note without a name", pdf => Word(pdf, "Note")),
        ["figure"] = ("Page 1 has a tag of the type Figure without a description", pdf => Word(pdf, "Figure")),
        ["link"] = ("Page 1 has a link without a tag", pdf => { Word(pdf, "P"); pdf.Pages[0].AddLink(new PdfRect(0, 0, 9, 9), "https://example.org/"); }),
        ["imported page"] = ("Page 2 was imported, and the tags of a page do not come with it", pdf => { Word(pdf, "P"); var other = Drawn(); Word(other, "P"); pdf.ImportPages(other); }),
    };

    public static TheoryData<string> WrongNames => [.. Wrong.Keys];

    [Theory]
    [MemberData(nameof(WrongNames))]
    public static void WhatNuxPdfCanSeeIsRefused(string name)
    {
        var pdf = Drawn();
        Wrong[name].Make(pdf);
        OnlyObstacle(Wrong[name].Starts, pdf);
        // Without the setting it is saved as before.
        pdf.PdfUA = PdfUALevel.None;
        True(!(SaysPdfUA(name == "protection" ? Unprotected(pdf) : pdf.ToArray())), name);

        static byte[] Unprotected(PdfDocument pdf) { pdf.Security.RemoveEncryption(); return pdf.ToArray(); }
    }

    [Fact]
    public static void AnOpenedFileIsRefusedForThatAlone()
    {
        var pdf = PdfDocument.Open(Accessible().ToArray());
        pdf.Language = null;
        pdf.PdfUA = PdfUALevel.UA1;
        OnlyObstacle("The document was opened from a file. NuxPdf saves as PDF/UA only what it made itself, as it does not check what is in a file. Save it with PdfUA left at PdfUALevel.None.", pdf);
    }

    [Fact]
    public static void MergedDocumentsKeepTheSettingAndAreRefused()
    {
        PdfDocument One() { var pdf = Drawn(); Word(pdf, "P"); return pdf; }
        Equal(PdfUALevel.UA1, PdfDocument.Merge(One(), One()).PdfUA);
        Equal(PdfUALevel.None, PdfDocument.Merge(One(), new PdfDocument()).PdfUA);
        Assert.Contains(Obstacles(PdfDocument.Merge(One(), One())), line => line.StartsWith("Page 1 was imported"));
    }

    /// <summary>The first page goes, with its heading, after a save that wrote its tags. What is left begins with level 2.</summary>
    [Fact]
    public static void TheTagsOfARemovedPageDoNotCount()
    {
        var pdf = Drawn();
        Word(pdf, "H1");
        pdf.AddPage();
        Word(pdf, "H2");
        True(SaysPdfUA(pdf.ToArray()), "both pages");
        pdf.RemovePage(0);
        OnlyObstacle("Page 1 has a heading of level 2 as the first of the document", pdf);
    }

    [Fact]
    public static void ProtectionThatLetsScreenReadersInIsAllowed()
    {
        var pdf = Drawn();
        Word(pdf, "P");
        pdf.Security.Encrypt("", "owner", PdfPermissions.ExtractForAccessibility);
        True(SaysPdfUA(pdf.ToArray()), "protected");
    }

    [Fact]
    public static void WhatADocumentCanHoldIsSaved()
    {
        var doc = Accessible();
        doc.PdfA = PdfALevel.A2u;
        var section = doc.AddSection();
        section.Header.AddParagraph("Header ").AddLink("link", "https://example.org/");
        section.AddHeading("One");
        section.AddTableOfContents();
        section.AddHeading("Two", level: 2);
        section.AddBullet("Item");
        section.AddBullet("Item beneath", level: 1);
        section.AddParagraph("Text ").AddFootnote("A note.").AddLink("a link", "https://example.org/");
        section.AddTextFrame(300, 300, 150).Content.AddParagraph("In a frame");
        section.AddQrCode("Code", 80);
        section.AddBarChart("Chart", new[] { 1, 2 }, n => "Bar " + n, n => n);
        var table = section.AddTable();
        for (int i = 0; i < 3; i++) table.AddColumn();
        table.AddHeaderRow("A", "B", "C");
        table.AddRow("Shorter than the others");
        table.AddRow().AddCell("Joined").ColumnSpan = 2;
        for (int i = 0; i < 60; i++) table.AddRow("1", "2", "3");
        section.AddTextField("name", "Name");
        section.AddRadioButton("kind", "single", "Single");
        byte[] file = TestOutput.Record(doc.ToArray());
        True(SaysPdfUA(file), "saved");
        Assert.Contains("<pdfaSchema:prefix>pdfuaid</pdfaSchema:prefix>", Encoding.UTF8.GetString(((PdfStream)new PdfReader(file).Trailer.GetDict("Root")!.Get("Metadata")!).Decode()));
    }

    // ---- signatures ----

    private static byte[] Signed(byte[] file, string name, PdfRect? box) =>
        new PdfSigner(TestCertificates.Of(name)) { Reason = "I agree", Box = box is { } area ? new PdfSignatureBox(0, area) : null }.Sign(file);

    private static PdfDictionary Root(byte[] file) => new PdfReader(file, "", new PdfWarningLog(strict: true)).Trailer.GetDict("Root")!;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public static void ASignatureInSuchAFileHasATag(bool withBox)
    {
        var doc = Accessible();
        doc.AddSection().AddHeading("Contract");
        doc.Sections[0].AddTextField("place", "Place");
        byte[] file = doc.ToArray();
        byte[] first = Signed(file, "Anna Example", withBox ? new PdfRect(50, 300, 200, 50) : null), second = TestOutput.Record(Signed(first, "Ben Example", withBox ? new PdfRect(300, 300, 200, 50) : null));
        True(first.AsSpan().StartsWith(file) && second.AsSpan().StartsWith(first), "the bytes before");
        Equal("valid whole | valid part, valid whole", string.Join(" | ", SignatureReader.Read((first, ""), (second, ""))));

        var root = Root(second);
        var tree = root.GetDict("StructTreeRoot")!;
        // The heading, the label, the paragraph with the field, and the signatures at the end.
        var tags = ((PdfDictionary)Assert.Single(tree.GetArray("K")!.Items).Resolve()).GetArray("K")!.Items.Select(kid => (PdfDictionary)kid.Resolve()).ToList();
        Equal("H1,P,P,Form,Form", string.Join(",", tags.Select(tag => tag.GetName("S"))));
        var numbers = tree.GetDict("ParentTree")!.GetArray("Nums")!;
        var fields = root.GetDict("AcroForm")!.GetArray("Fields")!.Items.Skip(1).Select(field => (PdfDictionary)field.Resolve()).ToList();
        foreach (var (field, tag, name) in fields.Zip(tags.Skip(3), ["Anna Example", "Ben Example"]))
        {
            Assert.StartsWith($"Signed by {name}, 20", field.GetText("TU"));
            Assert.EndsWith(", I agree", field.GetText("TU"));
            True(ReferenceEquals(field, tag.GetDict("K")!.Get("Obj")), "the tag names the field");
            int key = field.GetInt("StructParent"), at = numbers.Items.FindIndex(item => item is PdfNumber number && number.AsInt == key);
            True(at % 2 == 0 && ReferenceEquals(numbers.Items[at + 1].Resolve(), tag), "the number leads to the tag");
        }
        Equal(numbers.Count / 2, tree.GetInt("ParentTreeNextKey"));
        Equal("S", ((PdfDictionary)root.GetDict("Pages")!.GetArray("Kids")![0].Resolve()).GetName("Tabs"));
    }

    [Fact]
    public static void ASignatureChangesNoTagsOfAFileThatDoesNotSayItIsPdfUA()
    {
        var doc = Accessible();
        doc.PdfUA = PdfUALevel.None;
        doc.AddSection().AddHeading("Contract");
        var root = Root(Signed(doc.ToArray(), "Anna Example", new PdfRect(50, 300, 200, 50)));
        var field = (PdfDictionary)root.GetDict("AcroForm")!.GetArray("Fields")![0].Resolve();
        True(!(field.ContainsKey("StructParent") || field.ContainsKey("TU")), "no tag");
    }

    /// <summary>Files of other programs: the tree of numbers divided, one element that is no list, no number that comes next. And trees that cannot be followed.</summary>
    [Theory]
    [InlineData("/K 6 0 R /ParentTree 7 0 R", "<</Kids [8 0 R]>>", "<</Limits [0 4] /Nums [0 6 0 R 4 6 0 R]>>", 5)]
    [InlineData("/K [6 0 R 6 0 R] /ParentTree <</Nums [0 6 0 R]>> /ParentTreeNextKey 9", "null", "null", 9)]
    [InlineData("/ParentTree 7 0 R", "<</Nums []>>", "null", 0)]
    [InlineData("/K 6 0 R", "null", "null", null)]
    [InlineData("/K 6 0 R /ParentTree 7 0 R", "<</Kids [7 0 R]>>", "null", null)]
    [InlineData("/K 6 0 R /ParentTree 7 0 R", "<</Limits [0 4]>>", "null", null)]
    public static void TheTagGoesIntoTheTreeOfAnotherProgram(string tree, string numbers, string more, int? key)
    {
        const string Packet = "<x:xmpmeta xmlns:x='adobe:ns:meta/'><rdf:RDF xmlns:rdf='http://www.w3.org/1999/02/22-rdf-syntax-ns#'><rdf:Description rdf:about='' xmlns:u='http://www.aiim.org/pdfua/ns/id/' u:part='1'/></rdf:RDF></x:xmpmeta>";
        byte[] file = RawPdf.Build("/Root 1 0 R", ["<</Type /Catalog /Pages 2 0 R /StructTreeRoot 5 0 R /Metadata 4 0 R>>", "<</Type /Pages /Kids [3 0 R] /Count 1>>", "<</Type /Page /Parent 2 0 R /MediaBox [0 0 500 500]>>",
            $"<</Type /Metadata /Subtype /XML /Length {Packet.Length}>>\nstream\n{Packet}\nendstream", $"<</Type /StructTreeRoot {tree}>>", "<</S /Document /P 5 0 R>>", numbers, more]);
        var root = Root(Signed(file, "Anna Example", new PdfRect(50, 300, 200, 50)));
        var field = (PdfDictionary)root.GetDict("AcroForm")!.GetArray("Fields")![0].Resolve();
        Equal(key, field.ContainsKey("StructParent") ? field.GetInt("StructParent") : null);
        if (key is null) return;
        Equal("S", ((PdfDictionary)root.GetDict("Pages")!.GetArray("Kids")![0].Resolve()).GetName("Tabs"));
        var found = root.GetDict("StructTreeRoot")!.GetDict("ParentTree")!;
        if (found.GetArray("Kids") is { } kids) found = (PdfDictionary)kids.Items[^1].Resolve();
        var pairs = found.GetArray("Nums")!;
        Equal(key.Value, (int)pairs.Number(pairs.Count - 2));
        True(ReferenceEquals(field, ((PdfDictionary)pairs.Items[^1].Resolve()).GetDict("K")!.Get("Obj")), "the tag");
        Assert.Contains("Form", GuideTests.Elements(root.GetDict("StructTreeRoot")!.Get("K")).Select(tag => tag.GetName("S")));
    }
}
