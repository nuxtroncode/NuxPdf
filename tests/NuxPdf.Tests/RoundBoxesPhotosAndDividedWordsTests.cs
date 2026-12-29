using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// Round corners (NUXPDF-241), photos made smaller (NUXPDF-246), words divided by patterns (NUXPDF-244), Markdown (NUXPDF-247) and SVG pictures (NUXPDF-245) in
/// one document: each does what it does alone.
/// </summary>
public static class RoundBoxesPhotosAndDividedWordsTests
{
    private const string Words = "sa ne talomikerusa ne talosamineru sa kerutalomine";
    private static readonly PdfColor Blue = PdfColor.FromRgb(0, 0, 200), Yellow = PdfColor.FromRgb(250, 230, 0);

    /// <summary>720 by 540 pixels with noise, as a camera has, which take more than 100,000 bytes.</summary>
    private static readonly Lazy<byte[]> Photo = new(() => new TestJpeg
    {
        Width = 720, Height = 540, Step = 1, Of = (component, x, y) => 60 + component * 40 + x / 12 + MaxImageResolutionTests.Noise(component, (int)x, (int)y),
    }.ToFile());

    private static HyphenationPatterns Patterns(string language) => new(language, "1ta 1lo 1mi 1ke 1ru 1sa 1ne");

    /// <summary>A round box with a photo that fills it, one with text beside it, and a round frame with both beneath them.</summary>
    private static Document Made(double radius = 30, double? most = 100, bool patterns = true, string language = "qaa", double height = 500, int texts = 1, byte[]? photo = null)
    {
        var doc = new Document { Title = "Three in one", Language = language, MaxImageResolution = most };
        if (patterns) doc.Hyphenation.Add(Patterns(language));
        var section = doc.AddSection();
        section.PageSetup = new PageSetup { Size = new PageSize(340, height), Margins = new Margins(20) };
        var image = PdfImage.FromBytes(photo ?? Photo.Value);
        var side = section.AddSideBySide();
        (side.SpaceBefore, side.Gap) = (0, 20);
        var left = side.AddBox(180);
        (left.CornerRadius, left.Background, left.Border) = (radius, Yellow, new PdfPen(Blue, 1));
        left.AddImage(image, 180, "The north wall").SpaceBefore = 0;
        var right = side.AddBox();
        (right.CornerRadius, right.Background, right.BackgroundEnd, right.Padding) = (radius, Yellow, PdfColor.White, 4);
        for (int i = 0; i < texts; i++) right.AddParagraph(Words);
        var frame = section.AddTextFrame(0, 300, 90);
        (frame.VerticalReference, frame.CornerRadius, frame.Border, frame.Padding) = (FrameReference.Page, radius, new PdfPen(Blue, 2), 2);
        frame.AddParagraph(Words);
        frame.Content.AddImage(image, 86, "The same wall");
        return doc;
    }

    private const string Markdown = "## Site\n\n![The north wall](wall)\n\n- " + Words + "\n- [x] sa `talomikerusa` " + Words + "\n\n> " + Words + "\n\n```\nsa ne talomikerusa\n```\n\n![Another](other)";

    /// <summary>A Markdown text in a round box, with its photo through the program's own list.</summary>
    private static Document MadeOfMarkdown(double radius = 30, double? most = 100, byte[]? photo = null, string language = "qaa")
    {
        var doc = new Document { Title = "Four in one", Language = language, MaxImageResolution = most };
        doc.Hyphenation.Add(Patterns(language));
        var section = doc.AddSection();
        section.PageSetup = new PageSetup { Size = new PageSize(200, 300), Margins = new Margins(20) };
        section.AddHeading("sa");
        var box = section.AddSideBySide().AddBox();
        (box.CornerRadius, box.Background, box.BackgroundEnd) = (radius, Yellow, PdfColor.White);
        var image = PdfImage.FromBytes(photo ?? Photo.Value);
        box.AddMarkdown("![The north wall](wall)\n\n" + Markdown, headingLevel: 2, name => name == "wall" ? image : null);
        return doc;
    }

    private static byte[] Saved(Document doc)
    {
        var pdf = doc.Render();
        pdf.Reproducible = true;
        return pdf.ToArray();
    }

    private static List<PdfStream> Stored(PdfDocument pdf) => pdf.Pages.SelectMany(page => page.Dictionary.GetDict("Resources")?.GetDict("XObject")?.Entries.Values.ToArray() ?? [])
        .Select(value => (value as PdfRef)?.Value ?? value).OfType<PdfStream>().Distinct().ToList();

