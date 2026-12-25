using System.Text;
using NuxPdf;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// NUXPDF-103. Three things that strict mode accepted and the default mode repaired without a word, or passed on
/// to the file that was saved: a page whose content is no stream, a number too large for a reader of PDF, and an
/// object that is only a reference to another, for more of them in a row than are followed or round in a circle.
/// </summary>
public static partial class DamagedFileTests
{
    /// <summary>A file of one page, object 3, with these entries besides its own; its content is object 4, and more objects follow from 5.</summary>
    private static byte[] PageWith(string entries, params string[] more) => RawPdf.Build("/Root 1 0 R",
        new[] { Catalog, Pages, $"<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 300] {entries}>>", Content }.Concat(more).ToArray());

    private static void Merged(PdfDocument doc) => PdfDocument.Merge(doc).ToArray();
    private static void DrawnOn(PdfDocument doc) => doc.Pages[0].CreateGraphics();

    public static TheoryData<string> WaysToReachAPage => new() { "save", "merge", "draw" };

    private static Action<PdfDocument> Way(string way) => way switch { "save" => Save, "merge" => Merged, _ => DrawnOn };

    /// <summary>The file that is saved after a repair, opened without repair. It is kept for the checker that CI runs.</summary>
    private static PdfDocument SavedAfterRepair(PdfDocument doc) => PdfDocument.Open(TestOutput.Record(doc.ToArray()), Strict);

    // ---- the content of a page ---------------------------------------------------------------------------

    private static string NoContent(string what) =>
        $"What page 1 (object 3) names as its content (/Contents) is {what}, where a stream or an array of streams has to stand. The page has no content, and is saved without the entry.";

    public static TheoryData<string, string, string> ContentThatIsNoStream()
    {
        var data = new TheoryData<string, string, string>();
        foreach (string way in WaysToReachAPage)
        {
            data.Add("7", "a number", way);
            data.Add("5 0 R", "a dictionary", way);
            data.Add("<</A 1>>", "a dictionary", way);
            data.Add("/Name", "a name", way);
            data.Add("(BT ET)", "a string", way);
            data.Add("true", "a truth value", way);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(ContentThatIsNoStream))]
    public static void APageWhoseContentIsNoStreamLosesItAndIsReported(string contents, string what, string way)
    {
        byte[] file = PageWith($"/Contents {contents}", "<</A 1>>");
        var doc = Repaired(file, Way(way), W(PdfWarningKind.ObjectRepaired, NoContent(what), obj: 3));

        var saved = SavedAfterRepair(doc);
        // Drawing put its own content there, and nothing else is on the page.
        if (way == "draw") Assert.DoesNotContain("Hello", ContentOf(saved.Pages[0]));
        else True(!saved.Pages[0].Dictionary.ContainsKey("Contents"), "the page is saved without the entry");
    }

    private static string NotAllStreams(string which, string first, bool one = true) =>
        $"The array that page 1 (object 3) names as its content (/Contents) has to hold streams, and {which} something else: {first}. "
        + (one ? "It was taken out of the array, so what it should have held is missing from the page." : "They were taken out of the array, so what they should have held is missing from the page.");

    public static TheoryData<string, string, string> ContentArraysWithSomethingElse()
    {
        var data = new TheoryData<string, string, string>();
        foreach (string way in WaysToReachAPage)
        {
            data.Add("[4 0 R 5 0 R]", NotAllStreams("one of its entries is", "entry 2 is a dictionary"), way);
            // Null is no fault, and is not counted as one.
            data.Add("[null 4 0 R 99 0 R 7]", NotAllStreams("one of its entries is", "entry 4 is a number"), way);
            data.Add("[7 4 0 R (x) /N]", NotAllStreams("3 of its 4 entries are", "the first of them, entry 1, is a number", one: false), way);
            // The array itself can be an object, as it is in many files.
            data.Add("6 0 R", NotAllStreams("one of its entries is", "entry 1 is an array"), way);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(ContentArraysWithSomethingElse))]
    public static void AContentArrayKeepsItsStreamsAndWhatElseItHoldsIsReported(string contents, string message, string way)
    {
        byte[] file = PageWith($"/Contents {contents}", "<</A 1>>", "[[4 0 R] 4 0 R]");
        var doc = Repaired(file, Way(way), W(PdfWarningKind.ObjectRepaired, message, obj: 3));

        var page = SavedAfterRepair(doc).Pages[0];
        Assert.Contains(Drawn, ContentOf(page));
        True(page.Dictionary.GetArray("Contents")!.Items.TrueForAll(item => item.Resolve() is PdfStream), "what is saved holds streams only");
    }

    [Fact]
    public static void AContentArrayThatStrictModeRefusedIsRefusedByEveryLaterUseOfThePagesThatNameIt()
    {
        // Two pages name the same array. What is refused for one is refused again, for it and for the other.
        byte[] file = RawPdf.Build("/Root 1 0 R", Catalog, "<</Type /Pages /Kids [3 0 R 7 0 R] /Count 2 /MediaBox [0 0 200 300]>>",
            "<</Type /Page /Parent 2 0 R /Contents 6 0 R>>", Content, "<</A 1>>", "[4 0 R 5 0 R]", "<</Type /Page /Parent 2 0 R /Contents 6 0 R>>");
        var doc = PdfDocument.Open(file, Strict);
        foreach (int page in new[] { 0, 0, 1, 1, 0 })
            Assert.Contains("names as its content (/Contents) has to hold streams", Assert.Throws<PdfFormatException>(() => doc.Pages[page].CreateGraphics()).Message);
        True(doc.AsOpened, "nothing was changed");
        Assert.Contains("has to hold streams", Assert.Throws<PdfFormatException>(() => PdfDocument.Merge(doc)).Message);
        Assert.Contains("has to hold streams", Assert.Throws<PdfFormatException>(() => doc.ToArray()).Message);
    }

