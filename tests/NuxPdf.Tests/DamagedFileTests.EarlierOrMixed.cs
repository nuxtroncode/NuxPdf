using System.Diagnostics;
using System.Globalization;
using System.Text;
using NuxPdf;
using Xunit;
using static TestSupport;

/// <summary>
/// NUXPDF-139. Three kinds of damage in which a file that was saved several times was shown as it was before, or
/// as a mix of two of its states, without a word: a last line that names the table of an earlier save, a later
/// save that is cut off where the objects have to be looked for, and an object stream whose list names places
/// where no object begins.
/// </summary>
public static partial class DamagedFileTests
{
    // ---- the last line names the table of an earlier save ---------------------------------------------

    private static string Line(int table) => $"startxref\n{table}\n%%EOF\n";

    private static string LineOfAnEarlierSave(int stated, int table) =>
        $"The line that says where the table of the last save is ('startxref') gives byte {stated}, and that is the table of an earlier save. A later save follows it: its table, at byte {table}, leads to that one by the table before it that each table names. The file is read from the table of the later save.";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void TheLastSaveIsReadWhenTheLineNamesTheTableOfTheSaveBeforeIt(bool stream)
    {
        // A program that added a save wrote the old number again, or a digit is damaged and still leads to a table.
        byte[] first = SavedOnce;
        var (objects, table, right) = SaveAfter(first, 700, stream);
        Equal("700", Widths(Sound(first.Then(objects + table + right))));
        int at = first.Length + objects.Length;
        var doc = Repaired(first.Then(objects + table + Line(LastTableOf(first))), Nothing,
            W(PdfWarningKind.CrossReferenceRebuilt, LineOfAnEarlierSave(LastTableOf(first), at), offset: at));
        Equal("700", Widths(doc));
        Equal("700", Widths(Sound(doc.ToArray())));
    }

    [Fact]
    public static void OfThreeSavesTheLastIsReadWhenTheLineNamesTheTableOfTheFirstOrTheSecond()
    {
        byte[] twice = SavedTwice();
        var (objects, table, _) = SaveAfter(twice, 900);
        int at = twice.Length + objects.Length;
        foreach (int stated in new[] { LastTableOf(SavedOnce), LastTableOf(twice) })
            Equal("900", Widths(Repaired(twice.Then(objects + table + Line(stated)), Nothing,
                W(PdfWarningKind.CrossReferenceRebuilt, LineOfAnEarlierSave(stated, at), offset: at))));
    }

    [Theory]
    // It names another table as the one before it, or none: it is not the table of a later save of this file.
    [InlineData("/Size 4 /Root 1 0 R /Prev 15")]
    [InlineData("/Size 4 /Root 1 0 R")]
    // And it names something else as the catalog: the trailer that is used is the one the line leads to.
    [InlineData("/Size 4 /Root 2 0 R")]
    // It does not name the catalog.
    [InlineData("/Size 4 /Prev PREV")]
    public static void ATableAfterTheOneTheLineNamesThatDoesNotLeadToItIsLeftAloneAsBefore(string trailer)
    {
        byte[] first = SavedOnce;
        var (objects, table, _) = SaveAfter(first, 700, trailer: trailer);
        Equal("300", Widths(Sound(first.Then(objects + table + Line(LastTableOf(first))))));
        // So is one that cannot be read, and one that is not whole.
        Equal("300", Widths(Sound(first.Then(objects + SaveAfter(first, 700, entry: "PLACE 00000 x ").Table + Line(LastTableOf(first))))));
        Equal("300", Widths(Sound(first.Then(objects + SaveAfter(first, 700).Table[..^8] + Line(LastTableOf(first))))));
    }

