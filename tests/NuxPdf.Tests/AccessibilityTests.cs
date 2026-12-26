using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

public static class AccessibilityTests
{
    [Fact]
    public static void TaggedOutputIsConsistent()
    {
        var doc = new Document { Title = "Tagged", Language = "en-GB" };
        var s = doc.AddSection();
        s.Header.AddParagraph("Running header");
        s.Footer.AddParagraph().AddText("Page ").AddPageNumber();
        s.AddHeading("Heading");
        s.AddParagraph().AddText("Text with a ").AddLink("link", "https://example.org/").AddText(".");
        s.AddBullet("one"); s.AddBullet("two");
        s.AddParagraph("separator");
        s.AddBullet("three");
        s.AddImage(PdfImage.FromFile(Asset("logo.png")), 50, altText: "A logo");
        s.AddImage(PdfImage.FromFile(Asset("logo.png")), 50);          // decorative: no alt text
        var t = s.AddTable();
        t.AddHeaderRow("H1", "H2");
        t.AddRow("a", "");
        for (int i = 0; i < 80; i++) t.AddRow("r" + i, "v");
        var pdf = RoundTrip(doc.Render());

        Equal("en-GB", pdf.Language);
        True(pdf.Catalog.GetDict("MarkInfo")!.Get("Marked") is PdfBool { Value: true }, "document is marked as tagged");
        var root = pdf.Catalog.GetDict("StructTreeRoot")!;
        var nums = root.GetDict("ParentTree")!.GetArray("Nums")!;
        var parents = new Dictionary<int, PdfObject>();
        for (int i = 0; i < nums.Count; i += 2) parents[(int)nums.Number(i)] = nums[i + 1];
        foreach (var page in pdf.Pages)
        {
            string content = ContentOf(page);
            int mcids = System.Text.RegularExpressions.Regex.Matches(content, @"/MCID \d+").Count;
            var slots = (PdfArray)parents[page.Dictionary.GetInt("StructParents", -1)];
            Equal(mcids, slots.Count, "every marked-content id has a parent entry");
            True(slots.Items.All(x => x.Resolve() is PdfDictionary), "no dangling parent entries");
            Equal(System.Text.RegularExpressions.Regex.Matches(content, @"B[DM]C\b").Count, System.Text.RegularExpressions.Regex.Matches(content, @"\bEMC\b").Count, "marked content is balanced");
            True(content.Contains("/Artifact <</Type /Pagination /Subtype /Header>> BDC") && content.Contains("/Subtype /Footer"), "headers and footers are artifacts");
        }

        var counts = new Dictionary<string, int>();
        PdfDictionary? figure = null, link = null, emptyCell = null;
        void Walk(PdfDictionary e)
        {
            string type = e.GetName("S")!;
            counts[type] = counts.GetValueOrDefault(type) + 1;
            if (type == "Figure") figure = e;
            if (type == "Link") link = e;
            var kids = e.Get("K") as PdfArray;
            if (type == "TD" && kids!.Count == 0) emptyCell = e;
            foreach (var k in kids!.Items)
                if (k.Resolve() is PdfDictionary kd && kd.ContainsKey("S") && kd.GetName("Type") is not ("MCR" or "OBJR")) Walk(kd);
        }
        Walk((PdfDictionary)root.GetArray("K")![0]);
        Equal(1, counts["H1"]);
        Equal(2, counts["L"], "adjacent bullets share a list; a paragraph in between starts a new one");
        Equal(3, counts["LI"]); Equal(3, counts["Lbl"]); Equal(3, counts["LBody"]);
        Equal(1, counts["Figure"], "only the image with alt text is a figure");
        Equal("A logo", figure!.GetText("Alt"));
        True(figure.GetDict("A")!.GetArray("BBox") is { Count: 4 }, "figure has a bounding box");
        Equal(1, counts["Table"], "a table that spans pages stays one table");
        Equal(82, counts["TR"]); Equal(2, counts["TH"]); Equal(162, counts["TD"]);
        True(emptyCell != null, "empty cells are kept in the structure");
        True(((PdfArray)link!.Get("K")!).Items.Any(k => k.Resolve() is PdfDictionary d && d.GetName("Type") == "OBJR"), "link element references its annotation");
        var annot = (PdfDictionary)pdf.Pages[0].Dictionary.GetArray("Annots")![0];
        True(ReferenceEquals(parents[annot.GetInt("StructParent", -1)], link), "annotation points back to its link element");
        Equal("link", annot.GetText("Contents"));

        doc.Tagged = false;
        True(RoundTrip(doc.Render()).Catalog.Get("StructTreeRoot") is null, "tagging can be switched off");

        // Stamping a PDF that someone else tagged must not add untagged content.
        using (var g = pdf.Pages[0].CreateGraphics()) g.DrawString("STAMP", new PdfFont(PdfFontFace.Helvetica, 10), PdfColor.Red, 10, 10);
        True(ContentOf(RoundTrip(pdf).Pages[0]).Contains("/Artifact BMC"), "content added to a tagged file is an artifact");
        Throws<PdfNotSupportedException>(() => _ = pdf.Structure);
    }