    [Theory]
    [InlineData("")]                        // none
    [InlineData("/Contents null")]
    [InlineData("/Contents 99 0 R")]        // an object the file does not have, which is null
    [InlineData("/Contents []")]
    [InlineData("/Contents 4 0 R")]
    [InlineData("/Contents [4 0 R]")]
    [InlineData("/Contents [4 0 R 4 0 R]")]
    [InlineData("/Contents 5 0 R")]         // the array as an object of its own
    public static void APageWithoutContentOrWithStreamsIsInOrder(string entries)
    {
        byte[] file = PageWith(entries, "[4 0 R]");
        foreach (var reach in new[] { Save, Merged, DrawnOn })
        {
            reach(PdfDocument.Open(file, Strict));
            var doc = PdfDocument.Open(file);
            reach(doc);
            doc.ToArray();
            Equal(0, doc.Warnings.Count, "Warnings: " + string.Join(" | ", doc.Warnings));
        }
    }

    [Theory]
    [InlineData("[null 4 0 R]")]
    [InlineData("[4 0 R 99 0 R]")]          // an object the file does not have, which is null
    [InlineData("[null 4 0 R null 99 0 R]")]
    [InlineData("[null]")]
    [InlineData("5 0 R")]                   // the array as an object of its own
    public static void NullInAnArrayOfContentIsNoFaultAndIsTakenOutWithoutAWord(string contents)
    {
        // Null, also as a reference to an object that is not there, is nothing (ISO 32000-1, 7.3.10), in an array
        // as where one stream stands. Other programs complain about it in a file, so it is not saved.
        byte[] file = PageWith($"/Contents {contents}", "[null 4 0 R 98 0 R]");
        foreach (var reach in new[] { Save, Merged, DrawnOn })
            foreach (var mode in new[] { Strict, new PdfOpenOptions() })
            {
                var doc = PdfDocument.Open(file, mode);
                reach(doc);
                Equal(0, doc.Warnings.Count, "Warnings: " + string.Join(" | ", doc.Warnings));
                var page = SavedAfterRepair(doc).Pages[0];
                True(page.Dictionary.Get("Contents")!.Resolve() is PdfArray { } list && list.Items.TrueForAll(item => item.Resolve() is PdfStream), "what is saved holds streams only");
                if (contents != "[null]") Assert.Contains(Drawn, ContentOf(page));
            }
    }

    [Fact]
    public static void WhatLookingAtTheContentOfPagesCostsGoesByThePagesAndTheEntries()
    {
        // Counted, which no busy machine changes. A file can give every page the same fault, and one array to all.
        // The shared array is short enough to be gone through for every page (NUXPDF-169).
        const int Count = 3000, Shared = 300;
        byte[] Pages(string contents, params string[] more) => RawPdf.Build("/Root 1 0 R",
            [Catalog, $"<</Type /Pages /Kids [{string.Join(' ', Enumerable.Range(0, Count).Select(k => 5 + k + " 0 R"))}] /Count {Count} /MediaBox [0 0 200 300]>>", Content, more.Length > 0 ? more[0] : "null",
                .. Enumerable.Range(0, Count).Select(_ => $"<</Type /Page /Parent 2 0 R /Contents {contents}>>")]);
        string shared = $"[{string.Join(' ', Enumerable.Repeat("3 0 R", Shared))} 7]";

        foreach (var (file, steps, warnings) in new[] { (Pages("7"), 2L * Count, Count), (Pages("[3 0 R 7]"), 4L * Count, Count), (Pages("4 0 R", shared), Count + Shared + 1, 1), (Pages("3 0 R"), Count, 0) })
            foreach (var reach in new Action<PdfDocument>[] { Save, Merged, doc => { foreach (var page in doc.Pages) page.CreateGraphics(); }, doc => { var into = new PdfDocument(); for (int i = 0; i < Count; i++) into.ImportPages(doc, i, 1); } })
            {
                var doc = PdfDocument.Open(file);
                reach(doc);
                // A page looked at, each entry of an array looked at, and the pages counted through once for the
                // numbers in the messages. It was every page for every page, and every entry for every page.
                Equal(steps, doc.ContentChecks, "steps:");
                // Once looked at, a page is not looked at again.
                foreach (var page in doc.Pages) page.CreateGraphics();
                doc.ToArray();
                Equal(steps, doc.ContentChecks, "steps after more is done with the pages:");
                // The list of warnings holds so many and says that there were more.
                Equal(Math.Min(warnings, PdfWarningLog.Limit + 1), doc.Warnings.Count, "warnings:");
            }
    }

    [Fact]
    public static void ADrawingSurfaceThatIsRefusedLeavesTheDocumentAsItWasOpened()
    {
        var doc = PdfDocument.Open(PageWith("/Contents 7"), Strict);
        Assert.Throws<PdfFormatException>(() => doc.Pages[0].CreateGraphics());
        True(doc.AsOpened, "nothing was drawn, so nothing has changed");
        // One that is given does change it.
        var other = PdfDocument.Open(PageWith("/Contents 4 0 R"), Strict);
        other.Pages[0].CreateGraphics();
        True(!other.AsOpened, "a page that is drawn on is not as it was opened");
    }

