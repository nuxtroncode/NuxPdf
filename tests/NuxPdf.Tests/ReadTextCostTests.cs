using System.Text;
using NuxPdf;
using NuxPdf.Objects;
using NuxPdf.Reading;
using Xunit;
using static TestSupport;

/// <summary>NUXPDF-260. Small files that were made to use up time or memory when their text is read.</summary>
public static class ReadTextCostTests
{
    private const string Helvetica = "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding>>";

    private static string Repeated(string text, int length) => new StringBuilder(length + text.Length).Insert(0, text, length / text.Length).ToString();

    private static string Packed(string data, string entries = "") => RawPdf.Stream(entries + " /Filter /FlateDecode", PdfStream.Create(Encoding.Latin1.GetBytes(data)).RawData.ToArray());

    /// <summary>A file whose pages all have object 3 as their content, with a font F, object 4, and other objects from 5 on.</summary>
    private static byte[] File(string content, int pages = 1, string font = "4 0 R", string resources = "", params string[] others)
    {
        int first = 5 + others.Length;
        return RawPdf.Build("/Root 1 0 R",
        [
            "<</Type /Catalog /Pages 2 0 R>>", $"<</Type /Pages /Kids [{string.Join(' ', Enumerable.Range(first, pages).Select(i => i + " 0 R"))}] /Count {pages}>>",
            Packed(content), Helvetica, .. others,
            .. Enumerable.Repeat($"<</Type /Page /Parent 2 0 R /MediaBox [0 0 600 800] /Contents 3 0 R /Resources <</Font <</F {font}>> {resources}>>>>", pages),
        ]);
    }

    /// <summary>Reads the text of the page, and holds what is asked for in memory for it, all together, and the time.</summary>
    private static void Held(string what, byte[] file, double megaBytes, double seconds, bool? refused)
    {
        var page = PdfDocument.Open(file).Pages[0];
        long before = GC.GetAllocatedBytesForCurrentThread();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        string? why = null;
        try { page.ReadText(); }
        catch (PdfFormatException e) { why = e.Message; }
        double took = watch.Elapsed.TotalSeconds, asked = (GC.GetAllocatedBytesForCurrentThread() - before) / 1048576.0;
        True(asked < megaBytes, $"{what}: a file of {file.Length:N0} bytes took {asked:N0} MB, and {megaBytes:N0} is the most");
        if (refused is { } expected) True(expected == (why is not null), $"{what}: {why ?? "read"}");
        InTime(took < seconds, $"{what}: {took:F1} s, and {seconds} is the most");
    }

    [Fact]
    public static void ContentThatUnpacksToAGreatDealIsRefusedBeforeItIsHeldTwice()
    {
        // 95 MB in 90 KB. It was held several times over, 1.6 GB, before there was a limit.
        Held("content of 95 MB", File("BT /F 9 Tf " + Repeated("(abc) Tj ", 95 << 20)), 150, 5, refused: true);
        // The 60 MB are held twice while they are unpacked, and little more.
        Held("numbers", File("[" + Repeated("1 ", 60 << 20)), 260, 5, refused: true);
        Held("states", File(Repeated("q ", 60 << 20)), 260, 5, refused: false);
        Held("marks", File(Repeated("BMC ", 60 << 20)), 260, 5, refused: false);
        Held("one string", File("(" + new string('a', 60 << 20) + ") Tj"), 400, 5, refused: true);
    }

    [Fact]
    public static void MoreLettersThanAPageHasAreRefused()
    {
        string letters = "BT /F 1 Tf " + string.Concat(Enumerable.Range(0, ShownLetters.MostLetters / 100).Select(i => $"1 0 0 1 9 {i % 790} Tm ({new string('a', 100)})Tj "));
        Held("as many as there may be", File(letters), 700, 15, refused: false);
        Held("one more", File(letters + "(a)Tj"), 700, 10, refused: true);
    }

    [Theory]
    [InlineData("<<")]
    [InlineData("<</A ")]
    [InlineData("<</A[")]
    [InlineData("/A<<1>>BDC ")]
    [InlineData("/A<</B(")]
    [InlineData("BI ID ")]
    [InlineData("/A 0 Tf ")]
    public static void NonsenseInTheContentTakesTimeByItsSize(string text) => Held(text, File(" " + Repeated(text, 20 << 20)), 1000, 10, refused: null);

