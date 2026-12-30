using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// NUXPDF-27, after its review. Repairs that were made without a word, which strict mode accepted: each is a
/// warning now, and strict mode refuses the file. And two things that were read wrongly: a trailer that holds the
/// catalog itself, and a file written for readers old and new.
/// </summary>
public static partial class DamagedFileTests
{
    // ---- the trailer ---------------------------------------------------------------------------------

    private const string CatalogInPlace = "The trailer of the file holds the document catalog itself, where it has to name the object that holds it: its /Root is a dictionary written in place, not a reference. It was made an object of its own, and is saved as one.";
    private const string InformationInPlace = "The trailer of the file holds the document information itself, where it has to name the object that holds it: its /Info is a dictionary written in place, not a reference. It was made an object of its own, and is saved as one.";

    [Fact]
    public static void ATrailerThatHoldsTheCatalogItselfIsRepairedAndTheSavedFileHasEveryPage()
    {
        // Saving wrote such a catalog into the trailer again and nothing it leads to: the file that was saved
        // had no pages. tools/PdfFuzzer found it.
        byte[] file = RawPdf.Build("/Root <</Type /Catalog /Pages 1 0 R>>",
            "<</Type /Pages /Kids [2 0 R 4 0 R] /Count 2>>",
            "<</Type /Page /Parent 1 0 R /MediaBox [0 0 200 300] /Contents 3 0 R>>", Content,
            "<</Type /Page /Parent 1 0 R /MediaBox [0 0 100 100] /Contents 3 0 R>>");
        var doc = Repaired(file, Save, W(PdfWarningKind.TrailerRepaired, CatalogInPlace));
        Equal(2, doc.Pages.Count);

        byte[] written = doc.ToArray();
        var saved = PdfDocument.Open(written, Strict);
        Equal(2, saved.Pages.Count, "the file that is saved has every page:");
        Equal(Drawn + "\n", ContentOf(saved.Pages[0]));
        Equal(100.0, saved.Pages[1].Width);
        True(saved.Trailer["Root"] is PdfRef, "and names its catalog as an object");
    }

    [Fact]
    public static void ATrailerThatHoldsTheDocumentInformationItselfIsRepaired()
    {
        byte[] file = RawPdf.Build("/Root 1 0 R /Info <</Title (In the trailer) /Author 5 0 R>>", Catalog, Pages, Page, Content, "(Somebody)");
        var doc = Repaired(file, Save, W(PdfWarningKind.TrailerRepaired, InformationInPlace));
        Equal("In the trailer", doc.Info.Title);
        var saved = PdfDocument.Open(doc.ToArray(), Strict);
        Equal("In the trailer", saved.Info.Title, "the information is in the file that is saved:");
        Equal("Somebody", saved.Info.Author, "with what it leads to:");
    }

    public static TheoryData<string, string, int> FilesWhoseTrailerHoldsTheCatalog => new()
    {
        // The catalog in the trailer, and the page tree in the catalog.
        { "in place twice", "/Root <</Type /Catalog /Pages <</Type /Pages /Kids [1 0 R 3 0 R] /Count 2>>>>", 1 },
        // Both of the things a trailer names.
        { "both", "/Root <</Type /Catalog /Pages 5 0 R>> /Info <</Title (T)>>", 2 },
        // And a table that cannot be used, so that the trailer is found by reading through the file.
        { "rebuilt", "/Root <</Type /Catalog /Pages 5 0 R>>", 2 },
    };

    [Theory]
    [MemberData(nameof(FilesWhoseTrailerHoldsTheCatalog))]
    public static void TheFileThatIsSavedHasThePagesTheDocumentHad(string name, string trailer, int warnings)
    {
        // What can be promised of every file that opens: after it is saved, it opens again with as many pages.
        byte[] file = RawPdf.Build(trailer,
            "<</Type /Page /MediaBox [0 0 200 300] /Contents 2 0 R>>", Content,
            "<</Type /Page /MediaBox [0 0 100 100] /Contents 4 0 R>>", RawPdf.Stream("", Encoding.ASCII.GetBytes("q Q")),
            "<</Type /Pages /Kids [1 0 R 3 0 R] /Count 2>>");
        if (name == "rebuilt") file = Edit(file, "startxref", "startxrex");
        var doc = PdfDocument.Open(file);
        Equal(2, doc.Pages.Count);
        Equal(warnings, doc.Warnings.Count, "the warnings: " + string.Join(" | ", doc.Warnings));
        True(doc.Warnings.Any(w => w.Message == CatalogInPlace), "the catalog in the trailer is reported");
        Assert.Throws<PdfFormatException>(() => PdfDocument.Open(file, Strict));

        foreach (byte[] written in new[] { doc.ToArray(), PdfDocument.Merge(PdfDocument.Open(file)).ToArray() })
        {
            var saved = PdfDocument.Open(written, Strict);
            Equal(2, saved.Pages.Count, "the pages of the file that was saved:");
            Equal(Drawn + "\n", ContentOf(saved.Pages[0]));
            Equal("q Q\n", ContentOf(saved.Pages[1]));
        }
    }

    [Theory]
    [InlineData("[1 2]", "object 5, which is an array")]
    [InlineData("(Title)", "object 5, which is a string")]
    // NUXPDF-119. The dictionary of a stream was taken for the information, and a date was written into it.
    [InlineData("<</Title (Of a stream) /Length 3>>\nstream\nq Q\nendstream", "object 5, which is a stream")]
    public static void DocumentInformationThatIsNoDictionaryIsReportedAndTheDocumentHasNone(string information, string named)
    {
        byte[] file = RawPdf.Build("/Root 1 0 R /Info 5 0 R", Catalog, Pages, Page, Content, information);
        var doc = Repaired(file, Save,
            W(PdfWarningKind.TrailerRepaired,
                $"The trailer of the file names as the document information (/Info) {named}, not a dictionary. The document was opened as one that has no document information: no title, author or dates.", obj: 5));
        Assert.Null(doc.Info.Title);
        True(!doc.Trailer.ContainsKey("Info"), "the document has no information");
        doc.Info.Title = "Given here";
        Equal("Given here", PdfDocument.Open(doc.ToArray(), Strict).Info.Title, "information that is set is saved:");
    }

    [Fact]
    public static void TheDatesOfAProtectedFileWhoseInformationIsItsCrossReferenceStreamAreSavedAsDates()
    {
        // NUXPDF-119. A cross-reference stream is not encrypted. The date of a save went into its dictionary as the
        // document information, was encrypted there, and the file that was saved gave noise for it.
        var made = new PdfDocument();
        made.AddPage();
        made.Security.Encrypt("", "owner");
        byte[] sound = made.ToArray();
        string text = Text(sound);
        int table = LastTableOf(sound), number = int.Parse(text[table..text.IndexOf(' ', table)], System.Globalization.CultureInfo.InvariantCulture);
        var names = System.Text.RegularExpressions.Regex.Match(text[table..], @"/Info \d+ 0 R");
        True(text.IndexOf("/Type /XRef", table, StringComparison.Ordinal) > 0 && names.Success, "the file has a cross-reference stream, which names the information");
        // It stands in the dictionary of that stream, so every place the stream gives stays right.
        byte[] file = Edit(sound, names.Value, $"/Info {number} 0 R");
        var doc = PdfDocument.Open(file, "owner");
        Assert.Null(doc.Info.ModificationDate);
        var warning = Assert.Single(doc.Warnings);
        Equal(PdfWarningKind.TrailerRepaired, warning.Kind);
        Equal($"The trailer of the file names as the document information (/Info) object {number}, which is a stream, not a dictionary. The document was opened as one that has no document information: no title, author or dates.", warning.Message);
        var saved = PdfDocument.Open(doc.ToArray(), new PdfOpenOptions { Strict = true, Password = "owner" });
        // The document has no information, so none is made for the date of the save, and nothing reads as noise.
        Assert.Null(saved.Info.ModificationDate);
        saved.ToArray();
        Equal(0, saved.Warnings.Count, "the warnings of the file that was saved:");
    }

    [Fact]
    public static void DocumentInformationThatTheFileDoesNotHaveIsNotDamage()
    {
        // A reference to an object that is not there is null by the rules of the format.
        byte[] file = RawPdf.Build("/Root 1 0 R /Info 9 0 R", Catalog, Pages, Page, Content);
        var doc = PdfDocument.Open(file, Strict);
        Assert.Null(doc.Info.Title);
        doc.ToArray();
        Equal(0, doc.Warnings.Count);
    }

    [Theory]
    [InlineData("/CreationDate (yesterday)", "creation date", "CreationDate", "a string")]
    [InlineData("/CreationDate ()", "creation date", "CreationDate", "a string")]
    [InlineData("/CreationDate (D:20241350)", "creation date", "CreationDate", "a string")]
    [InlineData("/ModDate 20240131", "modification date", "ModDate", "a number")]
    [InlineData("/ModDate /Today", "modification date", "ModDate", "a name")]
    public static void ADateThatCannotBeReadIsLeftOutAndReported(string entry, string what, string key, string shown)
    {
        byte[] file = RawPdf.Build("/Root 1 0 R /Info 5 0 R", Catalog, Pages, Page, Content, $"<</Title (Dated) {entry}>>");
        var doc = Repaired(file, Save,
            W(PdfWarningKind.ObjectRepaired,
                $"The {what} in the document information of the file (/{key}) is {shown}, which is not a date as a PDF file writes one, D:20240131120000 for example. It was left out: the document is opened without a {what}, and is saved without it.", obj: 5));
        Assert.Null(doc.Info.CreationDate);
        Equal("Dated", doc.Info.Title, "the rest of the information is read:");
        True(!doc.Trailer.GetDict("Info")!.ContainsKey("CreationDate"), "what was no date is not in the document");
    }