    private static string Texts(PageContent page) => string.Join("\n", page.Texts.Select(text => FormattableString.Invariant($"{text.X:0.##} {text.Y:0.##} {text.Read}")));

    [Fact]
    public static void APhotoInARoundBoxIsMadeSmallerForTheWidthItHasAndCutOffAtTheCorners()
    {
        byte[] file = TestOutput.Record(Saved(Made()));
        var pdf = PdfDocument.Open(file);
        var stored = Assert.Single(Stored(pdf));
        // 180 points are 2.5 inches, wherever a corner cuts something off. The same photo in the frame is smaller.
        Equal((250.0, 188.0), (stored.Dictionary.GetNumber("Width")!.Value, stored.Dictionary.GetNumber("Height")!.Value), "pixels");
        var page = PageContent.WithoutCircles(pdf.Pages[0]);
        Equal(2, page.Pictures.Count(picture => picture.Round), "pictures cut off at round corners");
        Equal("180 86", string.Join(" ", page.Pictures.Select(picture => Math.Round(picture.Area.Width))), "their widths");

        var small = IndependentReader.Render(file, 1, 144);
        var whole = IndependentReader.Render(Saved(Made(most: null)), 1, 144);
        Equal(((byte)255, (byte)255, (byte)255), small.Pixel(2 * 22, 2 * 22), "the corner of the box;");
        // In the middle of the photo, away from its edges and those of the box, an average is the same with either file.
        foreach (var (x, y) in new[] { (60, 60), (110, 90), (160, 120) })
        {
            var (a, b) = (Average(small, x, y), Average(whole, x, y));
            True(Math.Abs(a - b) < 3, $"at {x} {y}: {a:0.0}, and {b:0.0} as the photo was given");
        }

        static double Average(RenderedPage picture, int x, int y)
        {
            double sum = 0;
            for (int i = 0; i < 400; i++) sum += picture.Pixel(2 * x + i % 20, 2 * y + i / 20).R;
            return sum / 400;
        }
    }

    [Fact]
    public static void ADamagedPhotoInARoundBoxIsNamedOnce()
    {
        var doc = Made(photo: Photo.Value[..(Photo.Value.Length / 2)]);
        _ = doc.ToArray();
        var warning = Assert.Single(doc.Warnings);
        Equal((LayoutWarningKind.ImageIncomplete, 1), (warning.Kind, warning.PageNumber));
        True(ReferenceEquals(((SideBySide)doc.Sections[0].Blocks[0]).Boxes[0].Blocks[0], warning.Source), "the block in the box, which is drawn first");
    }

    /// <summary>Round corners change no line of text, also where a box goes on over pages, and none of it is cut off.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(12)]
    public static void DividedWordsAreTheSameInRoundBoxesAndSquareOnes(int texts)
    {
        List<PageContent> Pages(double radius) => PdfDocument.Open(TestOutput.Record(Saved(Made(radius, texts: texts, height: 440)))).Pages.Select(PageContent.WithoutCircles).ToList();
        var (round, square) = (Pages(30), Pages(0));
        Equal(string.Join("\n\n", square.Select(Texts)), string.Join("\n\n", round.Select(Texts)));
        var runs = round.SelectMany(page => page.Texts).ToList();
        True(runs.TrueForAll(text => !text.Round && text.Clip is null), "text that is cut off");
        True(runs.Count(text => text.ActualText == "\u00AD") > texts, "words are divided, in the box and in the frame");
        Equal(texts > 1, round.Count > 1, "the box goes on over a page break:");
        // Each page has all of the words it starts, but for one that goes on in the box on the next page.
        Equal(texts + 1, string.Concat(runs.Select(text => text.Read)).Replace("\u00AD", "").Replace(" ", "").Split("kerutalomine").Length - 1, "whole words:");
    }

    [Fact]
    public static void TheLayoutReportHasThePhotosAndTheWholeWords()
    {
        var with = Made().GetLayout();
        Equal(0, with.Warnings.Count, "warnings");
        string[] inside = with.Boxes.Where(box => box.Kind is "Paragraph" or "ImageBlock").Select(box => FormattableString.Invariant($"{box.Kind} {box.Bounds.Width:0} {box.Text}")).ToArray();
        Equal(2, inside.Count(line => line.StartsWith("ImageBlock", StringComparison.Ordinal)), "photos");
        Equal(2, inside.Count(line => line.Contains("sa ne talomikerusa ne talosamineru", StringComparison.Ordinal)), string.Join("\n", inside));
        // Neither the corners nor the size of the photos in the file change where anything stands.
        Equal(Made(radius: 0, most: null).GetLayout().ToString(), with.ToString());
    }