    [Fact]
    public static void ManualTaggingWithDirectDrawing()
    {
        var doc = new PdfDocument { Language = "en" };
        var page = doc.AddPage();
        var g = page.Graphics;
        var font = new PdfFont(PdfFontFace.Helvetica, 12);
        var h = doc.Structure.Root.AddChild("H1");
        g.BeginMarkedContent(h); g.DrawString("Title", font, PdfColor.Black, 50, 50); g.EndMarkedContent();
        g.BeginArtifact(); g.DrawLine(PdfPen.Black(), 50, 60, 300, 60); g.EndMarkedContent();
        var p = doc.Structure.Root.AddChild("P");
        g.BeginMarkedContent(p); g.DrawString("Body", font, PdfColor.Black, 50, 80); g.EndMarkedContent();
        var back = RoundTrip(doc);
        var kids = ((PdfDictionary)back.Catalog.GetDict("StructTreeRoot")!.GetArray("K")![0]).GetArray("K")!;
        Equal(2, kids.Count);
        Equal("H1", ((PdfDictionary)kids[0]).GetName("S"));
        True(ContentOf(back.Pages[0]).Contains("/H1 <</MCID 0>> BDC"), "marked content written");
    }

    // ---- from the code review; a test with a KnownDefect trait starts to fail when its ticket is fixed ----

    [Fact]
    public static void StructureTypesAreEscapedInPageContent()
    {
        var doc = new PdfDocument { CompressObjects = false };
        var g = doc.AddPage().Graphics;
        var refused = Refusal(() => g.BeginMarkedContent(doc.Structure.Root.AddChild("Section Title")));
        string content = "";
        if (refused is null)
        {
            g.DrawString("x", new PdfFont(PdfFontFace.Helvetica, 12), PdfColor.Black, 10, 10);
            g.EndMarkedContent();
            byte[] bytes = doc.ToArray();
            True(System.Text.Encoding.Latin1.GetString(bytes).Contains("/S /Section#20Title"), "the structure tree itself already escapes the space");
            content = ContentOf(PdfDocument.Open(bytes).Pages[0]);
        }

        // Review finding L1, fixed with NUXPDF-22, which made every name the library writes into page content go
        // through one escaping helper. Before that the content said "/Section Title <</MCID 0>> BDC": a name
        // "Section" followed by a stray word.
        if (refused is null) Assert.Matches(@"/Section#20Title\s*<<\s*/MCID 0\s*>>\s*BDC", content);
    }

    /// <summary>
    /// Runs a call that a fix may answer by refusing its argument, which is as good as writing it safely.
    /// Returns the <see cref="ArgumentException"/>, or null when the call went through. Anything else is a broken test.
    /// </summary>
    private static ArgumentException? Refusal(Action call)
    {
        try { call(); return null; }
        catch (ArgumentException refused) { return refused; }
    }

    [Fact]
    public static void AnArtifactKindCannotAddOperatorsToThePage()
    {
        var doc = new PdfDocument();
        var g = doc.AddPage().Graphics;
        // The kind is a PdfArtifactKind now. The words the layout engine passes inside the library are checked too:
        // anything but "Header" and "Footer" is refused, so it never reaches the page.
        var refused = Refusal(() => g.BeginArtifact("Header>> BDC 1 0 0 rg 0 0 999 999 re f EMC /Artifact <</Subtype /Footer"));
        Assert.NotNull(refused);
        g.BeginArtifact(PdfArtifactKind.Header);
        g.EndMarkedContent();
        string content = ContentOf(RoundTrip(doc).Pages[0]);
        Assert.DoesNotContain("0 0 999 999 re f", content);
        True(content.Contains("/Artifact <</Type /Pagination /Subtype /Header>> BDC"), "the header that was asked for is written: " + content);
    }