    /// <summary>
    /// A file as it is written to be shown while it is loaded: the table for the first page stands at the start and
    /// names the table at the end as the one before it, and the line at the end names the table at the start.
    /// </summary>
    private static byte[] FirstPageFirst(bool stream, out int firstTable)
    {
        var sb = new StringBuilder("%PDF-1.7\n");
        var at = new int[6];
        void Put(int number, string body) { at[number] = sb.Length; sb.Append(CultureInfo.InvariantCulture, $"{number} 0 obj\n{body}\nendobj\n"); }
        string Places(params int[] numbers) => string.Concat(numbers.Select(n => (char)1 + "" + (char)(at[n] >> 8) + (char)(at[n] & 255)));
        Put(1, Catalog);
        // The table at the end is not written yet: its place is put in afterwards, with as many digits.
        firstTable = sb.Length;
        if (stream) { at[4] = sb.Length; sb.Append("4 0 obj\n" + RawPdf.Stream("/Type /XRef /W [1 2 0] /Index [1 1 4 1] /Size 6 /Root 1 0 R /Prev PREV", Encoding.Latin1.GetBytes(Places(1, 4))) + "\nendobj\n"); }
        else sb.Append(CultureInfo.InvariantCulture, $"xref\n1 1\n{at[1]:D10} 00000 n \ntrailer\n<</Size 6 /Root 1 0 R /Prev PREV>>\n");
        sb.Append("startxref\n0\n%%EOF\n");
        Put(2, Pages);
        Put(3, PageOf(300));
        int last = sb.Length;
        if (stream) { at[5] = last; sb.Append("5 0 obj\n" + RawPdf.Stream("/Type /XRef /W [1 2 0] /Index [2 2 5 1] /Size 6 /Root 1 0 R", Encoding.Latin1.GetBytes(Places(2, 3, 5))) + "\nendobj\n"); }
        else sb.Append(CultureInfo.InvariantCulture, $"xref\n0 1\n0000000000 65535 f \n2 2\n{at[2]:D10} 00000 n \n{at[3]:D10} 00000 n \ntrailer\n<</Size 6 /Root 1 0 R>>\n");
        sb.Append(Line(firstTable));
        return Encoding.Latin1.GetBytes(sb.ToString().Replace("PREV", last.ToString("D4", CultureInfo.InvariantCulture), StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void AFileWhoseFirstTableLeadsToTheOneAtItsEndIsSoundAndIsReadAsBefore(bool stream)
    {
        byte[] file = FirstPageFirst(stream, out int firstTable);
        Equal(firstTable, LastTableOf(file), "the line names the table at the start:");
        Equal("300", Widths(Sound(file)));
    }

    // ---- a later save that is cut off, where the objects are looked for --------------------------------

    private static string MixOfTwoStates(int begins) =>
        $"The file was saved again after the save that its last 'startxref' line belongs to, and the end of that later save is lost, with its table. It begins at byte {begins}. The objects of the file were looked for, and of each the one that stands last in the file is used: an object of the later save where it is still there, and the one of the save before it where it is not. Whether all the objects of the later save are there cannot be told without its table, so the document can be a mix of two states.";

    [Fact]
    public static void WhereTheObjectsAreLookedForALaterSaveThatIsCutOffIsUsedAndAWarningSaysThatTwoStatesCanBeMixed()
    {
        // The trailer of the first save does not name the catalog, so its table is set aside and the objects are
        // looked for. Of each the one that stands last is used: the page of the later save. Whether that save
        // changed more than the page, nobody can tell.
        byte[] first = RawPdf.Build("/Info 9 0 R", Catalog, Pages, PageOf(300));
        var doc = PdfDocument.Open(first.Then(SaveAfter(first, 700).Objects));
        Equal("700", Widths(doc));
        Assert.Equal([PdfWarningKind.CrossReferenceRebuilt, PdfWarningKind.CrossReferenceRebuilt, PdfWarningKind.TrailerRepaired], doc.Warnings.Select(w => w.Kind));
        Assert.Equal(MixOfTwoStates(first.Length), doc.Warnings[1].Message);
        Equal((long?)first.Length, doc.Warnings[1].Offset, "where the later save begins:");

        // The same where the table of the first save cannot be read at all.
        first = Edit(SavedOnce, " 65535 f ", " 65535 x ");
        doc = PdfDocument.Open(first.Then(SaveAfter(first, 700).Objects));
        Equal("700", Widths(doc));
        Assert.Equal([PdfWarningKind.CrossReferenceRebuilt, PdfWarningKind.CrossReferenceRebuilt], doc.Warnings.Select(w => w.Kind));
        Assert.Equal(MixOfTwoStates(first.Length), doc.Warnings[1].Message);
    }

    [Fact]
    public static void WhereTheTableIsSetAsideAfterwardsWhatWasSaidOfALaterSaveGivesWayToTheWarningOfAMix()
    {
        // Three saves. The table of the second has its page one byte from where it is, and the third lost its
        // table. Opening reads the second save and says that the third is not used. Then the page is asked for,
        // the table is set aside and the objects are looked for: of each the one that stands last is used, which
        // is that of the third save. The first warning would say the opposite of what is shown.
        var (objects, table, line) = SaveAfter(SavedOnce, 700, entry: "PLACE 00000 n ");
        string wrong = table.Replace(SavedOnce.Length.ToString("D10", CultureInfo.InvariantCulture), (SavedOnce.Length + 1).ToString("D10", CultureInfo.InvariantCulture), StringComparison.Ordinal);
        True(wrong != table, "the place of the page is in the table");
        byte[] twice = SavedOnce.Then(objects + wrong + line);
        byte[] file = twice.Then(SaveAfter(twice, 900).Objects);
        var doc = PdfDocument.Open(file);
        Equal("900", Widths(doc));
        Assert.Equal([PdfWarningKind.CrossReferenceRebuilt, PdfWarningKind.CrossReferenceRebuilt], doc.Warnings.Select(w => w.Kind));
        Assert.Equal(MixOfTwoStates(twice.Length), doc.Warnings[1].Message);
        // With a table that is right, the second save is read and the first warning stays.
        twice = SavedOnce.Then(objects + table + line);
        doc = PdfDocument.Open(twice.Then(SaveAfter(twice, 900).Objects));
        Equal("700", Widths(doc));
        Assert.Equal([PdfWarningKind.LastSaveNotRead], doc.Warnings.Select(w => w.Kind));
    }

    [Fact]
    public static void WhereTheObjectsAreLookedForALaterSaveThatHasNoObjectLeftIsStillNotRead()
    {
        // Only the beginning of its table is there. The document is the one before that save, and that is what is said.
        byte[] first = RawPdf.Build("/Info 9 0 R", Catalog, Pages, PageOf(300));
        var doc = PdfDocument.Open(first.Then("xref\n3 1\n"));
        Equal("300", Widths(doc));
        Assert.Equal([PdfWarningKind.CrossReferenceRebuilt, PdfWarningKind.TrailerRepaired, PdfWarningKind.LastSaveNotRead], doc.Warnings.Select(w => w.Kind));
        Assert.Equal(LaterSaveNotUsed(first.Length, 0), doc.Warnings[2].Message);
    }

    // ---- the list of an object stream names a place where the object does not start -------------------

    private static string StartsElsewhere(int stated, int starts) =>
        $"which is stored in object stream 4, could not be read and is treated as null, so what it held is missing from the document: The list of object stream 4, which says where each of its objects starts, gives byte {stated} of its objects for this one. The objects of the stream stand one after the other, and by them this one starts at byte {starts}: a digit of the list is wrong. Which of the two is right cannot be told, so neither is used.";

    [Theory]
    // The place of the page is that of the page tree: the page tree was shown as the page.
    [InlineData("<</Type /Pages")]
    // It leads into the page tree, to its list, and into the page itself, to its box and to a number in the box.
    [InlineData("[3 0 R]")]
    [InlineData("[0 0 200 300]")]
    [InlineData("200 300]")]
    public static void AnObjectWhoseEntryNamesAPlaceWhereItDoesNotStartIsNotUsedAndAWarningSaysSo(string there)
    {
        int starts = Catalog.Length + Pages.Length + 2, stated = $"{Catalog} {Pages} {PageOf(200)} ".IndexOf(there, StringComparison.Ordinal);
        True(stated > 0 && stated != starts, "the place is that of another object, or inside one");
        foreach (bool pack in new[] { true, false })
        {
            var doc = PdfDocument.Open(PackedWithList(ListOf(page: $"3 {stated}"), pack));
            Equal(0, doc.Pages.Count, "the page is the object that is not used");
            var warning = Assert.Single(doc.Warnings, w => w.Kind == PdfWarningKind.ObjectUnreadable);
            Equal("Object 3, " + StartsElsewhere(stated, starts), warning.Message);
            Equal(3, warning.ObjectNumber);
            Assert.DoesNotContain(doc.Warnings, w => w.Kind == PdfWarningKind.CrossReferenceRebuilt);
            Assert.Throws<PdfFormatException>(() => PdfDocument.Open(PackedWithList(ListOf(page: $"3 {stated}"), pack), Strict).Pages.Count);
        }
    }

    [Fact]
    public static void TheOtherObjectsOfSuchAStreamAreReadAndTheOneThatStartsWhereTheListSaysIsKept()
    {
        // The entry of the page tree names the place of the page: the page tree is not used, the page is the page.
        int page = Catalog.Length + Pages.Length + 2;
        var doc = PdfDocument.Open(PackedWithList(ListOf(pages: $"2 {page}")));
        Equal("Catalog", doc.Catalog.GetName("Type"));
        Equal(0, doc.Pages.Count, "the page tree is lost");
        Equal("Object 2, " + StartsElsewhere(page, Catalog.Length + 1), doc.Warnings[0].Message);
        Assert.DoesNotContain(doc.Warnings, w => w.ObjectNumber == 3);
    }

    [Fact]
    public static void InAListInAnotherOrderAPlaceWhereNoObjectStartsShowsAFault()
    {
        int page = Catalog.Length + Pages.Length + 2;
        const string before = "\u0002\u0000\u0004\u0000\u0002\u0000\u0004\u0001\u0002\u0000\u0004\u0002", after = "\u0002\u0000\u0004\u0001\u0002\u0000\u0004\u0002\u0002\u0000\u0004\u0000";
        // The page first, and the entry of the page tree names the place of the page too: every place is one where
        // an object starts. Which of the two starts there cannot be told, so neither is used (NUXPDF-199): the
        // page tree was read as the page before.
        var same = PdfDocument.Open(Edit(PackedWithList($"3 {page} 1 0 2 {page} ", pack: false), before, after));
        Equal("Catalog", same.Catalog.GetName("Type"));
        Equal(0, same.Pages.Count, "the page tree is not read from the place of the page:");
        var one = Assert.Single(same.Warnings, w => w.Kind == PdfWarningKind.ObjectUnreadable);
        Equal(2, one.ObjectNumber);
        Assert.EndsWith("the list gives that place for another of them too: a digit of the list is wrong. The list is not in the order of the objects, so which of the two starts there cannot be told, and neither is used.", one.Message, StringComparison.Ordinal);
        // The place of the page tree is that of its list, inside it: that object is not used, and the others are.
        int inside = Catalog.Length + 1 + Pages.IndexOf("[3 0 R]", StringComparison.Ordinal);
        var doc = PdfDocument.Open(Edit(PackedWithList($"3 {page} 1 0 2 {inside} ", pack: false), before, after));
        Equal("Catalog", doc.Catalog.GetName("Type"));
        var warning = Assert.Single(doc.Warnings, w => w.Kind == PdfWarningKind.ObjectUnreadable);
        Equal(2, warning.ObjectNumber);
        Assert.EndsWith($"gives byte {inside} of its objects for this one. The objects of the stream stand one after the other, and none of them starts there: a digit of the list is wrong. The list is not in the order of the objects, so where this one starts cannot be told, and it is not used.", warning.Message, StringComparison.Ordinal);
    }

    [Fact]
    public static void AListThatNamesEveryStartOnceInAnotherOrderIsUsedAsItIs()
    {
        // Each entry names a place where an object starts, and none is named twice: nothing shows a fault.
        string list = ListOf(catalog: $"3 {Catalog.Length + Pages.Length + 2}", pages: "1 0", page: $"2 {Catalog.Length + 1}");
        // The table has object 1 as entry 1 of the stream, object 2 as entry 2 and object 3 as entry 0.
        byte[] file = Edit(PackedWithList(list, pack: false), "\u0002\u0000\u0004\u0000\u0002\u0000\u0004\u0001\u0002\u0000\u0004\u0002", "\u0002\u0000\u0004\u0001\u0002\u0000\u0004\u0002\u0002\u0000\u0004\u0000");
        Equal("200", Widths(Sound(file)));
    }

    [Fact]
    public static void WhereTheObjectsDoNotStandOneAfterTheOtherTheStreamIsUsedAsBefore()
    {
        // Something that is no object stands after the last one, so the objects do not show where each starts. The
        // page tree is read from the place of the page, as it always was: nothing can be said of that.
        byte[] file = PackedWithList(ListOf(pages: $"2 {Catalog.Length + Pages.Length + 2}"), after: ") ");
        Assert.DoesNotContain(PdfDocument.Open(file).Warnings, w => w.Kind == PdfWarningKind.ObjectUnreadable);
        // With a list that is right, such a stream is sound.
        Equal("200", Widths(Sound(PackedWithList(ListOf(), after: ") "))));
    }

    [Fact]
    public static void AStreamWhoseListPassesOverAVeryLargeObjectCostsNoMoreThanReadingThatObjectOnce()
    {
        // Something very large stands before the three objects, and the list names where each of them starts. They
        // do not start where the data of the objects starts, so the stream is gone through once from there: that
        // reads the large thing once, and each of the others once more.
        string large = "[" + string.Concat(Enumerable.Repeat("0 ", 1_000_000)) + "] ";
        string list = $"1 {large.Length} 2 {large.Length + Catalog.Length + 1} 3 {large.Length + Catalog.Length + Pages.Length + 2} ";
        byte[] file = PackedWithList(list, before: large);
        var clock = Stopwatch.StartNew();
        var doc = PdfDocument.Open(file);
        Equal("200", Widths(doc));
        InTime(clock.Elapsed < TimeSpan.FromSeconds(5), $"it took {clock.Elapsed.TotalSeconds:0.0} seconds");
        Equal(0, doc.Warnings.Count, "warnings:");
    }
}