    [Fact]
    public static void ContentThatIsNoStreamIsFoundWhenThePageIsUsedAndNotWhenTheFileIsOpened()
    {
        // Opening reads the pages, not what they name as their content: that would be an object more for each page.
        byte[] file = PageWith("/Contents 5 0 R", "<</A 1>>");
        var lax = PdfDocument.Open(file);
        Equal(0, lax.Warnings.Count, "Warnings after opening:");
        _ = lax.Pages[0].Width;
        Equal(0, lax.Warnings.Count, "and after reading the size of the page:");

        var strict = PdfDocument.Open(file, Strict);
        // Each of the three refuses, and goes on refusing: the page is not taken for checked after the first time.
        for (int round = 0; round < 2; round++)
        {
            Assert.Equal(NoContent("a dictionary") + StrictAdvice, Assert.Throws<PdfFormatException>(() => strict.Pages[0].CreateGraphics()).Message);
            Assert.Equal(NoContent("a dictionary") + StrictAdvice, Assert.Throws<PdfFormatException>(() => new PdfDocument().ImportPages(strict)).Message);
            Assert.Equal(NoContent("a dictionary") + StrictAdvice, Assert.Throws<PdfFormatException>(() => strict.ToArray()).Message);
        }
    }

    [Fact]
    public static void ContentThatIsNoStreamIsReportedOnceAndForTheFileItIsIn()
    {
        byte[] file = PageWith("/Contents [4 0 R 5 0 R]", "<</A 1>>");
        var source = PdfDocument.Open(file);
        var target = new PdfDocument();
        target.ImportPages(source);
        target.ImportPages(source);
        using (var g = source.Pages[0].CreateGraphics()) g.DrawLine(PdfPen.Black(), 0, 0, 10, 10);
        source.ToArray();
        source.ToArray();

        Equal(1, source.Warnings.Count, "Warnings of the file: " + string.Join(" | ", source.Warnings));
        Equal(0, target.Warnings.Count, "Warnings of the document its pages went into:");
        var copies = SavedAfterRepair(target);
        Equal(2, copies.Pages.Count);
        foreach (var page in copies.Pages) Equal(Drawn + "\n", ContentOf(page));
    }

    [Fact]
    public static void AFormIsNotFlattenedOnAPageWhoseContentIsNoStreamInStrictMode()
    {
        // Flattening draws on the pages. It reads what it needs first, so that nothing is changed when it refuses:
        // here the first page is in order and the second names a number as its content.
        string Field(int number, int page) =>
            $"<</Type /Annot /Subtype /Widget /FT /Tx /T (f{number}) /F 4 /Rect [0 0 100 20] /V (old) /AP <</N 8 0 R>> /P {page} 0 R>>";
        byte[] file = RawPdf.Build("/Root 1 0 R",
            "<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [6 0 R 7 0 R]>>>>",
            "<</Type /Pages /Kids [3 0 R 5 0 R] /Count 2>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Resources <<>> /Contents 4 0 R /Annots [6 0 R]>>", Content,
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Resources <<>> /Contents 7 /Annots [7 0 R]>>",
            Field(1, 3), Field(2, 5),
            RawPdf.Stream("/Type /XObject /Subtype /Form /BBox [0 0 100 20]", Encoding.ASCII.GetBytes("BT (old) Tj ET")));
        string fault = "What page 2 (object 5) names as its content (/Contents) is a number, where a stream or an array of streams has to stand. The page has no content, and is saved without the entry.";

        var strict = PdfDocument.Open(file, Strict);
        Assert.Equal(fault + StrictAdvice, Assert.Throws<PdfFormatException>(() => strict.Form!.Flatten()).Message);
        Equal(2, strict.Form!.Fields.Count, "the fields after the refusal:");
        True(strict.Pages.All(page => page.Dictionary.Get("Annots") is not null), "and no page has lost its widget");
        Equal(Drawn + "\n", ContentOf(strict.Pages[0]), "nor has anything been drawn on the first:");

        var lax = PdfDocument.Open(file);
        lax.Form!.Flatten();
        Assert.Equal(fault, Assert.Single(lax.Warnings).Message);
        var saved = SavedAfterRepair(lax);
        Assert.Contains(Drawn, ContentOf(saved.Pages[0]));
        Assert.Contains(" Do Q", ContentOf(saved.Pages[1]));
    }

    // ---- numbers ---------------------------------------------------------------------------------------

    private const string LargestFloat = "340282346638528859811704183484516925440";
    private const string NoExponent = "is written with an exponent, which PDF does not have";
    private const string NoWholeNumber = "is beyond the whole numbers that NuxPdf and other programs hold, -9,223,372,036,854,775,808 to 9,223,372,036,854,775,807";
    private const string NoReal = "is beyond the largest real number that a PDF may hold, 3403 followed by 35 noughts either way";
    private const string AsItStands = "It is read as the number it stands for, and saved without the exponent.";
    private const string AsAReal = "It is read as a real number, and saved as one, with a decimal point.";
    private const string AsTheLargest = "It is read as the largest number that 32 bits hold, " + LargestFloat + ", and saved as that.";
    private const string StandsForMore = "The number it stands for is beyond the largest real number that a PDF may hold, 3403 followed by 35 noughts either way, so it is read as the largest number that 32 bits hold, " + LargestFloat + ", and saved as that.";

    private static string NotANumberOfAPdf(string written, int at, string what, string read, string where = " in object 3") =>
        $"The number '{written}' at byte {at}{where} {what}. {read}";