    [Theory]
    [InlineData(PdfArtifactKind.Header, "/Artifact <</Type /Pagination /Subtype /Header>> BDC")]
    [InlineData(PdfArtifactKind.Footer, "/Artifact <</Type /Pagination /Subtype /Footer>> BDC")]
    [InlineData(PdfArtifactKind.Watermark, "/Artifact <</Type /Pagination /Subtype /Watermark>> BDC")]
    [InlineData(PdfArtifactKind.Pagination, "/Artifact <</Type /Pagination>> BDC")]
    [InlineData(PdfArtifactKind.Layout, "/Artifact <</Type /Layout>> BDC")]
    [InlineData(PdfArtifactKind.Page, "/Artifact <</Type /Page>> BDC")]
    public static void EachKindOfArtifactIsWrittenWithTheNamesOfTheSpecification(PdfArtifactKind kind, string expected)
    {
        var doc = new PdfDocument();
        var g = doc.AddPage().Graphics;
        g.BeginArtifact(kind);
        g.DrawLine(PdfPen.Black(), 10, 10, 100, 10);
        g.EndMarkedContent();
        string content = ContentOf(RoundTrip(doc).Pages[0]);
        True(content.Contains(expected + "\n"), $"{kind}: {content}");
        Equal(1, System.Text.RegularExpressions.Regex.Matches(content, "EMC").Count, "one artifact, ended once;");
    }

    [Fact]
    public static void AnArtifactWithoutAKindIsWrittenAsBeforeAndAKindThatIsNoValueIsRefused()
    {
        var doc = new PdfDocument();
        var g = doc.AddPage().Graphics;
        g.BeginArtifact();
        g.EndMarkedContent();
        g.BeginArtifact(null);       // the layout engine's way of saying no kind
        g.EndMarkedContent();
        var e = Assert.Throws<ArgumentOutOfRangeException>(() => g.BeginArtifact((PdfArtifactKind)99));
        Equal("kind", e.ParamName, "parameter name;");
        True(e.Message.StartsWith("The kind of artifact is 99, which is not one of the values of PdfArtifactKind."), e.Message);
        string content = ContentOf(RoundTrip(doc).Pages[0]);
        Equal(2, System.Text.RegularExpressions.Regex.Matches(content, @"/Artifact BMC\n").Count, "two artifacts of no kind: " + content);
        Equal(2, System.Text.RegularExpressions.Regex.Matches(content, "EMC").Count, "and nothing of the refused one: " + content);
    }

    /// <summary>
    /// The structure tree of a saved file: whether it is marked as tagged, the kinds of its elements beneath the
    /// Document element, and how many pieces of the pages' content are decoration. Null when it has no tree.
    /// </summary>
    private static (string Kinds, int Artifacts)? TagsOf(PdfDocument saved)
    {
        var back = RoundTrip(saved);
        var tree = back.Catalog.GetDict("StructTreeRoot");
        if (tree is null)
        {
            True(back.Catalog.Get("MarkInfo") is null, "a file without a structure tree is not marked as tagged");
            return null;
        }
        True(back.Catalog.GetDict("MarkInfo")?.Get("Marked") is PdfBool { Value: true }, "a file with a structure tree is marked as tagged");
        var document = (PdfDictionary)tree.GetArray("K")!.Single().Resolve()!;
        Equal("Document", document.GetName("S"));
        string kinds = string.Join(", ", GuideTests.Elements(document.Get("K")).Select(e => e.GetName("S")).Where(kind => kind is not null));
        int artifacts = back.Pages.Sum(page => System.Text.RegularExpressions.Regex.Matches(ContentOf(page), @"/Artifact\b").Count);
        return (kinds, artifacts);
    }

    [Theory]
    [InlineData(1, null)]
    [InlineData(3, null)]
    [InlineData(1, "  ")]    // a description of only spaces describes nothing
    public static void ADocumentThatHoldsOnlyPicturesWithoutADescriptionIsSavedAsATaggedPdf(int pictures, string? altText)
    {
        // A picture without an altText counts as decoration, as it does beside text, and gets no tag of its own.
        // Before NUXPDF-78 a document in which nothing got a tag was saved with no structure tree and was not marked
        // as tagged, although Tagged was true, and nothing said so.
        var doc = new Document { Title = "Only pictures" };
        var section = doc.AddSection();
        for (int i = 0; i < pictures; i++) section.AddImage(PdfImage.FromFile(Asset("logo.png")), width: 120, altText: altText);
        True(doc.Tagged, "a new document is to be tagged");
        Equal(("", pictures), TagsOf(doc.Render()), "an empty Document element, and each picture decoration;");
        Equal(0, doc.Warnings.Count, "warnings, as for a picture without a description beside text;");

        // Beside text the same picture is decoration as well, and the file is tagged as it always was.
        section.AddParagraph("Text");
        Equal(("P", pictures), TagsOf(doc.Render()), "with a paragraph;");
        doc.Tagged = false;
        Equal(null, TagsOf(doc.Render()), "with tagging switched off;");
    }