    [Fact]
    public static void ManyFontsWithOneLargeMapReadItOnce()
    {
        string map = "beginbfchar " + string.Concat(Enumerable.Range(0, 200_000).Select(i => $"<{i:X6}> <0041> ")) + "endbfchar";
        string content = "BT " + string.Concat(Enumerable.Range(0, 3000).Select(i => $"/G{i} 9 Tf (a)Tj "));
        string fonts = "4 0 R " + string.Concat(Enumerable.Range(0, 3000).Select(i => $"/G{i} <</Type /Font /Subtype /Type1 /ToUnicode 5 0 R>> "));
        // They share it, so it is read once.
        Held("fonts", File(content, font: fonts, others: Packed(map)), 200, 5, refused: false);
    }

    private static string Symbolic(string kind, string program, int number) => $"<</Type /Font /Subtype /{kind} /BaseFont /ABCDEF+Some /FontDescriptor <</Type /FontDescriptor /FontName /Some /Flags 4 /{program} {number} 0 R>>>>";

    /// <summary>The steps that a page takes that shows a letter in each of these fonts, which name the objects from 5 on in turn.</summary>
    private static long StepsOfFonts(string kind, string program, int fonts, params string[] programs)
    {
        string content = "BT " + string.Concat(Enumerable.Range(0, fonts).Select(i => $"/G{i} 9 Tf (\\001)Tj "));
        var pdf = PdfDocument.Open(File(content, font: "4 0 R " + string.Concat(Enumerable.Range(0, fonts).Select(i => $"/G{i} {Symbolic(kind, program, 5 + i % programs.Length)} ")), others: programs));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        pdf.Pages[0].ReadText();
        InTime(watch.Elapsed.TotalSeconds < 5, $"{fonts} fonts with {program}: {watch.Elapsed.TotalSeconds:F1} s");
        return pdf.StepsOfReading;
    }

    /// <summary>A font can claim to have far more than its data holds. What lies beyond the data is not gone through.</summary>
    [Fact]
    public static void AFontThatClaimsMoreThanItHasTakesTimeByItsSize()
    {
        static string Raw(params byte[] program) => RawPdf.Stream("", program);
        // A list of one top dictionary that ends at 0xFFFFFFFF, and a number in it that never ends.
        string dictionary = Raw(1, 0, 4, 1, 0, 0, 0, 1, 4, 0, 0, 0, 1, 0xFF, 0xFF, 0xFF, 0xFF, 30, 0x11, 0x11, 0x11, 0x11, 0x11, 0x11, 0x11);
        foreach (int fonts in new[] { 1, 10, 2000 }) True(StepsOfFonts("Type1", "FontFile3", fonts, dictionary) < fonts * 12_000, $"{fonts} fonts that share it");
        True(StepsOfFonts("Type1", "FontFile3", 2000, [.. Enumerable.Repeat(dictionary, 2000)]) < 2000 * 12_000, "many fonts that each have it");
        // The number is cut where the data is, and the outer loop at 10,000 bytes holds for it too.
        Held("a long number", File("BT /F 9 Tf (a) Tj", font: Symbolic("Type1", "FontFile3", 5), others: Packed("\u0001\0\u0004\u0001\0\0\0\u0001\u0004\0\0\0\u0001\u00FF\u00FF\u00FF\u00FF\u001E" + new string('\u0011', 40 << 20))), 200, 5, refused: false);
        // Tables that claim 65,535 glyphs, 65,535 tables, and 100,000 groups of characters.
        byte[] head = [0, 1, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0];
        string names = Raw([.. head, .. "post"u8, 0, 0, 0, 0, 0, 0, 0, 28, 0, 0, 0, 34, 0, 2, 0, 0, .. new byte[28], 0xFF, 0xFF, 1, 4, 1, (byte)'A']);
        string tables = Raw([0, 1, 0, 0, 0xFF, 0xFF, 0, 0, 0, 0, 0, 0, .. "cmap"u8, 0, 0, 0, 0, 0, 0, 0, 28, 0, 0, 0, 50, 0, 0, 0xFF, 0xFF]);
        string groups = Raw([.. head, .. "cmap"u8, 0, 0, 0, 0, 0, 0, 0, 28, 0, 0, 0, 50, 0, 0, 0, 1, 0, 3, 0, 10, 0, 0, 0, 12, 0, 12, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0xFF, 0xFF, 0xFF, 0xFF]);
        foreach (string font in new[] { names, tables, groups })
        {
            long steps = StepsOfFonts("TrueType", "FontFile2", 1, font);
            True(steps < 25_000, $"a TrueType font: {steps:N0} steps");
        }
    }