    [Theory]
    [InlineData("D:20240131120000+01'00'", 2024)]
    [InlineData("D:2024", 2024)]
    [InlineData("20240131", 2024)]
    [InlineData("D:19991231235959Z", 1999)]
    public static void ADateThatCanBeReadIsNotReported(string date, int year)
    {
        byte[] file = RawPdf.Build("/Root 1 0 R /Info 5 0 R", Catalog, Pages, Page, Content, $"<</CreationDate ({date}) /ModDate ({date})>>");
        var doc = PdfDocument.Open(file, Strict);
        Equal(year, doc.Info.CreationDate!.Value.Year);
        Equal(0, doc.Warnings.Count);
    }

    [Fact]
    public static void TheDigitsOfADateAreReadAsDotNetReadsThem()
    {
        // The dates of a file are looked at each time one is opened, so the reader takes their digits apart by
        // hand. What .NET's own parser makes of the same digits is the measure of that.
        static DateTimeOffset? AsDotNetReadsIt(string s)
        {
            if (s.StartsWith("D:", StringComparison.Ordinal)) s = s[2..];
            string digits = new string(s.TakeWhile(char.IsDigit).ToArray());
            if (digits.Length < 4) return null;
            // What a date leaves out is the first of January and midnight.
            string all = (digits + "0101000000"[Math.Clamp(digits.Length - 4, 0, 10)..])[..14];
            // From .NET 11 on, its parser takes hour 24 for the midnight that ends the day. The hours of a PDF date end at 23.
            if (all[8..10] == "24") return null;
            if (!DateTime.TryParseExact(all, "yyyyMMddHHmmss", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var date)) return null;
            string rest = s[digits.Length..].Replace("'", "");
            var offset = TimeSpan.Zero;
            if (rest.Length >= 3 && rest[0] is '+' or '-' && int.TryParse(rest.AsSpan(1, 2), out int hours) && hours <= 14)
            {
                int minutes = rest.Length >= 5 && int.TryParse(rest.AsSpan(3, 2), out int m) && m < 60 && hours < 14 ? m : 0;
                offset = new TimeSpan(hours, minutes, 0);
                if (rest[0] == '-') offset = -offset;
            }
            long utc = date.Ticks - offset.Ticks;
            return utc < DateTime.MinValue.Ticks || utc > DateTime.MaxValue.Ticks ? null : new DateTimeOffset(date, offset);
        }

        var random = new Random(27);
        string[] years = { "0000", "0001", "1600", "1999", "2000", "2023", "2024", "9999" };
        string[] ends = { "", "", "", "Z", "+01'00'", "-05'30'", "+14'00'", "-14'00'", "+14'30'", "+15'00'", "+0100", "-0930", "Z00'00'", " ", "x", "+1", "-", "+13'59'", "+13'60'", "'", "+ 5'00'" };
        int dates = 0, cases = 0;
        void Compare(string text)
        {
            var expected = AsDotNetReadsIt(text);
            var actual = PdfDocumentInfo.ParseDate(text);
            True(expected == actual && expected?.Offset == actual?.Offset, $"'{text}' is read as {actual?.ToString("o") ?? "no date"}, and .NET reads its digits as {expected?.ToString("o") ?? "no date"}");
            cases++;
            if (actual != null) dates++;
        }
        for (int i = 0; i < 30_000; i++)
        {
            // Month 0 to 13, day 0 to 32, hour 0 to 24, minute and second 0 to 60: one more than there is, each way.
            string digits = (random.Next(8) == 0 ? random.Next(10_000).ToString("D4") : years[random.Next(years.Length)])
                + random.Next(14).ToString("D2") + random.Next(33).ToString("D2") + random.Next(25).ToString("D2") + random.Next(61).ToString("D2") + random.Next(61).ToString("D2");
            // Cut anywhere, a date in February among them, or with digits after it.
            if (random.Next(3) == 0) digits = digits[..4] + "02" + random.Next(27, 31).ToString("D2") + digits[8..];
            digits = random.Next(4) switch { 0 => digits[..random.Next(15)], 1 => digits + random.Next(1000), _ => digits };
            Compare((random.Next(4) == 0 ? "" : "D:") + digits + ends[random.Next(ends.Length)]);
        }
        foreach (string text in new[] { "", "D:", "D", "D:202", "2024", "D:２０２４０１０１", "D:2024０1", "d:20240101", "D:D:20240101", "D:000\u0660", "D:202\u0664", "D:2024\u0661\u0662", "D:20240229", "D:20230229", "D:21000229", "D:20000229", "D:99991231235959+00'00'", "D:99991231235959-01'00'", "D:00010101000000+01'00'" })
            Compare(text);
        True(dates > cases / 20 && dates < cases * 19 / 20, $"{dates} of {cases} are dates: both kinds are well covered");
    }

    // ---- a file for readers old and new (ISO 32000-1, 7.5.8.4) ---------------------------------------

    private const string FontInStream = "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica>>";
    private const string FontByItself = "<</Type /Font /Subtype /Type1 /BaseFont /Courier>>";

    /// <summary>
    /// A file with a table whose trailer names a cross-reference stream as well (/XRefStm). The page uses a
    /// font, object 5. The file has it twice: by itself, as Courier, and in object stream 7, as Helvetica.
    /// </summary>
    /// <param name="inTable">How the table has object 5: 'f' for free, 'n' for in use, where it stands by itself.</param>
    /// <param name="inStream">How the cross-reference stream has it: 0 for free, 1 for in use where it stands by itself, 2 for in object stream 7.</param>
    /// <param name="tableAt">Where the table starts.</param>
    private static byte[] ForOldAndNewReaders(char inTable, int inStream, out int tableAt)
    {
        var sb = new StringBuilder("%PDF-1.5\n");
        var at = new int[9];
        void Add(int number, string body)
        {
            at[number] = sb.Length;
            sb.Append(number).Append(" 0 obj\n").Append(body).Append("\nendobj\n");
        }
        Add(1, Catalog);
        Add(2, Pages);
        Add(3, "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 300] /Contents 4 0 R /Resources <</Font <</F1 5 0 R>>>>>>");
        Add(4, Content);
        Add(5, FontByItself);
        Add(7, ObjectStream(false, (5, FontInStream)));
        // One row, for object 5: its kind in one byte, then two bytes and one.
        byte[] row = inStream switch
        {
            0 => new byte[] { 0, 0, 0, 0 },
            1 => new byte[] { 1, (byte)(at[5] >> 8), (byte)at[5], 0 },
            _ => new byte[] { 2, 0, 7, 0 },
        };
        Add(8, RawPdf.Stream("/Type /XRef /Size 9 /Index [5 1] /W [1 2 1]", row));
        tableAt = sb.Length;
        sb.Append("xref\n0 9\n0000000000 65535 f \n");
        for (int number = 1; number <= 8; number++)
            sb.Append(number == 6 || (number == 5 && inTable == 'f') ? "0000000000 00001 f \n" : at[number].ToString("D10") + " 00000 n \n");
        sb.Append("trailer\n<</Size 9 /Root 1 0 R /XRefStm ").Append(at[8]).Append(">>\nstartxref\n").Append(tableAt).Append("\n%%EOF\n");
        return Encoding.Latin1.GetBytes(sb.ToString());
    }

    private static string? FontOfThePage(PdfDocument doc) =>
        doc.Pages[0].Dictionary.GetDict("Resources")?.GetDict("Font")?.GetDict("F1")?.GetName("BaseFont");

    [Theory]
    // The table hides the object from old readers by calling it free, and the stream has it: the stream counts.
    [InlineData('f', 2, "Helvetica")]
    [InlineData('f', 1, "Courier")]
    // Nothing else changes. What the table has in use stays as the table has it,
    [InlineData('n', 2, "Courier")]
    [InlineData('n', 0, "Courier")]
    // and what both call free is free.
    [InlineData('f', 0, null)]
    public static void AnObjectThatTheTableHidesIsFoundThroughTheCrossReferenceStreamOfItsTrailer(char inTable, int inStream, string? font)
    {
        byte[] file = ForOldAndNewReaders(inTable, inStream, out _);
        var doc = PdfDocument.Open(file, Strict);
        Equal(font, FontOfThePage(doc), "the font of the page:");
        byte[] written = doc.ToArray();
        Equal(0, doc.Warnings.Count, "nothing is wrong with such a file:");
        Equal(font, FontOfThePage(PdfDocument.Open(written, Strict)), "and it is saved with what was read:");
    }

    [Theory]
    [InlineData('n', 0)]    // the older table has it in use
    [InlineData('f', 2)]    // the older table hides it, and its cross-reference stream has it
    public static void AnObjectThatALaterTableGaveUpStaysGivenUp(char inTable, int inStream)
    {
        // The file was changed after it was made: a second table, which names the first, has object 5 as free.
        // That is the newest word about it, whatever the older table and its cross-reference stream say.
        byte[] first = ForOldAndNewReaders(inTable, inStream, out int tableAt);
        True(FontOfThePage(PdfDocument.Open(first, Strict)) != null, "before the change the page has its font");
        string update = $"xref\n5 1\n0000000000 00002 f \ntrailer\n<</Size 9 /Root 1 0 R /Prev {tableAt}>>\nstartxref\n{first.Length}\n%%EOF\n";
        byte[] file = first.Concat(Encoding.ASCII.GetBytes(update)).ToArray();
        var doc = PdfDocument.Open(file, Strict);
        Assert.Null(FontOfThePage(doc));
        doc.ToArray();
        Equal(0, doc.Warnings.Count, "a reference to an object that was given up is null by the rules of the format:");
    }