    [Theory]
    [InlineData(PdfALevel.A2u)]
    [InlineData(PdfALevel.A3u)]
    public static void ThreeInOneAreRightForPdfAAndPdfUA(PdfALevel level)
    {
        var doc = Made(texts: 12, height: 440);
        (doc.PdfA, doc.PdfUA) = (level, PdfUALevel.UA1);
        doc.Sections[0].AddParagraph("lo").Language = "en-GB";
        var pdf = PdfDocument.Open(TestOutput.Record(doc.ToArray()));
        Equal(0, doc.Warnings.Count, "warnings");
        string tags = TagTree.Of(pdf);
        Equal(2, tags.Split("Figure").Length - 1, "photos in the tags");
        Assert.Contains("talomi\u00ADkerusa", tags);
        Equal((250.0, 188.0), (Stored(pdf)[0].Dictionary.GetNumber("Width")!.Value, Stored(pdf)[0].Dictionary.GetNumber("Height")!.Value), "pixels");
    }

    [Fact]
    public static void RtfHasThePhotoAsItWasGivenAndTheWholeWords()
    {
        string rtf = Made(language: "de-DE").ToRtf();
        Equal(Made(radius: 0, most: null, language: "de-DE").ToRtf(), rtf);
        Assert.Contains("\\hyphauto1", rtf);
        Assert.Contains("talomikerusa", rtf);
        Assert.DoesNotContain("\\hyphauto1", Made(patterns: false, language: "de-DE").ToRtf());
    }

    /// <summary>One document rendered and saved by several threads, and documents that share the photo and the patterns, give the same file each time.</summary>
    [Fact]
    public static void ThreadsThatShareItAllGetTheSameFile()
    {
        var doc = Made(texts: 12, height: 440);
        byte[] expected = Saved(Made(texts: 12, height: 440));
        Parallel.For(0, 12, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i => True(expected.AsSpan().SequenceEqual(Saved(i % 3 == 0 ? Made(texts: 12, height: 440) : doc)), $"file {i}"));
    }

    // ---- a Markdown text (NUXPDF-247) in a round box ------------------------------------------------

    [Fact]
    public static void AMarkdownTextInARoundBoxHasSmallerPhotosAndDividedWords()
    {
        var doc = MadeOfMarkdown();
        var pdf = PdfDocument.Open(TestOutput.Record(Saved(doc)));
        Equal(LayoutWarningKind.MarkdownLeftOut, Assert.Single(doc.Warnings).Kind, "the picture that was not given:");
        var stored = Assert.Single(Stored(pdf));
        // 160 points at 100 dots to the inch.
        Equal(222.0, stored.Dictionary.GetNumber("Width")!.Value, "pixels across");
        var pages = pdf.Pages.Select(PageContent.WithoutCircles).ToList();
        True(pages[0].Pictures[0].Round, "cut off at the corners");
        True(pages.TrueForAll(page => page.Texts.TrueForAll(text => !text.Round)), "no text is");
        // Of the code no word is divided, and of the other text some are.
        string read = string.Concat(pages.SelectMany(page => page.Texts).Select(text => text.Read));
        True(read.Contains("\u00AD", StringComparison.Ordinal), "divided words");
        var code = pages.SelectMany(page => page.Texts).Where(text => text.Font.Contains("Cousine", StringComparison.Ordinal)).Select(text => text.Read.Trim()).ToList();
        Equal("talomikerusa / sa ne talomikerusa", string.Join(" / ", code), "code");
        // The corners move nothing.
        Equal(string.Join("\n\n", PdfDocument.Open(Saved(MadeOfMarkdown(radius: 0))).Pages.Select(PageContent.WithoutCircles).Select(Texts)), string.Join("\n\n", pages.Select(Texts)));
    }

    [Fact]
    public static void ADamagedPhotoOfAMarkdownTextIsNamedWithItsBlock()
    {
        var doc = MadeOfMarkdown(photo: Photo.Value[..(Photo.Value.Length / 2)]);
        _ = doc.ToArray();
        Equal("ImageIncomplete MarkdownLeftOut", string.Join(" ", doc.Warnings.Select(warning => warning.Kind.ToString()).Order()));
        Equal("The north wall", ((ImageBlock)doc.Warnings.Single(warning => warning.Kind == LayoutWarningKind.ImageIncomplete).Source!).AltText);
    }

