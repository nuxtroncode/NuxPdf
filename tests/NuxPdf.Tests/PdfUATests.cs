using System.Security.Cryptography.Pkcs;
using System.Text;
using System.Text.RegularExpressions;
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
            OnlyObstacle($"Page 1 has the {(radio ? "radio button \"yes\" of the " : "")}form field \"name\", and nothing says what it is for", pdf);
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
        ["level left out"] = ("Page 2 has a heading of level 3 beneath one of level 1. Leave out no level;", pdf => { Word(pdf, "H1"); Word(pdf, "H2"); Word(pdf, "H1"); pdf.AddPage(); Word(pdf, "H3"); }),
        ["first level"] = ("Page 1 has a heading of level 2 as the first of the document. Begin with level 1;", pdf => { Word(pdf, "H2"); Word(pdf, "H4"); }),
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
        ["imported page"] = ("Page 2 was imported without tags, as its document has none for it", pdf => { Word(pdf, "P"); var other = new PdfDocument(); other.AddPage(); pdf.ImportPages(other); }),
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

    /// <summary>The tags of the parts come, so documents that are each PDF/UA are so together, once the whole has a title. A part without tags is refused.</summary>
    [Fact]
    public static void MergedDocumentsKeepTheSettingAndAreSaved()
    {
        PdfDocument One() { var pdf = Drawn(); Word(pdf, "P"); return pdf; }
        Equal(PdfUALevel.UA1, PdfDocument.Merge(One(), One()).PdfUA);
        Equal(PdfUALevel.None, PdfDocument.Merge(One(), new PdfDocument()).PdfUA);
        var both = PdfDocument.Merge(One(), One());
        OnlyObstacle("The document has no title", both);
        both.Info.Title = "Both";
        True(SaysPdfUA(both.ToArray()), "both");
        var plain = new PdfDocument();
        plain.AddPage();
        both.ImportPages(plain);
        OnlyObstacle("Page 3 was imported without tags", both);
        // Of a part the pages after its first heading: it is not the first of the document any more.
        var headed = Drawn();
        Word(headed, "H1");
        headed.AddPage();
        Word(headed, "H2");
        var rest = Drawn();
        rest.RemovePage(0);
        rest.ImportPages(headed, 1, 1);
        OnlyObstacle("Page 1 has a heading of level 2 as the first of the document", rest);
        rest = Drawn();
        rest.RemovePage(0);
        for (int page = 0; page < 2; page++) rest.ImportPages(headed, page, 1);
        True(SaysPdfUA(rest.ToArray()), "all of it, page by page");
    }

    /// <summary>A stamp on a page that came with its tags is decoration, and in nobody's way. What a part has drawn without a tag is in the way of the whole too.</summary>
    [Fact]
    public static void AStampOnAMergedPageIsDecorationAndWhatAPartLacksIsLackingStill()
    {
        PdfDocument One() { var pdf = Drawn(); Word(pdf, "P"); return pdf; }
        var stamped = PdfDocument.Merge(One());
        stamped.Info.Title = "Stamped";
        stamped.Pages[0].Graphics.DrawRectangle(null, PdfColor.Red, 1, 1, 9, 9);
        True(SaysPdfUA(stamped.ToArray()), "stamped");
        var lacking = One();
        lacking.Pages[0].Graphics.DrawRectangle(null, PdfColor.Red, 1, 1, 9, 9);
        var merged = PdfDocument.Merge(lacking);
        merged.Info.Title = "Lacking";
        OnlyObstacle("Page 1 has something drawn that a screen reader is told nothing of", merged);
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

    /// <summary>The same when nothing was saved before the page was removed, and when the tag is in one that goes on.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public static void TheTagsOfARemovedPageDoNotCountInTheFirstSave(bool withinOne)
    {
        var pdf = Drawn();
        if (withinOne) { var part = pdf.Structure.Root.AddChild("Sect"); Word(pdf, "H1", part); pdf.AddPage(); Word(pdf, "H2", part); }
        else { Word(pdf, "H1"); pdf.AddPage(); Word(pdf, "H2"); }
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

    [Theory]
    [InlineData("en_US", false)]
    [InlineData("de-DE ", false)]
    [InlineData(" de", false)]
    [InlineData("en-", false)]
    [InlineData("en-US.UTF-8", false)]
    [InlineData("zz zz", false)]
    [InlineData("en\n", false)]
    [InlineData("abcdefghi", false)]
    [InlineData("en", true)]
    [InlineData("EN-us", true)]
    [InlineData("zh-Hans-CN", true)]
    [InlineData("x-klingon", true)]
    public static void ALanguageHasToBeWrittenAsAFileCanHaveIt(string language, bool good)
    {
        var doc = Accessible();
        doc.Language = language;
        doc.AddSection().AddParagraph("Word");
        var pdf = Drawn();
        Word(pdf, "P").Language = language;
        if (good) { doc.ToArray(); pdf.ToArray(); return; }
        OnlyObstacle($"The language of the document, \"{language}\", is no name of a language that a file can have. Write it like \"en\" or \"en-US\"".Split('\n')[0], doc.Render());
        OnlyObstacle($"Page 1 has a tag of the type P whose Language, \"{language}\", is no name of a language that a file can have.".Split('\n')[0], pdf);
        doc.PdfUA = pdf.PdfUA = PdfUALevel.None;
        doc.ToArray();
        pdf.ToArray();
    }

    [Fact]
    public static void AFormTagIsForAFieldOnly()
    {
        var doc = Accessible();
        var section = doc.AddSection();
        section.AddTextField("name", "Name");
        doc.ToArray();
        section.AddParagraph("Word").StructureType = "Form";
        OnlyObstacle("Page 1 has a tag of the type Form that does not hold a form field and nothing else.", doc.Render());
    }

    [Fact]
    public static void ADocumentWithoutTagsIsToldAllElseThatIsInTheWay()
    {
        var doc = Accessible();
        doc.Tagged = false;
        var section = doc.AddSection();
        section.AddHeading("Second", level: 2);
        section.AddImage(PdfImage.FromFile(Asset("logo.png")), 50);
        section.Add(new TextField("first"));
        var found = Obstacles(doc.Render());
        Equal(4, found.Length);
        Assert.StartsWith("The document has no tags.", found[0]);
        Assert.StartsWith("Page 1 has a picture", found[1]);
        Assert.StartsWith("Page 1 has the form field \"first\"", found[2]);
        Assert.StartsWith("Page 1 has a heading of level 2", found[3]);

        // Also one with nothing else in the way is refused.
        doc = Accessible();
        doc.Tagged = false;
        doc.AddSection().AddParagraph("Word");
        OnlyObstacle("The document has no tags.", doc.Render());
    }

    /// <summary>Nothing that is set on a merged document gives it tags, so nothing else is asked for.</summary>
    [Fact]
    public static void AMergedDocumentIsToldWhatHelpsIt()
    {
        var doc = new Document();
        doc.AddSection().AddParagraph("Word");
        doc.Tagged = false;
        var merged = PdfDocument.Merge(doc.Render(), doc.Render());
        merged.PdfUA = PdfUALevel.UA1;
        OnlyObstacle("Every page was imported without tags, as its document has none for it, or more than NuxPdf reads. Tag those documents, make one Document of all, or save this one with PdfUA set to PdfUALevel.None.", merged);
    }

    [Fact]
    public static void WithPdfAProtectionIsLeftOutAndNotMended()
    {
        var doc = Accessible();
        doc.PdfA = PdfALevel.A2u;
        doc.AddSection().AddParagraph("Word");
        var pdf = doc.Render();
        pdf.Security.Encrypt("", "owner", PdfPermissions.Print);
        Assert.Contains("Leave out Security.Encrypt.", Assert.Single(Obstacles(pdf, "PDF/A-2u and PDF/UA-1")));
    }

    [Theory]
    [InlineData("", "Page 1 has a heading of level 2 as the first of the document. Begin with level 1; a heading without text is none.")]
    [InlineData("First", "Page 1 has a heading of level 3 beneath one of level 1. Leave out no level; a heading without text is none.")]
    public static void AHeadingWithoutTextIsNone(string first, string says)
    {
        var section = Accessible() is var doc ? doc.AddSection() : null!;
        section.AddHeading(first);
        section.AddHeading(first.Length == 0 ? "Second" : " ", level: 2);
        if (first.Length > 0) section.AddHeading("Third", level: 3);
        OnlyObstacle(says, doc.Render());
    }

    /// <summary>What a program can write as the message says it, and which words in the line are those of a field.</summary>
    [Fact]
    public static void AFieldTakesTheWordsOnItsSide()
    {
        string[] Said(Action<Paragraph> add)
        {
            var doc = Accessible();
            add(doc.AddSection().AddParagraph(""));
            try { doc.ToArray(); return []; } catch (InvalidOperationException) { return Obstacles(doc.Render()); }
        }
        Assert.Empty(Said(p => p.AddText("Amount ").AddTextField("a")));
        Assert.Empty(Said(p => p.AddCheckBox("a").AddText(" Yes")));
        Assert.Empty(Said(p => p.AddField(new TextField("a") { Description = "Amount" }).AddText(" euro")));
        Assert.StartsWith("Page 1 has the form field \"a\", and nothing says what it is for. Give it a Description, as in Add(new TextField(...) { Description = \"...\" }), or put it into a line of text with AddField, right after the words that say it.",
            Assert.Single(Said(p => p.AddTextField("a").AddText(" euro"))));
        Assert.Contains("right before the words that say it.", Assert.Single(Said(p => p.AddText("Yes ").AddCheckBox("a"))));
        // The words before the first button are those of the group. The second button has none of its own.
        Assert.StartsWith("Page 1 has the radio button \"no\" of the form field \"a\", and nothing says", Assert.Single(Said(p => p.AddText("Member: ").AddRadioButton("a", "yes").AddText(" Yes\t").AddRadioButton("a", "no"))));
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
        // The signatures stand after the tag that holds the others, and each has a part of its own in the tree of numbers.
        var tags = tree.GetArray("K")!.Items.Select(kid => (PdfDictionary)kid.Resolve()).ToList();
        Equal("Document,Form,Form", string.Join(",", tags.Select(tag => tag.GetName("S"))));
        var parts = tree.GetDict("ParentTree")!.GetArray("Kids")!.Items.Select(part => (PdfDictionary)part.Resolve()).ToList();
        Equal("0 1, 2 2, 3 3", string.Join(", ", parts.Select(part => $"{part.GetArray("Limits")!.Number(0)} {part.GetArray("Limits")!.Number(1)}")));
        var numbers = new PdfArray(parts.SelectMany(part => part.GetArray("Nums")!.Items).ToArray());
        var fields = root.GetDict("AcroForm")!.GetArray("Fields")!.Items.Skip(1).Select(field => (PdfDictionary)field.Resolve()).ToList();
        foreach (var (field, tag, name) in fields.Zip(tags.Skip(1), ["Anna Example", "Ben Example"]))
        {
            Assert.StartsWith($"Signed by {name}, 20", field.GetText("TU"));
            Assert.EndsWith(", I agree", field.GetText("TU"));
            True(ReferenceEquals(field, tag.GetDict("K")!.Get("Obj")), "the tag names the field");
            Equal(false, tag.ContainsKey("Lang"), "the reason is in no known language:");
            int key = field.GetInt("StructParent"), at = numbers.Items.FindIndex(item => item is PdfNumber number && number.AsInt == key);
            True(at % 2 == 0 && ReferenceEquals(numbers.Items[at + 1].Resolve(), tag), "the number leads to the tag");
        }
        Equal(numbers.Count / 2, tree.GetInt("ParentTreeNextKey"));
        Equal("S", ((PdfDictionary)root.GetDict("Pages")!.GetArray("Kids")![0].Resolve()).GetName("Tabs"));
    }

    /// <summary>A signature writes only what is new, and not the tags and numbers of the whole document once more.</summary>
    [Fact]
    public static void ASignatureOfALongDocumentAddsNoMoreThanThatOfAShortOne()
    {
        int Added(int paragraphs)
        {
            var doc = Accessible();
            for (int i = 0; i < paragraphs; i++) doc.AddSection().AddParagraph("Text ").AddLink("link", "https://example.com");
            byte[] file = doc.ToArray();
            return Signed(file, "Anna Example", new PdfRect(50, 300, 200, 50)).Length - file.Length;
        }
        int few = Added(1), many = Added(400);
        True(many < few + 4000, $"{few} bytes for one paragraph and {many} for 400");
    }

    [Fact]
    public static void TheWordsOfASignatureWithoutAReasonAreEnglish()
    {
        var doc = Accessible();
        doc.AddSection().AddHeading("Contract");
        var root = Root(new PdfSigner(TestCertificates.Of("Anna Example")).Sign(doc.ToArray()));
        Equal("en", ((PdfDictionary)root.GetDict("StructTreeRoot")!.GetArray("K")![1].Resolve()).GetText("Lang"));
    }

    [Fact]
    public static void ACertifiedFileIsSignedTwice()
    {
        var doc = Accessible();
        doc.AddSection().AddHeading("Contract");
        var pdf = doc.Render();
        pdf.Pages[0].AddField(new PdfRect(50, 300, 200, 50), new TextField("anna") { Description = "Signature of Anna Example" });
        pdf.Pages[0].AddField(new PdfRect(300, 300, 200, 50), new TextField("ben") { Description = "Signature of Ben Example" });
        byte[] certified = Certified(pdf);
        byte[] first = new PdfSigner(TestCertificates.Of("Anna Example")) { FieldName = "anna" }.Sign(certified), second = TestOutput.Record(new PdfSigner(TestCertificates.Of("Ben Example")) { FieldName = "ben" }.Sign(first));
        True(first.AsSpan().StartsWith(certified) && second.AsSpan().StartsWith(first), "the bytes before");
        Equal("valid whole | valid part, valid whole | valid part, valid part, valid whole", string.Join(" | ", SignatureReader.Read((certified, ""), (first, ""), (second, ""))));
        var root = Root(second);
        Equal(2, root.GetDict("Perms")!.GetDict("DocMDP")!.GetArray("Reference")!.Items.Select(item => (PdfDictionary)item.Resolve()).Single().GetDict("TransformParams")!.GetInt("P"), "what the certification allows:");
        Equal("Document,Form", string.Join(",", root.GetDict("StructTreeRoot")!.GetArray("K")!.Items.Select(tag => ((PdfDictionary)tag.Resolve()).GetName("S"))));
    }

    /// <summary>
    /// Certifies a document, so that it may be signed in the fields it has and not changed otherwise. NuxPdf does not certify, and makes no empty signature field:
    /// this makes such fields of the text fields, signs the file, writes what makes a certification of a signature over entries of the same length, and signs
    /// those bytes anew with Microsoft's package.
    /// </summary>
    internal static byte[] Certified(PdfDocument pdf)
    {
        const string Language = "en-aaaaaaaa-aaaaaaaa-aaaaaaaa-aaaaaaaa", Reference = "/Reference [<</Type /SigRef /TransformMethod /DocMDP /TransformParams <</Type /TransformParams /P 2 /V /1.2>>>>]";
        pdf.CompressObjects = false;
        // A language may have any number of parts, so it makes room in the catalog for what is to stand there.
        pdf.Language = Language;
        var certificate = TestCertificates.Of("Carl Example");
        string text = Encoding.Latin1.GetString(new PdfSigner(certificate) { Location = new string('x', Reference.Length - "/Location ()".Length), Box = new PdfSignatureBox(0, new PdfRect(50, 400, 200, 50)) }.Sign(SignatureFields(pdf.ToArray())));

        void Put(string old, string now)
        {
            int at = text.LastIndexOf(old, StringComparison.Ordinal);
            True(at > 0 && now.Length <= old.Length, old);
            text = text[..at] + now.PadRight(old.Length) + text[(at + old.Length)..];
        }
        string number = Regex.Match(text, @"/V (\d+) 0 R").Groups[1].Value;
        Put($"/Lang ({Language})", $"/Lang (en) /Perms <</DocMDP {number} 0 R>>");
        Put($"/Location ({new string('x', Reference.Length - "/Location ()".Length)})", Reference);
        Put("/ETSI.CAdES.detached", "/adbe.pkcs7.detached");

        int from = text.LastIndexOf("/Contents <", StringComparison.Ordinal) + "/Contents ".Length, to = text.IndexOf('>', from) + 1;
        var cms = new SignedCms(new ContentInfo(Encoding.Latin1.GetBytes(text[..from] + text[to..])), detached: true);
        cms.ComputeSignature(new CmsSigner(certificate) { IncludeOption = System.Security.Cryptography.X509Certificates.X509IncludeOption.EndCertOnly });
        return Encoding.Latin1.GetBytes(text[..(from + 1)] + Convert.ToHexString(cms.Encode()).PadRight(to - from - 2, '0') + text[(to - 1)..]);
    }

    /// <summary>Makes empty signature fields of the text fields, each in one object with its box, over entries of the same length.</summary>
    private static byte[] SignatureFields(byte[] file)
    {
        string text = Encoding.Latin1.GetString(file), boxes = "";
        foreach (Match field in Regex.Matches(text, @"\n(\d+) 0 obj\n<</FT /Tx (/T \(\w+\)).*?/Kids \[(\d+ 0 R)\]"))
        {
            text = Regex.Replace(text, @$"/DA \([^)]*\) /Q 0(?= /TU \([^)]*\) /Parent {field.Groups[1]} 0 R)", old => $"/FT /Sig {field.Groups[2]}".PadRight(old.Length));
            text = text.Replace($"/Parent {field.Groups[1]} 0 R", new string(' ', $"/Parent {field.Groups[1]} 0 R".Length));
            boxes += field.Groups[3] + " ";
        }
        return Encoding.Latin1.GetBytes(Regex.Replace(text, @"/Fields \[[^]]*\] /DR \d+ 0 R", old => $"/Fields [{boxes}]".PadRight(old.Length)));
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
