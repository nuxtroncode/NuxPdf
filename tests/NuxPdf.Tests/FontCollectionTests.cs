using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// A font collection: an application registers its font files once, and asks for a family by its name.
/// </summary>
/// <remarks>
/// The font files are the built-in ones under other names (<see cref="TestFonts"/>), written to a folder of
/// the test's own, and the fonts in tests/assets. A face is told from another by its PostScript name, which
/// <see cref="PdfFontFace.Name"/> gives, and by the widths of its characters.
/// </remarks>
public static class FontCollectionTests
{
    private static readonly string[] BuiltInNames = ["Arimo", "Courier", "Cousine", "Helvetica", "Times", "Tinos"];
    private static readonly string[] QuillSansFaces = ["QuillSans-Regular", "QuillSans-Bold", "QuillSans-Italic", "QuillSans-BoldItalic"];

    /// <summary>The family names of a collection with these fonts of its own: the built-in ones and these, in order.</summary>
    private static string[] WithBuiltIn(params string[] own) => BuiltInNames.Concat(own).Order(StringComparer.OrdinalIgnoreCase).ToArray();

    /// <summary>The PostScript names of the regular, bold, italic and bold italic faces of a family.</summary>
    private static string[] Faces(PdfFontFamily family) => [family.Regular.Name, family.Bold.Name, family.Italic.Name, family.BoldItalic.Name];

    private static double Width(PdfFontFace face) => new PdfFont(face, 100).MeasureWidth("AVATAR Wave To Yo, 0123 ЖΩ");

    /// <summary>The fonts a saved file names on its pages, without the letters that mark a subset.</summary>
    private static List<string> FontsOf(byte[] pdf)
    {
        var names = new List<string>();
        foreach (var page in PdfDocument.Open(pdf).Pages)
            if (page.Dictionary.GetDict("Resources")?.GetDict("Font") is { } fonts)
                foreach (var entry in fonts.Entries.Values)
                    if (entry.Resolve() is PdfDictionary font && font.GetName("BaseFont") is { } name && !names.Contains(name[(name.IndexOf('+') + 1)..]))
                        names.Add(name[(name.IndexOf('+') + 1)..]);
        names.Sort(StringComparer.Ordinal);
        return names;
    }

    /// <summary>One line in each of the four styles, set in the family.</summary>
    private static Document FourStyles(PdfFontFamily family)
    {
        var doc = new Document { Font = family, Tagged = false };
        doc.AddSection().AddParagraph().AddText("Regular text, ").AddBold("bold text, ").AddItalic("italic text, ")
            .AddText("bold italic text.", new TextStyle { Bold = true, Italic = true });
        return doc;
    }

    private static string Content(Document doc) => ContentOf(RoundTrip(doc.Render()).Pages[0]);
    /// <summary>What the page content holds when a style is imitated: a thickened outline, a slanted text matrix.</summary>
    private const string ImitatedBold = "2 Tr", ImitatedItalic = "0.2126";

    private static PdfFontCollection Collection(params byte[][] fonts)
    {
        var collection = new PdfFontCollection();
        foreach (byte[] font in fonts) collection.AddBytes(font);
        return collection;
    }

    private static T Thrown<T>(Action action) where T : Exception
    {
        var thrown = Record.Exception(action);
        Assert.True(thrown is T, $"Expected {typeof(T).Name}, but {(thrown is null ? "nothing was thrown" : thrown.GetType().Name + " was: " + thrown.Message)}");
        return (T)thrown!;
    }

    // ---- registering ------------------------------------------------------------------------

    [Fact]
    public static void AFileAFolderBytesAndAStreamGiveTheSameFamily()
    {
        using var folder = new TestFonts.Folder();
        var files = TestFonts.QuillSans();
        folder.Write(files);

        var fromFolder = new PdfFontCollection().AddFolder(folder.Path);
        var fromFiles = new PdfFontCollection();
        // The order of registration makes no difference: the styles are read from the fonts.
        foreach (string name in files.Keys.Reverse()) fromFiles.AddFile(folder.PathOf(name));
        var fromBytes = new PdfFontCollection();
        foreach (byte[] bytes in files.Values)
        {
            byte[] mine = (byte[])bytes.Clone();
            fromBytes.AddBytes(mine);
            Array.Clear(mine);   // the collection has a copy
        }
        var fromStreams = new PdfFontCollection();
        foreach (byte[] bytes in files.Values)
        {
            // The font starts where the stream stands, and the stream is left open.
            using var stream = new MemoryStream([1, 2, 3, .. bytes]) { Position = 3 };
            fromStreams.AddStream(stream);
            True(stream.CanRead && stream.Position == stream.Length, "the stream was read to its end and not closed");
        }

        // What each face must measure: the built-in face its file was made from.
        double[] widths = [Width(PdfFontFamily.Arimo.Regular), Width(PdfFontFamily.Arimo.Bold), Width(PdfFontFamily.Arimo.Italic), Width(PdfFontFamily.Arimo.BoldItalic)];
        Equal(4, widths.Distinct().Count(), "sanity: the four faces measure differently, so measuring tells them apart");
        foreach (var (how, fonts) in new[] { ("a folder", fromFolder), ("files", fromFiles), ("bytes", fromBytes), ("streams", fromStreams) })
        {
            var family = fonts.GetFamily("Quill Sans");
            Assert.Equal(QuillSansFaces, Faces(family));
            Equal("Quill Sans", family.Name, "the name of the family registered from " + how);
            Assert.Equal(widths, new[] { Width(family.Regular), Width(family.Bold), Width(family.Italic), Width(family.BoldItalic) });
            Assert.Equal(WithBuiltIn("Quill Sans"), fonts.FamilyNames);
            Equal(0, fonts.SkippedFiles.Count, "files left out when registering from " + how);
        }
    }

    [Fact]
    public static void ADocumentUsesARegisteredFamilyByNameInAllFourStyles()
    {
        using var folder = new TestFonts.Folder();
        folder.Write(TestFonts.QuillSans());
        var fonts = new PdfFontCollection().AddFolder(folder.Path);

        var doc = FourStyles(fonts.GetFamily("Quill Sans"));
        byte[] pdf = doc.Render().ToArray();
        Equal(4, FontPrograms(pdf).Count, "embedded font programs");
        Assert.Equal(QuillSansFaces.Order(StringComparer.Ordinal), FontsOf(pdf));
        string content = ContentOf(PdfDocument.Open(pdf).Pages[0]);
        True(!content.Contains(ImitatedBold) && !content.Contains(ImitatedItalic), "every style has a file of its own, so nothing is imitated");

        // The same document from the four files wired up by hand is the same page.
        var byHand = PdfFontFamily.FromFiles(folder.PathOf("QuillSans-Regular.ttf"), folder.PathOf("QuillSans-Bold.ttf"), folder.PathOf("QuillSans-Italic.ttf"), folder.PathOf("QuillSans-BoldItalic.ttf"));
        Equal(Content(FourStyles(byHand)), content, "the page content");
    }

    [Fact]
    public static void AnIndependentReaderFindsTextSetInARegisteredFamily()
    {
        using var folder = new TestFonts.Folder();
        folder.Write(TestFonts.QuillSans());
        var fonts = new PdfFontCollection().AddFolder(folder.Path);
        byte[] pdf = FourStyles(fonts.GetFamily("quill sans")).Render().ToArray();
        Assert.Contains("Regular text, bold text, italic text, bold italic text.", IndependentReader.TextOf(pdf));
    }

    [Fact]
    public static void EveryFontOfACollectionFileIsRegistered()
    {
        // The file holds two fonts: DejaVu Sans, and its bold face.
        var fonts = new PdfFontCollection().AddFile(Asset("DejaVuSubset.ttc"));
        var family = fonts.GetFamily("DejaVu Sans");
        Assert.Equal(["DejaVuSans", "DejaVuSans-Bold", "DejaVuSans", "DejaVuSans-Bold"], Faces(family));
        Near(Width(PdfFontFace.FromFile(Asset("DejaVuSubset.ttc"), 0)), Width(family.Regular), "the first font of the file");
        Near(Width(PdfFontFace.FromFile(Asset("DejaVuSubset.ttc"), 1)), Width(family.Bold), "the second font of the file");
        True(Width(family.Bold) > Width(family.Regular) + 1, "sanity: the two fonts of the file measure differently");

        var doc = new Document { Font = family, Tagged = false };
        doc.AddSection().AddParagraph().AddText("Regular and ").AddBold("bold");
        byte[] pdf = doc.Render().ToArray();
        Assert.Equal(["DejaVuSans", "DejaVuSans-Bold"], FontsOf(pdf));
        Equal(2, FontPrograms(pdf).Count, "one font program for each font of the file");

        // From bytes and from a folder, the file gives the same two.
        Assert.Equal(Faces(family), Faces(Collection(File.ReadAllBytes(Asset("DejaVuSubset.ttc"))).GetFamily("DejaVu Sans")));
        using var folder = new TestFonts.Folder();
        File.Copy(Asset("DejaVuSubset.ttc"), folder.PathOf("Both.TTC"));
        Assert.Equal(Faces(family), Faces(new PdfFontCollection().AddFolder(folder.Path).GetFamily("DejaVu Sans")));
    }

    [Fact]
    public static void SubFoldersAreLeftOutUnlessTheyAreAskedFor()
    {
        using var folder = new TestFonts.Folder();
        folder.Write(TestFonts.QuillSans());
        folder.Write(TestFonts.QuillSerif(), Path.Combine("more", "serif"));
        // Not fonts by their names, so not looked at, whatever is in them.
        File.WriteAllText(folder.PathOf("readme.txt"), "The fonts of this application.");
        File.WriteAllText(folder.PathOf("QuillSans-Regular.ttf.bak"), "not a font");

        var top = new PdfFontCollection().AddFolder(folder.Path);
        Assert.Equal(WithBuiltIn("Quill Sans"), top.FamilyNames);
        var all = new PdfFontCollection().AddFolder(folder.Path, includeSubfolders: true);
        Assert.Equal(WithBuiltIn("Quill Sans", "Quill Serif"), all.FamilyNames);
        Equal("QuillSerif-Black", all.GetFace("Quill Serif Black").Name);
        Equal(0, top.SkippedFiles.Count + all.SkippedFiles.Count, "files left out");
    }

    [Fact]
    public static void RegisteringTheSameFontAgainChangesNothing()
    {
        using var folder = new TestFonts.Folder();
        var files = TestFonts.QuillSans();
        folder.Write(files);
        string copy = folder.Write(files, "copy");

        var fonts = new PdfFontCollection().AddFolder(folder.Path);
        var family = fonts.GetFamily("Quill Sans");
        var regular = family.Regular;

        // The same files, the same files under another spelling of their path, copies of them, and their bytes.
        fonts.AddFolder(folder.Path).AddFolder(Path.Combine(folder.Path, "copy", ".."));
        foreach (string name in files.Keys) fonts.AddFile(folder.PathOf(name)).AddFile(Path.Combine(copy, name)).AddBytes(files[name]);
        fonts.AddFolder(copy);

        Assert.Equal(WithBuiltIn("Quill Sans"), fonts.FamilyNames);
        var again = fonts.GetFamily("Quill Sans");
        Assert.Equal(QuillSansFaces, Faces(again));
        True(ReferenceEquals(family, again), "nothing new was registered, so the family is the one that was made before");
        True(ReferenceEquals(regular, again.Regular), "the face is the one that was loaded before");
        Equal(0, fonts.SkippedFiles.Count, "a font that is there already is not a file that could not be used");

        // The first one stays: the copies were never opened to load a font, so they can be gone.
        Directory.Delete(copy, recursive: true);
        Equal(4, FontPrograms(FourStyles(again).Render().ToArray()).Count, "the four faces load from the files that were registered first");
    }

    // ---- names ------------------------------------------------------------------------------

    [Fact]
    public static void ANameIsMatchedWhateverItsCaseAndTheSpacesAroundIt()
    {
        var fonts = Collection(TestFonts.QuillSans().Values.ToArray());
        var family = fonts.GetFamily("Quill Sans");
        foreach (string spelling in new[] { "quill sans", "QUILL SANS", "qUILL sANS", "  Quill Sans", "Quill Sans \t", "\r\n quill SANS \n" })
        {
            True(ReferenceEquals(family, fonts.GetFamily(spelling)), $"\"{spelling}\" is the family \"Quill Sans\"");
            True(fonts.TryGetFamily(spelling, out var found) && ReferenceEquals(family, found), $"TryGetFamily finds \"{spelling}\"");
            True(ReferenceEquals(family.Bold, fonts.GetFace(spelling, bold: true)), $"GetFace finds \"{spelling}\"");
        }
        True(ReferenceEquals(PdfFontFamily.Tinos, fonts.GetFamily(" tinos ")), "a built-in name is matched the same way");
        // A name is not matched when it differs inside: that is another name, and the error says which one is close.
        Equal("Quill Sans", Thrown<PdfFontNotFoundException>(() => fonts.GetFamily("Quill  Sans")).ClosestName);
        Equal("Quill Sans", Thrown<PdfFontNotFoundException>(() => fonts.GetFamily("QuillSans")).ClosestName);
    }

    [Fact]
    public static void AFontIsUnderItsTypographicFamilyNameAndItsOrdinaryOneToo()
    {
        // Latin Modern Roman 10 says "Latin Modern Roman" for its typographic family (name 16) and "LM Roman 10"
        // for its ordinary one (name 1), which is what a program that knows only ordinary names shows.
        var fonts = new PdfFontCollection().AddFile(Asset("lmroman10-regular.otf"));
        var family = fonts.GetFamily("Latin Modern Roman");
        Equal("LMRoman10-Regular", family.Regular.Name);
        Equal("Latin Modern Roman", family.Name);
        Assert.Equal(WithBuiltIn("Latin Modern Roman"), fonts.FamilyNames);

        var ordinary = fonts.GetFamily("LM Roman 10");
        True(ReferenceEquals(family.Regular, ordinary.Regular), "the ordinary family name gives the same face");
        Equal("LM Roman 10", ordinary.Name);
        // The names of the one face: its full name as Windows and as the Macintosh have it, and family with style.
        foreach (string name in new[] { "LMRoman10-Regular", "Latin Modern Roman 10 Regular", "latin modern roman 10 regular" })
            True(ReferenceEquals(family.Regular, fonts.GetFace(name)), $"\"{name}\" is a name of the face");

        // A font without typographic names is under its ordinary family name.
        Equal("DejaVuSans", new PdfFontCollection().AddFile(Asset("DejaVuSans.ttf")).GetFamily("DejaVu Sans").Regular.Name);
        byte[] pdf = FourStyles(family).Render().ToArray();
        Assert.Equal(["LMRoman10-Regular"], FontsOf(pdf));
    }