    [Theory]
    // An exponent, which PDF does not have and some programs write: the number is the one it stands for.
    [InlineData("1e2", NoExponent, AsItStands, "100")]
    [InlineData("1.5e-5", NoExponent, AsItStands, "0.000015")]
    [InlineData("1e18", NoExponent, AsItStands, "1000000000000000000")]
    [InlineData("-9.2e18", NoExponent, AsItStands, "-9200000000000000000")]
    [InlineData("+1e19", NoExponent, AsItStands, "10000000000000000000.0")]
    [InlineData("-1E19", NoExponent, AsItStands, "-10000000000000000000.0")]
    [InlineData("1e30", NoExponent, AsItStands, "1000000000000000019884624838656.0")]
    [InlineData("1e300", NoExponent, StandsForMore, LargestFloat + ".0")]
    [InlineData("-1e308", NoExponent, StandsForMore, "-" + LargestFloat + ".0")]
    // A whole number of more digits than 64 bits hold. Without a decimal point it would be saved as one again.
    [InlineData("9223372036854775808", NoWholeNumber, AsAReal, "9223372036854775808.0")]            // 2 to the power of 63
    [InlineData("-9223372036854775809", NoWholeNumber, AsAReal, "-9223372036854775808.0")]
    [InlineData("99999999999999999999", NoWholeNumber, AsAReal, "100000000000000000000.0")]
    [InlineData("-340282346638528859811704183484516925440", NoWholeNumber, AsAReal, "-" + LargestFloat + ".0")]
    [InlineData("340300000000000000000000000000000000000", NoWholeNumber, AsAReal, "340299999999999993642572978492905881600.0")]
    [InlineData("1000000000000000000000000000000000000000", NoWholeNumber, StandsForMore, LargestFloat + ".0")]
    // A real number beyond the largest that the format allows.
    [InlineData("340300000000000100000000000000000000000.", NoReal, AsTheLargest, LargestFloat + ".0")]
    [InlineData("350000000000000000000000000000000000000.0", NoReal, AsTheLargest, LargestFloat + ".0")]
    [InlineData("-1000000000000000000000000000000000000000.5", NoReal, AsTheLargest, "-" + LargestFloat + ".0")]
    public static void ANumberThatAPdfMayNotHoldKeepsItsValueAsFarAsThatGoesAndIsReported(string written, string what, string read, string saved)
    {
        byte[] file = PageWith($"/Contents 4 0 R /Piece [{written}]");
        int at = At(file, "/Piece") + 8;
        // The page is read when the file is opened, so that is when it is found.
        var doc = Repaired(file, _ => { }, W(PdfWarningKind.ObjectRepaired, NotANumberOfAPdf(written.Length > 40 ? written[..40] + "..." : written, at, what, read), obj: 3, offset: at));

        // Before NUXPDF-103 it was saved as a whole number of up to 301 digits, which other programs refuse.
        doc.CompressObjects = false;
        byte[] first = TestOutput.Record(doc.ToArray());
        Assert.Contains($"/Piece [{saved}]", Text(first));
        // What is saved is a number of a PDF, and is read back as the number it is.
        var again = PdfDocument.Open(first, Strict);
        Equal(((PdfNumber)doc.Pages[0].Dictionary.GetArray("Piece")![0]).Value, ((PdfNumber)again.Pages[0].Dictionary.GetArray("Piece")![0]).Value);
        again.CompressObjects = false;
        Assert.Contains($"/Piece [{saved}]", Text(again.ToArray()));
    }

    [Theory]
    [InlineData("1e400")]
    [InlineData("-1e999")]
    [InlineData("+Infinity")]
    public static void WhatIsMoreThanAnyNumberIsReadAsNoughtAsItAlwaysWas(string written)
    {
        // Such a page size made the page one of US Letter before, with what it shows in view, and still does.
        string shown = written.Length > 40 ? written[..40] + "..." : written;
        byte[] file = PageWith($"/Contents 4 0 R /Piece [{written}]");
        int at = At(file, "/Piece") + 8;
        var doc = Repaired(file, _ => { }, W(PdfWarningKind.ObjectRepaired, $"'{shown}' at byte {at} in object 3 starts like a number and is none. It is read as 0.", obj: 3, offset: at));
        doc.CompressObjects = false;
        Assert.Contains("/Piece [0]", Text(doc.ToArray()));
    }

    [Fact]
    public static void ANumberOfManyDigitsIsCutInItsMessage()
    {
        string written = "1" + new string('0', 300);
        byte[] file = PageWith($"/Contents 4 0 R /Piece {written}");
        var doc = PdfDocument.Open(file);
        Assert.Equal(NotANumberOfAPdf("1" + new string('0', 39) + "...", At(file, "/Piece") + 7, NoWholeNumber, StandsForMore), Assert.Single(doc.Warnings).Message);
    }

    [Theory]
    // Whole numbers, up to what 64 bits hold either way.
    [InlineData("0", "0")]
    [InlineData("-7", "-7")]
    [InlineData("+7", "7")]
    [InlineData("2147483648", "2147483648")]
    [InlineData("4294967295", "4294967295")]
    [InlineData("-2147483649", "-2147483649")]
    [InlineData("9007199254740992", "9007199254740992")]
    [InlineData("9223372036854775807", "9223372036854775807")]
    [InlineData("-9223372036854775808", "-9223372036854775808")]
    // Real numbers, saved as before.
    [InlineData("0.5", "0.5")]
    [InlineData("-.5", "-0.5")]
    [InlineData("4.", "4")]
    [InlineData("123456.789012", "123456.789012")]
    [InlineData("0.000001", "0.000001")]
    // Real numbers from 2 to the power of 63 on, up to the largest that the format allows (ISO 32000-1, annex C):
    // a box that is to hold everything is written with them. They were saved without the decimal point, as whole
    // numbers of up to 39 digits, which other programs refuse.
    [InlineData("9223372036854775807.5", "9223372036854775808.0")]
    [InlineData("9223372036854775808.0", "9223372036854775808.0")]
    [InlineData("-9223372036854775808.0", "-9223372036854775808.0")]
    [InlineData("1000000000000000000000000000000.5", "1000000000000000019884624838656.0")]
    [InlineData("123456789012345678901234567890.123", "123456789012345677877719597056.0")]
    [InlineData("340282346638528859811704183484516925440.0", LargestFloat + ".0")]
    [InlineData("-340282346638528859811704183484516925440.", "-" + LargestFloat + ".0")]
    // As it is often written, in eight digits, and the limit as the standard gives it, in four.
    [InlineData("340282350000000000000000000000000000000.0", "340282349999999991754788743781432688640.0")]
    [InlineData("-340300000000000000000000000000000000000.0", "-340299999999999993642572978492905881600.0")]
    public static void ANumberOfAPdfIsReadWithoutAWordInStrictModeToo(string written, string saved)
    {
        byte[] file = PageWith($"/Contents 4 0 R /Piece [{written}]");
        var doc = PdfDocument.Open(file, Strict);
        doc.CompressObjects = false;
        byte[] first = TestOutput.Record(doc.ToArray());
        Assert.Contains($"/Piece [{saved}]", Text(first));
        Equal(0, doc.Warnings.Count);
        // And it is read back as the number it is.
        var again = PdfDocument.Open(first, Strict);
        Equal(((PdfNumber)doc.Pages[0].Dictionary.GetArray("Piece")![0]).Value, ((PdfNumber)again.Pages[0].Dictionary.GetArray("Piece")![0]).Value);
    }