    [Fact]
    public static void AFontProgramThatManyFontsShareIsReadOnce()
    {
        string type1 = Packed("%!PS /Encoding 256 array dup 1 /A put readonly def " + new string(' ', 100_000)), cff = ReadTextOfOtherFilesTests.Cff(true, false);
        string trueType = ReadTextOfOtherFilesTests.TrueType([('A', 5)], [.. Enumerable.Range(0, 200).Select(i => (0xF000 + i, 5))]);
        foreach (var (kind, key, program) in new[] { ("Type1", "FontFile", type1), ("Type1", "FontFile3", cff), ("TrueType", "FontFile2", trueType) })
        {
            // 10,000 steps are those of any font, and about 200 those of its letter.
            long one = StepsOfFonts(kind, key, 1, program), many = StepsOfFonts(kind, key, 500, program);
            True(many - one < 499 * 10_300, $"{key}: {one:N0} steps for one, {many:N0} for 500");
        }
        // Names that one font adds are not in the next, and one stream can be named as programs of two kinds.
        string font = Symbolic("Type1", "FontFile3", 5), other = font.Replace("/FontDescriptor <<", "/Encoding <</Differences [1 /B]>> /FontDescriptor <<"), wrong = Symbolic("Type1", "FontFile", 5);
        var page = PdfDocument.Open(File("BT /W 9 Tf (\\001)Tj /O 9 Tf (\\001)Tj /F 9 Tf (\\001)Tj /W 9 Tf (\\001)Tj", font: $"{font} /O {other} /W {wrong}", others: cff)).Pages[0];
        Equal("BA", page.ReadText().Text.Replace("\uFFFD", ""));
    }

    /// <summary>Whatever is changed in a font that is whole, it takes little more to read.</summary>
    [Fact]
    public static void DamageInAFontDoesNotMakeItLong()
    {
        var rng = new Random(260);
        string trueType = ReadTextOfOtherFilesTests.TrueType([('A', 5), ('b', 6)], [(0xF001, 5), (0xF002, 1)], [258, 259], "alpha", "uni0416");
        foreach (var (kind, key, program) in new[] { ("Type1", "FontFile3", ReadTextOfOtherFilesTests.Cff(true, false)), ("Type1", "FontFile3", ReadTextOfOtherFilesTests.Cff(true, false, ranges: true)), ("Type1", "FontFile3", ReadTextOfOtherFilesTests.Cff(true, true)), ("TrueType", "FontFile2", trueType) })
        {
            int start = program.IndexOf("stream\n", StringComparison.Ordinal) + 7, end = program.LastIndexOf("\nendstream", StringComparison.Ordinal);
            byte[] whole = Encoding.Latin1.GetBytes(program[start..end]);
            for (int batch = 0; batch < 10; batch++)
            {
                var damaged = Enumerable.Range(0, 200).Select(_ =>
                {
                    byte[] data = [.. whole];
                    for (int k = rng.Next(1, 7); k > 0; k--) data[rng.Next(data.Length)] = rng.Next(3) switch { 0 => 0xFF, 1 => new byte[] { 0, 1, 4, 12, 30, 0x7F, 0x80 }[rng.Next(7)], _ => (byte)rng.Next(256) };
                    return RawPdf.Stream("", rng.Next(4) == 0 ? data[..rng.Next(1, data.Length)] : data);
                });
                long steps = StepsOfFonts(kind, key, 200, [.. damaged]);
                // A table of Unicode of a few bytes can claim ranges of 400,000 characters, which are counted.
                if (key == "FontFile3") True(steps < 200 * 40_000, $"{key}: {steps:N0} steps");
            }
        }
    }

    [Fact]
    public static void FormsWithinFormsHaveAnEnd()
    {
        // Twelve deep, each drawing the next one forty times.
        var forms = Enumerable.Range(0, 12).Select(i => Packed(Repeated("/X Do ", 240), $"/Type /XObject /Subtype /Form /BBox [0 0 9 9] /Resources <</XObject <</X {6 + i} 0 R>>>>")).Append(Packed("", "/Type /XObject /Subtype /Form /BBox [0 0 9 9]"));
        Held("forms", File("/X Do", resources: "/XObject <</X 5 0 R>>", others: [.. forms]), 300, 10, refused: true);
    }