    [Fact]
    public static void AStyleTheFamilyHasNoFileForIsImitated()
    {
        // Regular and bold are registered; there is no italic file.
        var fonts = new PdfFontCollection().AddFile(Asset("DejaVuSans-Bold.ttf")).AddFile(Asset("DejaVuSans.ttf"));
        var family = fonts.GetFamily("DejaVu Sans");
        Assert.Equal(["DejaVuSans", "DejaVuSans-Bold", "DejaVuSans", "DejaVuSans-Bold"], Faces(family));

        string content = Content(FourStyles(family));
        True(content.Contains(ImitatedItalic) && !content.Contains(ImitatedBold), "italic is the regular face slanted; bold is the bold file");
        // That is what a family put together by hand from the same two files does.
        Equal(Content(FourStyles(PdfFontFamily.FromFiles(Asset("DejaVuSans.ttf"), bold: Asset("DejaVuSans-Bold.ttf")))), content, "the page content");

        // Drawing: GetFont imitates what is missing, GetFace gives the closest face as it is.
        var italic = fonts.GetFont("DejaVu Sans", 12, italic: true);
        True(ReferenceEquals(family.Regular, italic.Face) && italic.SyntheticItalic && !italic.SyntheticBold, "italic is drawn with the regular face, slanted");
        var bold = fonts.GetFont("dejavu sans", 14, bold: true);
        True(ReferenceEquals(family.Bold, bold.Face) && !bold.SyntheticItalic && !bold.SyntheticBold && bold.Size == 14, "bold is drawn with the bold face at the size asked for");
        var both = fonts.GetFont("DejaVu Sans", 12, bold: true, italic: true);
        True(ReferenceEquals(family.Bold, both.Face) && both.SyntheticItalic && !both.SyntheticBold, "bold italic is drawn with the bold face, slanted");
        var plain = fonts.GetFont("DejaVu Sans", 12);
        True(ReferenceEquals(family.Regular, plain.Face) && !plain.SyntheticItalic && !plain.SyntheticBold, "regular is drawn as it is");
        True(ReferenceEquals(family.Regular, fonts.GetFace("DejaVu Sans", italic: true)), "GetFace gives the regular face for italic");
        True(ReferenceEquals(family.Bold, fonts.GetFace("DejaVu Sans", bold: true, italic: true)), "GetFace gives the bold face for bold italic");

        var page = new PdfDocument();
        page.AddPage().Graphics.DrawString("Slanted", italic, PdfColor.Black, 50, 50);
        True(ContentOf(RoundTrip(page).Pages[0]).Contains(ImitatedItalic), "text drawn with the font from GetFont is slanted");

        // With the regular file alone, bold is imitated too.
        string regularOnly = Content(FourStyles(new PdfFontCollection().AddFile(Asset("DejaVuSans.ttf")).GetFamily("DejaVu Sans")));
        True(regularOnly.Contains(ImitatedItalic) && regularOnly.Contains(ImitatedBold), "a family of one file imitates bold and italic");
    }

    [Fact]
    public static void AFamilyWithMoreThanFourFacesHasItsFourAndTheOthersUnderTheirOwnNames()
    {
        using var folder = new TestFonts.Folder();
        folder.Write(TestFonts.QuillSerif());
        var fonts = new PdfFontCollection().AddFolder(folder.Path);

        // Fourteen faces, one family. Regular is the weight 400, bold the 700, of normal width.
        Assert.Equal(WithBuiltIn("Quill Serif"), fonts.FamilyNames);
        var family = fonts.GetFamily("Quill Serif");
        Assert.Equal(["QuillSerif-Regular", "QuillSerif-Bold", "QuillSerif-Italic", "QuillSerif-BoldItalic"], Faces(family));
        string content = Content(FourStyles(family));
        True(!content.Contains(ImitatedBold) && !content.Contains(ImitatedItalic), "the family has a face for each of the four styles");

        // A lighter face is the regular face of a family of its own, with its own italic. It has no bold of its own.
        var light = fonts.GetFamily("Quill Serif Light");
        Assert.Equal(["QuillSerif-Light", "QuillSerif-Light", "QuillSerif-LightItalic", "QuillSerif-LightItalic"], Faces(light));
        Equal("Quill Serif Light", light.Name);
        True(fonts.GetFont("Quill Serif Light", 10, bold: true).SyntheticBold, "bold of the light face is imitated");
        True(!fonts.GetFont("Quill Serif Light", 10, italic: true).SyntheticItalic, "italic of the light face is the light italic file");

        // A face that is bold enough is its own bold face: it is not thickened further.
        var black = fonts.GetFamily("Quill Serif Black");
        Assert.Equal(["QuillSerif-Black", "QuillSerif-Black", "QuillSerif-BlackItalic", "QuillSerif-BlackItalic"], Faces(black));
        var blackBold = fonts.GetFont("Quill Serif Black", 10, bold: true, italic: true);
        True(!blackBold.SyntheticBold && !blackBold.SyntheticItalic && blackBold.Face.Name == "QuillSerif-BlackItalic", "black italic is drawn as it is");

        // The condensed faces are left out of the family, and are a family of their own.
        Assert.Equal(["QuillSerif-Condensed", "QuillSerif-CondensedBold", "QuillSerif-Condensed", "QuillSerif-CondensedBold"], Faces(fonts.GetFamily("Quill Serif Condensed")));

        // Every face by a name of its own: its full name, family with style, its PostScript name.
        Equal("QuillSerif-Medium", fonts.GetFace("Quill Serif Medium").Name);
        Equal("QuillSerif-SemiBold", fonts.GetFace("quillserif-semibold").Name);
        Equal("QuillSerif-Thin", fonts.GetFace("Quill Serif Thin").Name);
        Equal("QuillSerif-ExtraBold", fonts.GetFace("Quill Serif ExtraBold").Name);
        Equal("QuillSerif-CondensedBold", fonts.GetFace("Quill Serif Condensed Bold").Name);
        var lightItalic = fonts.GetFamily("Quill Serif Light Italic");
        Assert.Equal(Enumerable.Repeat("QuillSerif-LightItalic", 4), Faces(lightItalic));
        True(!fonts.GetFont("Quill Serif Light Italic", 10, italic: true).SyntheticItalic, "an italic face is not slanted again");
        True(ReferenceEquals(light.Italic, lightItalic.Regular), "the face is the same object under each of its names");

        // Any other combination is put together from faces.
        var mixed = new PdfFontFamily(fonts.GetFace("Quill Serif Light"), bold: fonts.GetFace("Quill Serif SemiBold"));
        Assert.Equal(["QuillSerif-Light", "QuillSerif-SemiBold"], FontsOf(FourStyles(mixed).Render().ToArray()));
    }

    /// <summary>
    /// Text in an area has the imitated style on each line, as <see cref="PdfGraphics.DrawString"/> gives it (NUXPDF-217). That changes
    /// nothing else: without the outline and the slant the page is that of the plain font, with the same lines at the same places.
    /// </summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public static void TextInAnAreaImitatesAMissingStyleOnEachLine(bool bold, bool italic)
    {
        var fonts = new PdfFontCollection().AddFile(Asset("DejaVuSans.ttf"));
        const string text = "Heavy words that go on to a second\u00ADary line, a third one and\ta last\none. Averylongwordthatiscutinsideofit";
        foreach (var alignment in Enum.GetValues<TextAlignment>())
            foreach (var vertical in Enum.GetValues<VerticalAlignment>())
            {
                (string Content, double Height) Drawn(PdfFont font)
                {
                    var pdf = new PdfDocument();
                    double height = pdf.AddPage().Graphics.DrawText(text, font, PdfColor.Black, new PdfRect(50, 50, 120, 300), alignment, vertical);
                    return (ContentOf(RoundTrip(pdf).Pages[0]), height);
                }
                var plain = Drawn(new PdfFont(fonts.GetFace("DejaVu Sans"), 14));
                var styled = Drawn(fonts.GetFont("DejaVu Sans", 14, bold, italic));
                int runs = Count(plain.Content, "BT ");
                True(runs >= 6, $"{alignment}: {runs} runs");
                Equal(bold ? runs : 0, Count(styled.Content, ImitatedBold), $"{alignment}, {vertical}: runs that are outlined;");
                Equal(italic ? runs : 0, Count(styled.Content, ImitatedItalic), $"{alignment}, {vertical}: runs that are slanted;");
                Equal(plain.Height, styled.Height, $"{alignment}, {vertical}: the height;");
                string without = styled.Content.Replace("0 0 0 RG 0.42 w 2 Tr ", "").Replace(" 0 Tr ET", " ET").Replace(ImitatedItalic, "0");
                Equal(plain.Content, without, $"{alignment}, {vertical}: the rest;");
            }

        static int Count(string content, string what) => content.Split(what).Length - 1;
    }

    [Fact]
    public static void RegularAndBoldAreChosenByWeight()
    {
        byte[] upright = TestFonts.BuiltIn("Cousine-Regular"), slanted = TestFonts.BuiltIn("Cousine-Italic");
        // A face of the family "Reed" that is not one of its four: it has an ordinary family of its own.
        byte[] Face(string style, int weight, bool italic = false, bool? markedBold = null) =>
            TestFonts.Renamed(italic ? slanted : upright, "Reed " + style, italic ? "Italic" : "Regular", weight, italic, typographicFamily: "Reed", typographicStyle: style, markedBold: markedBold);
        // One of the family's own four.
        byte[] OfTheFour(string style, int weight, bool italic = false) => TestFonts.Renamed(italic ? slanted : upright, "Reed", style, weight, italic);
        string[] Chosen(params byte[][] faces) => Faces(Collection(faces).GetFamily("Reed"));
        PdfFontCollection reed;

        // No face of weight 400: of the two that are equally near, the heavier one is regular. Neither is bold.
        Assert.Equal(["Reed-Medium", "Reed-Medium", "Reed-Medium", "Reed-Medium"], Chosen(Face("Light", 300), Face("Medium", 500)));
        True(Collection(Face("Light", 300), Face("Medium", 500)).GetFont("Reed", 10, bold: true).SyntheticBold, "a medium face is not a bold face, so bold is imitated");
        // Bold has to be heavier than regular, and semi-bold at least.
        Assert.Equal(["Reed-SemiBold", "Reed-ExtraBold", "Reed-SemiBold", "Reed-ExtraBold"], Chosen(Face("SemiBold", 600), Face("ExtraBold", 800)));
        // Of two that are equally near to 700, the heavier one.
        Assert.Equal(["Reed-Book", "Reed-ExtraBold", "Reed-Book", "Reed-ExtraBold"], Chosen(Face("ExtraBold", 800), Face("Book", 400), Face("SemiBold", 600)));
        Assert.Equal(["Reed-Book", "Reed-Heavy", "Reed-Book", "Reed-Heavy"], Chosen(Face("Thin", 100), Face("Heavy", 900), Face("Book", 400), Face("Medium", 500)));

        // A bold file alone: it is regular and bold at once, and is not thickened.
        reed = Collection(OfTheFour("Bold", 700));
        Assert.Equal(["Reed-Bold", "Reed-Bold", "Reed-Bold", "Reed-Bold"], Faces(reed.GetFamily("Reed")));
        True(!reed.GetFont("Reed", 10, bold: true).SyntheticBold && reed.GetFont("Reed", 10, italic: true).SyntheticItalic, "bold is the file itself; italic is imitated");
        // An italic file alone: it is not slanted again.
        reed = Collection(OfTheFour("Italic", 400, italic: true));
        Assert.Equal(["Reed-Italic", "Reed-Italic", "Reed-Italic", "Reed-Italic"], Faces(reed.GetFamily("Reed")));
        True(!reed.GetFont("Reed", 10, italic: true).SyntheticItalic && reed.GetFont("Reed", 10, bold: true).SyntheticBold, "italic is the file itself; bold is imitated");

        // Italic goes with regular, bold italic with bold.
        Assert.Equal(["Reed-Regular", "Reed-Bold", "Reed-Italic", "Reed-BoldItalic"], Chosen(
            Face("Light Italic", 300, italic: true), OfTheFour("Bold Italic", 700, italic: true), Face("Black Italic", 900, italic: true),
            OfTheFour("Italic", 400, italic: true), OfTheFour("Regular", 400), OfTheFour("Bold", 700), Face("Black", 900)));
        // A bold italic file without an italic one is used for bold italic; italic alone is the regular face, slanted.
        reed = Collection(OfTheFour("Regular", 400), OfTheFour("Bold", 700), OfTheFour("Bold Italic", 700, italic: true));
        var boldItalic = reed.GetFont("Reed", 10, bold: true, italic: true);
        True(boldItalic.Face.Name == "Reed-BoldItalic" && !boldItalic.SyntheticBold && !boldItalic.SyntheticItalic, "bold italic is the bold italic file");
        var italicAlone = reed.GetFont("Reed", 10, italic: true);
        True(italicAlone.Face.Name == "Reed-Regular" && italicAlone.SyntheticItalic && !italicAlone.SyntheticBold, "a bold italic file is not the italic face: italic is the regular face, slanted");

        // The font's own flag counts: a face marked bold is bold, whatever weight it gives.
        Assert.Equal(["Reed-Plain", "Reed-Strong", "Reed-Plain", "Reed-Strong"], Chosen(Face("Strong", 400, markedBold: true), Face("Plain", 400)));
        // Two faces of one weight: the one of the family's own four comes first, then the one registered first.
        Assert.Equal(["Reed-Regular", "Reed-Regular", "Reed-Regular", "Reed-Regular"], Chosen(Face("Text", 400), OfTheFour("Regular", 400)));
        Assert.Equal(["Reed-Text", "Reed-Text", "Reed-Text", "Reed-Text"], Chosen(Face("Text", 400), Face("Display", 400)));
    }

