using System.Globalization;
using System.Text;
using NuxPdf;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// NUXPDF-110. A file that was saved again has a second save behind its first: the objects that changed, a table
/// and a line that leads to the table. A reader starts at the last such line. Where the last save lost its line,
/// the one before it is the last, and the document was read as it was before, with no warning.
///
/// What follows the line that is used is looked at. A later save whose table is whole and names the table before
/// it is read. Any other is not, and a warning says that the document is shown as it was before that save. Another
/// file, and bytes that are not the beginning of a save, are left alone as they were.
/// </summary>
public static partial class DamagedFileTests
{
    // ---- a file that is saved again -------------------------------------------------------------------

    /// <summary>A file of one page, 300 wide: a catalog, the page tree and the page, a table and a trailer.</summary>
    private static byte[] SavedOnce => RawPdf.Build("/Root 1 0 R", Catalog, Pages, PageOf(300));

    /// <summary>Where the last 'startxref' line of a file says its table is.</summary>
    private static int LastTableOf(byte[] file)
    {
        string text = Text(file);
        int line = text.LastIndexOf("startxref", StringComparison.Ordinal) + 9;
        return int.Parse(text[line..text.IndexOf('%', line)].Trim(), CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// A save that follows a file: the page with another width, the table for it, and the line that leads to the
    /// table. The three are given apart, so that a file can have the first one or two of them.
    /// </summary>
    /// <param name="file">The file as it is so far. It has objects 1 to 3 and ends with a line break.</param>
    /// <param name="width">The width of the page in this save.</param>
    /// <param name="stream">Whether the table is a cross-reference stream.</param>
    /// <param name="trailer">What the trailer has; "PREV" stands for the table of the file.</param>
    /// <param name="entry">The entry of the table for the page; "PLACE" stands for where the page is.</param>
    /// <param name="entries">How many entries the table says it has.</param>
    private static (string Objects, string Table, string Line) SaveAfter(byte[] file, int width, bool stream = false,
        string trailer = "/Size 4 /Root 1 0 R /Prev PREV", string entry = "PLACE 00000 n ", int entries = 1)
    {
        string page = $"3 0 obj\n{PageOf(width)}\nendobj\n";
        int at = file.Length + page.Length;
        trailer = trailer.Replace("PREV", LastTableOf(file).ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
        string table = stream
            // Object 3 at its place and object 4, this stream, at its own: a type and a place of two bytes each.
            ? $"4 0 obj\n{RawPdf.Stream("/Type /XRef /W [1 2 0] /Index [3 2] " + trailer.Replace("/Size 4", "/Size 5", StringComparison.Ordinal),
                [1, (byte)(file.Length >> 8), (byte)file.Length, 1, (byte)(at >> 8), (byte)at])}\nendobj\n"
            : $"xref\n3 {entries}\n{entry.Replace("PLACE", file.Length.ToString("D10", CultureInfo.InvariantCulture), StringComparison.Ordinal)}\ntrailer\n<<{trailer}>>\n";
        return (page, table, $"startxref\n{at}\n%%EOF\n");
    }

    private static byte[] SavedTwice(bool stream = false)
    {
        var (objects, table, line) = SaveAfter(SavedOnce, 700, stream);
        return SavedOnce.Then(objects + table + line);
    }

    private static string LineLost(int table) =>
        $"The line that says where the table of the last save is ('startxref') is missing or not whole: the end of the file is lost. The table was found at byte {table}, by the table before it that it names, and the file is read from there.";

    private const string TableLostOfTheSave = "Its table, which says which objects it changed, is missing or not whole.";

    private static string LaterSaveNotUsed(int begins, int whole, string table = TableLostOfTheSave) =>
        $"The file was saved again after the save that is read, and the end of that later save is lost. It begins at byte {begins}. {table}"
        + $" Whether all its objects are there cannot be told without the table, so the {whole} that are whole are not used: the document is shown as it was before that save.";

    private static void Nothing(PdfDocument doc) { }

    /// <summary>Opens a file that needs no repair: it has no warnings, and strict mode opens it too.</summary>
    private static PdfDocument Sound(byte[] file)
    {
        var doc = PdfDocument.Open(file);
        True(doc.Warnings.Count == 0, "no warning was expected:\n" + string.Join("\n", doc.Warnings.Select(w => $"  {w.Kind}: {w.Message}")));
        _ = PdfDocument.Open(file, Strict).Pages.Count;
        return doc;
    }

    [Fact]
    public static void AFileThatWasSavedAgainAndIsWholeIsReadAsItWasSavedLast()
    {
        // The ordinary case, a signed file for one: every save has its line, and nothing follows the last.
        foreach (bool stream in new[] { false, true })
        {
            byte[] twice = SavedTwice(stream);
            Equal("700", Widths(Sound(twice)));
            var (objects, table, line) = SaveAfter(twice, 900);
            Equal("900", Widths(Sound(twice.Then(objects + table + line))));
        }
    }

    [Theory]
    [InlineData(false, "")]
    [InlineData(false, "start")]
    [InlineData(false, "startxre")]
    [InlineData(false, "\n\n% the line is gone\n")]
    [InlineData(true, "")]
    [InlineData(true, "startx")]
    public static void TheLastSaveIsReadWhenOnlyTheLineThatLeadsToItsTableIsLost(bool stream, string left)
    {
        var (objects, table, _) = SaveAfter(SavedOnce, 700, stream);
        byte[] file = SavedOnce.Then(objects + table + left);
        int at = SavedOnce.Length + objects.Length;
        var doc = Repaired(file, Nothing, W(PdfWarningKind.CrossReferenceRebuilt, LineLost(at), offset: at));
        Equal("700", Widths(doc));
        // It is saved as a whole file, and that one has nothing to say.
        Equal("700", Widths(Sound(doc.ToArray())));
    }

    [Theory]
    // No table is where this says.
    [InlineData("startxref\n99999999\n%%EOF\n")]
    [InlineData("startxref\n12\n%%EOF\n")]
    [InlineData("startxref\n")]
    public static void TheLastSaveIsReadWhenItsLineGivesAWrongNumber(string line)
    {
        // The line is the last in the file, so it is the one that is used, and it leads nowhere. The objects are
        // looked for then, and of each the one that was saved last is used.
        var (objects, table, _) = SaveAfter(SavedOnce, 700);
        var doc = PdfDocument.Open(SavedOnce.Then(objects + table + line));
        Equal("700", Widths(doc));
        Assert.Equal([PdfWarningKind.CrossReferenceRebuilt], doc.Warnings.Select(w => w.Kind));
        Assert.Contains("The objects were found by reading through the whole file instead.", doc.Warnings[0].Message);
    }

    [Fact]
    public static void OfThreeSavesTheLastIsReadByItsTableOrTheSecondWithAWarning()
    {
        byte[] twice = SavedTwice();
        var (objects, table, _) = SaveAfter(twice, 900);
        int at = twice.Length + objects.Length;
        Equal("900", Widths(Repaired(twice.Then(objects + table), Nothing, W(PdfWarningKind.CrossReferenceRebuilt, LineLost(at), offset: at))));
        Equal("700", Widths(Repaired(twice.Then(objects), Nothing, W(PdfWarningKind.LastSaveNotRead, LaterSaveNotUsed(twice.Length, 1), offset: twice.Length))));
    }

    [Theory]
    // The table is not there, or not all of it.
    [InlineData("objects", 1)]
    [InlineData("half a table", 1)]
    [InlineData("half a trailer", 1)]
    [InlineData("a trailer without the catalog", 1)]
    // It names another table as the one before it, or none: it is not the table of a save of this file.
    [InlineData("a table that names another", 1)]
    [InlineData("a table that names none", 1)]
    [InlineData("a cross-reference stream that names another", 2)]
    // It has the name and what a table has, and is no cross-reference stream.
    [InlineData("an object that only looks like a cross-reference stream", 2)]
    // The save is cut off in its first object.
    [InlineData("half an object", 0)]
    [InlineData("the start of an object", 0)]
    [InlineData("the word xref", 0)]
    // A comment stands before it.
    [InlineData("a comment and objects", 1)]
    // Two objects, and the word in the data of a stream.
    [InlineData("two objects", 2)]
    public static void ALaterSaveWithoutAWholeTableIsNotUsedAndAWarningSaysSo(string what, int whole)
    {
        byte[] first = SavedOnce;
        var (objects, table, _) = SaveAfter(first, 700);
        var stream = SaveAfter(first, 700, stream: true, trailer: "/Size 4 /Root 1 0 R /Prev 15");
        string later = what switch
        {
            "objects" => objects,
            "half a table" => objects + table[..20],
            "half a trailer" => objects + table[..^8],
            "a trailer without the catalog" => objects + SaveAfter(first, 700, trailer: "/Size 4 /Prev PREV").Table,
            "a table that names another" => objects + SaveAfter(first, 700, trailer: "/Size 4 /Root 1 0 R /Prev 15").Table,
            "a table that names none" => objects + SaveAfter(first, 700, trailer: "/Size 4 /Root 1 0 R").Table,
            "a cross-reference stream that names another" => stream.Objects + stream.Table,
            "an object that only looks like a cross-reference stream" => objects + $"9 0 obj\n<</Kind /XRef /Root 1 0 R /Prev {LastTableOf(first)}>>\nendobj\n",
            "half an object" => objects[..(objects.Length / 2)],
            "the start of an object" => "3 0 obj\n",
            "the word xref" => "xref\n3 1\n",
            "a comment and objects" => "% saved again\n" + objects,
            _ => objects + $"5 0 obj\n{RawPdf.Stream("", Encoding.ASCII.GetBytes("q Q"))}\nendobj\n",
        };
        int begins = first.Length + (what == "a comment and objects" ? 14 : 0);
        var doc = Repaired(first.Then(later), Nothing, W(PdfWarningKind.LastSaveNotRead, LaterSaveNotUsed(begins, whole), offset: begins));
        Equal("300", Widths(doc));
        // What is saved is the document that was read, and whole.
        Equal("300", Widths(Sound(doc.ToArray())));
    }

    [Theory]
    [InlineData("PLACE 00000 x ", "The table at byte TABLE has an entry at byte ENTRY that says neither 'n', for an object in use, nor 'f', for a free one.")]
    [InlineData("PLACE n ", "A whole number should stand at byte NUMBER, and 'n' does.")]
    // The entry for the page is read before the one that cannot be: it is not kept.
    [InlineData("PLACE 00000 n \n0000000015 00000 x ", "The table at byte TABLE has an entry at byte SECOND that says neither 'n', for an object in use, nor 'f', for a free one.", 2)]
    public static void ALaterSaveWhoseTableCannotBeReadIsNotUsedEither(string entry, string why, int entries = 1)
    {
        // The table is found, and reading it fails. Nothing of it is kept.
        byte[] first = SavedOnce;
        var (objects, table, _) = SaveAfter(first, 700, entry: entry, entries: entries);
        int at = first.Length + objects.Length;
        why = why.Replace("TABLE", $"{at}", StringComparison.Ordinal).Replace("ENTRY", $"{at + 9}", StringComparison.Ordinal).Replace("SECOND", $"{at + 29}", StringComparison.Ordinal).Replace("NUMBER", $"{at + 20}", StringComparison.Ordinal);
        var doc = Repaired(first.Then(objects + table), Nothing,
            W(PdfWarningKind.LastSaveNotRead, LaterSaveNotUsed(first.Length, 1, $"Its table, at byte {at}, cannot be used: {why}"), offset: first.Length));
        Equal("300", Widths(doc));
    }

    [Fact]
    public static void WhereTheTableOfTheLastSaveIsFoundAndCannotBeUsedOnlyTheSearchForTheObjectsIsToldOf()
    {
        // The last save lost its line, and its table is found. Its trailer names an object that is not there as
        // the catalog, so the objects are looked for while the file is opened. That the file is read from the
        // table is not said then: it is not.
        var (objects, table, _) = SaveAfter(SavedOnce, 700, trailer: "/Size 4 /Root 9 0 R /Prev PREV");
        var doc = PdfDocument.Open(SavedOnce.Then(objects + table));
        Equal("700", Widths(doc));
        Assert.Equal([PdfWarningKind.CrossReferenceRebuilt, PdfWarningKind.TrailerRepaired], doc.Warnings.Select(w => w.Kind));
        Assert.DoesNotContain(doc.Warnings, w => w.Message.Contains("is read from there", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void TheTableOfALaterSaveIsTheLastThingInItThatLooksLikeOne(bool stream)
    {
        // An object of the later save has the words that a table is found by, before the table itself.
        var (objects, table, _) = SaveAfter(SavedOnce, 700, stream);
        string note = "9 0 obj\n<</Note (trailer <</Size 4>>) /Kind /XRef>>\nendobj\n";
        byte[] file = SavedOnce.Then(note + objects + table);
        // The table has the place of the page as it was without the note before it, so the page is that of the
        // first save by the table, and the objects are looked for: but the table was found, and that is said.
        var doc = PdfDocument.Open(file);
        int at = SavedOnce.Length + note.Length + objects.Length;
        Assert.Equal(LineLost(at), doc.Warnings[0].Message);
    }

    [Fact]
    public static void ALaterSaveWhoseCrossReferenceStreamIsCutOffIsNotUsedEither()
    {
        byte[] first = SavedOnce;
        var (objects, table, _) = SaveAfter(first, 700, stream: true);
        var doc = PdfDocument.Open(first.Then(objects + table[..^30]));
        Equal("300", Widths(doc));
        Equal(PdfWarningKind.LastSaveNotRead, doc.Warnings.Single().Kind);
        Assert.StartsWith($"The file was saved again after the save that is read, and the end of that later save is lost. It begins at byte {first.Length}. Its table, at byte {first.Length + objects.Length}, cannot be used: Byte {first.Length + objects.Length}, where the table should be, has an object that is not a cross-reference stream.", doc.Warnings[0].Message);
    }

    /// <summary>
    /// A file as it is written for old and new readers: the page tree and the page are in an object stream, object 4,
    /// and the table has them as free. A cross-reference stream, object 5, lists them, and a second table at the end,
    /// which has no entries, names that stream and the first table.
    /// </summary>
    /// <param name="secondTable">Where the second table begins.</param>
    /// <param name="stream">Where the cross-reference stream is.</param>
    private static byte[] ForOldAndNewReaders(out int secondTable, out int stream)
    {
        var sb = new StringBuilder("%PDF-1.5\n");
        var at = new int[6];
        void Put(int number, string body) { at[number] = sb.Length; sb.Append(CultureInfo.InvariantCulture, $"{number} 0 obj\n{body}\nendobj\n"); }
        Put(1, Catalog);
        string list = $"2 0 3 {Pages.Length + 1} ";
        Put(4, RawPdf.Stream($"/Type /ObjStm /N 2 /First {list.Length}", Encoding.Latin1.GetBytes($"{list}{Pages} {PageOf(200)} ")));
        Put(5, RawPdf.Stream("/Type /XRef /Size 6 /W [1 2 1] /Index [2 2] /Root 1 0 R", [2, 0, 4, 0, 2, 0, 4, 1]));
        int table = sb.Length;
        sb.Append(CultureInfo.InvariantCulture, $"xref\n0 6\n0000000000 65535 f \n{at[1]:D10} 00000 n \n0000000000 65535 f \n0000000000 65535 f \n{at[4]:D10} 00000 n \n{at[5]:D10} 00000 n \ntrailer\n<</Size 6 /Root 1 0 R>>\nstartxref\n{table}\n%%EOF\n");
        (secondTable, stream) = (sb.Length, at[5]);
        sb.Append(CultureInfo.InvariantCulture, $"xref\n0 0\ntrailer\n<</Size 6 /Root 1 0 R /Prev {table} /XRefStm {at[5]}>>\nstartxref\n{secondTable}\n%%EOF\n");
        return Encoding.Latin1.GetBytes(sb.ToString());
    }

    [Fact]
    public static void AFileForOldAndNewReadersThatIsCutOffInItsLastTableStillHasItsPages()
    {
        // NUXPDF-140. The table that names the cross-reference stream is lost, and the table before it has every
        // object of the object stream as free: the document opened with no pages.
        byte[] whole = ForOldAndNewReaders(out int second, out int stream);
        Equal("200", Widths(Sound(whole)));
        string text = Text(whole);
        int trailer = text.LastIndexOf("trailer", StringComparison.Ordinal), line = text.LastIndexOf("startxref", StringComparison.Ordinal);
        foreach (int cut in new[] { second + 1, second + 4, second + 9, trailer, trailer + 20, line - 3 })
        {
            string added = $" That save was a table and no more. The table that is read has objects as free that the cross-reference stream at byte {stream} lists, which no table names: a file written for old and new readers has such a stream, and the table that is lost named it. The stream was read for those objects.";
            var doc = Repaired(whole[..cut], Nothing, W(PdfWarningKind.LastSaveNotRead, LaterSaveNotUsed(second, 0) + added, offset: second));
            Equal("200", Widths(doc));
        }
        // With the whole table and without the line after it, the table is found, as that of any save is.
        Equal("200", Widths(Repaired(whole[..line], Nothing, W(PdfWarningKind.CrossReferenceRebuilt, LineLost(second), offset: second))));
    }

    [Fact]
    public static void ALaterSaveWithAnObjectIsNotTakenForTheTableThatNamesTheStream()
    {
        // The save that is lost begins with an object: it is a save of its own, and the table it had would name a
        // stream of that save, not the one before it. Nothing is said of the stream, and the file is read as before.
        byte[] whole = ForOldAndNewReaders(out int second, out _);
        var doc = PdfDocument.Open(whole[..second].Then("6 0 obj\nnull\nendobj\nxref\n0 0\ntrai"));
        var warning = Assert.Single(doc.Warnings, w => w.Kind == PdfWarningKind.LastSaveNotRead);
        Assert.DoesNotContain("That save was a table and no more.", warning.Message, StringComparison.Ordinal);
        Equal(0, doc.Pages.Count);
    }

    [Fact]
    public static void AnObjectThatASaveInBetweenRemovedIsNotBroughtBackByTheStreamThatWasRead()
    {
        // The table of the file is a cross-reference stream, a save after it removed the page, and a third save is
        // cut off in its table. The stream has been read, and the page is free by the save after it: the stream is
        // not read a second time to say otherwise.
        byte[] whole = PackedWithList(ListOf());
        byte[] removed = whole.Then($"xref\n3 1\n0000000000 00001 f \ntrailer\n<</Size 6 /Root 1 0 R /Prev {LastTableOf(whole)}>>\nstartxref\n{whole.Length}\n%%EOF\n");
        var before = PdfDocument.Open(removed);
        Equal(0, before.Pages.Count);
        var doc = PdfDocument.Open(removed.Then("xref\n0 0\n"));
        Equal(0, doc.Pages.Count);
        Assert.Contains(doc.Warnings, w => w.Kind == PdfWarningKind.LastSaveNotRead && w.Message == LaterSaveNotUsed(removed.Length, 0));
        Equal(before.Warnings.Count + 1, doc.Warnings.Count);
    }

    [Fact]
    public static void ACrossReferenceStreamThatChangesNothingIsNotSpokenOfWhereALaterTableIsLost()
    {
        // A file whose table is a cross-reference stream, and one that has such a stream which only names objects the table has in use.
        byte[] modern = PackedWithList(ListOf());
        Equal("200", Widths(Repaired(modern.Then("xref\n0 0\n"), Nothing, W(PdfWarningKind.LastSaveNotRead, LaterSaveNotUsed(modern.Length, 0), offset: modern.Length))));
        byte[] first = RawPdf.Build("/Root 1 0 R", Catalog, Pages, PageOf(300), RawPdf.Stream("/Type /XRef /Size 4 /W [1 2 1] /Index [3 1] /Root 1 0 R", [1, 0, 9, 0]));
        Equal("300", Widths(Repaired(first.Then("xref\n0 0\n"), Nothing, W(PdfWarningKind.LastSaveNotRead, LaterSaveNotUsed(first.Length, 0), offset: first.Length))));
    }

    [Theory]
    // NUXPDF-140. The file ends within the first bytes of the later save: before the word 'obj' is whole, or the word 'xref'.
    [InlineData("3")]
    [InlineData("3 ")]
    [InlineData("12 0")]
    [InlineData("3 0\n")]
    [InlineData("3 0 o")]
    [InlineData("12 0 ob")]
    [InlineData("% saved again\n3 0 ob")]
    [InlineData("x")]
    [InlineData("xre")]
    public static void ALaterSaveThatIsCutOffInItsFirstBytesIsToldOfToo(string later)
    {
        byte[] first = SavedOnce;
        int begins = first.Length + (later[0] == '%' ? 14 : 0);
        var doc = Repaired(first.Then(later), Nothing, W(PdfWarningKind.LastSaveNotRead, LaterSaveNotUsed(begins, 0), offset: begins));
        Equal("300", Widths(doc));
        Equal("300", Widths(Sound(doc.ToArray())));
    }

    [Theory]
    [InlineData("")]
    // What only starts like a save and goes on as something else.
    [InlineData("3 0 x")]
    [InlineData("3 0 0")]
    [InlineData("3.0")]
    [InlineData("3 0 obx")]
    [InlineData("xr ")]
    [InlineData("xyz")]
    [InlineData("-3 0")]
    [InlineData("\r\n\r\n   \n")]
    [InlineData("%%EOF\n%%EOF\n")]
    [InlineData("% a comment and nothing after it\n")]
    [InlineData("</body></html>\n<!-- 1 0 obj -->\n")]
    [InlineData("This is not a save.\n3 0 obj\n<</Type /Page /Parent 2 0 R /MediaBox [0 0 700 300]>>\nendobj\n")]
    [InlineData("trailer\n<</Root 1 0 R>>\n")]
    [InlineData("endstream\nendobj\n3 0 obj\n<</Type /Page /Parent 2 0 R /MediaBox [0 0 700 300]>>\nendobj\n")]
    [InlineData("xrefs are tables\n")]
    [InlineData("3 0 object\n")]
    [InlineData("3 obj\n")]
    public static void WhatFollowsTheEndOfAFileAndIsNoSaveIsLeftAloneAsBefore(string after)
    {
        Equal("300", Widths(Sound(SavedOnce.Then(after))));
    }

    [Fact]
    public static void BytesThatAreNoTextAfterTheEndOfAFileAreLeftAloneToo()
    {
        Equal("300", Widths(Sound([.. SavedOnce, .. new byte[4096]])));
        Equal("300", Widths(Sound([.. SavedOnce, .. Enumerable.Range(0, 5120).Select(i => (byte)(i * 7 + 128))])));
    }

    [Fact]
    public static void AnotherFileAfterTheEndOfAFileIsNoSaveOfIt()
    {
        // Two files joined. The second begins with its header; cut off before its table, it has no line of its own,
        // and the first file is read as it always was.
        byte[] other = RawPdf.Build("/Root 1 0 R", Catalog, Pages, PageOf(700));
        byte[] cut = other[..(Text(other).LastIndexOf("xref\n0 ", StringComparison.Ordinal))];
        Equal("300", Widths(Sound([.. SavedOnce, .. cut])));
        Equal("300", Widths(Sound([.. SavedOnce, .. cut, .. Encoding.ASCII.GetBytes("xref\n0 1\n0000000000 65535 f \ntrailer\n<</Root 1 0 R /Size 4>>\n")])));
    }

    [Fact]
    public static void AnAttachedPdfAtTheEndOfAFileIsNoSaveOfIt()
    {
        // The attached file is not packed, so its line is in the bytes of the file, and it is the last one when the
        // file has lost its own. What follows it is the end of the stream it is in: no save.
        byte[] attached = RawPdf.Build("/Root 1 0 R", Catalog, Pages, PageOf(700));
        byte[] whole = RawPdf.Build("/Root 1 0 R", Catalog, Pages, PageOf(300), RawPdf.Stream("/Type /EmbeddedFile", attached));
        Equal("300", Widths(Sound(whole)));
        byte[] cut = whole[..(Text(whole).LastIndexOf("xref\n0 ", StringComparison.Ordinal))];
        var doc = PdfDocument.Open(cut);
        Equal("300", Widths(doc));
        Assert.DoesNotContain(doc.Warnings, w => w.Kind == PdfWarningKind.LastSaveNotRead);

        // The file with the attached one is saved again, and that save loses its table.
        var (objects, table, _) = SaveAfter(whole, 500, trailer: "/Size 5 /Root 1 0 R /Prev PREV");
        Equal("300", Widths(Repaired(whole.Then(objects), Nothing, W(PdfWarningKind.LastSaveNotRead, LaterSaveNotUsed(whole.Length, 1), offset: whole.Length))));
        int at = whole.Length + objects.Length;
        Equal("500", Widths(Repaired(whole.Then(objects + table), Nothing, W(PdfWarningKind.CrossReferenceRebuilt, LineLost(at), offset: at))));
    }

    /// <summary>
    /// A file as one that is made for reading over a network: the table of its first page comes first, with a
    /// line of its own after it, and the line at the end of the file leads back to that table, which names the
    /// table of the rest.
    /// </summary>
    private static byte[] FirstPageFirst()
    {
        string Made(int page, int rest, int top)
        {
            var text = new StringBuilder("%PDF-1.7\n");
            int first = text.Length;
            text.Append($"xref\n3 1\n{page:D10} 00000 n \ntrailer\n<</Size 4 /Root 1 0 R /Prev {rest:D10}>>\nstartxref\n0\n%%EOF\n");
            int pageAt = text.Length;
            text.Append($"3 0 obj\n{PageOf(300)}\nendobj\n");
            int catalogAt = text.Length;
            text.Append($"1 0 obj\n{Catalog}\nendobj\n");
            int pagesAt = text.Length;
            text.Append($"2 0 obj\n{Pages}\nendobj\n");
            int restAt = text.Length;
            text.Append($"xref\n0 3\n0000000000 65535 f \n{catalogAt:D10} 00000 n \n{pagesAt:D10} 00000 n \ntrailer\n<</Size 3>>\nstartxref\n{top:D10}\n%%EOF\n");
            return page == pageAt && rest == restAt && top == first ? text.ToString() : Made(pageAt, restAt, first);
        }
        return Encoding.Latin1.GetBytes(Made(0, 0, 0));
    }

    [Fact]
    public static void AFileWithTheTableOfItsFirstPageAtItsStartIsReadAsBeforeAndItsLaterSavesLikeAnyOther()
    {
        // The line that is used is the last in the file, though the table it leads to is the first.
        byte[] file = FirstPageFirst();
        Equal("300", Widths(Sound(file)));
        var (objects, table, line) = SaveAfter(file, 700);
        Equal("700", Widths(Sound(file.Then(objects + table + line))));
        int at = file.Length + objects.Length;
        Equal("700", Widths(Repaired(file.Then(objects + table), Nothing, W(PdfWarningKind.CrossReferenceRebuilt, LineLost(at), offset: at))));
        Equal("300", Widths(Repaired(file.Then(objects), Nothing, W(PdfWarningKind.LastSaveNotRead, LaterSaveNotUsed(file.Length, 1), offset: file.Length))));
    }

    [Fact]
    public static void BytesBeforeTheHeaderDoNotHideALaterSave()
    {
        // The places in the file are counted from its header, also the one the later table names.
        string before = "junk before the header\n";
        var (objects, table, _) = SaveAfter(SavedOnce, 700);
        var doc = PdfDocument.Open(After(before, SavedOnce.Then(objects + table)));
        Equal("700", Widths(doc));
        Assert.Equal([PdfWarningKind.HeaderMisplaced, PdfWarningKind.CrossReferenceRebuilt], doc.Warnings.Select(w => w.Kind));
        doc = PdfDocument.Open(After(before, SavedOnce.Then(objects)));
        Equal("300", Widths(doc));
        Assert.Equal([PdfWarningKind.HeaderMisplaced, PdfWarningKind.LastSaveNotRead], doc.Warnings.Select(w => w.Kind));
        Assert.Equal(LaterSaveNotUsed(before.Length + SavedOnce.Length, 1), doc.Warnings[1].Message);
    }

    /// <summary>What opening a file gives: the widths of its pages and the kinds of its warnings, or what it is refused with.</summary>
    private static string OutcomeOf(byte[] file, string password)
    {
        try
        {
            var doc = PdfDocument.Open(file, password);
            return Widths(doc) + " " + string.Join(",", doc.Warnings.Select(w => w.Kind)) + " " + doc.Security.WasEncrypted;
        }
        catch (Exception e) when (e is PdfFormatException or PdfPasswordException or PdfNotSupportedException) { return e.GetType().Name + ": " + e.Message; }
    }

    [Theory]
    [MemberData(nameof(ProtectionKeptTests.KindNames), MemberType = typeof(ProtectionKeptTests))]
    public static void TheTrailerOfALaterSaveThatLostItsLineSaysHowTheFileIsProtectedLikeAnyOther(string kind)
    {
        byte[] first = ProtectionKeptTests.ProtectedFile(kind);
        string text = Text(first);
        int trailer = text.LastIndexOf("trailer\n<<", StringComparison.Ordinal) + 10;
        string entries = text[trailer..text.LastIndexOf(">>\nstartxref", StringComparison.Ordinal)];
        string page = "3 0 obj\n<</Type /Page /Parent 2 0 R /MediaBox [0 0 700 200] /Contents 5 0 R /Resources <</Font <</F1 4 0 R>>>>>>\nendobj\n";
        string Table(string has) => $"xref\n3 1\n{first.Length:D10} 00000 n \ntrailer\n<<{has} /Prev {LastTableOf(first)}>>\n";
        string line = $"startxref\n{first.Length + page.Length}\n%%EOF\n";

        // With the trailer the file had: the later save is read with the password, and not without.
        byte[] lost = first.Then(page + Table(entries));
        var doc = PdfDocument.Open(lost, "user");
        Equal("700", Widths(doc));
        True(doc.Security.WasEncrypted, "it is known to be protected");
        Assert.Contains("Readable page text", ContentOf(doc.Pages[0]));
        Assert.Equal([PdfWarningKind.CrossReferenceRebuilt], doc.Warnings.Select(w => w.Kind));
        Throws<PdfPasswordException>(() => PdfDocument.Open(lost));
        Throws<PdfPasswordException>(() => PdfDocument.Open(lost, "wrong"));

        // Whatever the trailer of the later save says of the protection, it is taken as that of a whole file is.
        int encrypt = entries.IndexOf("/Encrypt", StringComparison.Ordinal);
        string without = entries[..encrypt] + "/Root 1 0 R";
        foreach (string has in new[] { entries, without, entries.Replace("/Standard", "/Other", StringComparison.Ordinal) })
            foreach (string password in new[] { "", "user", "wrong" })
            {
                string whole = OutcomeOf(first.Then(page + Table(has) + line), password), cut = OutcomeOf(first.Then(page + Table(has)), password);
                Assert.Equal(whole.Replace("700  ", "700 CrossReferenceRebuilt ", StringComparison.Ordinal), cut);
            }

        // Without its table the later save is not used: the first is read, with the password it has.
        doc = PdfDocument.Open(first.Then(page), "owner");
        Equal("300", Widths(doc));
        Assert.Equal([PdfWarningKind.LastSaveNotRead], doc.Warnings.Select(w => w.Kind));
        Throws<PdfPasswordException>(() => PdfDocument.Open(first.Then(page)));
    }

    [Fact]
    public static void LookingForTheTableOfALaterSaveTakesNoMoreThanTheFileIsLong()
    {
        // The words a table is known by, many thousand times, and none of them a table.
        foreach (string word in new[] { "xref\n", "trailer\n", "trailer\n<</Root 1 0 R /Prev 15>>\nxref\n", "5 0 obj\n<</Type /XRef>>\nendobj\n", "/XRef 0 obj ", "trailer <<<<<<<<" })
        {
            var later = new StringBuilder("3 0 obj\n" + PageOf(700) + "\nendobj\n");
            while (later.Length < 3_000_000) later.Append(word);
            byte[] first = RawPdf.Build("/Root 1 0 R", Catalog, Pages, PageOf(200));
            byte[] file = first.Then(later.ToString());
            Assert.Null(Bounded(file, 40, doc => Assert.Equal([PdfWarningKind.LastSaveNotRead], doc.Warnings.Select(w => w.Kind))));
            // Twice the bytes take about twice as long, and not four times.
            byte[] twice = first.Then(later.ToString() + later);
            double ratio = ThreadCpu.Ratio(() => PdfDocument.Open(twice), () => PdfDocument.Open(file));
            True(ratio < 3, $"'{word.Trim()}': twice the bytes took {ratio:0.0} times as long");
        }
    }
}