    [Fact]
    public static void AMarkdownTextWithAllOfItIsRightForPdfAAndPdfUAAndRtf()
    {
        var doc = MadeOfMarkdown();
        (doc.PdfA, doc.PdfUA) = (PdfALevel.A2u, PdfUALevel.UA1);
        string tags = TagTree.Of(PdfDocument.Open(TestOutput.Record(doc.ToArray())));
        Equal(2, tags.Split("Figure").Length - 1, "photos in the tags");
        Assert.Contains("BlockQuote[P[", tags);
        Assert.Contains("\u00AD", tags);
        Equal(MadeOfMarkdown(radius: 0, most: null, language: "de-DE").ToRtf(), MadeOfMarkdown(language: "de-DE").ToRtf());
        byte[] expected = Saved(MadeOfMarkdown());
        var shared = MadeOfMarkdown();
        Parallel.For(0, 8, new ParallelOptions { MaxDegreeOfParallelism = 2 }, i => True(expected.AsSpan().SequenceEqual(Saved(shared)), $"file {i}"));
    }

    // ---- SVG pictures (NUXPDF-245) beside all of it ---------------------------------------------------

    /// <summary>A square of one color with a circle in it. Broken: with a shadow too, which is left out. Inside: with the photo in it.</summary>
    private static PdfImage Drawing(bool broken = false, bool inside = false) => PdfImage.FromBytes(System.Text.Encoding.UTF8.GetBytes(
        "<svg xmlns='http://www.w3.org/2000/svg' width='100' height='100'><filter id='s'><feDropShadow/></filter><rect width='100' height='100' fill='#0000c8'/>"
        + (inside ? $"<image x='10' y='10' width='72' height='54' href='data:image/jpeg;base64,{Convert.ToBase64String(Photo.Value)}'/>" : "")
        + $"<circle cx='50' cy='50' r='20' fill='#fae600'{(broken ? " filter='url(#s)'" : "")}/><text x='20' y='95' font-size='10'>sa ne</text></svg>"));

    /// <summary>The drawing in a round box, in a round frame, in the header and in a Markdown text.</summary>
    private static Document MadeOfDrawings(PdfImage drawing, double radius = 40, string language = "qaa", PdfImage? photo = null)
    {
        var doc = new Document { Title = "Five in one", Language = language, MaxImageResolution = 72 };
        doc.Hyphenation.Add(Patterns(language));
        var section = doc.AddSection();
        section.PageSetup = new PageSetup { Size = new PageSize(340, 500), Margins = new Margins(60, 20, 20, 20), HeaderDistance = 10 };
        section.Header.AddImage(drawing, 30, "In the header");
        var side = section.AddSideBySide();
        (side.SpaceBefore, side.Gap) = (0, 20);
        var left = side.AddBox(150);
        left.CornerRadius = radius;
        left.AddImage(drawing, 150, "In a box").SpaceBefore = 0;
        var right = side.AddBox();
        (right.CornerRadius, right.Background, right.BackgroundEnd) = (radius, Yellow, PdfColor.White);
        right.AddMarkdown("sa ne talomikerusa\n\n![In a text](drawing)\n\n> " + Words, images: name => name == "drawing" ? drawing : null);
        var frame = section.AddTextFrame(0, 260, 90);
        (frame.CornerRadius, frame.Padding) = (radius, 0);
        frame.Content.AddImage(drawing, 90, "In a frame").SpaceBefore = 0;
        if (photo != null) section.AddImage(photo, 100, "The wall");
        return doc;
    }

    [Fact]
    public static void ADrawingIsCutOffAtTheCornersAndIsInTheFileOnce()
    {
        var doc = MadeOfDrawings(Drawing());
        byte[] file = TestOutput.Record(Saved(doc));
        Equal(0, doc.Warnings.Count, "warnings");
        Equal("Form", Assert.Single(Stored(PdfDocument.Open(file))).Dictionary.GetName("Subtype"));
        var at = IndependentReader.Render(file, 1, 288);
        (byte, byte, byte) Pixel(double x, double y) => at.Pixel((int)(x * 4), (int)(y * 4));
        foreach (double off in new[] { 1.0, 5, 10 })
        {
            Equal(((byte)255, (byte)255, (byte)255), Pixel(20 + off, 60 + off), $"the upper corner of the box, {off} points in;");
            Equal(((byte)255, (byte)255, (byte)255), Pixel(170 - off, 60 + off), $"the corner at the right, {off} points in;");
        }
        Equal(((byte)0, (byte)0, (byte)200), Pixel(36, 76), "inside the curve;");
        Equal(((byte)250, (byte)230, (byte)0), Pixel(95, 135), "the circle in the middle;");
        // Nothing of the header is cut off.
        Equal(((byte)0, (byte)0, (byte)200), Pixel(21, 11), "the drawing in the header;");
        // The corners move nothing.
        Equal(MadeOfDrawings(Drawing(), radius: 0).GetLayout().ToString(), doc.GetLayout().ToString());
    }