    // ---- references and the generation of an object --------------------------------------------------

    private static string GenerationMessage(int number, long asked, long actual) =>
        $"A reference in the file asks for object {number} with generation {asked}, and the file has that object with generation {actual}. By the rules of the format such a reference leads to nothing. NuxPdf follows it to the object all the same.";

    [Fact]
    public static void AReferenceWithTheWrongGenerationIsFollowedAndReported()
    {
        byte[] file = Edit(OnePage(), "/Contents 4 0 R", "/Contents 4 7 R");
        Equal(0, PdfDocument.Open(file).Warnings.Count, "nothing is known before the object is read:");
        var doc = Repaired(file, ReadContent, W(PdfWarningKind.ObjectRepaired, GenerationMessage(4, 7, 0), obj: 4));
        Equal(Drawn + "\n", ContentOf(doc.Pages[0]), "the object is used all the same:");
    }

    [Fact]
    public static void AReferenceWithTheWrongGenerationIsReportedWhicheverIsReadFirst()
    {
        // Two pages with the same content. The first names it rightly, the second with generation 3. By the time
        // the second reference is read, the object has been: the first page was read, and its content.
        byte[] file = RawPdf.Build("/Root 1 0 R", Catalog, "<</Type /Pages /Kids [3 0 R 5 0 R] /Count 2>>", Page, Content,
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 300] /Contents 6 0 R>>", "[4 3 R]");
        static void FirstThenSecond(PdfDocument doc)
        {
            _ = ContentOf(doc.Pages[0]);
            _ = ContentOf(doc.Pages[1]);
        }
        var doc = Repaired(file, FirstThenSecond, W(PdfWarningKind.ObjectRepaired, GenerationMessage(4, 3, 0), obj: 4));
        Equal(Drawn + "\n", ContentOf(doc.Pages[1]));

        // References that give different generations for one object, both wrong, read before the object is.
        byte[] both = RawPdf.Build("/Root 1 0 R", Catalog, "<</Type /Pages /Kids [3 0 R 5 0 R] /Count 2>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 300] /Contents 4 1 R>>", Content,
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 300] /Contents 4 2 R>>");
        Repaired(both, FirstThenSecond,
            W(PdfWarningKind.ObjectRepaired, GenerationMessage(4, 1, 0), obj: 4),
            W(PdfWarningKind.ObjectRepaired, GenerationMessage(4, 2, 0), obj: 4));
    }

    [Theory]
    [InlineData("5", "00005")]            // an object that was written a second time under its number
    [InlineData("65535", "65535")]        // the highest generation the format has
    [InlineData("70000", "00000")]        // beyond it: read like any other, as long as the references agree
    public static void AnObjectOfAnotherGenerationThanZeroIsReadWhenItsReferencesSaySo(string generation, string inTable)
    {
        byte[] good = OnePage();
        byte[] file = Encoding.Latin1.GetBytes(Text(good)
            .Replace("/Contents 4 0 R", $"/Contents 4 {generation} R")
            .Replace("4 0 obj", $"4 {generation} obj"));
        // The object and everything after it have moved by the digits that were added: the table is written anew.
        file = Retabled(file, (4, inTable));
        var doc = PdfDocument.Open(file, Strict);
        Equal(Drawn + "\n", ContentOf(doc.Pages[0]));
        doc.ToArray();
        Equal(0, doc.Warnings.Count);
    }

    [Theory]
    [InlineData("4294967296")]             // does not fit in 32 bits
    [InlineData("99999999999999")]
    public static void AnObjectWhoseGenerationIsBeyondAllNumbersIsReadAndTheReferenceToItReported(string generation)
    {
        // No reference can give such a generation, so every reference to the object disagrees with it. Once
        // the generation was turned into a smaller number without a check; a check that throws would be an
        // exception that is not about the file.
        byte[] file = Retabled(Encoding.Latin1.GetBytes(Text(OnePage()).Replace("4 0 obj", $"4 {generation} obj")));
        var doc = Repaired(file, ReadContent, W(PdfWarningKind.ObjectRepaired, GenerationMessage(4, 0, long.Parse(generation)), obj: 4));
        Equal(Drawn + "\n", ContentOf(doc.Pages[0]));
    }

    /// <summary>The file with its table written anew, for objects that have moved. Each object is found by its "n g obj".</summary>
    private static byte[] Retabled(byte[] file, params (int Number, string Generation)[] generations)
    {
        string text = Text(file);
        int table = text.IndexOf("xref\n", StringComparison.Ordinal);
        var sb = new StringBuilder(text[..table]);
        var starts = System.Text.RegularExpressions.Regex.Matches(text[..table], @"(?<=\n)(\d+) \d+ obj\n").ToDictionary(m => int.Parse(m.Groups[1].Value), m => m.Index);
        sb.Append("xref\n0 ").Append(starts.Count + 1).Append("\n0000000000 65535 f \n");
        for (int number = 1; number <= starts.Count; number++)
        {
            string generation = generations.FirstOrDefault(g => g.Number == number).Generation ?? "00000";
            sb.Append(starts[number].ToString("D10")).Append(' ').Append(generation).Append(" n \n");
        }
        sb.Append("trailer\n<</Size ").Append(starts.Count + 1).Append(" /Root 1 0 R>>\nstartxref\n").Append(table).Append("\n%%EOF\n");
        return Encoding.Latin1.GetBytes(sb.ToString());
    }

    [Fact]
    public static void AnObjectStreamThatGivesAnotherNumberForAnObjectIsReported()
    {
        // The table has object 5 as the first object of object stream 6. The stream says its first object is 9.
        byte[] file = ModernFile(
            new[]
            {
                (1, Catalog), (2, Pages),
                (3, "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 300] /Contents 4 0 R /Resources <</Font <</F1 5 0 R>>>>>>"), (4, Content),
                (6, ObjectStream(false, (9, FontInStream))),
            },
            new[] { (5, 6, 0) });
        Equal(0, PdfDocument.Open(file).Warnings.Count, "nothing is known before the object is read:");
        var doc = Repaired(file, Save,
            W(PdfWarningKind.ObjectRepaired,
                "The cross-reference table has object 5 as entry 0 of object stream 6, counted from 0, and the stream gives the number 9 for that entry. It is used as object 5 all the same.", obj: 5));
        Equal("Helvetica", FontOfThePage(doc));
    }

    [Fact]
    public static void AnObjectStreamWhoseNumbersAgreeWithTheTableIsNotReported()
    {
        byte[] file = ModernFile(
            new[]
            {
                (1, Catalog), (2, Pages),
                (3, "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 300] /Contents 4 0 R /Resources <</Font <</F1 5 0 R>>>>>>"), (4, Content),
                (6, ObjectStream(true, (5, FontInStream), (7, "(second)"))),
            },
            new[] { (5, 6, 0), (7, 6, 1) }, packTable: true);
        var doc = PdfDocument.Open(file, Strict);
        Equal("Helvetica", FontOfThePage(doc));
        doc.ToArray();
        Equal(0, doc.Warnings.Count);
    }

    // ---- pages ---------------------------------------------------------------------------------------

    [Theory]
    [InlineData("45", "45, which is not a multiple of 90 degrees", 0)]
    [InlineData("89.9", "89.9, which is not a multiple of 90 degrees", 90)]
    [InlineData("135", "135, which is not a multiple of 90 degrees", 180)]
    [InlineData("-100", "-100, which is not a multiple of 90 degrees", 270)]
    [InlineData("/Sideways", "a name, where a number of degrees has to stand", 0)]
    [InlineData("(90)", "a string, where a number of degrees has to stand", 0)]
    public static void ARotationThatIsNoQuarterTurnIsReadAsTheNearestAndReported(string rotate, string said, int used)
    {
        byte[] file = RawPdf.Build("/Root 1 0 R", Catalog, Pages, $"<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 300] /Contents 4 0 R /Rotate {rotate}>>", Content);
        var doc = Repaired(file, Save,
            W(PdfWarningKind.PageRotationAssumed,
                $"Page 1 (object 3) says how far it is turned when it is shown (/Rotate) with {said}. It is read as turned by {used} degrees.", obj: 3));
        Equal(used, doc.Pages[0].Rotation);
        var saved = PdfDocument.Open(doc.ToArray(), Strict);
        Equal(used, saved.Pages[0].Rotation, "the page is saved with what was used:");
        True(saved.Pages[0].Dictionary.Get("Rotate") is PdfNumber { IsInteger: true }, "as a whole number");
    }

    [Theory]
    [InlineData("0", 0)]
    [InlineData("90", 90)]
    [InlineData("-90", 270)]
    [InlineData("450", 90)]
    [InlineData("180.0", 180)]
    [InlineData("360", 0)]
    public static void ARotationByQuarterTurnsIsNotReported(string rotate, int shown)
    {
        byte[] file = RawPdf.Build("/Root 1 0 R", Catalog, Pages, $"<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 300] /Contents 4 0 R /Rotate {rotate}>>", Content);
        var doc = PdfDocument.Open(file, Strict);
        Equal(shown, doc.Pages[0].Rotation);
        doc.ToArray();
        Equal(0, doc.Warnings.Count);
    }