    [Fact]
    public static void AFamilyIsReadFromTheFontsFlagsWhenItHasNoStyleTable()
    {
        // A font without an OS/2 table still says in its header whether it is bold or italic. Such a font is made
        // here by renaming the table, so the reader does not find it.
        static byte[] WithoutStyleTable(byte[] font)
        {
            int count = (font[4] << 8) | font[5];
            for (int i = 0; i < count; i++)
                if (font[12 + 16 * i] == 'O' && font[13 + 16 * i] == 'S') font[12 + 16 * i] = (byte)'X';
            return font;
        }
        var fonts = Collection(
            WithoutStyleTable(TestFonts.Renamed(TestFonts.BuiltIn("Cousine-Bold"), "Old", "Bold", 700)),
            WithoutStyleTable(TestFonts.Renamed(TestFonts.BuiltIn("Cousine-Italic"), "Old", "Italic", italic: true)),
            WithoutStyleTable(TestFonts.Renamed(TestFonts.BuiltIn("Cousine-Regular"), "Old", "Regular")));
        Assert.Equal(["Old-Regular", "Old-Bold", "Old-Italic", "Old-Bold"], Faces(fonts.GetFamily("Old")));
    }

    // ---- the built-in fonts -----------------------------------------------------------------

    [Fact]
    public static void TheFontsThatComeWithNuxPdfAreInEveryCollection()
    {
        var fonts = new PdfFontCollection();
        Assert.Equal(BuiltInNames, fonts.FamilyNames);
        var builtIn = new (string Name, PdfFontFamily Family)[]
        {
            ("Arimo", PdfFontFamily.Arimo), ("Tinos", PdfFontFamily.Tinos), ("Cousine", PdfFontFamily.Cousine),
            ("Helvetica", PdfFontFamily.Helvetica), ("Times", PdfFontFamily.Times), ("Courier", PdfFontFamily.Courier),
        };
        foreach (var (name, family) in builtIn)
        {
            True(ReferenceEquals(family, fonts.GetFamily(name)), name + " is the family every document gets");
            True(ReferenceEquals(family, fonts.GetFamily(name.ToUpperInvariant() + " ")), name + " is found whatever its case");
            True(fonts.TryGetFamily(name, out var found) && ReferenceEquals(family, found), "TryGetFamily finds " + name);
            True(ReferenceEquals(family.BoldItalic, fonts.GetFace(name, bold: true, italic: true)), "GetFace gives the bold italic face of " + name);
            var font = fonts.GetFont(name, 9, bold: true);
            True(ReferenceEquals(family.Bold, font.Face) && !font.SyntheticBold && font.Size == 9, "GetFont gives the bold face of " + name);
        }
        // A name from a settings file works for a built-in font and for one of the application's own alike.
        fonts.AddFile(Asset("DejaVuSans.ttf"));
        foreach (string fromSettings in new[] { "Tinos", "DejaVu Sans", "Courier" })
        {
            var doc = new Document { Font = fonts.GetFamily(fromSettings) };
            doc.AddSection().AddParagraph("Text in " + fromSettings);
            Equal(1, doc.Render().Pages.Count, "a document set in " + fromSettings);
        }
    }

    [Fact]
    public static void ARegisteredFontTakesTheNameOfABuiltInOne()
    {
        // The application's own Arimo: one file, the regular face.
        byte[] regular = TestFonts.BuiltIn("Arimo-Regular");
        var fonts = Collection(regular);
        var arimo = fonts.GetFamily("Arimo");
        True(!ReferenceEquals(PdfFontFamily.Arimo, arimo) && !ReferenceEquals(PdfFontFamily.Arimo.Regular, arimo.Regular), "the registered font is used, not the built-in one");
        Equal("Arimo-Regular", arimo.Regular.Name);
        // The family is what was registered, not a mix: there is no bold file, so bold is imitated.
        True(fonts.GetFont("Arimo", 10, bold: true).SyntheticBold, "bold of the registered Arimo is imitated");
        Assert.Equal(BuiltInNames, fonts.FamilyNames);

        // The other built-in fonts, other collections and the fonts every document gets are as they were.
        True(ReferenceEquals(PdfFontFamily.Tinos, fonts.GetFamily("Tinos")), "Tinos is still the built-in one");
        True(ReferenceEquals(PdfFontFamily.Arimo, new PdfFontCollection().GetFamily("Arimo")), "another collection has the built-in Arimo");
        Equal("Arimo-Bold", PdfFontFamily.Arimo.Bold.Name, "PdfFontFamily.Arimo is the built-in family");

        // A standard font's name can be taken too: a Helvetica of the application's own is embedded.
        var own = Collection(TestFonts.Renamed(TestFonts.BuiltIn("Cousine-Regular"), "Helvetica", "Regular"));
        var doc = new Document { Font = own.GetFamily("helvetica") };
        doc.AddSection().AddParagraph("Embedded");
        Equal(1, FontPrograms(doc.Render().ToArray()).Count, "the registered Helvetica is embedded; the standard one never is");

        // Before the font is registered the name means the built-in one, afterwards the registered one.
        var later = new PdfFontCollection();
        True(ReferenceEquals(PdfFontFamily.Arimo, later.GetFamily("Arimo")), "the built-in Arimo, while nothing else has the name");
        later.AddBytes(regular);
        True(!ReferenceEquals(PdfFontFamily.Arimo, later.GetFamily("Arimo")), "the registered Arimo, once it is there");
    }

    // ---- a name that is not there -----------------------------------------------------------

    [Fact]
    public static void AnUnknownNameSaysWhatWasAskedForWhatIsRegisteredAndWhatIsClosest()
    {
        var fonts = Collection(TestFonts.QuillSans().Values.ToArray()).AddFile(Asset("DejaVuSans.ttf"));
        string[] registered = ["Arimo", "Courier", "Cousine", "DejaVu Sans", "Helvetica", "Quill Sans", "Times", "Tinos"];

        var thrown = Thrown<PdfFontNotFoundException>(() => fonts.GetFamily("Quil Sans"));
        Equal("Quil Sans", thrown.FamilyName);
        Equal("Quill Sans", thrown.ClosestName);
        Assert.Equal(registered, thrown.RegisteredFamilies);
        Equal(
            "The font family \"Quil Sans\" is not in this font collection. Did you mean \"Quill Sans\"?\n" +
            "Registered families: Arimo, Courier, Cousine, DejaVu Sans, Helvetica, Quill Sans, Times, Tinos.\n" +
            "Register the font's .ttf, .otf or .ttc file with AddFile, AddFolder, AddResources, AddBytes or AddStream before asking for it. " +
            "NuxPdf does not look for the fonts that are installed on the computer.",
            thrown.Message);

        // Every way of asking fails the same way; TryGetFamily says no instead.
        Equal("Quill Sans", Thrown<PdfFontNotFoundException>(() => fonts.GetFace("Quill Sand", bold: true)).ClosestName);
        Equal("Quill Sans", Thrown<PdfFontNotFoundException>(() => fonts.GetFont("quillsans", 12)).ClosestName);
        True(!fonts.TryGetFamily("Quil Sans", out var none) && none is null, "TryGetFamily gives false for a name that is not there");

        // What counts as close: a few letters, spaces and hyphens, a name of one face, the one family that starts so.
        (string Asked, string? Closest)[] cases =
        [
            ("Dejavu-Sans", "DejaVu Sans"), ("Deja Vu Sans", "DejaVu Sans"), ("DejaVu Sanz", "DejaVu Sans"),
            ("Helvetca", "Helvetica"), ("Tino", "Tinos"), ("Courrier", "Courier"), ("cousin", "Cousine"),
            ("DejaVu", "DejaVu Sans"), ("Quill", "Quill Sans"), ("Arimo Bolt", "Arimo Bold"), ("Helvetica-Obliqe", "Helvetica Oblique"),
            ("QuillSans-Bolt", "Quill Sans Bold"), ("Quill Sans Bold Italics", "Quill Sans Bold Italic"),
            ("Zapfino", null), ("Noto Serif", null), ("X", null), ("Sans", null),
        ];
        foreach (var (asked, closest) in cases)
        {
            var notFound = Thrown<PdfFontNotFoundException>(() => fonts.GetFamily(asked));
            Equal(closest, notFound.ClosestName, $"the closest name to \"{asked}\"");
            Assert.StartsWith($"The font family \"{asked}\" is not in this font collection.", notFound.Message);
            True(notFound.Message.Contains("Did you mean") == (closest is not null), $"the message for \"{asked}\" names a closest name only when there is one");
            foreach (string name in registered) Assert.Contains(name, notFound.Message);
        }

        // The fonts most computers have are asked for by habit. The built-in font with the same widths is named.
        foreach (var (installed, builtIn) in new[] { ("Arial", "Arimo"), ("times new roman", "Tinos"), (" Courier New ", "Cousine") })
        {
            var notFound = Thrown<PdfFontNotFoundException>(() => fonts.GetFamily(installed));
            Equal(builtIn, notFound.ClosestName);
            Assert.Contains($"\"{builtIn}\", which comes with NuxPdf, has the same character widths as ", notFound.Message);
            Assert.Contains("NuxPdf does not look for the fonts that are installed on the computer.", notFound.Message);
        }

        // No name at all, as an empty setting gives it.
        foreach (string empty in new[] { "", "   " })
        {
            var notFound = Thrown<PdfFontNotFoundException>(() => fonts.GetFamily(empty));
            Assert.StartsWith("The name of the font family is empty.\nRegistered families: Arimo, ", notFound.Message);
            True(notFound.ClosestName is null && !fonts.TryGetFamily(empty, out _), "an empty name is close to nothing");
        }
        Throws<ArgumentNullException>(() => fonts.GetFamily(null!));
        Throws<ArgumentNullException>(() => fonts.TryGetFamily(null!, out _));
        Throws<ArgumentNullException>(() => fonts.GetFace(null!));
        Throws<ArgumentNullException>(() => fonts.GetFont(null!, 10));
    }

    [Fact]
    public static void AnUnknownNameInALargeCollectionListsTheFirstFamiliesAndSaysHowManyMoreThereAre()
    {
        var fonts = new PdfFontCollection();
        byte[] font = TestFonts.BuiltIn("Cousine-Regular");
        for (int i = 0; i < 60; i++) fonts.AddBytes(TestFonts.Renamed(font, $"Family {i:00}", "Regular"));
        var thrown = Thrown<PdfFontNotFoundException>(() => fonts.GetFamily("Nothing like it"));
        Equal(66, thrown.RegisteredFamilies.Count, "every family is in the list of the exception");
        Assert.Contains("Family 36, and 26 more (PdfFontCollection.FamilyNames has them all).", thrown.Message);
        Assert.DoesNotContain("Family 37", thrown.Message);
        Equal("Family 07", Thrown<PdfFontNotFoundException>(() => fonts.GetFamily("Family 7")).ClosestName, "a family that the message has no room for is still found as the closest");
    }

    // ---- files that are not fonts -----------------------------------------------------------

    [Fact]
    public static void AFileThatIsNotAUsableFontThrowsNamingTheFileAndTheReason()
    {
        using var folder = new TestFonts.Folder();
        byte[] good = TestFonts.QuillSans()["QuillSans-Regular.ttf"];
        var bad = new (string File, byte[] Bytes, string Reason)[]
        {
            ("text.ttf", "This is a text file that somebody named text.ttf."u8.ToArray(), "Unrecognized font format."),
            ("empty.ttf", [], "It is empty."),
            ("short.otf", [0, 1, 0, 0, 0], "Not a font file."),
            ("web.woff2", [.. "wOF2"u8, .. new byte[60]], "It is a WOFF file, a font packed for web pages. Use the font's TrueType or OpenType file (.ttf, .otf or .ttc)."),
            ("header-only.ttf", good[..100], "The font's list of tables is cut short."),
            ("forbidden.ttf", TestFonts.Renamed(good, "Locked", "Regular", embeddingForbidden: true), "This font's license flags do not permit embedding."),
            ("no-names.ttf", WithoutTable(good, "name"), "The font does not say what its family name is, so it cannot be asked for by name."),
            ("no-glyphs.ttf", WithoutTable(good, "glyf"), "Font is missing the required 'glyf' table."),
            ("collection.ttc", [.. "ttcf"u8, 0, 1, 0, 0, 0, 0, 0, 2, 0, 0, 0, 20, 0, 0, 0, 20, .. "OTTO"u8, .. new byte[40]], "Font 1 of the 2 in the collection: Collections of CFF-flavoured OpenType fonts are not supported; use a single .otf file."),
        };
        var fonts = new PdfFontCollection();
        foreach (var (file, bytes, reason) in bad)
        {
            string path = folder.PathOf(file);
            File.WriteAllBytes(path, bytes);
            var thrown = Thrown<PdfNotSupportedException>(() => fonts.AddFile(path));
            Equal($"The file '{path}' is not a font that can be used: {reason}", thrown.Message);
            Equal($"The {bytes.Length} bytes are not a font that can be used: {reason}", Thrown<PdfNotSupportedException>(() => fonts.AddBytes(bytes)).Message);
            Equal($"The {bytes.Length} bytes are not a font that can be used: {reason}", Thrown<PdfNotSupportedException>(() => fonts.AddStream(new MemoryStream(bytes))).Message);
        }
        // A file that ends in the middle: the first table that lies beyond the end is named.
        string half = folder.PathOf("half.ttf");
        File.WriteAllBytes(half, good[..(good.Length / 2)]);
        Assert.Matches(@"^The file '.*half\.ttf' is not a font that can be used: The font's '....' table lies outside the file\.$", Thrown<PdfNotSupportedException>(() => fonts.AddFile(half)).Message);
        Assert.Equal(BuiltInNames, fonts.FamilyNames);   // nothing of them was registered
        Equal(0, fonts.SkippedFiles.Count, "a file that was refused with an exception is not listed as left out");

        // A file that is not there, a folder given as a file, and nothing at all.
        string missing = folder.PathOf("missing.ttf");
        Assert.Contains(missing, Thrown<FileNotFoundException>(() => fonts.AddFile(missing)).Message);
        Assert.Contains(missing, Thrown<FileNotFoundException>(() => fonts.AddFile(Path.Combine(missing, "inside.ttf"))).Message);
        var isFolder = Thrown<ArgumentException>(() => fonts.AddFile(folder.Path));
        True(isFolder.Message.Contains(folder.Path) && isFolder.Message.Contains("AddFolder"), "a folder given to AddFile is named, with what to call instead");
        Throws<ArgumentNullException>(() => fonts.AddFile(null!));
        Throws<ArgumentNullException>(() => fonts.AddBytes(null!));
        Throws<ArgumentNullException>(() => fonts.AddStream(null!));
        Throws<ArgumentNullException>(() => fonts.AddFolder(null!));
    }