    [Fact]
    public static void APhotoInADrawingStaysAsItIsAndOneBesideItIsMadeSmaller()
    {
        var photo = PdfImage.FromBytes(Photo.Value);
        var pdf = PdfDocument.Open(TestOutput.Record(Saved(MadeOfDrawings(Drawing(inside: true), photo: photo))));
        var stored = Stored(pdf);
        Equal(100.0, stored.Single(picture => picture.Dictionary.GetName("Subtype") == "Image").Dictionary.GetNumber("Width")!.Value, "pixels across of the photo beside it");
        var inside = (PdfStream)Assert.Single(stored.Single(picture => picture.Dictionary.GetName("Subtype") == "Form").Dictionary.GetDict("Resources")!.GetDict("XObject")!.Entries.Values).Resolve();
        True(inside.RawData.Span.SequenceEqual(Photo.Value), "the photo in it, byte for byte");
    }

    [Fact]
    public static void ADrawingWithPartsLeftOutAndADamagedPhotoHaveAWarningEach()
    {
        var doc = MadeOfDrawings(Drawing(broken: true), photo: PdfImage.FromBytes(Photo.Value[..(Photo.Value.Length / 2)]));
        _ = doc.ToArray();
        Equal(2, doc.Warnings.Count, "warnings");
        True(doc.Warnings.All(warning => warning.Kind == LayoutWarningKind.ImageIncomplete && warning.PageNumber == 1), string.Join("\n", doc.Warnings));
        Equal("In a box / The wall", string.Join(" / ", doc.Warnings.Select(warning => ((ImageBlock)warning.Source!).AltText).Order().Select(text => text == "In the header" ? "In a box" : text)));
        // The document that was laid out does not say of the drawing again what the layout said.
        var pdf = doc.Render();
        _ = pdf.ToArray();
        Equal(PdfWarningKind.ImageIncomplete, Assert.Single(pdf.Warnings).Kind);
    }

    [Theory]
    [InlineData(PdfALevel.A2u)]
    [InlineData(PdfALevel.A3u)]
    public static void DrawingsWithAllOfItAreRightForPdfAAndPdfUAAndRtfAndThreads(PdfALevel level)
    {
        var drawing = Drawing(inside: true);
        var doc = MadeOfDrawings(drawing, photo: PdfImage.FromBytes(Photo.Value));
        (doc.PdfA, doc.PdfUA) = (level, PdfUALevel.UA1);
        var described = new List<string>();
        Figures(PdfDocument.Open(TestOutput.Record(doc.ToArray())).Trailer.GetDict("Root")!.GetDict("StructTreeRoot")!.Get("K"));
        Equal("In a box / In a frame / In a text / The wall", string.Join(" / ", described.Order(StringComparer.Ordinal)), "pictures in the tags, without that of the header");
        string rtf = MadeOfDrawings(drawing, language: "de-DE").ToRtf();
        foreach (string text in new[] { "In the header", "In a box", "In a text" }) Assert.Contains(text, rtf);
        Assert.DoesNotContain("\\pict", rtf);
        byte[] expected = Saved(MadeOfDrawings(drawing));
        var shared = MadeOfDrawings(drawing);
        Parallel.For(0, 8, new ParallelOptions { MaxDegreeOfParallelism = 2 }, i => True(expected.AsSpan().SequenceEqual(Saved(shared)), $"file {i}"));

        void Figures(PdfObject? tag)
        {
            if (tag?.Resolve() is PdfArray several) foreach (var one in several.Items) Figures(one);
            else if (tag?.Resolve() is PdfDictionary element)
            {
                if (element.GetName("S") == "Figure") described.Add(((PdfString)element.Get("Alt")!.Resolve()).ToText());
                Figures(element.Get("K"));
            }
        }
    }
}