    [Fact]
    public static void ARotationThatPagesTakeFromTheirGroupIsReportedForEachPage()
    {
        byte[] file = RawPdf.Build("/Root 1 0 R", Catalog, "<</Type /Pages /Kids [3 0 R 5 0 R] /Count 2 /Rotate 100>>", Page, Content,
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 300] /Contents 4 0 R>>");
        var doc = Repaired(file, Save,
            W(PdfWarningKind.PageRotationAssumed, "Page 1 (object 3) says how far it is turned when it is shown (/Rotate) with 100, which is not a multiple of 90 degrees. It is read as turned by 90 degrees.", obj: 3),
            W(PdfWarningKind.PageRotationAssumed, "Page 2 (object 5) says how far it is turned when it is shown (/Rotate) with 100, which is not a multiple of 90 degrees. It is read as turned by 90 degrees.", obj: 5));
        Equal(90, doc.Pages[1].Rotation);
    }

    [Theory]
    [InlineData("[0 0 0 0]", "[0 0 0 0]")]
    [InlineData("[0 0 200 0]", "[0 0 200 0]")]          // no height
    [InlineData("[50 10 50 300]", "[50 10 50 300]")]    // no width
    public static void APageWhoseSizeSpansNoAreaGetsLetterSizeAndIsReported(string box, string shown)
    {
        byte[] file = RawPdf.Build("/Root 1 0 R", Catalog, Pages, $"<</Type /Page /Parent 2 0 R /Contents 4 0 R /MediaBox {box}>>", Content);
        var doc = Repaired(file, Save,
            W(PdfWarningKind.PageSizeAssumed,
                $"Page 1 (object 3) does not say how large it is: its /MediaBox, {shown}, spans no area. The size of US Letter, 612 by 792 points, is used for it.", obj: 3));
        Equal(612.0, doc.Pages[0].Width);
        Equal(792.0, doc.Pages[0].Height);
        var saved = PdfDocument.Open(doc.ToArray(), Strict);
        Equal(612.0, saved.Pages[0].Width, "the page is saved with the size that was used:");
    }

    [Fact]
    public static void ACropBoxThatSpansNoAreaIsPassedOverLikeOneThatIsNoBox()
    {
        byte[] file = RawPdf.Build("/Root 1 0 R", Catalog, Pages, "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 300] /CropBox [0 0 0 0] /Contents 4 0 R>>", Content);
        var doc = PdfDocument.Open(file, Strict);
        Equal(200.0, doc.Pages[0].Width);
        Equal(300.0, doc.Pages[0].Height);
        doc.ToArray();
        True(doc.Pages[0].Dictionary.ContainsKey("CropBox"), "a page that is only saved keeps it");
        using (var g = doc.Pages[0].CreateGraphics()) g.DrawRectangle(null, PdfColor.Red, 1, 1, 5, 5);
        True(!PdfDocument.Open(doc.ToArray()).Pages[0].Dictionary.ContainsKey("CropBox"), "one that is drawn on is shown whole by every viewer");
        Equal(0, doc.Warnings.Count);
    }

    // ---- the page tree -------------------------------------------------------------------------------

    private const string Skipped = " It was skipped, so the document may have fewer pages than the file was meant to have.";

    [Fact]
    public static void TheCatalogInThePageTreeIsSkippedAndNeverWrittenToAsAPage()
    {
        // The catalog became page 2, and was saved with the entries of a page: a size and a parent.
        byte[] file = RawPdf.Build("/Root 1 0 R", Catalog, "<</Type /Pages /Kids [3 0 R 1 0 R] /Count 2>>", Page, Content);
        var doc = Repaired(file, Save,
            W(PdfWarningKind.PageTreeNodeSkipped,
                "Entry 2 in the list of pages (/Kids) of object 2 is object 1, which is the document catalog, not a page or a group of pages." + Skipped, obj: 1));
        Equal(1, doc.Pages.Count);
        foreach (var catalog in new[] { doc.Catalog, PdfDocument.Open(doc.ToArray(), Strict).Catalog })
            Equal("Pages, Type", string.Join(", ", catalog.Entries.Keys.Where(k => k != "Metadata").OrderBy(k => k, StringComparer.Ordinal)), "the catalog has what a catalog has:");
    }

    [Fact]
    public static void ACatalogThatNamesItselfAsThePageTreeHasNoPages()
    {
        byte[] file = RawPdf.Build("/Root 1 0 R", "<</Type /Catalog /Pages 1 0 R /Kids [2 0 R]>>", Page.Replace("/Parent 2 0 R", "/Parent 1 0 R").Replace("/Contents 4 0 R", "/Contents 3 0 R"), Content);
        var doc = Repaired(file, SaveWithAPage,
            W(PdfWarningKind.PageTreeNodeSkipped,
                "What the document catalog names as the pages of the document (/Pages) is object 1, which is the document catalog, not a page or a group of pages. The document was opened without pages.", obj: 1));
        Equal(1, doc.Pages.Count);
        True(!doc.Catalog.ContainsKey("MediaBox") && !doc.Catalog.ContainsKey("Parent"), "the catalog was not written to as a page");
    }

    [Theory]
    [InlineData("<</Type /Font /Subtype /Type1 /BaseFont /Helvetica>>", "Font")]
    [InlineData("<</Type /Annot /Subtype /Link /Rect [0 0 9 9]>>", "Annot")]
    [InlineData("<</Type /page /MediaBox [0 0 9 9]>>", "page")]
    [InlineData("<</Type /Catalog /Pages 2 0 R>>", "Catalog")]
    public static void WhatSaysItIsSomethingElseThanAPageIsSkippedAndNotWrittenTo(string other, string type)
    {
        byte[] file = RawPdf.Build("/Root 1 0 R", Catalog, "<</Type /Pages /Kids [3 0 R 5 0 R] /Count 2>>", Page, Content, other);
        var doc = Repaired(file, Save,
            W(PdfWarningKind.PageTreeNodeSkipped,
                $"Entry 2 in the list of pages (/Kids) of object 2 is object 5, which is a dictionary that says it is of the type '{type}' (/Type), not a page or a group of pages." + Skipped, obj: 5));
        Equal(1, doc.Pages.Count);
        // A file that is opened afresh and saved: what was skipped is not given the entries of a page.
        var fresh = PdfDocument.Open(file);
        var listed = (PdfDictionary)fresh.Catalog.GetDict("Pages")!.GetArray("Kids")![1];
        fresh.ToArray();
        True(!listed.ContainsKey("Parent") && !listed.ContainsKey("Resources"), "it was not given the entries of a page");
    }

    [Fact]
    public static void APageThatDoesNotSayWhatItIsIsStillAPage()
    {
        // Files whose pages leave /Type out exist. Reading them as pages loses nothing, so nothing is reported.
        byte[] file = RawPdf.Build("/Root 1 0 R", Catalog, "<</Kids [3 0 R] /Count 1>>", "<</Parent 2 0 R /MediaBox [0 0 200 300] /Contents 4 0 R>>", Content);
        var doc = PdfDocument.Open(file, Strict);
        Equal(1, doc.Pages.Count);
        Equal(Drawn + "\n", ContentOf(doc.Pages[0]));
        doc.ToArray();
        Equal(0, doc.Warnings.Count);
    }

    [Fact]
    public static void AGroupOfPagesThatIsListedBeneathItselfIsSkippedThere()
    {
        byte[] file = RawPdf.Build("/Root 1 0 R", Catalog, "<</Type /Pages /Kids [3 0 R 5 0 R] /Count 2>>", Page, Content,
            "<</Type /Pages /Parent 2 0 R /Kids [2 0 R 5 0 R 6 0 R] /Count 1>>",
            "<</Type /Page /Parent 5 0 R /MediaBox [0 0 100 100] /Contents 4 0 R>>");
        var doc = Repaired(file, Save,
            W(PdfWarningKind.PageTreeNodeSkipped,
                "Entry 1 in the list of pages (/Kids) of object 5 is object 2, a group of pages that this entry is itself beneath. It was skipped, because a group cannot be one of the pages it holds.", obj: 2),
            W(PdfWarningKind.PageTreeNodeSkipped,
                "Entry 2 in the list of pages (/Kids) of object 5 is object 5, a group of pages that this entry is itself beneath. It was skipped, because a group cannot be one of the pages it holds.", obj: 5));
        Equal(2, doc.Pages.Count, "the pages beside the ring are read:");
    }

    // ---- what a stream says about how its data was prepared ------------------------------------------