    [Fact]
    public static void AFormWhoseBoxIsTheLargestThatTheFormatAllowsIsStillShown()
    {
        // What a page shows through such a form is lost if its box is read as nothing: NUXPDF-103 as it first was.
        const string Box = "[-340282346638528859811704183484516925440.0 -340282346638528859811704183484516925440.0 340282346638528859811704183484516925440.0 340282346638528859811704183484516925440.0]";
        byte[] file = RawPdf.Build("/Root 1 0 R", Catalog, Pages,
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 300] /UserUnit 1.5 /Resources <</XObject <</F 5 0 R>>>> /Contents 4 0 R>>",
            RawPdf.Stream("", "/F Do"u8.ToArray()),
            RawPdf.Stream($"/Type /XObject /Subtype /Form /BBox {Box} /Matrix [1 0 0 1 0 0]", Encoding.ASCII.GetBytes(Drawn)));
        foreach (var way in new Func<PdfDocument, byte[]>[] { doc => doc.ToArray(), doc => PdfDocument.Merge(doc).ToArray() })
        {
            var doc = PdfDocument.Open(file, Strict);
            var made = way(doc);
            Equal(0, doc.Warnings.Count);
            var saved = PdfDocument.Open(TestOutput.Record(made), Strict);
            var form = (PdfStream)saved.Pages[0].Dictionary.GetDict("Resources")!.GetDict("XObject")!.Get("F")!.Resolve();
            Assert.Equal(new[] { -(double)float.MaxValue, -(double)float.MaxValue, float.MaxValue, float.MaxValue }, Enumerable.Range(0, 4).Select(form.Dictionary.GetArray("BBox")!.Number).ToArray());
        }
    }

    public static TheoryData<string, string, string, string, bool> NumbersInWhatSaysWhereTheObjectsAre()
    {
        var data = new TheoryData<string, string, string, string, bool>();
        foreach (string number in new[] { "99999999999999999999", "1e30", "1e300" })
        {
            // A cross-reference stream: how many objects, which ones, how wide its fields are, where an older one is.
            data.Add("stream", "/Size 6", $"/Size {number}", number, true);
            data.Add("stream", "/W [1 4 2]", $"/W [{number} 4 2]", number, true);
            data.Add("stream", "/W [1 4 2]", $"/W [1 {number} 2]", number, true);
            data.Add("stream", "/W [1 4 2]", $"/W [1 4 {number}]", number, true);
            data.Add("stream", "/Root 1 0 R", $"/Root 1 0 R /Index [0 {number}]", number, true);
            data.Add("stream", "/Root 1 0 R", $"/Root 1 0 R /Index [{number} 6]", number, true);
            data.Add("stream", "/Root 1 0 R", $"/Root 1 0 R /Prev {number}", number, true);
            // A table and its trailer.
            data.Add("table", "/Root 1 0 R", $"/Root 1 0 R /Prev {number}", number, true);
            data.Add("table", "/Root 1 0 R", $"/Root 1 0 R /XRefStm {number}", number, true);
            data.Add("table", "/Size 5", $"/Size {number}", number, false);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(NumbersInWhatSaysWhereTheObjectsAre))]
    public static void ANumberThatAPdfMayNotHoldInWhatSaysWhereTheObjectsAreLeavesTheFileReadable(string kind, string from, string to, string number, bool rebuilt)
    {
        // Such a number keeps its value, so what it stands in is as unusable as it was before NUXPDF-103, and the
        // objects are found by reading through the file. Read as 0 it looked usable, and the file was refused.
        byte[] good = kind == "stream" ? ModernFile(new[] { (1, Catalog), (2, Pages), (3, Page), (4, Content) }) : RawPdf.Build("/Root 1 0 R", Catalog, Pages, Page, Content);
        byte[] file = Edit(good, from, to);
        var doc = PdfDocument.Open(file);
        doc.ToArray();
        Assert.Equal(rebuilt ? [PdfWarningKind.ObjectRepaired, PdfWarningKind.CrossReferenceRebuilt] : new[] { PdfWarningKind.ObjectRepaired }, doc.Warnings.Select(w => w.Kind).ToArray());
        Assert.StartsWith($"The number '{number}' at byte {At(file, number)}", doc.Warnings[0].Message);
        var saved = SavedAfterRepair(doc);
        Equal(1, saved.Pages.Count);
        Equal(Drawn + "\n", ContentOf(saved.Pages[0]));
        Assert.Throws<PdfFormatException>(() => PdfDocument.Open(file, Strict));
    }

    [Fact]
    public static void ANumberWithAnExponentInAnObjectStreamIsReportedWhenItsObjectIsAskedFor()
    {
        // All objects of an object stream are read when the first is. What is wrong with one waits for that one.
        byte[] file = ModernFile(
            new[]
            {
                (1, Catalog), (2, Pages),
                (3, "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 300] /Contents 4 0 R /PieceA 5 0 R /PieceB 7 0 R>>"), (4, Content),
                (6, ObjectStream(true, (5, "(first)"), (7, "[1 1e30]"))),
            },
            new[] { (5, 6, 0), (7, 6, 1) });
        var doc = PdfDocument.Open(file);
        True(doc.Pages[0].Dictionary.Get("PieceA") is PdfString, "the first object of the stream is read");
        Equal(0, doc.Warnings.Count, "Warnings before the second is asked for:");

        Repaired(file, Save,
            W(PdfWarningKind.ObjectRepaired, NotANumberOfAPdf("1e30", 19, NoExponent, AsItStands, " of the unpacked data of object stream 6 in object 7"), obj: 7));
    }

    [Fact]
    public static void ANumberInAnObjectThatALaterSaveReplacedIsNotRead()
    {
        // A file that was changed and saved by adding to its end keeps what it had before. Only what counts is read.
        byte[] first = PageWith("/Contents 4 0 R /Piece 5 0 R", "[1e300 99999999999999999999]");
        var text = new StringBuilder(Text(first));
        int changed = text.Length;
        text.Append("5 0 obj\n[1 2]\nendobj\n");
        int table = text.Length;
        text.Append($"xref\n5 1\n{changed:D10} 00000 n \ntrailer\n<</Size 6 /Root 1 0 R /Prev {At(first, "xref\n")}>>\nstartxref\n{table}\n%%EOF\n");
        byte[] file = Encoding.Latin1.GetBytes(text.ToString());

        var doc = PdfDocument.Open(file, Strict);
        Assert.Contains("/Piece 5 0 R", Text(first));
        doc.CompressObjects = false;
        Assert.Contains("[1 2]", Text(TestOutput.Record(doc.ToArray())));
        // The file as it was before that save has the damage.
        Assert.Throws<PdfFormatException>(() => PdfDocument.Open(first, Strict).ToArray());
    }

    [Fact]
    public static void ANumberInTheContentOfAPageIsNotRead()
    {
        // The content of a page is copied as it is. What it says is not checked, by either mode.
        byte[] content = Encoding.ASCII.GetBytes("1e300 0 m 99999999999999999999 5 l S");
        byte[] file = RawPdf.Build("/Root 1 0 R", Catalog, Pages, Page, RawPdf.Stream("", content));
        var doc = PdfDocument.Open(file, Strict);
        var merged = PdfDocument.Open(PdfDocument.Merge(doc).ToArray(), Strict);
        Assert.Equal(content, ((PdfStream)merged.Pages[0].Dictionary.Get("Contents")!).Decode());
        Equal(0, doc.Warnings.Count);
    }

    // ---- an object that is only a reference to another -----------------------------------------------------

    /// <summary>A page that names object 5, the first of so many objects that are each only a reference to the next; a dictionary follows them.</summary>
    private static byte[] Chain(int references, string named = "/Contents 4 0 R /Piece 5 0 R", string last = "<</End (reached)>>") =>
        PageWith(named, Enumerable.Range(6, references).Select(next => $"{next} 0 R").Append(last).ToArray());

    private static string TooManyInARow(int number) =>
        $"Object {number} is treated as null, so what it stood for is missing from the document: it is only a reference to another object, which is one again, and so on through 64 objects or more. No real file has that, and NuxPdf does not follow them further.";

    private static string InACircle(int number, string way) =>
        $"Object {number} is treated as null, so what it stood for is missing from the document: it is only a reference to another object, and following such references leads round in a circle ({way}), so there is no object at the end. The others in the circle are treated as null too.";

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(63)]
    public static void AReferenceIsFollowedThroughSixtyThreeObjectsThatAreOnlyReferences(int references)
    {
        byte[] file = Chain(references);
        foreach (var options in new[] { Strict, new PdfOpenOptions() })
        {
            var doc = PdfDocument.Open(file, options);
            Equal("reached", doc.Pages[0].Dictionary.GetDict("Piece")?.GetText("End"));
            Merged(doc);
            // What is saved has the object at the end of them still.
            Equal("reached", PdfDocument.Open(doc.ToArray(), Strict).Pages[0].Dictionary.GetDict("Piece")?.GetText("End"));
            Equal(0, doc.Warnings.Count);
        }
    }

    [Theory]
    [InlineData(64)]
    [InlineData(100)]
    public static void SixtyFourObjectsInARowThatAreOnlyReferencesAreNotFollowedAndThatIsReported(int references)
    {
        byte[] file = Chain(references);
        // Nothing of NuxPdf reads the entry, so it is found when the file is saved, or when its pages are copied.
        foreach (var reach in new[] { Save, Merged, doc => _ = doc.Pages[0].Dictionary.Get("Piece") })
        {
            var doc = Repaired(file, reach, W(PdfWarningKind.ObjectUnreadable, TooManyInARow(5), obj: 5));
            True(doc.Pages[0].Dictionary.Get("Piece") is null, "the object is null");
            True(SavedAfterRepair(doc).Pages[0].Dictionary.Get("Piece") is null, "and is saved as null");
        }
    }

    [Fact]
    public static void AnObjectNearEnoughToTheEndOfALongRowIsStillReached()
    {
        // 100 in a row, objects 5 to 104: object 5 is too far from the end, and object 42, the first of 63, is not.
        byte[] file = Chain(100, "/Contents 4 0 R /Far 5 0 R /Near 42 0 R");
        var doc = PdfDocument.Open(file);
        doc.ToArray();
        Assert.Equal(TooManyInARow(5), Assert.Single(doc.Warnings).Message);
        True(doc.Pages[0].Dictionary.Get("Far") is null, "the far one is null");
        Equal("reached", doc.Pages[0].Dictionary.GetDict("Near")?.GetText("End"));
    }

    public static TheoryData<string[], string> Circles => new()
    {
        { new[] { "5 0 R" }, "object 5" },
        { new[] { "6 0 R", "5 0 R" }, "object 5, then object 6" },
        { new[] { "6 0 R", "7 0 R", "8 0 R", "6 0 R" }, "object 5, then object 6, then object 7, then object 8" },
    };

    [Theory]
    [MemberData(nameof(Circles))]
    public static void ReferencesThatLeadRoundInACircleAreNullAndReported(string[] objects, string way)
    {
        byte[] file = PageWith("/Contents 4 0 R /Piece 5 0 R /Other 6 0 R", objects);
        foreach (var reach in new[] { Save, Merged, doc => _ = doc.Pages[0].Dictionary.Get("Piece") })
        {
            var doc = Repaired(file, reach, W(PdfWarningKind.ObjectUnreadable, InACircle(5, way), obj: 5));
            doc.ToArray();
            Equal(1, doc.Warnings.Count, "every object of the circle is null after the one warning: " + string.Join(" | ", doc.Warnings));
            var saved = SavedAfterRepair(doc);
            True(saved.Pages[0].Dictionary.Get("Piece") is null && saved.Pages[0].Dictionary.Get("Other") is null, "both are saved as null");
        }
    }

    [Fact]
    public static void ACircleOfMoreThanSixtyFourReferencesIsNotFollowedEither()
    {
        // 70 objects, the last of which leads back to the first. Seen from any of them it is a row without an end.
        byte[] file = Chain(69, last: "5 0 R");
        var doc = Repaired(file, Save, W(PdfWarningKind.ObjectUnreadable, TooManyInARow(5), obj: 5));
        True(SavedAfterRepair(doc).Pages[0].Dictionary.Get("Piece") is null, "it is saved as null");
    }

    [Fact]
    public static void ContentBehindTooManyReferencesIsMissingAndReported()
    {
        // The ticket's case: an object behind 100 references was not seen, and nothing said so.
        byte[] file = Chain(100, "/Contents 5 0 R", Content);
        foreach (var reach in new[] { Save, Merged, DrawnOn })
        {
            var doc = Repaired(file, reach, W(PdfWarningKind.ObjectUnreadable, TooManyInARow(5), obj: 5));
            SavedAfterRepair(doc);
        }
        // Behind 63 the content is there.
        Equal(Drawn + "\n", ContentOf(PdfDocument.Open(Chain(63, "/Contents 5 0 R", Content), Strict).Pages[0]));
    }

    [Fact]
    public static void ACircleIsReportedTheSameInAFileWhoseTableIsRebuilt()
    {
        // A rebuild reads every object to see what it is. What it reads then is not reported, and changes nothing.
        byte[] file = Edit(PageWith("/Contents 4 0 R /Piece 5 0 R", "6 0 R", "5 0 R"), "startxref", "startxrex");
        var doc = PdfDocument.Open(file);
        doc.ToArray();
        Equal(2, doc.Warnings.Count, "Warnings: " + string.Join(" | ", doc.Warnings));
        Equal(PdfWarningKind.CrossReferenceRebuilt, doc.Warnings[0].Kind);
        Assert.Equal(InACircle(5, "object 5, then object 6"), doc.Warnings[1].Message);
        SavedAfterRepair(doc);
    }

    [Fact]
    public static void ACircleThatARebuildComesUponIsReportedWhenItIsAskedForInEarnest()
    {
        // A rebuild reads each stream to see where it ends, and so follows what the stream gives as its length: here
        // a circle. What it reads while it only looks around is thrown away, so the circle is not made null there
        // without a word: it is reported when the stream is read for the document.
        string content = $"<</Length 5 0 R>>\nstream\n{Drawn}\nendstream";
        byte[] file = Edit(RawPdf.Build("/Root 1 0 R", Catalog, Pages, Page, content, "6 0 R", "5 0 R"), "startxref", "startxrex");
        var doc = PdfDocument.Open(file);
        Equal(1, doc.Warnings.Count, "Warnings after opening: " + string.Join(" | ", doc.Warnings));
        doc.ToArray();
        Assert.Equal(new[] { PdfWarningKind.CrossReferenceRebuilt, PdfWarningKind.ObjectUnreadable, PdfWarningKind.StreamLengthRepaired }, doc.Warnings.Select(w => w.Kind).ToArray());
        Assert.Equal(InACircle(5, "object 5, then object 6"), doc.Warnings[1].Message);
        Equal(Drawn + "\n", ContentOf(SavedAfterRepair(doc).Pages[0]));
    }

    [Fact]
    public static void ACircleThroughTwoFilesIsToldByTheFileThatIsAskedAndTheOtherIsLeftAsItIs()
    {
        // An object of one file can be given what an object of another is. Each file says what is wrong with its
        // own objects, and changes no object of the other.
        var one = PdfDocument.Open(Chain(1));
        var other = PdfDocument.Open(Chain(1));
        var ours = (PdfRef)one.Pages[0].Dictionary.Entries["Piece"];
        var theirs = (PdfRef)other.Pages[0].Dictionary.Entries["Piece"];
        ours.Value = theirs;
        theirs.Value = ours;

        True(ours.Resolve() is PdfNull, "the circle leads to nothing");
        Assert.Equal(InACircle(5, "object 5, then object 5"), Assert.Single(one.Warnings).Message);
        True(ours.Value is PdfNull, "the object of the file that was asked is null from now on");
        True(ReferenceEquals(theirs.Value, ours), "the object of the other file is as it was");
        Equal(0, other.Warnings.Count, "Warnings of the other file:");
    }

    [Theory]
    [InlineData(1)]         // 5 is 6, and 6 is 5 again
    [InlineData(65)]        // a row too long to follow
    public static void AnImportThatStrictModeRefusesIsRefusedEveryTimeAndBringsNothing(int references)
    {
        // The font of the page is an object that leads to none. The first import was refused and the second, into
        // the same document, went through: the page came without its font.
        string[] more = references == 1 ? ["6 0 R", "5 0 R"] : [.. Enumerable.Range(6, references).Select(next => $"{next} 0 R"), "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica>>"];
        byte[] file = PageWith("/Contents 4 0 R /Resources <</Font <</F1 5 0 R>>>>", more);
        var source = PdfDocument.Open(file, Strict);
        var target = new PdfDocument();
        string? first = null;
        for (int attempt = 1; attempt <= 3; attempt++)
        {
            string refused = Assert.Throws<PdfFormatException>(() => target.ImportPages(source)).Message;
            Assert.StartsWith(references == 1 ? InACircle(5, "object 5, then object 6") : TooManyInARow(5), refused);
            Equal(first ??= refused, refused, $"attempt {attempt}:");
            Equal(0, target.Pages.Count, $"pages of the target after attempt {attempt}:");
        }
        // The target is as it was: what comes from a file that is in order comes whole.
        target.ImportPages(PdfDocument.Open(RawPdf.Build("/Root 1 0 R", Catalog, Pages, Page, Content), Strict));
        var saved = SavedAfterRepair(target);
        Equal(1, saved.Pages.Count);
        Equal(Drawn + "\n", ContentOf(saved.Pages[0]));

        // Without strict mode the page comes, without its font, and the source says so.
        var lax = PdfDocument.Open(file);
        var into = new PdfDocument();
        into.ImportPages(lax);
        Equal(PdfWarningKind.ObjectUnreadable, Assert.Single(lax.Warnings).Kind);
        True(SavedAfterRepair(into).Pages[0].Dictionary.GetDict("Resources")!.GetDict("Font")!.Get("F1")?.Resolve() is null or PdfNull, "the font is null in the copy");
    }

    [Theory]
    [InlineData("<</Font <</F1 5 0 R>>>>")]
    [InlineData("<</Font <<>> /Held [/F1 [5 0 R]]>>")]      // reached through a list
    public static void AfterARefusedImportAPageThatNeedsTheSameObjectIsRefusedAndAPageThatDoesNotComes(string resources)
    {
        // Three pages. The first two share their resources, whose font leads round in a circle; the third has none.
        byte[] file = RawPdf.Build("/Root 1 0 R", Catalog, "<</Type /Pages /Kids [3 0 R 8 0 R 9 0 R] /Count 3 /MediaBox [0 0 200 300]>>",
            "<</Type /Page /Parent 2 0 R /Contents 4 0 R /Resources 7 0 R>>", RawPdf.Stream("", "BT /F1 9 Tf (Hello) Tj ET"u8.ToArray()), "6 0 R", "5 0 R", resources,
            "<</Type /Page /Parent 2 0 R /Contents 4 0 R /Resources 7 0 R>>", "<</Type /Page /Parent 2 0 R /Contents 10 0 R>>", Content);
        var source = PdfDocument.Open(file, Strict);
        var target = new PdfDocument();
        string first = Assert.Throws<PdfFormatException>(() => target.ImportPages(source, 0, 1)).Message;
        Assert.StartsWith(InACircle(5, "object 5, then object 6"), first);
        // The resources have their place in the target by now, and nothing would ask for the font again.
        foreach (int page in new[] { 1, 0, 1 })
            Equal(first, Assert.Throws<PdfFormatException>(() => target.ImportPages(source, page, 1)).Message, $"page {page + 1}:");
        Equal(0, target.Pages.Count);
        target.ImportPages(source, 2, 1);
        Equal(first, Assert.Throws<PdfFormatException>(() => target.ImportPages(source)).Message, "all three:");
        var saved = SavedAfterRepair(target);
        Equal(1, saved.Pages.Count);
        Equal(Drawn + "\n", ContentOf(saved.Pages[0]));
        target.CompressObjects = false;
        True(!Text(target.ToArray()).Contains("/F1"), "nothing of the pages that were refused is saved");
    }

    [Fact]
    public static void AnObjectThatWasRefusedAndThatTheProgramThenMendsComesWithTheNextImport()
    {
        byte[] file = PageWith("/Contents 4 0 R /Resources <</Font <</F1 5 0 R>>>>", "6 0 R", "5 0 R");
        var source = PdfDocument.Open(file, Strict);
        var target = new PdfDocument();
        for (int attempt = 0; attempt < 2; attempt++) Assert.Throws<PdfFormatException>(() => target.ImportPages(source, 0, 1));
        // The place of the font in the target is known and empty. The source gives the font now, so it is brought.
        var fonts = source.Pages[0].Dictionary.GetDict("Resources")!.GetDict("Font")!;
        var mended = new PdfDictionary();
        mended.Set("Type", "Font"); mended.Set("Subtype", "Type1"); mended.Set("BaseFont", "Helvetica");
        ((PdfRef)fonts["F1"]!).Value = mended;
        target.ImportPages(source, 0, 1);
        var font = SavedAfterRepair(target).Pages[0].Dictionary.GetDict("Resources")!.GetDict("Font")!.GetDict("F1");
        Equal("Helvetica", font?.GetName("BaseFont"), "the font of the page in what the target saves:");
    }

    [Fact]
    public static void ReferencesThatAProgramMadeItselfAreLeftAsTheyAre()
    {
        // No file is behind them, so there is nowhere to report to: Resolve gives a reference back, as it did.
        var circle = new PdfRef(PdfNull.Instance);
        circle.Value = circle;
        True(circle.Resolve() is PdfRef, "a circle a program made");

        PdfObject row = new PdfDictionary();
        for (int i = 0; i < 64; i++) row = new PdfRef(row);
        True(row.Resolve() is PdfDictionary, "64 in a row");
        True(new PdfRef(row).Resolve() is PdfRef, "65 in a row");
    }
}