    [Fact]
    public static void RegisteringDamagedBytesRegistersThemOrThrowsNotSupportedException()
    {
        // Registering reads the list of tables and a few small tables. Whatever is wrong in them, the caller
        // gets the one exception the doc comments name, or a font that is registered under some name. Loading
        // such a font is another matter, and not looked at here.
        var random = new Random(34);
        foreach (string asset in new[] { "DejaVuSubset.ttc", "lmroman10-regular.otf" })
        {
            byte[] original = File.ReadAllBytes(Asset(asset));
            var outcomes = new Dictionary<string, int>();
            void Try(byte[] damaged, string what)
            {
                var fonts = new PdfFontCollection();
                var thrown = Record.Exception(() => fonts.AddBytes(damaged));
                True(thrown is null or PdfNotSupportedException, $"{asset}, {what}: {thrown?.GetType().Name}: {thrown?.Message}");
                if (thrown is null) True(fonts.FamilyNames.Count >= 6, $"{asset}, {what}: the collection lists its families");
                string outcome = thrown is null ? "registered" : "refused";
                outcomes[outcome] = outcomes.GetValueOrDefault(outcome) + 1;
            }

            // Cut short at every length where the headers are, and at some lengths further on.
            for (int length = 0; length < 1200; length++) Try(original[..length], $"cut to {length} bytes");
            for (int i = 0; i < 300; i++)
            {
                int length = random.Next(1200, original.Length);
                Try(original[..length], $"cut to {length} bytes");
            }
            // Bytes changed where the structure is: the headers and the list of tables at the start, and anywhere.
            for (int i = 0; i < 6000; i++)
            {
                byte[] damaged = (byte[])original.Clone();
                int changes = random.Next(1, 5);
                var changed = new List<string>();
                for (int c = 0; c < changes; c++)
                {
                    int at = random.Next(i % 3 == 0 ? damaged.Length : 700);
                    byte value = random.Next(4) switch { 0 => 0, 1 => 0xFF, 2 => (byte)(damaged[at] ^ 0x80), _ => (byte)random.Next(256) };
                    damaged[at] = value;
                    changed.Add($"{at}={value}");
                }
                Try(damaged, "bytes changed: " + string.Join(", ", changed));
            }
            True(outcomes.GetValueOrDefault("registered") > 500 && outcomes.GetValueOrDefault("refused") > 500,
                $"sanity for {asset}: both outcomes are seen often ({string.Join(", ", outcomes.Select(o => $"{o.Key} {o.Value}"))})");
        }
    }

    /// <summary>The font with one of its tables made unfindable: its tag in the list of tables is overwritten.</summary>
    private static byte[] WithoutTable(byte[] font, string tag)
    {
        font = (byte[])font.Clone();
        int count = (font[4] << 8) | font[5];
        for (int i = 0; i < count; i++)
            if (System.Text.Encoding.ASCII.GetString(font, 12 + 16 * i, 4) == tag) font[12 + 16 * i] = (byte)'~';
        return font;
    }

    [Fact]
    public static void AFolderWithABadFileRegistersTheOthersAndSaysWhatItLeftOut()
    {
        using var folder = new TestFonts.Folder();
        folder.Write(TestFonts.QuillSans());
        string text = folder.PathOf("NotAFont.ttf"), empty = folder.PathOf("Empty.otf"), web = folder.PathOf("QuillSans-Regular.woff2");
        File.WriteAllText(text, "This is a text file that somebody named NotAFont.ttf.");
        File.WriteAllBytes(empty, []);
        File.WriteAllBytes(web, [.. "wOF2"u8, .. new byte[60]]);

        var fonts = new PdfFontCollection().AddFolder(folder.Path);
        Assert.Equal(QuillSansFaces, Faces(fonts.GetFamily("Quill Sans")));
        // In the order of their paths, compared character by character.
        Assert.Equal(
            [
                PdfSkippedFontFile.Of(empty, "It is empty."),
                PdfSkippedFontFile.Of(text, "Unrecognized font format."),
                PdfSkippedFontFile.Of(web, "It is a WOFF file, a font packed for web pages. Use the font's TrueType or OpenType file (.ttf, .otf or .ttc)."),
            ],
            fonts.SkippedFiles);

        // Whoever asks for a font that is not there is told about the files that were left out.
        string message = Thrown<PdfFontNotFoundException>(() => fonts.GetFamily("Not A Font")).Message;
        Assert.Contains($"\n3 font files were left out when they were registered, among them: '{empty}' (It is empty.); '{text}' (Unrecognized font format.); '{web}' (It is a WOFF file", message);

        // Adding the folder again does not list them twice. A file that has become a font is registered and no longer listed.
        File.WriteAllBytes(text, TestFonts.Renamed(TestFonts.BuiltIn("Cousine-Regular"), "Mended", "Regular"));
        fonts.AddFolder(folder.Path);
        Assert.Equal(new[] { empty, web }, fonts.SkippedFiles.Select(skipped => skipped.Source));
        Equal("Mended-Regular", fonts.GetFace("Mended").Name);
        Assert.Contains("\n2 font files were left out when they were registered, among them: ", Thrown<PdfFontNotFoundException>(() => fonts.GetFamily("Not A Font")).Message);

        File.Delete(web);
        var one = new PdfFontCollection().AddFolder(folder.Path);
        Assert.Contains($"\nOne font file was left out when it was registered: '{empty}' (It is empty.).\n", Thrown<PdfFontNotFoundException>(() => one.GetFamily("Not A Font")).Message);

        // A folder that is not there, and a file given as a folder.
        string missing = folder.PathOf("no-such-folder");
        Equal($"The font folder '{missing}' does not exist.", Thrown<DirectoryNotFoundException>(() => fonts.AddFolder(missing)).Message);
        var isFile = Thrown<DirectoryNotFoundException>(() => fonts.AddFolder(empty));
        True(isFile.Message.Contains(empty) && isFile.Message.Contains("AddFile"), "a file given to AddFolder is named, with what to call instead");
        // A folder without fonts is not an error. Asking for a font says that none of the application's own is there.
        Assert.Equal(BuiltInNames, new PdfFontCollection().AddFolder(Directory.CreateDirectory(folder.PathOf("nothing-here")).FullName).FamilyNames);
    }

    // ---- what is read, and when -------------------------------------------------------------

    [Fact]
    public static void AFontIsLoadedWhenItIsFirstUsedAndNotBefore()
    {
        using var folder = new TestFonts.Folder();
        folder.Write(TestFonts.QuillSans());
        folder.Write(TestFonts.QuillSerif());
        var fonts = new PdfFontCollection().AddFolder(folder.Path);

        // Every file but two is taken away. Had the collection to read one of them again, it would fail.
        foreach (string file in Directory.GetFiles(folder.Path))
            if (Path.GetFileName(file) is not ("QuillSans-Regular.ttf" or "QuillSans-Bold.ttf")) File.Delete(file);

        // Asking for families loads nothing, and a document loads the faces it uses.
        var sans = fonts.GetFamily("Quill Sans");
        var serif = fonts.GetFamily("Quill Serif");
        _ = fonts.GetFamily("Quill Serif Black");
        var doc = new Document { Font = sans, Tagged = false };
        doc.AddSection().AddParagraph().AddText("Regular and ").AddBold("bold");
        Assert.Equal(["QuillSans-Bold", "QuillSans-Regular"], FontsOf(doc.Render().ToArray()));

        // A face whose file is gone fails when it is first used, and the error names the font and the file.
        string italicFile = folder.PathOf("QuillSans-Italic.ttf");
        var gone = Thrown<IOException>(() => _ = sans.Italic);
        Assert.StartsWith($"The font \"Quill Sans Italic\" could not be loaded: the file '{italicFile}' could be read when the font was registered, but not now, when it is first used.", gone.Message);
        True(gone.InnerException is FileNotFoundException, "the reason is kept");
        // In a document that is while it is laid out, and the same exception comes out of Render.
        var italicDoc = FourStyles(sans);
        Assert.Contains(italicFile, Thrown<IOException>(() => italicDoc.Render()).Message);
        Assert.Contains(folder.PathOf("QuillSerif-Regular.ttf"), Thrown<IOException>(() => fonts.GetFace("Quill Serif")).Message);

        // The failure is not remembered: with the file back, the face loads.
        File.WriteAllBytes(italicFile, TestFonts.QuillSans()["QuillSans-Italic.ttf"]);
        Equal("QuillSans-Italic", sans.Italic.Name);
        True(ReferenceEquals(sans.Italic, fonts.GetFace("Quill Sans", italic: true)), "and it is the one face from then on");

        // A file that has turned into something else since it was registered fails the same way.
        string boldItalicFile = folder.PathOf("QuillSans-BoldItalic.ttf");
        File.WriteAllText(boldItalicFile, "This was a font when it was registered.");
        var changed = Thrown<IOException>(() => _ = sans.BoldItalic);
        Equal($"The font \"Quill Sans Bold Italic\" could not be loaded: the file '{boldItalicFile}' has changed since the font was registered, " +
            "and is not a font that can be used now (Unrecognized font format.) Font files have to stay as they are while the collection is in use.", changed.Message);

        // So does a file that holds another font now. What is at the path is not loaded in place of what was registered.
        string boldFile = folder.PathOf("QuillSans-Bold.ttf");
        var other = new PdfFontCollection().AddFile(boldFile);
        File.WriteAllBytes(boldFile, TestFonts.QuillSerif()["QuillSerif-Black.ttf"]);
        var replaced = Thrown<IOException>(() => other.GetFace("Quill Sans", bold: true));
        Equal($"The font \"Quill Sans Bold\" could not be loaded: the file '{boldFile}' has changed since the font was registered, " +
            "and holds the font \"Quill Serif Black\" now. Font files have to stay as they are while the collection is in use.", replaced.Message);
        // And so does a file that holds another font under the same names: other glyphs, or another version of the
        // font. What was registered is this font, not whatever goes by its names.
        File.WriteAllBytes(boldFile, TestFonts.Renamed(TestFonts.BuiltIn("Tinos-Bold"), "Quill Sans", "Bold", 700));
        var sameNames = Thrown<IOException>(() => other.GetFace("Quill Sans", bold: true));
        Equal($"The font \"Quill Sans Bold\" could not be loaded: the file '{boldFile}' has changed since the font was registered, " +
            "and holds a different font that is named \"Quill Sans Bold\" now. Font files have to stay as they are while the collection is in use.", sameNames.Message);
        Assert.Contains(boldFile, Thrown<IOException>(() => FourStyles(other.GetFamily("Quill Sans")).Render()).Message);
        // A file that is cut short is not the font either.
        byte[] registered = TestFonts.QuillSans()["QuillSans-Bold.ttf"];
        File.WriteAllBytes(boldFile, registered[..(registered.Length / 2)]);
        Assert.Contains("has changed since the font was registered, and is not a font that can be used now (", Thrown<IOException>(() => other.GetFace("Quill Sans", bold: true)).Message);
        // With the font that was registered in the file again, it loads: the same bytes, or the same font behind
        // something that was added to the file.
        File.WriteAllBytes(boldFile, [.. registered, .. new byte[64]]);
        Near(Width(PdfFontFamily.Arimo.Bold), Width(other.GetFace("Quill Sans", bold: true)), "the font that was registered");
        _ = serif;
    }