    [Theory]
    [InlineData("/DecodeParms 7", "its /DecodeParms is not a dictionary, and was passed over")]
    [InlineData("/DecodeParms (none)", "its /DecodeParms is not a dictionary, and was passed over")]
    [InlineData("/DecodeParms <</Predictor /Up /Columns 4>>", "the /Predictor in its /DecodeParms is not a number, and was passed over")]
    // The format has no predictor 0. It stands for none, which 1 does: main read it so, and it is read so again.
    [InlineData("/DecodeParms <</Predictor 0 /Columns 4>>", "the /Predictor in its /DecodeParms is 0, which the format does not have, and was read as none")]
    [InlineData("/DecodeParms <</Predictor -3>>", "the /Predictor in its /DecodeParms is -3, which the format does not have, and was read as none")]
    public static void WhatAStreamSaysAboutItsPredictorIsPassedOverWhenItCannotBeReadAndReported(string parms, string passedOver)
    {
        byte[] file = WithContent("/Filter /FlateDecode " + parms, Deflated(Drawn));
        Equal(0, PdfDocument.Open(file).Warnings.Count, "nothing is known before the data is unpacked:");
        var doc = Repaired(file, ReadContent,
            W(PdfWarningKind.StreamNotDecoded,
                $"The stream of object 4 says how its data was prepared for compression in a way that is not by the rules: {passedOver}. Its data may not be what the file meant.", obj: 4));
        Equal(Drawn + "\n", ContentOf(doc.Pages[0]), "the data is given as it was unpacked:");
    }

    [Theory]
    [InlineData("/DecodeParms <</Predictor 12 /Columns (4)>>", "the /Columns in its /DecodeParms is not a number, and was passed over")]
    [InlineData("/DecodeParms <</Predictor 12 /Columns 4 /Colors /Three>>", "the /Colors in its /DecodeParms is not a number, and was passed over")]
    [InlineData("/DecodeParms <</Predictor 12 /Columns 4 /BitsPerComponent [8]>>", "the /BitsPerComponent in its /DecodeParms is not a number, and was passed over")]
    public static void OtherNumbersOfThePredictorThatAreNoNumbersAreReportedToo(string parms, string passedOver)
    {
        // Two rows of four bytes, each with the byte before it that says how the row was prepared.
        byte[] file = WithContent("/Filter /FlateDecode " + parms, Deflated("\0abcd\0efgh"));
        var doc = PdfDocument.Open(file);
        _ = Unpacked(doc);
        Equal($"The stream of object 4 says how its data was prepared for compression in a way that is not by the rules: {passedOver}. Its data may not be what the file meant.", doc.Warnings[0].Message);
        Equal(PdfWarningKind.StreamNotDecoded, doc.Warnings[0].Kind);
        Assert.Throws<PdfFormatException>(() => Unpacked(PdfDocument.Open(file, Strict)));
    }

    [Theory]
    [InlineData("", "/Filter /FlateDecode")]
    [InlineData("/DecodeParms null", "/Filter /FlateDecode")]
    [InlineData("/DecodeParms <<>>", "/Filter /FlateDecode")]
    [InlineData("/DecodeParms <</Predictor 1>>", "/Filter /FlateDecode")]
    [InlineData("/DecodeParms [null]", "/Filter [/FlateDecode]")]
    [InlineData("/DP <</Predictor 1 /Columns 4>>", "/Filter /Fl")]
    public static void AStreamWithoutAPredictorIsNotReported(string parms, string filter)
    {
        var doc = PdfDocument.Open(WithContent(filter + " " + parms, Deflated(Drawn)), Strict);
        Equal(Drawn + "\n", ContentOf(doc.Pages[0]));
        Equal(0, doc.Warnings.Count);
    }

    [Fact]
    public static void ARowThatSaysItWasPreparedInAWayTheFormatDoesNotHaveIsLeftAsItIsAndReported()
    {
        // Three rows of four bytes. The byte before the second says 7, and the format has 0 to 4.
        byte[] file = WithContent("/Filter /FlateDecode /DecodeParms <</Predictor 12 /Columns 4>>", Deflated("\0abcd\u0007efgh\u0002\u0001\u0001\u0001\u0001"));
        var doc = PdfDocument.Open(file);
        Equal("abcdefghfghi", Encoding.Latin1.GetString(Unpacked(doc)), "the row is left as it is, and the next is read from it:");
        var warning = Assert.Single(doc.Warnings);
        Equal(PdfWarningKind.StreamNotDecoded, warning.Kind);
        Equal(4, warning.ObjectNumber);
        Assert.Equal("The data of the stream of object 4 is damaged: a row of its data says it was filtered in a way the format does not have, and was left as it is. What could be unpacked of it is used, which is 12 bytes.", warning.Message);
        var refused = Assert.Throws<PdfFormatException>(() => Unpacked(PdfDocument.Open(file, Strict)));
        Assert.Equal(warning.Message + StrictAdvice, refused.Message);

        // Rows prepared in each way the format has are undone, and nothing is reported.
        byte[] rows = { 0, 10, 20, 30, 40, 1, 1, 1, 1, 1, 2, 1, 1, 1, 1, 3, 2, 2, 2, 2, 4, 1, 1, 1, 1 };
        var good = PdfDocument.Open(WithContent("/Filter /FlateDecode /DecodeParms <</Predictor 15 /Columns 4>>", Packed(rows)), Strict);
        Equal("10 20 30 40 | 1 2 3 4 | 2 3 4 5 | 3 5 6 7 | 4 6 7 8", string.Join(" | ", Unpacked(good).Chunk(4).Select(row => string.Join(" ", row))));
        Equal(0, good.Warnings.Count);
    }

    // ---- strings that have no end ----------------------------------------------------------------------

    [Fact]
    public static void AStringWithoutItsEndIsReadToTheEndOfTheFileAndReported()
    {
        // The title is an object of its own, and its closing parenthesis is missing.
        byte[] file = RawPdf.Build("/Root 1 0 R /Info 5 0 R", Catalog, Pages, Page, Content, "<</Title 6 0 R>>", "(never closed");
        int start = At(file, "(never closed");
        var doc = Repaired(file, Save,
            W(PdfWarningKind.ObjectRepaired, $"The string that starts at byte {start} in object 6 has no closing ')' before the end of the data. It is read up to that end.", obj: 6, offset: start));
        Assert.StartsWith("never closed\nendobj\nxref", doc.Info.Title);
    }

    [Fact]
    public static void AHexadecimalStringWithoutItsEndIsReadToTheEndOfItsDataAndReported()
    {
        // In a file with a table and a trailer, a '>' always follows somewhere. So the string is the last thing
        // in an object stream, whose data ends where the string should.
        byte[] file = ModernFile(
            new[]
            {
                (1, Catalog), (2, Pages),
                (3, "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 300] /Contents 4 0 R /PieceA 5 0 R>>"), (4, Content),
                (6, ObjectStream(false, (5, "<4869"))),
            },
            new[] { (5, 6, 0) });
        var doc = Repaired(file, Save,
            W(PdfWarningKind.ObjectRepaired,
                "The hexadecimal string that starts at byte 4 of the unpacked data of object stream 6 in object 5 has no closing '>' before the end of the data. It is read up to that end.", obj: 5));
        Equal("Hi", Encoding.ASCII.GetString(((PdfString)doc.Pages[0].Dictionary.Get("PieceA")!).Bytes));
    }

    // ---- the header ------------------------------------------------------------------------------------

    [Fact]
    public static void TheHeaderIsLookedForInTheFirst1024BytesAndNoFurther()
    {
        byte[] good = OnePage();
        var within = PdfDocument.Open(new byte[1024].Select(_ => (byte)'%').Concat(good).ToArray());
        Equal(PdfWarningKind.HeaderMisplaced, within.Warnings[0].Kind);
        Assert.Equal(BytesBefore(1024) + FromItsHeader, within.Warnings[0].Message);
        Equal(1, within.Pages.Count);
        within.ToArray();
        Equal(1, within.Warnings.Count, "the table of the file is used:");

        // One byte further, and it is not a PDF file: a header that far in is something else that holds a PDF.
        foreach (var options in new[] { new PdfOpenOptions(), Strict })
        {
            var refused = Assert.Throws<PdfFormatException>(() => PdfDocument.Open(new byte[1025].Select(_ => (byte)'%').Concat(good).ToArray(), options));
            Assert.Equal("This is not a PDF file: the header '%PDF-', which a PDF starts with, is not within its first 1,024 bytes.", refused.Message);
        }
    }

    // NUXPDF-77. Bytes before the header: the places the file gives are counted from the header.

    private const string FromItsHeader = " The places the file gives for its table and its objects are counted from the header, as they were before those bytes were put in front.";
    private const string FromItsFirstByte = " The places the file gives for its table and its objects are counted from its first byte, as the file has them.";

    private static string BytesBefore(int count) => $"The file does not start with the PDF header: {count} bytes come before '%PDF-'. They were passed over.";

    /// <summary>The file with something put in front of it, as a web response saved with its headers has.</summary>
    private static byte[] After(string before, byte[] file) => Encoding.Latin1.GetBytes(before + Text(file));

    private const string WebHeaders = "HTTP/1.1 200 OK\r\n\r\n";   // 19 bytes

    [Fact]
    public static void AFileWithBytesBeforeItsHeaderIsReadByItsOwnTable()
    {
        // Object 4, the content of the page, is in this file twice. The table has the first. The second was left
        // behind by whatever wrote the file: nothing leads to it. Reading through the whole file, which is what
        // a table that cannot be used leads to, takes the last one of a number and so shows what the file does not.
        byte[] good = Edit(OnePage(RawPdf.Stream("", Encoding.ASCII.GetBytes("BT (Left behind) Tj ET"))), "5 0 obj", "4 0 obj");
        var sound = PdfDocument.Open(good, Strict);
        Equal(Drawn + "\n", ContentOf(sound.Pages[0]), "the file as it is:");
        sound.ToArray();
        Equal(0, sound.Warnings.Count);

        var doc = Repaired(After(WebHeaders, good), Save, W(PdfWarningKind.HeaderMisplaced, BytesBefore(19) + FromItsHeader, offset: 0));
        Equal(Drawn + "\n", ContentOf(doc.Pages[0]), "with bytes before its header, the file shows what its table has:");
    }