    [Fact]
    public static void ADocumentWithNothingButDecorationOrNothingAtAllIsSavedAsATaggedPdf()
    {
        var header = new Document();
        header.AddSection().Header.AddImage(PdfImage.FromFile(Asset("logo.png")), width: 90, altText: "A logo");
        Equal(("", 1), TagsOf(header.Render()), "a picture in the running header, which is decoration even with a description;");

        var empty = new Document();
        empty.AddSection();
        Equal(("", 0), TagsOf(empty.Render()), "a document with nothing in it;");
    }

    [Fact]
    public static void APageThatIsDrawnOnIsTaggedOnlyWhenItsStructureIsUsed()
    {
        var logo = PdfImage.FromFile(Asset("logo.png"));
        var plain = new PdfDocument();
        plain.AddPage().Graphics.DrawImage(logo, 72, 72, 120);
        Equal(null, TagsOf(plain), "a picture drawn on a page of a document whose Structure is not used;");

        var marked = new PdfDocument();
        var g = marked.AddPage().Graphics;
        g.BeginArtifact();
        g.DrawImage(logo, 72, 72, 120);
        g.EndMarkedContent();
        Equal(null, TagsOf(marked), "a picture marked as decoration: an artifact alone does not ask for tags;");

        // Using Structure asks for tags. A document that then holds only decoration is tagged all the same.
        var asked = new PdfDocument();
        _ = asked.Structure.Root;
        g = asked.AddPage().Graphics;
        g.BeginArtifact();
        g.DrawImage(logo, 72, 72, 120);
        g.EndMarkedContent();
        Equal(("", 1), TagsOf(asked), "a picture marked as decoration in a document whose Structure is used;");

        // A figure drawn without a description is written as it was asked for, with no Alt.
        var figure = new PdfDocument();
        var element = figure.Structure.Root.AddChild("Figure");
        g = figure.AddPage().Graphics;
        g.BeginMarkedContent(element);
        g.DrawImage(logo, 72, 72, 120);
        g.EndMarkedContent();
        Equal(("Figure", 0), TagsOf(figure), "a figure with no description;");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public static void NothingOfAHeaderRowWithAPictureIsReadAgainWhereTheRowIsRepeated(int headerRows)
    {
        // NUXPDF-159: the end of the picture ended the artifact of the repeated row, so what followed was real content.
        var doc = new Document { Font = PdfFontFamily.Helvetica, PageSetup = new PageSetup { Size = new PageSize(300, 200), Margins = new Margins(20) } };
        var section = doc.AddSection();
        section.AddSpacer(30);
        var t = section.AddTable();
        t.HeaderRowCount = headerRows;
        for (int i = 0; i < headerRows; i++)
        {
            var row = t.AddRow();
            row.AddCell("").AddImage(PdfImage.FromFile(Asset("logo.png")), 20, altText: "A logo");
            row.AddCell("After the picture");
        }
        for (int i = 0; i < 20; i++) t.AddRow("one", "two");
        var pdf = doc.Render();
        True(pdf.Pages.Count > 2, "the table goes on");
        // The box of the picture is where it is on the first page.
        var figures = new List<PdfStructureElement>();
        Find(pdf.Structure.Root);
        Equal(headerRows, figures.Count);
        True(((PdfNumber)figures[0].Attributes!.GetArray("BBox")![3]).Value < 150, "beneath the spacer, not at the top of the last page");
        for (int p = 0; p < pdf.Pages.Count; p++)
        {
            string content = ContentOf(pdf.Pages[p]);
            int depth = 0, artifact = 0;
            bool pictureSeen = false, textSeen = false;
            foreach (string line in content.Split('\n'))
            {
                if (line.EndsWith(" BDC", StringComparison.Ordinal) || line.EndsWith(" BMC", StringComparison.Ordinal))
                {
                    depth++;
                    if (line.StartsWith("/Artifact", StringComparison.Ordinal)) artifact = depth;
                }
                else if (line == "EMC") { if (depth-- == artifact) artifact = 0; }
                else if (line.EndsWith(" Do Q", StringComparison.Ordinal))
                {
                    pictureSeen = true;
                    Equal(p > 0, artifact > 0, $"page {p + 1}, the picture is decoration:");
                }
                else if (line.Contains("(After the picture)", StringComparison.Ordinal))
                {
                    textSeen = true;
                    Equal(p > 0, artifact > 0, $"page {p + 1}, the text after the picture is decoration:");
                }
                True(depth is 0 or 1, $"page {p + 1}: marked content is not in one another, and all of it is ended");
            }
            True(pictureSeen && textSeen, $"page {p + 1} has the header row");
            Equal(0, depth, $"page {p + 1}, left open:");
        }

        void Find(PdfStructureElement e)
        {
            if (e.Type == "Figure") figures.Add(e);
            foreach (var child in e.Kids.OfType<PdfStructureElement>()) Find(child);
        }
    }

    /// <summary>The tags beneath an element, each with those in it in brackets.</summary>
    private static string TagsIn(PdfStructureElement e) => string.Join(" ", e.Kids.OfType<PdfStructureElement>()
        .Select(kid => kid.Type + (kid.Kids.OfType<PdfStructureElement>().Any() ? $"({TagsIn(kid)})" : "")));

    [Fact]
    public static void AHeadingWithANumberIsTaggedAsAHeading()
    {
        // NUXPDF-201: it was a list with one item, and a screen reader that goes from heading to heading did not find it.
        var doc = new Document { Font = PdfFontFamily.Helvetica };
        var s = doc.AddSection();
        Numbered(s.AddHeading("Payment"), "2");
        s.AddNumbered(1, "One");
        s.AddNumbered(2, "Two");
        Numbered(s.AddHeading("Terms", 2), "2.1");
        s.AddNumbered(3, "Three");
        s.AddBullet("Four");
        var own = s.AddParagraph("By its type");
        own.StructureType = "H3";
        Numbered(own, "2.1.1");
        var quote = s.AddParagraph("No heading");
        quote.StructureType = "BlockQuote";
        Numbered(quote, "a)");
        Numbered(s.AddTable().AddRow().AddCell("").AddHeading("In a cell", 6), "7");
        var plain = s.AddParagraph("Without a level");
        plain.StructureType = "H";
        Numbered(plain, "8");
        var pdf = doc.Render();
        Equal("H1(Lbl) L(LI(Lbl LBody) LI(Lbl LBody)) H2(Lbl) L(LI(Lbl LBody) LI(Lbl LBody)) H3(Lbl) L(LI(Lbl LBody(BlockQuote))) Table(TR(TD(H6(Lbl)))) H(Lbl)",
            TagsIn(pdf.Structure.Root));
        // The number is read first, then the text.
        var texts = PageContent.OfAll(pdf.ToArray())[0].Texts;
        Equal("2:Lbl Payment:H1", string.Join(" ", texts.Take(2).Select(t => t.Value + ":" + t.Tag)));

        static void Numbered(Paragraph p, string number) => (p.ListMarker, p.LeftIndent) = (number, 40);
    }

    [Theory]
    [InlineData("BlockQuote", "LBody(BlockQuote)")]
    [InlineData("Note", "LBody(Note)")]
    [InlineData("P", "LBody")]
    [InlineData("LI", "LBody")]
    [InlineData("LBody", "LBody")]
    [InlineData("", "LBody")]
    [InlineData(null, "LBody")]
    public static void AListItemKeepsATypeOfItsOwn(string? type, string body)
    {
        // NUXPDF-202: the item was tagged as one, and that it is a quotation was lost.
        var doc = new Document { Font = PdfFontFamily.Helvetica };
        var s = doc.AddSection();
        s.AddBullet("Before");
        s.AddBullet("The text");
        s.Blocks.OfType<Paragraph>().Last().StructureType = type;
        s.AddBullet("After");
        var pdf = doc.Render();
        Equal($"L(LI(Lbl LBody) LI(Lbl {body}) LI(Lbl LBody))", TagsIn(pdf.Structure.Root));
        var texts = PageContent.OfAll(TestOutput.Record(pdf.ToArray()))[0].Texts;
        string tag = body == "LBody" ? "LBody" : type!;
        Equal($"\u2022:Lbl The text:{tag}", string.Join(" ", texts.Skip(2).Take(2).Select(t => t.Value + ":" + t.Tag)));
    }
}