    [Fact]
    public static void WhatIsDrawnAgainCountsAgain()
    {
        // A form of a megabyte, drawn 300 times, and letters that each stand for 200.
        Held("one form again and again", File(Repeated("/X Do ", 1800), resources: "/XObject <</X 5 0 R>>", others: [Packed(Repeated(" ", 1 << 20), "/Type /XObject /Subtype /Form /BBox [0 0 9 9]")]), 100, 5, refused: true);
        string map = Packed($"begincmap 1 beginbfchar <61> <{Repeated("0062", 800)}> endbfchar endcmap");
        Held("letters that stand for many", File("BT /F 0.1 Tf 9 9 Td " + Repeated("(aaaaaaaaaa) Tj ", 16 * 800), font: "5 0 R",
            others: ["<</Type /Font /Subtype /Type1 /BaseFont /Helvetica /ToUnicode 6 0 R>>", map]), 100, 5, refused: true);
    }

    [Fact]
    public static void PuttingLettersInOrderIsCounted()
    {
        // 2,000 pieces of 5 letters each: going through the content alone is some 80,000 steps.
        var pdf = PdfDocument.Open(File("BT /F 6 Tf " + string.Concat(Enumerable.Range(0, 2000).Select(i => $"1 0 0 1 {i % 10 * 60} {i / 10 * 4} Tm (ab{i % 7}{i % 11}x) Tj "))));
        pdf.Pages[0].ReadText();
        True(pdf.StepsOfReading is > 10 * 10_000 + 400 * 2000 and < 5_000_000, $"{pdf.StepsOfReading:N0} steps");
    }