    [Fact]
    public static void AFileThatWasChangedAndHasBytesBeforeItsHeaderIsReadThroughAllItsTables()
    {
        // A file that was changed after it was made: the change is added at its end, with a table of its own
        // that names the table before it (/Prev). That place is counted from the header like every other.
        byte[] first = OnePage();
        var text = new StringBuilder(Text(first));
        int changed = text.Length;
        text.Append("4 0 obj\n").Append(RawPdf.Stream("", Encoding.ASCII.GetBytes("BT (Changed) Tj ET"))).Append("\nendobj\n");
        int table = text.Length;
        text.Append($"xref\n4 1\n{changed:D10} 00000 n \ntrailer\n<</Size 5 /Root 1 0 R /Prev {At(first, "xref\n")}>>\nstartxref\n{table}\n%%EOF\n");
        byte[] good = Encoding.Latin1.GetBytes(text.ToString());
        var sound = PdfDocument.Open(good, Strict);
        Equal("BT (Changed) Tj ET\n", ContentOf(sound.Pages[0]));

        var doc = Repaired(After(WebHeaders, good), Save, W(PdfWarningKind.HeaderMisplaced, BytesBefore(19) + FromItsHeader, offset: 0));
        Equal(1, doc.Pages.Count, "the page, which only the first table has:");
        Equal("BT (Changed) Tj ET\n", ContentOf(doc.Pages[0]), "its content, which the second table has:");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void AFileOfPackedObjectsWithBytesBeforeItsHeaderIsReadByItsTable(bool packTable)
    {
        // The table is a cross-reference stream here, and one object is in an object stream.
        byte[] good = ModernFile(
            new[]
            {
                (1, Catalog), (2, Pages),
                (3, "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 300] /Contents 4 0 R /PieceA 5 0 R>>"), (4, Content),
                (6, ObjectStream(true, (5, "(Hi)"))),
            },
            new[] { (5, 6, 0) }, packTable: packTable);
        Equal(0, PdfDocument.Open(good, Strict).Warnings.Count);
        var doc = Repaired(After(WebHeaders, good), Save, W(PdfWarningKind.HeaderMisplaced, BytesBefore(19) + FromItsHeader, offset: 0));
        Equal("Hi", Encoding.ASCII.GetString(((PdfString)doc.Pages[0].Dictionary.Get("PieceA")!).Bytes));
        Equal(Drawn + "\n", ContentOf(doc.Pages[0]));
    }

    [Fact]
    public static void AFileForOldAndNewReadersWithBytesBeforeItsHeaderIsReadThroughItsTableAndItsStream()
    {
        // The trailer of the table names a cross-reference stream (/XRefStm), which has the font of the page
        // where the table hides it. That place is counted from the header too.
        byte[] good = ForOldAndNewReaders('f', 2, out _);
        var doc = Repaired(After(WebHeaders, good), Save, W(PdfWarningKind.HeaderMisplaced, BytesBefore(19) + FromItsHeader, offset: 0));
        Equal("Helvetica", FontOfThePage(doc), "the font of the page, which only the stream leads to:");
    }

    [Fact]
    public static void AFileThatCountsFromItsFirstByteInSpiteOfBytesBeforeItsHeaderIsReadAsItCounts()
    {
        // Written, or put right, by a program that counted the bytes in front: nothing starts where the places
        // lead counted from the header, and the table is where the file says counted from its first byte.
        const string before = "%!first line\n";
        var doc = Repaired(CountingWhatIsInFront(before, OnePage()), Save, W(PdfWarningKind.HeaderMisplaced, BytesBefore(before.Length) + FromItsFirstByte, offset: 0));
        Equal(Drawn + "\n", ContentOf(doc.Pages[0]));

        // Counted from the header, the place of the table falls into the middle of a number here, the 5 of
        // "15 0 obj". An object starts at the start of its number and nowhere else, so nothing starts there.
        byte[] good = OnePage();
        byte[] withMore = Edit(good, ">>\nstartxref", ">>\n15 0 obj\n(left behind)\nendobj\nstartxref");
        string front = "%" + new string('x', At(withMore, "15 0 obj") + 1 - At(withMore, "xref\n") - 2) + "\n";
        byte[] file = CountingWhatIsInFront(front, withMore);
        int table = At(file, "xref\n");
        Equal("5 0 obj", Text(file).Substring(table + front.Length, 7), "where the place of the table leads when it is counted from the header:");
        doc = Repaired(file, Save, W(PdfWarningKind.HeaderMisplaced, BytesBefore(front.Length) + FromItsFirstByte, offset: 0));
        Equal(Drawn + "\n", ContentOf(doc.Pages[0]));
    }

    /// <summary>The file with something in front of it, and every place it gives counted from the first byte of what results.</summary>
    private static byte[] CountingWhatIsInFront(string before, byte[] file)
    {
        string moved = Regex.Replace(Text(file), @"(\d{10}) 00000 n", m => (long.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) + before.Length).ToString("D10", CultureInfo.InvariantCulture) + " 00000 n");
        moved = Regex.Replace(moved, @"startxref\n(\d+)", m => "startxref\n" + (int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) + before.Length).ToString(CultureInfo.InvariantCulture));
        return Encoding.Latin1.GetBytes(before + moved);
    }

    /// <summary>
    /// One page whose content, object 4, is in the file twice. The table has the first. Reading through the
    /// whole file takes the second, so a reader that sets the table aside shows "Left behind".
    /// </summary>
    private static byte[] WithAnObjectLeftBehind() =>
        Edit(OnePage(RawPdf.Stream("", Encoding.ASCII.GetBytes("BT (Left behind) Tj ET"))), "5 0 obj", "4 0 obj");

    [Theory]
    // The 'startxref' line leads to the end of the line before the word 'xref'. A table is read from there:
    // white space before it is passed over.
    [InlineData(WebHeaders, true, false)]
    [InlineData(WebHeaders, false, false)]
    // With one byte in front, that place counted from the header is the word itself, so a table is found
    // both ways. Its entries lead to their objects only when they are counted from the first byte.
    [InlineData("\n", true, false)]
    // The word 'xref' follows the 'endobj' before it with nothing between them.
    [InlineData(WebHeaders, true, true)]
    [InlineData("\n", true, true)]
    public static void AFileThatCountsFromItsFirstByteIsReadByItsTableAsAFileWithoutBytesInFrontIs(string before, bool leftBehind, bool tight)
    {
        byte[] good = leftBehind ? WithAnObjectLeftBehind() : OnePage();
        int table = At(good, "xref\n");
        good = tight
            ? Edit(Edit(good, "endobj\nxref\n", "endobjxref\n"), $"startxref\n{table}", $"startxref\n{table - 1}")
            : Edit(good, $"startxref\n{table}", $"startxref\n{table - 1}");
        // By itself the file is sound: it is read by its table, in strict mode too.
        var sound = PdfDocument.Open(good, Strict);
        Equal(Drawn + "\n", ContentOf(sound.Pages[0]), "the file as it is:");
        sound.ToArray();
        Equal(0, sound.Warnings.Count);

        var doc = Repaired(CountingWhatIsInFront(before, good), Save, W(PdfWarningKind.HeaderMisplaced, BytesBefore(before.Length) + FromItsFirstByte, offset: 0));
        Equal(1, doc.Pages.Count);
        Equal(Drawn + "\n", ContentOf(doc.Pages[0]), "the page shows what the table has:");
    }

    [Fact]
    public static void AFileThatHoldsATableForEachWayOfCountingIsReadCountingFromItsHeader()
    {
        // A file made for it: 400 bytes in front, then the objects twice, each time with their own content, and
        // two tables 400 bytes apart. The 'startxref' line gives the place of the first table counted from the
        // first byte, which counted from the header is the place of the second. The first table has the second
        // set of objects where they are counted from the first byte, the second table has the first set where
        // they are counted from the header. Each way of counting finds a table and every object of it.
        const int inFront = 400;
        var sb = new StringBuilder(new string('%', inFront - 1) + "\n%PDF-1.7\n");
        var sets = new[] { new List<int>(), new List<int>() };
        string[] shown = { "BT (Counted from the header) Tj ET", "BT (Counted from the first byte) Tj ET" };
        for (int set = 0; set < 2; set++)
        {
            int number = 0;
            foreach (string body in new[] { Catalog, Pages, Page, RawPdf.Stream("", Encoding.ASCII.GetBytes(shown[set])) })
            {
                sets[set].Add(sb.Length);
                sb.Append(++number).Append(" 0 obj\n").Append(body).Append("\nendobj\n");
            }
        }
        static string Table(List<int> places, int less) =>
            "xref\n0 5\n0000000000 65535 f \n" + string.Concat(places.Select(place => (place - less).ToString("D10", CultureInfo.InvariantCulture) + " 00000 n \n")) + "trailer\n<</Size 5 /Root 1 0 R>>\n";
        int first = sb.Length;
        string fromTheFirstByte = Table(sets[1], 0);
        sb.Append(fromTheFirstByte).Append(' ', inFront - fromTheFirstByte.Length - 1).Append('\n');
        Equal(first + inFront, sb.Length, "the second table is 400 bytes after the first:");
        sb.Append(Table(sets[0], inFront)).Append("startxref\n").Append(first).Append("\n%%EOF\n");
        byte[] file = Encoding.Latin1.GetBytes(sb.ToString());

        var doc = Repaired(file, Save, W(PdfWarningKind.HeaderMisplaced, BytesBefore(inFront) + FromItsHeader, offset: 0));
        Equal(shown[0] + "\n", ContentOf(doc.Pages[0]));

        // Without its second table the same file counts from its first byte, and is read so.
        byte[] oneTable = Encoding.Latin1.GetBytes(sb.ToString().Replace(Table(sets[0], inFront), ""));
        doc = Repaired(oneTable, Save, W(PdfWarningKind.HeaderMisplaced, BytesBefore(inFront) + FromItsFirstByte, offset: 0));
        Equal(shown[1] + "\n", ContentOf(doc.Pages[0]));

        // So it does when its second table leads to objects, but for each number to an object of another
        // number: an object counts for a table when it is the one the table has there.
        var toOthers = sets[0].Skip(1).Append(sets[0][0]).ToList();
        byte[] wrongNumbers = Encoding.Latin1.GetBytes(sb.ToString().Replace(Table(sets[0], inFront), Table(toOthers, inFront)));
        doc = Repaired(wrongNumbers, Save, W(PdfWarningKind.HeaderMisplaced, BytesBefore(inFront) + FromItsFirstByte, offset: 0));
        Equal(shown[1] + "\n", ContentOf(doc.Pages[0]));
    }

    [Theory]
    // The table before the last one is the stream itself, or a table that names the stream as the one before it.
    [InlineData(false)]
    [InlineData(true)]
    public static void AStreamThatATableNamesTwiceStillLeadsToTheTableBeforeIt(bool withATableBetween)
    {
        // NUXPDF-271. Three saves. The first has a table, the second a cross-reference stream that names it (/Prev). The last table
        // names that stream both for new readers (/XRefStm) and as the one before it (/Prev). Reading it for the one is not reading
        // what comes before it for the other: the text of the page is in the first save alone, and was lost without a warning.
        var sb = new StringBuilder("%PDF-1.5\n");
        var at = new int[6];
        void Add(int number, string body)
        {
            at[number] = sb.Length;
            sb.Append(number).Append(" 0 obj\n").Append(body).Append("\nendobj\n");
        }
        string Line() => sb.Length.ToString(CultureInfo.InvariantCulture) + "\n%%EOF\n";
        Add(4, Content);
        string end = Line();
        int first = sb.Length;
        sb.Append(CultureInfo.InvariantCulture, $"xref\n0 1\n0000000000 65535 f \n4 1\n{at[4]:D10} 00000 n \ntrailer\n<</Size 5 /Root 1 0 R>>\nstartxref\n{end}");
        Add(1, Catalog);
        Add(2, Pages);
        Add(3, "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 300] /Contents 4 0 R>>");
        byte[] rows = [.. new[] { 1, 2, 3 }.SelectMany(number => new byte[] { 1, (byte)(at[number] >> 8), (byte)at[number], 0 })];
        end = Line();
        Add(5, RawPdf.Stream($"/Type /XRef /Size 6 /Index [1 3] /W [1 2 1] /Root 1 0 R /Prev {first}", rows));
        sb.Append("startxref\n").Append(end);
        int before = at[5];
        if (withATableBetween)
        {
            end = Line();
            before = sb.Length;
            sb.Append(CultureInfo.InvariantCulture, $"xref\n0 0\ntrailer\n<</Size 6 /Root 1 0 R /Prev {at[5]}>>\nstartxref\n{end}");
        }
        end = Line();
        sb.Append(CultureInfo.InvariantCulture, $"xref\n0 0\ntrailer\n<</Size 6 /Root 1 0 R /XRefStm {at[5]} /Prev {before}>>\nstartxref\n{end}");
        byte[] file = Encoding.Latin1.GetBytes(sb.ToString());

        // Nothing of it is damaged, so there is nothing to warn of.
        Equal(Drawn + "\n", ContentOf(PdfDocument.Open(file, Strict).Pages[0]));
    }

    [Fact]
    public static void WithBytesBeforeTheHeaderTheStreamThatATableNamesIsNotTakenForTheTableBeforeIt()
    {
        // A file that was changed, with bytes before its header. Its last table names a cross-reference stream
        // (/XRefStm) and the table before it (/Prev). The file has as many bytes in front as there are between
        // that earlier table and the stream, so the number the file gives for the stream is the byte where the
        // earlier table is. Each is read at its own place: what has been read is told apart by where it is.
        var sb = new StringBuilder("%PDF-1.5\n");
        var at = new int[11];
        void Add(int number, string body)
        {
            at[number] = sb.Length;
            sb.Append(number).Append(" 0 obj\n").Append(body).Append("\nendobj\n");
        }
        Add(1, Catalog);
        Add(2, Pages);
        Add(3, "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 300] /Contents 4 0 R /PieceA 9 0 R /PieceB 10 0 R>>");
        Add(4, Content);
        Add(9, "(From the first table)");
        int earlier = sb.Length;
        sb.Append("xref\n0 5\n0000000000 65535 f \n");
        for (int number = 1; number <= 4; number++) sb.Append(at[number].ToString("D10", CultureInfo.InvariantCulture)).Append(" 00000 n \n");
        sb.Append("9 1\n").Append(at[9].ToString("D10", CultureInfo.InvariantCulture)).Append(" 00000 n \ntrailer\n<</Size 10 /Root 1 0 R>>\nstartxref\n").Append(earlier).Append("\n%%EOF\n");
        Add(10, "(From the stream)");
        // One row, for object 10: in use, its place in two bytes, its generation.
        Add(8, RawPdf.Stream("/Type /XRef /Size 11 /Index [10 1] /W [1 2 1]", new byte[] { 1, (byte)(at[10] >> 8), (byte)at[10], 0 }));
        int last = sb.Length;
        sb.Append("xref\n0 1\n0000000000 65535 f \ntrailer\n<</Size 11 /Root 1 0 R /XRefStm ").Append(at[8]).Append(" /Prev ").Append(earlier).Append(">>\nstartxref\n").Append(last).Append("\n%%EOF\n");
        byte[] good = Encoding.Latin1.GetBytes(sb.ToString());
        static string Piece(PdfDocument doc, string key) => Encoding.ASCII.GetString(((PdfString)doc.Pages[0].Dictionary.Get(key)!).Bytes);
        var sound = PdfDocument.Open(good, Strict);
        Equal("From the first table", Piece(sound, "PieceA"));
        Equal("From the stream", Piece(sound, "PieceB"));

        string before = "%" + new string('x', at[8] - earlier - 2) + "\n";
        byte[] file = After(before, good);
        Equal(at[8], At(file, "xref\n0 5"), "the earlier table is at the byte the file gives for the stream:");
        var doc = Repaired(file, Save, W(PdfWarningKind.HeaderMisplaced, BytesBefore(before.Length) + FromItsHeader, offset: 0));
        Equal("From the first table", Piece(doc, "PieceA"));
        Equal("From the stream", Piece(doc, "PieceB"));
    }

    [Fact]
    public static void WithBytesBeforeTheHeaderATableThatLeadsNowhereIsStillRebuiltAndThePlacesAreToldAsTheFileCounts()
    {
        byte[] good = OnePage();
        int table = At(good, "xref\n"), content = At(good, "4 0 obj");

        // A place that is no place, 0, stays that: the bytes in front are not added to it.
        byte[] none = After(WebHeaders, Edit(good, $"startxref\n{table}", "startxref\n0"));
        Repaired(none, Save,
            W(PdfWarningKind.HeaderMisplaced, BytesBefore(19) + FromItsHeader, offset: 0),
            W(PdfWarningKind.CrossReferenceRebuilt,
                $"The cross-reference table of the file, which says where each object is, could not be used: The 'startxref' line at byte {At(none, "startxref")} gives byte 0 for the table, counted from the header at byte 19, and the file has {none.Length} bytes. The objects were found by reading through the whole file instead."));

        // The 'startxref' line leads to nothing, counted either way: the objects are found by reading through the file.
        byte[] nowhere = After(WebHeaders, Edit(good, $"startxref\n{table}", "startxref\n7"));
        var doc = Repaired(nowhere, Save,
            W(PdfWarningKind.HeaderMisplaced, BytesBefore(19) + FromItsHeader, offset: 0),
            W(PdfWarningKind.CrossReferenceRebuilt,
                "The cross-reference table of the file, which says where each object is, could not be used: Byte 26, where the table should be, has neither a table (the word 'xref') nor a cross-reference stream. The objects were found by reading through the whole file instead."));
        Equal(Drawn + "\n", ContentOf(doc.Pages[0]));

        // A place beyond the end of the file is told as the file gives it, with where the file counts from.
        byte[] beyond = After(WebHeaders, Edit(good, $"startxref\n{table}", "startxref\n99999"));
        Repaired(beyond, Save,
            W(PdfWarningKind.HeaderMisplaced, BytesBefore(19) + FromItsHeader, offset: 0),
            W(PdfWarningKind.CrossReferenceRebuilt,
                $"The cross-reference table of the file, which says where each object is, could not be used: The 'startxref' line at byte {At(beyond, "startxref")} gives byte 99999 for the table, counted from the header at byte 19, and the file has {beyond.Length} bytes. The objects were found by reading through the whole file instead."));

        byte[] entry = After(WebHeaders, Edit(good, $"{content:D10} 00000 n", "0000099999 00000 n"));
        doc = Repaired(entry, Save,
            W(PdfWarningKind.HeaderMisplaced, BytesBefore(19) + FromItsHeader, offset: 0),
            W(PdfWarningKind.CrossReferenceRebuilt,
                $"Object 4 could not be read from the place the cross-reference table gives for it: The table gives byte 99999 for it, counted from the header at byte 19, and the file has {entry.Length} bytes. The table was set aside, and the objects were found by reading through the whole file instead.", obj: 4));
        Equal(Drawn + "\n", ContentOf(doc.Pages[0]));

        // Once the objects were found by reading through the file, their places are where they are in the bytes,
        // and are told so. The object that the page names here stands at the very first byte, before the header,
        // which is the one place the reader does not take an object from.
        byte[] names = Encoding.Latin1.GetBytes(Text(good).Replace("/Contents 4 0 R", "/Contents 4 0 R /PieceA 9 0 R"));
        byte[] inFront = After("9 0 obj\n(In front)\nendobj\n", Edit(names, $"startxref\n{table}", "startxref\n7"));
        var last = PdfDocument.Open(inFront);
        last.ToArray();
        Assert.Equal($"Object 9 could not be read and is treated as null, so what it held is missing from the document: The table gives byte 0 for it, and the file has {inFront.Length} bytes.",
            last.Warnings.Single(w => w.Kind == PdfWarningKind.ObjectUnreadable).Message);

        // The same fault in a file that starts with its header is told without that.
        Repaired(Edit(good, $"{content:D10} 00000 n", "0000099999 00000 n"), Save,
            W(PdfWarningKind.CrossReferenceRebuilt,
                $"Object 4 could not be read from the place the cross-reference table gives for it: The table gives byte 99999 for it, and the file has {good.Length} bytes. The table was set aside, and the objects were found by reading through the whole file instead.", obj: 4));
    }

    // ---- what goes with a page that is removed ---------------------------------------------------------

    [Theory]
    [InlineData("<</Type /Font /Subtype /Type1 /BaseFont /Helvetica>>", true)]
    // What does not say it is something else can be an annotation, and goes with the page.
    [InlineData("<</Subtype /Link /Rect [0 0 9 9] /BaseFont /Helvetica>>", false)]
    [InlineData("<</Type /Annot /Subtype /Link /Rect [0 0 9 9] /BaseFont /Helvetica>>", false)]
    public static void WhatARemovedPageListsAsAnAnnotationAndIsSomethingElseStaysInTheDocument(string listed, bool stays)
    {
        // A damaged or hostile file: the second page lists, among its annotations, the font of the first.
        // Taking the second page out must not take the font of the page that stays.
        byte[] file = RawPdf.Build("/Root 1 0 R", Catalog, "<</Type /Pages /Kids [3 0 R 5 0 R] /Count 2>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 300] /Contents 4 0 R /Resources <</Font <</F1 6 0 R>>>>>>", Content,
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 300] /Contents 4 0 R /Annots [6 0 R]>>", listed);
        var doc = PdfDocument.Open(file);
        doc.RemovePage(1);
        var saved = PdfDocument.Open(doc.ToArray(), Strict);
        Equal(1, saved.Pages.Count);
        Equal(stays ? "Helvetica" : null, FontOfThePage(saved), "the font of the page that stays:");
    }

    // ---- warnings that are left out are counted once ---------------------------------------------------

    [Fact]
    public static void AWarningThatIsLeftOutIsCountedOnceHoweverOftenItIsMet()
    {
        // 1,200 pages, each with content that is cut short. The list keeps the first thousand warnings.
        byte[] cut = Deflated(LongContent)[..40];
        var objects = new List<string> { Catalog, "" };
        var kids = new StringBuilder();
        for (int i = 0; i < 1200; i++)
        {
            objects.Add($"<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 300] /Contents {objects.Count + 2} 0 R>>");
            kids.Append(objects.Count).Append(" 0 R ");
            objects.Add(RawPdf.Stream("/Filter /FlateDecode", cut));
        }
        objects[1] = $"<</Type /Pages /Kids [{kids}] /Count 1200>>";
        var doc = PdfDocument.Open(RawPdf.Build("/Root 1 0 R", objects.ToArray()));
        Equal(1200, doc.Pages.Count);
        const string leftOut = "200 more warnings were left out: the list keeps the first 1,000. A file with this many is damaged throughout.";
        for (int round = 0; round < 3; round++)
        {
            ReadContent(doc);
            Equal(1001, doc.Warnings.Count);
            Assert.Equal(leftOut, doc.Warnings[1000].Message);
        }
        var before = doc.Warnings;
        ReadContent(doc);
        True(ReferenceEquals(before, doc.Warnings), "when nothing new comes in, the list is the one that was read before");
    }

    // ---- pages that were imported keep the mode of their file ------------------------------------------

    private static void DrawOn(PdfDocument doc, int page)
    {
        doc.Pages[page].Graphics.DrawLine(new PdfPen(PdfColor.Black, 1), 0, 0, 10, 10);
        doc.ToArray();
    }

    [Fact]
    public static void DamageFoundLaterOnAnImportedPageIsListedForTheDocumentThePageIsInAndNamesThePageAndTheObject()
    {
        // The content of the page is cut short. Importing the page copies the stream as it is, so nothing is
        // found then. It is found when the page is drawn on, in the document it was imported into.
        byte[] packed = Deflated(LongContent);
        byte[] file = WithContent("/Filter /FlateDecode", packed[..(packed.Length / 2)]);
        var source = PdfDocument.Open(file);
        var target = new PdfDocument();
        target.AddPage();
        target.ImportPages(source);
        Equal(0, source.Warnings.Count + target.Warnings.Count, "nothing is known when the page has been imported:");

        int unpacked = Unpacked(PdfDocument.Open(file)).Length;
        DrawOn(target, 1);
        var warning = Assert.Single(target.Warnings);
        Equal(PdfWarningKind.StreamNotDecoded, warning.Kind);
        Assert.Equal($"The data of a stream of the content of page 2, which was imported from another file, where it is object 4, is damaged: its compressed data is cut short. What could be unpacked of it is used, which is {unpacked} bytes.", warning.Message);
        True(warning.ObjectNumber is null && warning.Offset is null, "the number of an object in another file is in the message only");
        Equal(0, source.Warnings.Count, "the file it came from was not being read when the damage was found:");

        // Unpacking the stream by itself says the same of it, without the page, which the stream does not know.
        var again = new PdfDocument();
        again.ImportPages(PdfDocument.Open(file));
        _ = Unpacked(again);
        Assert.Equal($"The data of a stream, which was imported from another file, where it is object 4, is damaged: its compressed data is cut short. What could be unpacked of it is used, which is {unpacked} bytes.", Assert.Single(again.Warnings).Message);
    }

    [Fact]
    public static void DamageFoundLaterOnAPageImportedFromAFileThatWasOpenedStrictIsRefused()
    {
        byte[] packed = Deflated(LongContent);
        byte[] file = WithContent("/Filter /FlateDecode", packed[..(packed.Length / 2)]);
        int unpacked = Unpacked(PdfDocument.Open(file)).Length;
        var target = new PdfDocument();
        target.ImportPages(PdfDocument.Open(file, Strict));

        // The document the page is in now was not opened strict: it was made here. The page keeps the mode
        // of the file it came from.
        var refused = Assert.Throws<PdfFormatException>(() => DrawOn(target, 0));
        Assert.Equal($"The data of a stream of the content of page 1, which was imported from another file, where it is object 4, is damaged: its compressed data is cut short. What could be unpacked of it is used, which is {unpacked} bytes." + StrictAdvice, refused.Message);
        Assert.Throws<PdfFormatException>(() => Unpacked(target));
        Equal(0, target.Warnings.Count);

        // And it keeps it when the page is imported a second time, from the document it was imported into.
        var third = new PdfDocument();
        var second = new PdfDocument();
        second.ImportPages(PdfDocument.Open(file, Strict));
        third.ImportPages(second);
        Assert.Throws<PdfFormatException>(() => Unpacked(third));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void ContentOfAnImportedPageThatCannotBeUnpackedIsReportedTheSameWay(bool strict)
    {
        byte[] file = RawPdf.Build("/Root 1 0 R", Catalog, Pages, Page, RawPdf.Stream("/Filter /NoSuchDecode", Encoding.ASCII.GetBytes(Drawn)));
        var target = new PdfDocument();
        target.ImportPages(PdfDocument.Open(file, new PdfOpenOptions { Strict = strict }));
        const string message = "The content of page 1 could not be read: A stream, which was imported from another file, where it is object 4, is packed with the filter 'NoSuchDecode', which NuxPdf cannot unpack. The content stays as it is. NuxPdf could not see whether it leaves the page turned, moved or scaled, so what is drawn over it may come out turned, moved, scaled or in other colors.";
        if (strict)
        {
            Assert.Equal(message + StrictAdvice, Assert.Throws<PdfFormatException>(() => DrawOn(target, 0)).Message);
            Equal(0, target.Warnings.Count);
        }
        else
        {
            DrawOn(target, 0);
            var warning = Assert.Single(target.Warnings);
            Assert.Equal(message, warning.Message);
            Equal(PdfWarningKind.StreamNotDecoded, warning.Kind);
            True(warning.ObjectNumber is null, "the page has no number in a file yet");
        }
    }
}