    [Fact]
    public static void RegisteringAFolderReadsTheNamesOfTheFontsAndNotTheFonts()
    {
        // Ninety-six files: each of the twelve built-in files eight times, under a family name of its own.
        using var folder = new TestFonts.Folder();
        long onDisk = 0;
        foreach (string name in NuxPdf.Fonts.BundledFontFiles.Names)
            for (int copy = 0; copy < 8; copy++)
            {
                var (builtIn, style) = (name.Split('-')[0], name.Split('-')[1]);
                byte[] font = TestFonts.Renamed(TestFonts.BuiltIn(name), $"{builtIn} Copy {copy}", style.Replace("BoldItalic", "Bold Italic"),
                    style.StartsWith("Bold") ? 700 : 400, style.EndsWith("Italic"));
                File.WriteAllBytes(folder.PathOf($"{name}-{copy}.ttf"), font);
                onDisk += font.Length;
            }
        True(onDisk > 40_000_000, "sanity: the folder holds more than 40 MB of fonts");

        var fonts = new PdfFontCollection();
        long before = GC.GetAllocatedBytesForCurrentThread();
        fonts.AddFolder(folder.Path);
        long registering = GC.GetAllocatedBytesForCurrentThread() - before;
        Equal(24 + 6, fonts.FamilyNames.Count, "families");
        // Reading the files whole would allocate what they hold, more than 40 MB. The names take a few thousand
        // bytes a file, under 1 MB for them all; the limit is a tenth of the files, to be safe on every machine.
        True(registering < onDisk / 10, $"Registering {onDisk:N0} bytes of font files allocated {registering:N0} bytes. The fonts are not to be read until they are used.");

        // Using one face loads one file.
        var family = fonts.GetFamily("Tinos Copy 5");
        long file = new FileInfo(folder.PathOf("Tinos-Bold-5.ttf")).Length;
        before = GC.GetAllocatedBytesForCurrentThread();
        var bold = family.Bold;
        long loading = GC.GetAllocatedBytesForCurrentThread() - before;
        Equal("TinosCopy5-Bold", bold.Name);
        True(loading >= file && loading < 4 * file, $"Loading one face of {file:N0} bytes allocated {loading:N0} bytes: the file itself and what is read out of it, and no other file.");

        // Asking again allocates nothing to speak of: the family and the face are the ones that are there.
        before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++) True(ReferenceEquals(bold, fonts.GetFamily("Tinos Copy 5").Bold), "the same face every time");
        long askingAgain = GC.GetAllocatedBytesForCurrentThread() - before;
        True(askingAgain < 20_000, $"Asking a hundred times for a family that is there allocated {askingAgain:N0} bytes.");
    }

    [Fact]
    public static void ASecondRequestGivesTheSameFaceObjects()
    {
        using var folder = new TestFonts.Folder();
        folder.Write(TestFonts.QuillSans());
        var fonts = new PdfFontCollection().AddFolder(folder.Path);

        var first = fonts.GetFamily("Quill Sans");
        var second = fonts.GetFamily("quill sans");
        True(ReferenceEquals(first, second), "the same family object");
        foreach (var (bold, italic) in new[] { (false, false), (true, false), (false, true), (true, true) })
        {
            var face = first.Get(bold, italic);
            True(ReferenceEquals(face, second.Get(bold, italic)), "the same face from the family asked for again");
            True(ReferenceEquals(face, fonts.GetFace("Quill Sans", bold, italic)), "the same face from GetFace");
            True(ReferenceEquals(face, fonts.GetFont("Quill Sans", 10, bold, italic).Face), "the same face from GetFont");
        }
        // A face under another of its names is the same object too.
        True(ReferenceEquals(first.Bold, fonts.GetFace("Quill Sans Bold")) && ReferenceEquals(first.Bold, fonts.GetFace("QuillSans-Bold")), "the bold face under its own names");

        // Registering more fonts makes the families anew, from the faces that are there already.
        fonts.AddFile(Asset("DejaVuSans.ttf"));
        var third = fonts.GetFamily("Quill Sans");
        True(ReferenceEquals(first.Regular, third.Regular) && ReferenceEquals(first.BoldItalic, third.BoldItalic), "the faces are the same objects after another font was registered");

        // A family that gets a file later uses it from then on: bold was imitated, now it is the bold file.
        var growing = new PdfFontCollection().AddFile(folder.PathOf("QuillSans-Regular.ttf"));
        var before = growing.GetFamily("Quill Sans");
        True(growing.GetFont("Quill Sans", 10, bold: true).SyntheticBold, "bold is imitated while there is no bold file");
        growing.AddFile(folder.PathOf("QuillSans-Bold.ttf"));
        var after = growing.GetFamily("Quill Sans");
        True(!growing.GetFont("Quill Sans", 10, bold: true).SyntheticBold && after.Bold.Name == "QuillSans-Bold", "bold is the bold file once it is registered");
        True(ReferenceEquals(before.Regular, after.Regular), "the regular face is the same object as before");
        True(before.Bold.Name == "QuillSans-Regular", "a family that was handed out earlier stays as it was");
    }

    [Fact]
    public static void TwoLookupsOfAFamilyEmbedTheFontOnce()
    {
        using var folder = new TestFonts.Folder();
        folder.Write(TestFonts.QuillSans());
        var fonts = new PdfFontCollection().AddFolder(folder.Path);

        var doc = new Document { Tagged = false };
        var section = doc.AddSection();
        section.AddParagraph("The first paragraph asks for the family.").TextStyle.Font = fonts.GetFamily("Quill Sans");
        section.AddParagraph("The second paragraph asks for it again.").TextStyle.Font = fonts.GetFamily("QUILL SANS");
        section.AddParagraph("The third paragraph asks for the regular face by its own name.").TextStyle.Font = fonts.GetFamily("Quill Sans Regular");
        byte[] pdf = doc.Render().ToArray();
        Equal(1, FontPrograms(pdf).Count, "font programs in a document whose paragraphs each asked for the family");
        Assert.Equal(["QuillSans-Regular"], FontsOf(pdf));

        // Loaded twice by hand, the same file is two fonts to a document. That is what the collection saves.
        var twice = new Document { Tagged = false };
        section = twice.AddSection();
        section.AddParagraph("Loaded once.").TextStyle.Font = PdfFontFamily.FromFiles(folder.PathOf("QuillSans-Regular.ttf"));
        section.AddParagraph("Loaded again.").TextStyle.Font = PdfFontFamily.FromFiles(folder.PathOf("QuillSans-Regular.ttf"));
        Equal(2, FontPrograms(twice.Render().ToArray()).Count, "sanity: font programs when the file is loaded twice");

        // Drawing directly, with fonts that are asked for at every call.
        var drawn = new PdfDocument();
        for (int page = 0; page < 3; page++)
        {
            var g = drawn.AddPage().Graphics;
            g.DrawString("A heading", fonts.GetFont("Quill Sans", 18, bold: true), PdfColor.Black, 50, 60);
            g.DrawString("A line", new PdfFont(fonts.GetFace("Quill Sans", bold: true), 11), PdfColor.Black, 50, 90);
        }
        Equal(1, FontPrograms(drawn.ToArray()).Count, "font programs in a drawing that asked for the bold face six times");
    }

    // ---- one font under a name ----------------------------------------------------------------

    [Fact]
    public static void ADifferentFontWithTheNamesOfARegisteredOneIsNeverDroppedSilently()
    {
        using var folder = new TestFonts.Folder();
        // Two versions of one font: the names, the weight and the style are the same, the glyphs are not.
        byte[] first = TestFonts.Renamed(TestFonts.BuiltIn("Arimo-Regular"), "Twin", "Regular");
        byte[] second = TestFonts.Renamed(TestFonts.BuiltIn("Tinos-Regular"), "Twin", "Regular");
        string firstFile = folder.PathOf("Twin-1.ttf"), secondFile = folder.PathOf("Twin-2.ttf");
        File.WriteAllBytes(firstFile, first);
        File.WriteAllBytes(secondFile, second);
        double firstWidth = Width(PdfFontFamily.Arimo.Regular);
        True(Math.Abs(firstWidth - Width(PdfFontFamily.Tinos.Regular)) > 1, "sanity: the two versions measure differently");
        const string advice = " The two are not the same font. A collection keeps one font under a name: register only one of them, or put the other into a collection of its own.";

        // One at a time, the second is an error that names both, and nothing of it is registered.
        var fonts = new PdfFontCollection().AddFile(firstFile);
        Equal($"The file '{secondFile}' holds the font \"Twin Regular\", and a font of that name is registered already, from the file '{firstFile}'." + advice,
            Thrown<InvalidOperationException>(() => fonts.AddFile(secondFile)).Message);
        Equal($"The {second.Length} bytes hold the font \"Twin Regular\", and a font of that name is registered already, from the file '{firstFile}'." + advice,
            Thrown<InvalidOperationException>(() => fonts.AddBytes(second)).Message);
        Equal($"'version 2 of Twin' holds the font \"Twin Regular\", and a font of that name is registered already, from the file '{firstFile}'." + advice,
            Thrown<InvalidOperationException>(() => fonts.AddBytes(second, "version 2 of Twin")).Message);
        Equal($"'upload 17' holds the font \"Twin Regular\", and a font of that name is registered already, from the file '{firstFile}'." + advice,
            Thrown<InvalidOperationException>(() => fonts.AddStream(new MemoryStream(second), "upload 17")).Message);
        Near(firstWidth, Width(fonts.GetFace("Twin")), "the font that was registered first is the one in use");
        Equal(0, fonts.SkippedFiles.Count, "what is refused with an exception is not listed as left out");

        // The same font again is still nothing to speak of, wherever it comes from.
        string copies = folder.Write(new Dictionary<string, byte[]> { ["Twin-copy.ttf"] = first }, "copies");
        fonts.AddFile(Path.Combine(copies, "Twin-copy.ttf")).AddBytes(first, "the same bytes").AddStream(new MemoryStream(first)).AddFolder(copies);
        Equal(0, fonts.SkippedFiles.Count, "the same font again is not left out; it is there");

        // The one that stays is named by what it was called when it was registered.
        var named = new PdfFontCollection().AddBytes(first, "Twin, version 1");
        Assert.Contains(" is registered already, from 'Twin, version 1'. ", Thrown<InvalidOperationException>(() => named.AddFile(secondFile)).Message);
        var unnamed = new PdfFontCollection().AddStream(new MemoryStream(first));
        Assert.Contains(" is registered already, from bytes that were given no name. ", Thrown<InvalidOperationException>(() => unnamed.AddBytes(second)).Message);

        // A folder registers the first by path and lists the other, with the file that stays.
        var fromFolder = new PdfFontCollection().AddFolder(folder.Path);
        var leftOut = PdfSkippedFontFile.Of(secondFile,
            $"It holds the font \"Twin Regular\", and a font of that name is registered already, from the file '{firstFile}'. The two are not the same font, and the one that was registered first stays.");
        Assert.Equal([leftOut], fromFolder.SkippedFiles);
        Near(firstWidth, Width(fromFolder.GetFace("Twin")), "the first file by path is the one in use");
        Assert.Equal([leftOut], fromFolder.AddFolder(folder.Path).SkippedFiles);   // not listed twice
        Assert.Contains($"\nOne font file was left out when it was registered: '{secondFile}' (It holds the font \"Twin Regular\"", Thrown<PdfFontNotFoundException>(() => fromFolder.GetFamily("Triplet")).Message);
        // A font that is registered before the folder stays too, and both files of the folder are told so.
        var before = new PdfFontCollection().AddBytes(second, "the one from the database").AddFolder(folder.Path);
        Assert.Equal(new[] { firstFile }, before.SkippedFiles.Select(skipped => skipped.Source));
        Assert.Contains("from 'the one from the database'.", before.SkippedFiles[0].Reason);

        // A file registers whole or not at all: a collection file with one font of a registered name is refused.
        var bold = new PdfFontCollection().AddFile(Asset("DejaVuSans-Bold.ttf"));
        string subset = Asset("DejaVuSubset.ttc");
        Assert.StartsWith($"The file '{Path.GetFullPath(subset)}' holds the font \"DejaVu Sans Bold\", and a font of that name is registered already, from the file '{Path.GetFullPath(Asset("DejaVuSans-Bold.ttf"))}'.",
            Thrown<InvalidOperationException>(() => bold.AddFile(subset)).Message);
        Assert.Equal(["DejaVuSans-Bold", "DejaVuSans-Bold", "DejaVuSans-Bold", "DejaVuSans-Bold"], Faces(bold.GetFamily("DejaVu Sans")));

        // The same font in a collection file and in a file of its own is one font: the tables are the same, only
        // where they lie differs.
        byte[] collection = File.ReadAllBytes(subset);
        var both = new PdfFontCollection().AddFile(subset);
        var boldFace = both.GetFace("DejaVu Sans", bold: true);
        both.AddBytes(TestFonts.OutOfCollection(collection, 1), "the bold font on its own").AddBytes(TestFonts.OutOfCollection(collection, 0));
        True(ReferenceEquals(boldFace, both.GetFace("DejaVu Sans", bold: true)), "the font out of the collection file is the font that is there");
        Equal("DejaVuSans-Bold", PdfFontFace.FromBytes(TestFonts.OutOfCollection(collection, 1)).Name, "sanity: the font taken out of the collection is a font");
    }

    [Fact]
    public static void BytesAndStreamsAreCalledByTheNameTheyWereGiven()
    {
        byte[] text = "This is not a font."u8.ToArray();
        var fonts = new PdfFontCollection();
        Equal("'fonts/Corporate.ttf' is not a font that can be used: Unrecognized font format.",
            Thrown<PdfNotSupportedException>(() => fonts.AddBytes(text, "fonts/Corporate.ttf")).Message);
        Equal("'the font of tenant 12' is not a font that can be used: It is empty.",
            Thrown<PdfNotSupportedException>(() => fonts.AddStream(new MemoryStream(), "the font of tenant 12")).Message);
        Equal("The 19 bytes are not a font that can be used: Unrecognized font format.", Thrown<PdfNotSupportedException>(() => fonts.AddBytes(text)).Message);

        // The name is for messages. It is not the name of the font, which the font says itself.
        fonts.AddBytes(TestFonts.QuillSans()["QuillSans-Regular.ttf"], "fonts/Corporate.ttf");
        Assert.Equal(WithBuiltIn("Quill Sans"), fonts.FamilyNames);
        True(!fonts.TryGetFamily("fonts/Corporate.ttf", out _) && !fonts.TryGetFamily("Corporate", out _), "the name given to the bytes is not a font name");
    }

    // ---- fonts that are resources of an assembly ----------------------------------------------

    [Fact]
    public static void TheFontsEmbeddedInAnAssemblyAreRegisteredFromItsResources()
    {
        // The built-in fonts are resources of the NuxPdf.Fonts assembly: twelve font files, and three licence
        // texts, which are not looked at because they do not end like a font file.
        var assembly = typeof(NuxPdf.Fonts.BundledFontFiles).Assembly;
        Equal(15, assembly.GetManifestResourceNames().Length, "sanity: resources of NuxPdf.Fonts");
        var fonts = new PdfFontCollection();
        long before = GC.GetAllocatedBytesForCurrentThread();
        fonts.AddResources(assembly);
        long registering = GC.GetAllocatedBytesForCurrentThread() - before;

        Equal(0, fonts.SkippedFiles.Count, "resources left out");
        Assert.Equal(BuiltInNames, fonts.FamilyNames);
        // They are fonts of the collection's own now, under the names of the built-in ones.
        foreach (var builtIn in new[] { PdfFontFamily.Arimo, PdfFontFamily.Tinos, PdfFontFamily.Cousine })
        {
            var family = fonts.GetFamily(builtIn.Name);
            True(!ReferenceEquals(builtIn, family) && !ReferenceEquals(builtIn.Bold, family.Bold), builtIn.Name + " is the font from the resources");
            Assert.Equal(new[] { "Regular", "Bold", "Italic", "BoldItalic" }.Select(style => $"{builtIn.Name}-{style}"), Faces(family));
            Assert.Equal(new[] { Width(builtIn.Regular), Width(builtIn.Bold), Width(builtIn.Italic), Width(builtIn.BoldItalic) },
                new[] { Width(family.Regular), Width(family.Bold), Width(family.Italic), Width(family.BoldItalic) });
            True(ReferenceEquals(family.BoldItalic, fonts.GetFace(builtIn.Name + " Bold Italic")), "a face of it by its full name");
        }
        // As with a folder, registering reads the names: the twelve files hold more than 5 MB.
        True(registering < 500_000, $"Registering the resources allocated {registering:N0} bytes. The fonts are not to be read until they are used.");
        Equal(4, FontPrograms(FourStyles(fonts.GetFamily("tinos")).Render().ToArray()).Count, "embedded font programs of a document set in the registered Tinos");

        // The same resources again change nothing.
        var tinos = fonts.GetFamily("Tinos");
        True(ReferenceEquals(tinos, fonts.AddResources(assembly).GetFamily("Tinos")) && fonts.SkippedFiles.Count == 0, "registering the resources again changes nothing");

        // A prefix picks some of the resources.
        var arimoOnly = new PdfFontCollection().AddResources(assembly, "Arimo-");
        True(!ReferenceEquals(PdfFontFamily.Arimo, arimoOnly.GetFamily("Arimo")), "Arimo is registered from the resources");
        True(ReferenceEquals(PdfFontFamily.Tinos, arimoOnly.GetFamily("Tinos")), "Tinos is not, so the name is the built-in font's");
        // A prefix that fits no resource is a mistake, and the names that are there show how to mend it.
        var wrong = Thrown<ArgumentException>(() => new PdfFontCollection().AddResources(assembly, "arimo-"));
        Assert.StartsWith("No resource of the assembly NuxPdf.Fonts has a name that starts with 'arimo-'. Its resources are: Arimo-Bold.ttf, Arimo-BoldItalic.ttf, Arimo-Italic.ttf, Arimo-Regular.ttf, Cousine-Bold.ttf, ", wrong.Message);
        Equal("prefix", wrong.ParamName);
        // Resources that are there but are not fonts: nothing to register, and no error, as for a folder without fonts.
        Assert.Equal(BuiltInNames, new PdfFontCollection().AddResources(assembly, "OFL-").FamilyNames);
        Throws<ArgumentNullException>(() => fonts.AddResources(null!));
    }

    [Fact]
    public static void AResourceThatCannotBeUsedIsLeftOutAndListed()
    {
        // The resources of this test assembly, named as a project names the files of its folders "fonts" and
        // "more": a font, a collection file with another font of the same names, a picture that is called .ttf;
        // and a font and a picture in the other folder.
        var assembly = typeof(FontCollectionTests).Assembly;
        const string bold = "NuxPdf.Tests.fonts.DejaVuSans-Bold.ttf", collection = "NuxPdf.Tests.fonts.DejaVuSubset.ttc", picture = "NuxPdf.Tests.fonts.NotAFont.ttf";
        Assert.Equal([bold, collection, picture, "NuxPdf.Tests.more.lmroman10-regular.otf", "NuxPdf.Tests.more.photo.jpg"], assembly.GetManifestResourceNames().Order(StringComparer.Ordinal));

        var fonts = new PdfFontCollection().AddResources(assembly, "NuxPdf.Tests.fonts.");
        Assert.Equal(
            [
                PdfSkippedFontFile.Of(collection, $"It holds the font \"DejaVu Sans Bold\", and a font of that name is registered already, from the resource '{bold}' of the assembly NuxPdf.Tests. " +
                    "The two are not the same font, and the one that was registered first stays."),
                PdfSkippedFontFile.Of(picture, "Unrecognized font format."),
            ],
            fonts.SkippedFiles);
        Assert.Equal(WithBuiltIn("DejaVu Sans"), fonts.FamilyNames);
        var face = fonts.GetFace("DejaVu Sans");
        Equal("DejaVuSans-Bold", face.Name);
        Near(Width(PdfFontFace.FromFile(Asset("DejaVuSans-Bold.ttf"))), Width(face), "the font of the resource");
        Assert.Contains($"\n2 font files were left out when they were registered, among them: '{collection}' (It holds the font \"DejaVu Sans Bold\"", Thrown<PdfFontNotFoundException>(() => fonts.GetFamily("Latin Modern Roman")).Message);

        // Without a prefix the other folder is taken too. What is not a font by its name is not looked at.
        var all = new PdfFontCollection().AddResources(assembly);
        Assert.Equal(WithBuiltIn("DejaVu Sans", "Latin Modern Roman"), all.FamilyNames);
        Assert.Equal(new[] { collection, picture }, all.SkippedFiles.Select(skipped => skipped.Source));
        Equal("LMRoman10-Regular", all.GetFace("LM Roman 10").Name);
        // Again, and what was left out is not listed twice.
        Equal(2, all.AddResources(assembly).AddResources(assembly, "NuxPdf.Tests.more.").SkippedFiles.Count, "resources left out");
    }

    // ---- the faces of the built-in fonts ------------------------------------------------------

    [Fact]
    public static void ASingleFaceOfABuiltInFontHasItsNamesToo()
    {
        var fonts = new PdfFontCollection();
        (string Name, PdfFontFace Face, bool Bold, bool Italic)[] faces =
        [
            ("Arimo Bold", PdfFontFamily.Arimo.Bold, true, false), ("arimo-bolditalic", PdfFontFamily.Arimo.BoldItalic, true, true),
            ("Tinos Italic", PdfFontFamily.Tinos.Italic, false, true), (" Cousine Regular ", PdfFontFamily.Cousine.Regular, false, false),
            ("Cousine Bold Italic", PdfFontFamily.Cousine.BoldItalic, true, true),
            // The standard fonts, by the names the PDF format gives them and in plain words.
            ("Times-Roman", PdfFontFace.TimesRoman, false, false), ("Times Bold Italic", PdfFontFace.TimesBoldItalic, true, true),
            ("Helvetica-BoldOblique", PdfFontFace.HelveticaBoldOblique, true, true), ("Helvetica Bold", PdfFontFace.HelveticaBold, true, false),
            ("Courier Oblique", PdfFontFace.CourierOblique, false, true), ("Courier-Bold", PdfFontFace.CourierBold, true, false),
        ];
        foreach (var (name, face, bold, italic) in faces)
        {
            var family = fonts.GetFamily(name);
            True(ReferenceEquals(face, family.Regular) && ReferenceEquals(face, fonts.GetFace(name)), $"\"{name}\" is that face of the built-in font");
            True(ReferenceEquals(family, new PdfFontCollection().GetFamily(name.ToUpperInvariant())), $"\"{name}\" is one family object, whoever asks");
            // The face is what it is: a bold face is not thickened when bold is asked of it, an italic one not slanted.
            var same = fonts.GetFont(name, 10, bold, italic);
            True(ReferenceEquals(face, same.Face) && !same.SyntheticBold && !same.SyntheticItalic, $"\"{name}\" in its own style is drawn as it is");
            if (!bold) True(fonts.GetFont(name, 10, bold: true).SyntheticBold, $"bold of \"{name}\" is imitated");
            if (!italic) True(fonts.GetFont(name, 10, italic: true).SyntheticItalic, $"italic of \"{name}\" is imitated");
        }
        Equal("Arimo", fonts.GetFamily("Arimo Bold").Name, "the family name of one face of Arimo");

        var doc = new Document { Font = fonts.GetFamily("Tinos Bold Italic"), Tagged = false };
        doc.AddSection().AddParagraph("One face");
        Assert.Equal(["Tinos-BoldItalic"], FontsOf(doc.Render().ToArray()));

        // When "Arimo" is a font of the application's own, the family is what was registered and nothing else:
        // "Arimo Bold" is no longer the built-in face, and the error says what the family has.
        var own = Collection(TestFonts.BuiltIn("Arimo-Regular"));
        var thrown = Thrown<PdfFontNotFoundException>(() => own.GetFamily("Arimo Bold"));
        Equal("Arimo", thrown.ClosestName);
        Assert.StartsWith(
            "The font \"Arimo Bold\" is not in this font collection. The family \"Arimo\" is, but it has no face called \"Bold\": its faces are Regular. " +
            "For text in that style, ask for \"Arimo\" and make the text bold or italic: a style without a face of its own is imitated.\n", thrown.Message);
        True(!ReferenceEquals(PdfFontFamily.Arimo.Regular, own.GetFace("Arimo Regular")), "\"Arimo Regular\" is the registered face");
        True(ReferenceEquals(PdfFontFamily.Tinos.Bold, own.GetFace("Tinos Bold")), "the other built-in fonts are as they were");
    }

    // ---- a name that is a family and a style -------------------------------------------------

    [Fact]
    public static void ANameThatIsAFamilyAndAStyleTheFamilyLacksSaysWhatTheFamilyHas()
    {
        byte[] font = TestFonts.Small();
        var fonts = Collection(
            TestFonts.Renamed(font, "Reed", "Regular"), TestFonts.Renamed(font, "Reed", "Bold", 700),
            TestFonts.Renamed(font, "Reed Mono", "Regular"), TestFonts.Renamed(font, "Reed Mono", "Italic", italic: true),
            TestFonts.Renamed(font, "Reed Serif", "Regular"));
        const string rest =
            "\nRegistered families: Arimo, Courier, Cousine, Helvetica, Reed, Reed Mono, Reed Serif, Times, Tinos.\n" +
            "Register the font's .ttf, .otf or .ttc file with AddFile, AddFolder, AddResources, AddBytes or AddStream before asking for it. " +
            "NuxPdf does not look for the fonts that are installed on the computer.";
        const string imitate = " and make the text bold or italic: a style without a face of its own is imitated.";

        // Two families start the name, "Reed" and "Reed Mono". The longer one is the family that was meant.
        var thrown = Thrown<PdfFontNotFoundException>(() => fonts.GetFamily("Reed Mono Bold"));
        Equal("Reed Mono", thrown.ClosestName);
        Equal("The font \"Reed Mono Bold\" is not in this font collection. The family \"Reed Mono\" is, but it has no face called \"Bold\": its faces are Regular, Italic. " +
            "For text in that style, ask for \"Reed Mono\"" + imitate + rest, thrown.Message);
        // Written as a PostScript name, and through the other ways of asking.
        thrown = Thrown<PdfFontNotFoundException>(() => fonts.GetFace("reedmono-BoldItalic"));
        Equal("Reed Mono", thrown.ClosestName);
        Assert.StartsWith("The font \"reedmono-BoldItalic\" is not in this font collection. The family \"Reed Mono\" is, but it has no face called \"BoldItalic\": its faces are Regular, Italic. For text in that style, ", thrown.Message);
        // A style that is not bold or italic cannot be imitated, so nothing is said about that.
        thrown = Thrown<PdfFontNotFoundException>(() => fonts.GetFont("Reed Light", 10));
        Equal("Reed", thrown.ClosestName);
        Equal("The font \"Reed Light\" is not in this font collection. The family \"Reed\" is, but it has no face called \"Light\": its faces are Regular, Bold." + rest, thrown.Message);
        // A built-in family has its four faces.
        thrown = Thrown<PdfFontNotFoundException>(() => fonts.GetFamily("Cousine Light Italic"));
        Equal("Cousine", thrown.ClosestName);
        Assert.StartsWith("The font \"Cousine Light Italic\" is not in this font collection. The family \"Cousine\" is, but it has no face called \"Light Italic\": its faces are Regular, Bold, Italic, Bold Italic.\n", thrown.Message);

        // One letter wrong is a slip, and the name that was meant is given.
        thrown = Thrown<PdfFontNotFoundException>(() => fonts.GetFamily("Reed Mono Itallic"));
        Equal("Reed Mono Italic", thrown.ClosestName);
        Equal("The font family \"Reed Mono Itallic\" is not in this font collection. Did you mean \"Reed Mono Italic\"?" + rest, thrown.Message);
        Equal("Reed Serif", Thrown<PdfFontNotFoundException>(() => fonts.GetFamily("Reed Serf")).ClosestName, "a family that another family's name starts");
        // The family has to end where a word ends: "Reedy" is not "Reed" in a style.
        Assert.DoesNotContain("it has no face", Thrown<PdfFontNotFoundException>(() => fonts.GetFamily("Reedy River")).Message);

        // A name that several families start with gets the nearest of them, which is the shortest.
        var quill = Collection(TestFonts.Renamed(font, "Quill Serif", "Regular"), TestFonts.Renamed(font, "Quill Sans Mono", "Regular"), TestFonts.Renamed(font, "Quill Sans", "Regular"));
        thrown = Thrown<PdfFontNotFoundException>(() => quill.GetFamily("Quill"));
        Equal("Quill Sans", thrown.ClosestName);
        Assert.StartsWith("The font family \"Quill\" is not in this font collection. Did you mean \"Quill Sans\"?\n", thrown.Message);
        // A name that starts with several families, written without a break, gets the longest of them.
        Equal("Quill Sans Mono", Thrown<PdfFontNotFoundException>(() => quill.GetFamily("QuillSansMonoHeavy")).ClosestName);
        Equal("Quill Serif", Thrown<PdfFontNotFoundException>(() => quill.GetFamily("QuillSerifDisplay")).ClosestName);
    }

    // ---- width --------------------------------------------------------------------------------

    [Fact]
    public static void TheFourFacesComeFromAWidthThatHasAFaceOfOrdinaryWeight()
    {
        byte[] font = TestFonts.Small();
        byte[] Face(string style, int weight, int width, bool italic = false) =>
            TestFonts.Renamed(font, "Slim " + style, italic ? "Italic" : "Regular", weight, italic, width, typographicFamily: "Slim", typographicStyle: style);
        string[] Chosen(params byte[][] faces) => Faces(Collection(faces).GetFamily("Slim"));

        // A family of condensed faces with one black face of normal width. The black face is not the family.
        var fonts = Collection(Face("Black", 900, 5), Face("Condensed", 400, 3), Face("Condensed Bold", 700, 3), Face("Condensed Italic", 400, 3, italic: true));
        Assert.Equal(["Slim-Condensed", "Slim-CondensedBold", "Slim-CondensedItalic", "Slim-CondensedBold"], Faces(fonts.GetFamily("Slim")));
        True(!fonts.GetFont("Slim", 10, bold: true).SyntheticBold && !fonts.GetFont("Slim", 10, italic: true).SyntheticItalic, "bold and italic are faces of the family");
        Equal("Slim-Black", fonts.GetFace("Slim Black").Name, "the black face under its own name");

        // Normal width, where it has such a face.
        Assert.Equal(["Slim-Book", "Slim-Book", "Slim-Book", "Slim-Book"], Chosen(Face("Condensed", 400, 3), Face("Condensed Bold", 700, 3), Face("Book", 400, 5)));
        // A light or a medium face is of ordinary weight; a semi-bold one is not.
        Assert.Equal(["Slim-Light", "Slim-Light", "Slim-Light", "Slim-Light"], Chosen(Face("Condensed", 400, 3), Face("Light", 300, 5)));
        Assert.Equal(["Slim-Medium", "Slim-Medium", "Slim-Medium", "Slim-Medium"], Chosen(Face("Condensed", 400, 3), Face("Medium", 500, 5)));
        Assert.Equal(["Slim-Condensed", "Slim-Condensed", "Slim-Condensed", "Slim-Condensed"], Chosen(Face("Condensed", 400, 3), Face("SemiBold", 600, 5)));
        // An italic face of ordinary weight does not make its width the family's.
        Assert.Equal(["Slim-Condensed", "Slim-Condensed", "Slim-Condensed", "Slim-Condensed"], Chosen(Face("Condensed", 400, 3), Face("Italic", 400, 5, italic: true)));
        // Of the widths that have such a face, the one nearest to normal; of two that are equally near, the narrower.
        Assert.Equal(["Slim-SemiCondensed", "Slim-SemiCondensed", "Slim-SemiCondensed", "Slim-SemiCondensed"],
            Chosen(Face("Condensed", 400, 3), Face("SemiCondensed", 400, 4), Face("Expanded", 400, 7), Face("Black", 900, 5)));
        Assert.Equal(["Slim-SemiCondensed", "Slim-SemiCondensed", "Slim-SemiCondensed", "Slim-SemiCondensed"], Chosen(Face("SemiExpanded", 400, 6), Face("SemiCondensed", 400, 4)));
        // No width has a face of ordinary weight: the width nearest to normal, as it is for any family.
        Assert.Equal(["Slim-Black", "Slim-Black", "Slim-Black", "Slim-Black"], Chosen(Face("Condensed Bold", 700, 3), Face("Black", 900, 5)));
    }

    [Fact]
    public static void AFontWithATypographicFamilyAndNoTypographicStyleIsNotTakenForTheRegularFace()
    {
        byte[] font = TestFonts.Small();
        // The light faces say that they belong to the family "Q" (name 16) and do not say what they are called in
        // it (no name 17). Their ordinary family is "Q Light", and in that they are "Regular" and "Italic".
        var fonts = Collection(
            TestFonts.Renamed(font, "Q Light", "Regular", 300, typographicFamily: "Q", fullName: "Q Light", postScriptName: "Q-Light"),
            TestFonts.Renamed(font, "Q Light", "Italic", 300, italic: true, typographicFamily: "Q", fullName: "Q Light Italic", postScriptName: "Q-LightItalic"),
            TestFonts.Renamed(font, "Q", "Regular"));

        // "Q Regular" is the regular face. The light one, which is "Regular" in "Q Light", does not take the name.
        Equal("Q-Regular", fonts.GetFace("Q Regular").Name);
        Assert.Equal(["Q-Regular", "Q-Regular", "Q-LightItalic", "Q-LightItalic"], Faces(fonts.GetFamily("Q")));
        Assert.Equal(["Q-Light", "Q-Light", "Q-LightItalic", "Q-LightItalic"], Faces(fonts.GetFamily("Q Light")));
        Equal("Q-Light", fonts.GetFace("Q Light Regular").Name, "the light face by its ordinary names");
        Equal("Q-LightItalic", fonts.GetFace("Q Light Italic").Name);
        // What a face is called in the family is worked out from the two family names.
        Assert.Contains("it has no face called \"Bold\": its faces are Light, Light Italic, Regular.", Thrown<PdfFontNotFoundException>(() => fonts.GetFamily("Q Bold")).Message);

        // Where the two family names have nothing in common, the style within the family is not known, and
        // family and style together are not made a name of the face.
        var apart = Collection(
            TestFonts.Renamed(font, "Beta Light", "Regular", 300, typographicFamily: "Alpha", fullName: "Beta Light", postScriptName: "BetaLight"),
            TestFonts.Renamed(font, "Alpha", "Regular", postScriptName: "Alpha-Regular"));
        Equal("Alpha-Regular", apart.GetFace("Alpha Regular").Name);
        Assert.Equal(["Alpha-Regular", "Alpha-Regular", "Alpha-Regular", "Alpha-Regular"], Faces(apart.GetFamily("Alpha")));
        Equal("BetaLight", apart.GetFace("Beta Light").Name);
    }

    // ---- what registering costs, whatever the file says ---------------------------------------

    /// <summary>Runs a registration, and gives what it threw, how long it took and what this thread allocated for it.</summary>
    private static (Exception? Thrown, double Milliseconds, long Allocated) Cost(Action register)
    {
        long before = GC.GetAllocatedBytesForCurrentThread();
        double started = ThreadCpu.Seconds();
        var thrown = Record.Exception(register);
        return (thrown, (ThreadCpu.Seconds() - started) * 1000, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    /// <summary>
    /// Fails when a registration took a second or allocated more than it may. A second is a thousand times what
    /// these registrations take; other tests run at the same time, and no tighter time can be asked for.
    /// </summary>
    private static void IsCheap((Exception? Thrown, double Milliseconds, long Allocated) cost, long mayAllocate, string what) =>
        True(cost.Milliseconds < 1000 && cost.Allocated < mayAllocate,
            $"{what} took {cost.Milliseconds:F1} ms and allocated {cost.Allocated:N0} bytes. It may take a second and allocate {mayAllocate:N0} bytes at most.");

    [Fact]
    public static void AFontWhoseNameRecordsAddUpToGigabytesIsRefusedAtOnce()
    {
        // A name table is a list of records that say where each name's bytes are, and nothing in the format stops
        // them from all pointing at the same bytes. This one is 1 MiB: 65,535 records, each a full name of 65,534
        // bytes that starts where the table starts. Read one after another, they are four gigabytes of text.
        byte[] font = TestFonts.BuiltIn("Arimo-Regular");
        byte[] hostile = TestFonts.WithNameRecords(font, Enumerable.Repeat(TestFonts.NameRecord.Windows(4, 65_534, 0), 65_535).ToArray(), [], textsAt: 0, size: 1 << 20);
        using var folder = new TestFonts.Folder();
        string file = folder.PathOf("Hostile.ttf");
        File.WriteAllBytes(file, hostile);
        folder.Write(TestFonts.QuillSans());
        const string reason = "Its full name (name 4) is 65534 bytes long. A font name of more than 512 bytes is not read.";
        new PdfFontCollection().AddBytes(font);   // what is made once for the first font is not counted below

        var fonts = new PdfFontCollection();
        var cost = Cost(() => fonts.AddFile(file));
        Equal($"The file '{file}' is not a font that can be used: {reason}", (cost.Thrown as PdfNotSupportedException)?.Message);
        // From a file, only the pieces that are looked at are read: the 1.5 MB of the file are not.
        IsCheap(cost, 300_000, "Refusing the file");

        cost = Cost(() => fonts.AddBytes(hostile, "hostile bytes"));
        Equal($"'hostile bytes' is not a font that can be used: {reason}", (cost.Thrown as PdfNotSupportedException)?.Message);
        IsCheap(cost, hostile.Length + 300_000, "Refusing the bytes, of which a copy is made,");

        cost = Cost(() => fonts.AddStream(new MemoryStream(hostile), "hostile stream"));
        Equal($"'hostile stream' is not a font that can be used: {reason}", (cost.Thrown as PdfNotSupportedException)?.Message);
        IsCheap(cost, 5 * hostile.Length, "Refusing the stream, which is read into memory,");

        // In a folder it is left out, and the fonts beside it are registered.
        cost = Cost(() => fonts.AddFolder(folder.Path));
        True(cost.Thrown is null, "a folder with the file in it registers");
        Assert.Equal([PdfSkippedFontFile.Of(file, reason)], fonts.SkippedFiles);
        Assert.Equal(WithBuiltIn("Quill Sans"), fonts.FamilyNames);
        IsCheap(cost, 500_000, "Registering the folder");

        // The same table with names of a length that names have: the font registers, as fast. Its family name is
        // in the first record; every other record is the full name again.
        byte[] family = System.Text.Encoding.BigEndianUnicode.GetBytes("Many"), full = System.Text.Encoding.BigEndianUnicode.GetBytes("Many Names");
        var records = new[] { TestFonts.NameRecord.Windows(1, family.Length, 0) }
            .Concat(Enumerable.Repeat(TestFonts.NameRecord.Windows(4, full.Length, 0), 5_000)).ToArray();
        string many = folder.PathOf("Many.ttf");
        File.WriteAllBytes(many, TestFonts.WithNameRecords(font, records, full));
        cost = Cost(() => fonts.AddFile(many));
        True(cost.Thrown is null, "a font with five thousand records of one name registers: " + cost.Thrown?.Message);
        IsCheap(cost, 300_000, "Registering a font with five thousand name records");
        Near(Width(PdfFontFamily.Arimo.Regular), Width(fonts.GetFace("Many Names")), "the font is found by the full name that its records give");
        True(ReferenceEquals(fonts.GetFace("Many Names"), fonts.GetFace("Many")), "and by its family name");
    }

    [Fact]
    public static void OneSpellingOfEachNameIsReadAndItIsTheOneForWindowsInEnglish()
    {
        byte[] font = TestFonts.Small();
        byte[] early = "Early Name"u8.ToArray(), late = System.Text.Encoding.BigEndianUnicode.GetBytes("Late Name"), style = "Plain"u8.ToArray();
        byte[] texts = [.. early, .. late, .. style];
        // A family name for the Macintosh, records of a style name, and then the family name for Windows.
        byte[] With(int between) => TestFonts.WithNameRecords(font,
            [
                TestFonts.NameRecord.Macintosh(1, early.Length, 0),
                .. Enumerable.Repeat(TestFonts.NameRecord.Macintosh(2, style.Length, early.Length + late.Length), between),
                TestFonts.NameRecord.Windows(1, late.Length, early.Length),
            ], texts);

        // The name for Windows in US English is the one a font is known by, wherever it stands among the records
        // that are looked at. The font is not known by its other spellings.
        var fonts = Collection(With(3));
        Assert.Equal(WithBuiltIn("Late Name"), fonts.FamilyNames);
        True(!fonts.TryGetFamily("Early Name", out _), "the Macintosh spelling of the family name is not a name of the font");
        Equal("Plain", Thrown<PdfFontNotFoundException>(() => fonts.GetFamily("Late Name Bold")).Message.Split("its faces are ")[1].Split('.')[0], "the style, from the only record that gives one");

        // 4,096 records are looked at, from the first. The record for Windows is the last of them here...
        Assert.Equal(WithBuiltIn("Late Name"), Collection(With(4094)).FamilyNames);
        // ... and the one after them here: it is not seen, and the font goes by the name that was.
        byte[] tooFar = With(4095);
        var cost = Cost(() => fonts.AddBytes(tooFar));
        True(cost.Thrown is null, "a font with more name records than are looked at registers: " + cost.Thrown?.Message);
        IsCheap(cost, tooFar.Length + 200_000, "Registering a font with 4,097 name records, of whose bytes a copy is made,");
        Assert.Equal(WithBuiltIn("Early Name", "Late Name"), fonts.FamilyNames);

        // A name of 512 bytes is read: 256 characters for Windows. A longer one is not a name, and the font is refused.
        byte[] WithFamilyOf(int bytes) => TestFonts.WithNameRecords(font, [TestFonts.NameRecord.Windows(1, bytes, 0)], System.Text.Encoding.BigEndianUnicode.GetBytes(new string('N', bytes / 2)));
        Assert.Equal(WithBuiltIn(new string('N', 256)), Collection(WithFamilyOf(512)).FamilyNames);
        Equal("'too long' is not a font that can be used: Its family name (name 1) is 514 bytes long. A font name of more than 512 bytes is not read.",
            Thrown<PdfNotSupportedException>(() => new PdfFontCollection().AddBytes(WithFamilyOf(514), "too long")).Message);
        // Only the record that is chosen counts: a spelling that is not read may be as long as it likes.
        byte[] longMac = TestFonts.WithNameRecords(font, [TestFonts.NameRecord.Macintosh(1, 600, 0), TestFonts.NameRecord.Windows(1, late.Length, 600)], [.. new byte[600], .. late]);
        Assert.Equal(WithBuiltIn("Late Name"), Collection(longMac).FamilyNames);
    }

    [Fact]
    public static void ACollectionFileWhoseEntriesAreAllOneFontIsReadOnce()
    {
        byte[] font = TestFonts.Renamed(TestFonts.Small(), "Echo", "Regular");
        using var folder = new TestFonts.Folder();
        string Written(string name, byte[] bytes)
        {
            File.WriteAllBytes(folder.PathOf(name), bytes);
            return folder.PathOf(name);
        }
        new PdfFontCollection().AddBytes(font);   // what is made once for the first font is not counted below

        // 4,096 entries, the most a collection file may have, and every one points at the same font. The font is
        // read once, and it is one font of the collection.
        string same = Written("Same.ttc", TestFonts.CollectionOfOneFont(font, 4096));
        var fonts = new PdfFontCollection();
        var cost = Cost(() => fonts.AddFile(same));
        True(cost.Thrown is null, "a collection file of one font 4,096 times registers: " + cost.Thrown?.Message);
        IsCheap(cost, 400_000, "Registering a collection file whose 4,096 entries are one font");
        Assert.Equal(WithBuiltIn("Echo"), fonts.FamilyNames);
        Equal("Echo-Regular", fonts.GetFace("Echo").Name, "the font loads");

        // Each entry with a list of tables of its own, and every list names the same tables at the same places:
        // the lists are read, which is two short reads for each, and the font is read once.
        byte[] ofLists = TestFonts.CollectionOfOneFont(font, 4096, aListForEach: true);
        string lists = Written("Lists.ttc", ofLists);
        var each = new PdfFontCollection();
        cost = Cost(() => each.AddBytes(ofLists));
        True(cost.Thrown is null, "a collection file of 4,096 lists of tables registers: " + cost.Thrown?.Message);
        IsCheap(cost, ofLists.Length + 400_000, "Registering a collection of 4,096 lists of the same tables, of whose bytes a copy is made,");
        // From a file that is 8,192 reads. How long they take depends on what else the computer is doing, so
        // only what is allocated is held to a limit here.
        cost = Cost(() => new PdfFontCollection().AddFile(lists));
        True(cost.Thrown is null && cost.Allocated < 400_000, $"Registering a collection file of 4,096 lists of the same tables allocated {cost.Allocated:N0} bytes. It may allocate 400,000 at most. {cost.Thrown?.Message}");
        Assert.Equal(WithBuiltIn("Echo"), each.FamilyNames);
        Equal("Echo-Regular", each.GetFace("Echo").Name, "the font loads");
        True(ReferenceEquals(each.GetFace("Echo"), each.AddFile(same).AddFile(lists).GetFace("Echo Regular")), "the same font from another file is the font that is there");

        // More entries than that, and the file is refused before any font is read.
        string more = Written("More.ttc", TestFonts.CollectionOfOneFont(font, 4097));
        cost = Cost(() => fonts.AddFile(more));
        Equal($"The file '{more}' is not a font that can be used: The font collection claims to hold 4097 fonts; at most 4096 are read.", (cost.Thrown as PdfNotSupportedException)?.Message);
        IsCheap(cost, 100_000, "Refusing a collection file of 4,097 entries");

        // A font says how many tables it has. Fonts have a few dozen; one that claims more than 256 is refused.
        byte[] tables = (byte[])TestFonts.BuiltIn("Arimo-Regular").Clone();
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(tables.AsSpan(4), 257);
        cost = Cost(() => fonts.AddBytes(tables, "many tables"));
        Equal("'many tables' is not a font that can be used: It claims to have 257 tables. A font of more than 256 tables is not read.", (cost.Thrown as PdfNotSupportedException)?.Message);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(tables.AsSpan(4), 65_535);
        cost = Cost(() => fonts.AddBytes(tables, "many tables"));
        True(cost.Thrown is PdfNotSupportedException, "a font that claims 65,535 tables is refused");
        IsCheap(cost, tables.Length + 100_000, "Refusing a font that claims 65,535 tables");
    }

    // ---- a name of one font is not a name of another -------------------------------------------

    [Fact]
    public static void AFontThatSharesOneNameWithADifferentFontIsAClash()
    {
        byte[] font = TestFonts.Small(), other = TestFonts.BuiltIn("Cousine-Regular");
        const string keepsOne = " A collection keeps one font under a name: register only one of them, or put the other into a collection of its own.";

        // Two fonts of one family, style and weight, with full names of their own, and the same PostScript name.
        byte[] one = TestFonts.Renamed(font, "Dup", "Regular", fullName: "Dup One", postScriptName: "Dup-Regular");
        byte[] two = TestFonts.Renamed(other, "Dup", "Regular", fullName: "Dup Two", postScriptName: "Dup-Regular");
        var fonts = new PdfFontCollection().AddBytes(one, "one.ttf");
        Equal("'two.ttf' holds the font \"Dup Two\". Its name \"Dup-Regular\" is already a name of the font \"Dup One\", which was registered from 'one.ttf'." + keepsOne,
            Thrown<InvalidOperationException>(() => fonts.AddBytes(two, "two.ttf")).Message);
        True(!fonts.TryGetFamily("Dup Two", out _), "nothing of the second font is registered");
        Equal("Dup-Regular", fonts.GetFace("Dup-Regular").Name);

        // PostScript names of their own too: family and style together are still the name of one face.
        byte[] three = TestFonts.Renamed(other, "Dup", "Regular", fullName: "Dup Three", postScriptName: "Dup-Three");
        Equal("'three.ttf' holds the font \"Dup Three\". Its name \"Dup Regular\" is already a name of the font \"Dup One\", which was registered from 'one.ttf'." + keepsOne,
            Thrown<InvalidOperationException>(() => fonts.AddBytes(three, "three.ttf")).Message);
        // The full name of one is the PostScript name of the other.
        byte[] four = TestFonts.Renamed(other, "Other", "Regular", fullName: "Dup-Regular", postScriptName: "Other-Regular");
        Assert.StartsWith("'four.ttf' holds the font \"Dup-Regular\". Its name \"Dup-Regular\" is already a name of the font \"Dup One\", ", Thrown<InvalidOperationException>(() => fonts.AddBytes(four, "four.ttf")).Message);
        Assert.Equal(WithBuiltIn("Dup"), fonts.FamilyNames);

        // From a folder, the first by path stays and the other is listed with the name they share.
        using var folder = new TestFonts.Folder();
        folder.Write(new Dictionary<string, byte[]> { ["1.ttf"] = one, ["2.ttf"] = two });
        var fromFolder = new PdfFontCollection().AddFolder(folder.Path);
        Assert.Equal(
            [PdfSkippedFontFile.Of(folder.PathOf("2.ttf"), $"It holds the font \"Dup Two\". Its name \"Dup-Regular\" is already a name of the font \"Dup One\", which was registered from the file '{folder.PathOf("1.ttf")}', and the one that was registered first stays.")],
            fromFolder.SkippedFiles);
        // Two such fonts in one collection file.
        byte[] collection = File.ReadAllBytes(Asset("DejaVuSubset.ttc"));
        byte[] inOne = Joined(TestFonts.Renamed(TestFonts.OutOfCollection(collection, 0), "Pair", "Regular", fullName: "Pair A", postScriptName: "Pair-A"),
            TestFonts.Renamed(TestFonts.OutOfCollection(collection, 1), "Pair", "Regular", fullName: "Pair B", postScriptName: "Pair-B"));
        Equal("'pair.ttc' holds two different fonts that are both named \"Pair Regular\". A collection keeps one font under a name.",
            Thrown<InvalidOperationException>(() => new PdfFontCollection().AddBytes(inOne, "pair.ttc")).Message);

        // Faces of one family with a style each are not a clash, whatever their weights: both are there, under
        // their names, and the family takes the one that was registered first for the style they share.
        var optical = Collection(TestFonts.Renamed(font, "Lens", "Regular"), TestFonts.Renamed(other, "Lens", "Caption", typographicFamily: "Lens", typographicStyle: "Caption"));
        Equal("Lens-Regular", optical.GetFace("Lens").Name);
        Equal("Lens-Caption", optical.GetFace("Lens Caption").Name);

        // Many families give every face the family's name as its full name. That is the name of the family, not
        // of one face, and the faces do not clash over it.
        var plain = Collection(
            TestFonts.Renamed(font, "Plain", "Regular", fullName: "Plain"), TestFonts.Renamed(other, "Plain", "Bold", 700, fullName: "Plain"),
            TestFonts.Renamed(font, "Plain", "Italic", italic: true, fullName: "Plain"));
        Assert.Equal(["Plain-Regular", "Plain-Bold", "Plain-Italic", "Plain-Bold"], Faces(plain.GetFamily("Plain")));
    }

    /// <summary>A collection file of two fonts, each with its own tables.</summary>
    private static byte[] Joined(byte[] first, byte[] second)
    {
        const int header = 12 + 4 * 2;
        int secondAt = (header + first.Length + 3) & ~3;
        var file = new byte[secondAt + second.Length];
        "ttcf"u8.CopyTo(file);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(4), 0x00010000);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(8), 2);
        foreach (var (font, at, entry) in new[] { (first, header, 12), (second, secondAt, 16) })
        {
            font.CopyTo(file, at);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(entry), (uint)at);
            // Every table lies further on by the place of its font.
            int tables = System.Buffers.Binary.BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan(4));
            for (int record = at + 12; record < at + 12 + 16 * tables; record += 16)
                System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(record + 8), System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(record + 8)) + (uint)at);
        }
        return file;
    }

    // ---- errors that name what failed ---------------------------------------------------------

    /// <summary>A stream that fails when it is read, as a file on a network drive that has gone does.</summary>
    private sealed class FailingStream : MemoryStream
    {
        public override int Read(byte[] buffer, int offset, int count) => throw new IOException("The network path was not found.");
        public override int Read(Span<byte> buffer) => throw new IOException("The network path was not found.");
        public override void CopyTo(Stream destination, int bufferSize) => throw new IOException("The network path was not found.");
    }

    /// <summary>A stream that is only written to.</summary>
    private sealed class WriteOnlyStream : MemoryStream
    {
        public override bool CanRead => false;
    }

    [Fact]
    public static void AStreamThatFailsAndAnAssemblyWithoutResourcesAreNamedInTheError()
    {
        var fonts = new PdfFontCollection();
        var failed = Thrown<IOException>(() => fonts.AddStream(new FailingStream(), "fonts/Corporate.ttf"));
        Equal("'fonts/Corporate.ttf' could not be read: The network path was not found.", failed.Message);
        True(failed.InnerException is IOException { Message: "The network path was not found." }, "the stream's own exception is kept");
        Equal("The stream of a font could not be read: The network path was not found.", Thrown<IOException>(() => fonts.AddStream(new FailingStream())).Message);
        var unreadable = Thrown<ArgumentException>(() => fonts.AddStream(new WriteOnlyStream(), "upload 17"));
        Assert.StartsWith("The stream 'upload 17' cannot be read from.", unreadable.Message);
        Equal("font", unreadable.ParamName);

        // An assembly that is made while the program runs has no resources, and asking it for them is an error
        // of the runtime's that does not say what was asked for.
        var dynamic = System.Reflection.Emit.AssemblyBuilder.DefineDynamicAssembly(new System.Reflection.AssemblyName("MadeAtRunTime"), System.Reflection.Emit.AssemblyBuilderAccess.Run);
        var refused = Thrown<ArgumentException>(() => fonts.AddResources(dynamic));
        Assert.StartsWith("The assembly MadeAtRunTime is a dynamic assembly, one that is made while the program runs. It has no embedded resources to register.", refused.Message);
        Equal("assembly", refused.ParamName);
        Assert.Equal(BuiltInNames, fonts.FamilyNames);
    }

    // ---- names that are not styles, and fonts that every computer has -------------------------

    [Fact]
    public static void ANameThatGoesOnWithOtherWordsThanAStyleIsAnotherFamily()
    {
        var fonts = Collection(TestFonts.Renamed(TestFonts.Small(), "Reed", "Regular"));
        const string rest = "\nRegistered families: Arimo, Courier, Cousine, Helvetica, Reed, Times, Tinos.\n";

        // "Helvetica Neue" is not a face that Helvetica lacks. It is a family that is not here.
        var thrown = Thrown<PdfFontNotFoundException>(() => fonts.GetFamily("Helvetica Neue"));
        Assert.StartsWith("The font family \"Helvetica Neue\" is not in this font collection. Did you mean \"Helvetica\"?" + rest, thrown.Message);
        Equal("Helvetica", thrown.ClosestName);
        foreach (string name in new[] { "Reed Display", "Reed Pro", "Reed Mono 12", "Courier Prime", "Times Ten", "Reed Sans Bold", "Arimo Nerd Font" })
        {
            thrown = Thrown<PdfFontNotFoundException>(() => fonts.GetFamily(name));
            Assert.StartsWith($"The font family \"{name}\" is not in this font collection. Did you mean \"{name.Split(' ')[0]}\"?" + rest, thrown.Message);
            Assert.DoesNotContain("it has no face", thrown.Message);
        }
        // What follows the family is a style when it is made of the words styles are made of, however they are written.
        foreach (string style in new[] { "Bold", "Light Italic", "SemiBold", "Semi Bold Condensed", "ExtraLight", "extra-bold oblique", "Black", "Medium", "Thin", "Narrow Bold", "DemiBold Italic", "Book" })
        {
            thrown = Thrown<PdfFontNotFoundException>(() => fonts.GetFamily("Reed " + style));
            Assert.StartsWith($"The font \"Reed {style}\" is not in this font collection. The family \"Reed\" is, but it has no face called \"{style}\": its faces are Regular.", thrown.Message);
            Equal("Reed", thrown.ClosestName);
        }

        // Arial, Times New Roman and Courier New are on most computers and in most settings files. None is
        // registered here. The error says so, with the built-in font that has the same widths; nothing is put in
        // the place of the font that was asked for.
        (string Asked, string Installed, string BuiltIn)[] wellKnown =
        [
            ("Courier New Bold", "Courier New", "Cousine"), ("Arial Italic", "Arial", "Arimo"), ("arial-bolditalic", "Arial", "Arimo"),
            ("Times New Roman Bold Italic", "Times New Roman", "Tinos"), ("ArialMT", "Arial", "Arimo"), ("Arial-BoldMT", "Arial", "Arimo"),
            ("TimesNewRomanPSMT", "Times New Roman", "Tinos"), ("TimesNewRomanPS-BoldItalicMT", "Times New Roman", "Tinos"), ("CourierNewPS-ItalicMT", "Courier New", "Cousine"),
            ("Courier New Regular", "Courier New", "Cousine"),
        ];
        foreach (var (asked, installed, builtIn) in wellKnown)
        {
            thrown = Thrown<PdfFontNotFoundException>(() => fonts.GetFamily(asked));
            Assert.StartsWith($"The font \"{asked}\" is not in this font collection: {installed} is not registered. \"{builtIn}\", which comes with NuxPdf, has the same character widths as {installed}." + rest, thrown.Message);
            Equal(builtIn, thrown.ClosestName);
            True(!fonts.TryGetFamily(asked, out _), $"\"{asked}\" is not found: the built-in font is not given in its place");
        }
        thrown = Thrown<PdfFontNotFoundException>(() => fonts.GetFamily("Courier New"));
        Assert.StartsWith("The font family \"Courier New\" is not in this font collection. \"Cousine\", which comes with NuxPdf, has the same character widths as Courier New." + rest, thrown.Message);
        // Other fonts that start with these names have other widths, and nothing is said about widths.
        foreach (string name in new[] { "Arial Narrow", "Arial Black", "Arial Unicode MS", "Arial Rounded MT Bold", "Courier New Baltic" })
            Assert.DoesNotContain("character widths", Thrown<PdfFontNotFoundException>(() => fonts.GetFamily(name)).Message);

        // When the application has registered an Arial of its own, Arial is a family like any other.
        var own = Collection(TestFonts.Renamed(TestFonts.Small(), "Arial", "Regular"));
        thrown = Thrown<PdfFontNotFoundException>(() => own.GetFamily("Arial Bold Italic"));
        Assert.StartsWith("The font \"Arial Bold Italic\" is not in this font collection. The family \"Arial\" is, but it has no face called \"Bold Italic\": its faces are Regular.", thrown.Message);
        Equal("Arial-Regular", own.GetFace("Arial").Name);
    }

    [Fact]
    public static void AFileThatWasLeftOutCanStillBeMadeAndTakenApartUntilVersion1()
    {
        var one = PdfSkippedFontFile.Of("a.ttf", "It is empty.");
        Equal("PdfSkippedFontFile { Source = a.ttf, Reason = It is empty. }", one.ToString());
        True(one == PdfSkippedFontFile.Of("a.ttf", "It is empty.") && one != PdfSkippedFontFile.Of("b.ttf", "It is empty.") && one != PdfSkippedFontFile.Of("a.ttf", ""), "compared by value");
#pragma warning disable CS0618 // What goes in version 1.0.0 is what is tried here.
        var (source, reason) = one;
        True(one.Equals(new PdfSkippedFontFile(source, reason)) && one.GetHashCode() == new PdfSkippedFontFile(source, reason).GetHashCode(), "taken apart and made again");
#pragma warning restore CS0618
    }
}