    [Fact]
    public static void ManyLinesWithoutATagAreReadInAFileWithTags()
    {
        // Most letters have a tag, and 12,000 lines have none.
        var pdf = PdfDocument.Open(RawPdf.Build("/Root 1 0 R",
        [
            "<</Type /Catalog /Pages 2 0 R /StructTreeRoot <</Type /StructTreeRoot /K <</S /P /Pg 5 0 R /K 0>>>>>>", "<</Type /Pages /Kids [5 0 R] /Count 1>>",
            Packed("BT /F 1 Tf 9 790 Td /P <</MCID 0>> BDC " + Repeated("(aaaaaaaaaa) Tj ", 16 * 2000) + "EMC /F 0.1 Tf " + string.Concat(Enumerable.Range(0, 12_000).Select(i => FormattableString.Invariant($"1 0 0 1 9 {780 - i * 0.06:0.##} Tm (b) Tj ")))), Helvetica,
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 30000 800] /Contents 3 0 R /Resources <</Font <</F 4 0 R>>>>>>",
        ]));
        Equal(12_001, pdf.Pages[0].ReadText().Lines.Count);
    }

    [Fact]
    public static void WhatThePagesShareIsCountedForTheFile()
    {
        // 5,000 pages with the same 30 MB.
        var pdf = PdfDocument.Open(File(Repeated("1 0 0 1 0 0 cm ", 30 << 20), pages: 5000));
        int read = 0;
        string? why = null;
        try { foreach (var page in pdf.Pages) { page.ReadText(); read++; } }
        catch (PdfFormatException e) { why = e.Message; }
        True(read is > 20 and < 200 && why!.Contains("the pages that were read before"), $"{read} pages were read: {why}");
        // A page that was read is not counted again, however often it is asked for.
        long steps = pdf.StepsOfReading;
        try { pdf.Pages[0].ReadText(); } catch (PdfFormatException) { }
        Equal(steps, pdf.StepsOfReading);
    }

    [Fact]
    public static void AMailingWithALetterheadIsReadToItsEnd()
    {
        // 10,000 letters that share 100 KB of drawing are no attack.
        var pdf = PdfDocument.Open(File(Repeated("1 0 0 1 0 0 cm ", 100_000) + "BT /F 9 Tf 9 9 Td (Dear customer) Tj ET", pages: 10_000));
        foreach (var page in pdf.Pages.Take(3)) Equal("Dear customer", page.ReadText().Text);
        True(pdf.StepsOfReading / 3 * 10_000 < pdf.MostStepsOfReading, $"{pdf.StepsOfReading / 3:N0} steps for a page, {pdf.MostStepsOfReading:N0} for all");
    }

    [Fact]
    public static void FontsOfALongFileAreLetGo()
    {
        var fonts = new FontsRead();
        var font = new PdfDictionary();
        var work = new ReadingWork(PdfDocument.Open(File("q")), 1, counts: false);
        var first = fonts.Of(font, work);
        fonts.LetGo();
        Assert.Same(first, fonts.Of(font, work));
        fonts.Holds(65 << 20);
        fonts.LetGo();
        Assert.NotSame(first, fonts.Of(font, work));
    }

    /// <summary>One line can have as many letters as a page, so what is done for each must not go with those before it.</summary>
    [Theory]
    [InlineData("[", "(a)250(\\264)", "] TJ", 120_000, "0.012", "")]
    [InlineData("[", "(\\264)250(a)", "] TJ", 120_000, "0.012", "")]
    [InlineData("[", "(\\264)", "] TJ", 200_000, "0.012", "")]
    [InlineData("", "/F 0.02 Tf 0.01 Ts (x) Tj /F 0.04 Tf 0 Ts (y) Tj ", "", 200_000, "1", "")]
    [InlineData("", "/F 0.02 Tf 0.01 Ts (1) Tj /F 0.04 Tf 0 Ts (2) Tj ", "", 200_000, "1", "")]
    // With letters from right to left: words and numbers by turns, brackets, and marks on one letter.
    [InlineData("[", "(A 1 b\\()", "] TJ", 60_000, "0.03", "right")]
    [InlineData("[(A)", "(b\\()", "] TJ", 200_000, "0.03", "right")]
    [InlineData("[(A)", "(1%-)", "] TJ", 150_000, "0.03", "right")]
    [InlineData("[(A)", "(%)", "] TJ", 400_000, "0.03", "right")]
    [InlineData("[(b)", "(\\()", "(A)] TJ", 400_000, "0.03", "right")]
    [InlineData("[(A)", "(M)500", "] TJ", 200_000, "0.03", "right")]
    [InlineData("[", "(AM)", "] TJ", 200_000, "0.03", "right")]
    public static void OneLineOfManyLettersTakesTimeByItsLength(string before, string text, string after, int times, string size, string map)
    {
        string content = $"BT /F {size} Tf 5 9 Td {before}{string.Concat(Enumerable.Repeat(text, times))}{after} ET";
        string its = Packed("begincmap 2 beginbfchar <41> <05D0> <4D> <05B8> endbfchar endcmap");
        var file = RawPdf.Build("/Root 1 0 R", "<</Type /Catalog /Pages 2 0 R>>", "<</Type /Pages /Kids [3 0 R] /Count 1>>",
            $"<</Type /Page /Parent 2 0 R /MediaBox [0 0 14000 800] /Contents 4 0 R /Resources <</Font <</F <</Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding {(map.Length > 0 ? "/ToUnicode 5 0 R" : "")}>>>>>>>>", Packed(content), its);
        Held(text, file, 3000, 6, refused: null);
    }

    [Fact]
    public static void AMapWithManyListsOfCodesIsCounted()
    {
        string cmap = Packed("begincmap 100 begincodespacerange " + string.Concat(Enumerable.Range(0, 100).Select(i => $"<FF{i:X6}> <FF{i:X6}> ")) + "endcodespacerange endcmap");
        var others = new[] { "<</Type /Font /Subtype /Type0 /BaseFont /A /Encoding 6 0 R /DescendantFonts [<</Type /Font /Subtype /CIDFontType0 /BaseFont /A>>]>>", cmap };
        // By steps and not by time: each code of four letters is looked for in 100 lists, for each of its lengths.
        var pdf = PdfDocument.Open(File("BT /F 9 Tf 9000 0 Td (" + new string('a', 10_000) + ") Tj", font: "5 0 R", others: others));
        pdf.Pages[0].ReadText();
        True(pdf.StepsOfReading > 400L * 2500, $"{pdf.StepsOfReading:N0} steps");
        Held("lists", File("BT /F 9 Tf 9000 0 Td " + Repeated("(aaaaaaaaaaaaaaaaaaaaaaaaaaaaaa) Tj ", 40 << 20), font: "5 0 R", others: others), 300, 8, refused: true);
    }
}
