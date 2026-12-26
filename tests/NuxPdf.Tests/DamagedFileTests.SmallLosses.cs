using System.Globalization;
using System.Text;
using NuxPdf;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// NUXPDF-110, the smaller losses: one entry that is no number in the list of an object stream lost every object
/// of the stream, and a warning said that the trailer did not lead to the catalog when it did.
/// </summary>
public static partial class DamagedFileTests
{
    // ---- the list of an object stream with an entry that is no number ----------------------------------

    /// <summary>A file whose catalog, page tree and page are in an object stream, object 4, with the list given; the table is a cross-reference stream.</summary>
    private static byte[] PackedWithList(string list, bool pack = true, string after = "", string before = "")
    {
        string bodies = $"{before}{Catalog} {Pages} {PageOf(200)} {after}";
        byte[] data = Encoding.Latin1.GetBytes(list + bodies);
        string entries = $"/Type /ObjStm /N 3 /First {list.Length}";
        var text = new StringBuilder("%PDF-1.7\n");
        int streamAt = text.Length;
        text.Append($"4 0 obj\n{(pack ? RawPdf.Stream(entries + " /Filter /FlateDecode", Packed(data)) : RawPdf.Stream(entries, data))}\nendobj\n");
        int table = text.Length;
        // Object 0 is free, 1 to 3 are entries 0 to 2 of object stream 4, and 4 and 5 stand by themselves.
        byte[] rows = [0, 0, 0, 0, 2, 0, 4, 0, 2, 0, 4, 1, 2, 0, 4, 2, 1, (byte)(streamAt >> 8), (byte)streamAt, 0, 1, (byte)(table >> 8), (byte)table, 0];
        text.Append($"5 0 obj\n{RawPdf.Stream("/Type /XRef /W [1 2 1] /Size 6 /Root 1 0 R", rows)}\nendobj\nstartxref\n{table}\n%%EOF\n");
        return Encoding.Latin1.GetBytes(text.ToString());
    }

    private static string ListOf(string catalog = "1 0", string pages = "2 CATALOG", string page = "3 PAGES") =>
        $"{catalog} {pages} {page} ".Replace("CATALOG", $"{Catalog.Length + 1}", StringComparison.Ordinal).Replace("PAGES", $"{Catalog.Length + Pages.Length + 2}", StringComparison.Ordinal);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public static void AnObjectStreamWithASoundListIsReadWithoutAWarning(bool pack)
    {
        Equal("200", Widths(Sound(PackedWithList(ListOf(), pack))));
    }

    [Theory]
    // The place of an object is no number: that object is lost and the others are read.
    [InlineData("3 x", 3, "The list of object stream 4, which says where each of its objects starts, is damaged where it should say that for this one: no number stands there.")]
    [InlineData("3 12x", 3, "The list of object stream 4, which says where each of its objects starts, is damaged where it should say that for this one: no number stands there.")]
    public static void OneEntryOfTheListOfAnObjectStreamThatIsNoNumberLosesThatObjectOnly(string entry, int lost, string why)
    {
        // Before, nothing of the stream was read: the catalog is in it, so the objects were looked for, and
        // those of this stream were not found either.
        var doc = PdfDocument.Open(PackedWithList(ListOf(page: entry)));
        Equal(0, doc.Pages.Count, "the page is the object that is lost");
        Equal("Catalog", doc.Catalog.GetName("Type"));
        var warning = Assert.Single(doc.Warnings, w => w.Kind == PdfWarningKind.ObjectUnreadable);
        Assert.Contains(why, warning.Message);
        Equal(lost, warning.ObjectNumber);
        Assert.DoesNotContain(doc.Warnings, w => w.Kind == PdfWarningKind.CrossReferenceRebuilt);
        Assert.Throws<PdfFormatException>(() => PdfDocument.Open(PackedWithList(ListOf(page: entry)), Strict).Pages.Count);
    }

    [Fact]
    public static void AnEntryWhoseNumberIsNoNumberLeavesTheObjectWhereTheTableHasIt()
    {
        // The table says which object is which entry of the stream, so the object is used, as with a wrong number.
        Equal("200", Widths(Repaired(PackedWithList(ListOf(page: "x PAGES")), Nothing,
            W(PdfWarningKind.ObjectRepaired, "The cross-reference table has object 3 as entry 2 of object stream 4, counted from 0, and the stream gives a number that no object can have for that entry. It is used as object 3 all the same.", obj: 3))));
    }

    [Fact]
    public static void WhichObjectHasTheDamagedEntryDecidesWhatIsLost()
    {
        // The page tree: the catalog is read, and the document has no pages.
        var doc = PdfDocument.Open(PackedWithList(ListOf(pages: "2 x")));
        Equal("Catalog", doc.Catalog.GetName("Type"));
        Assert.Equal([PdfWarningKind.ObjectUnreadable, PdfWarningKind.PageTreeNodeSkipped], doc.Warnings.Select(w => w.Kind));
        // The catalog: no other object is one, and the file is refused for that, as a file is that has none.
        var refused = Assert.Throws<PdfFormatException>(() => PdfDocument.Open(PackedWithList(ListOf(catalog: "1 x"))));
        Assert.StartsWith("The file has no document catalog, which is what leads to its pages:", refused.Message);
        // Its number only: it is entry 0 of the stream, as the table says.
        Equal("200", Widths(Repaired(PackedWithList(ListOf(catalog: "x 0")), Nothing,
            W(PdfWarningKind.ObjectRepaired, "The cross-reference table has object 1 as entry 0 of object stream 4, counted from 0, and the stream gives a number that no object can have for that entry. It is used as object 1 all the same.", obj: 1))));
    }

    [Theory]
    // One entry too few or too many: nothing says which number belongs to which object.
    [InlineData("1 0 2 CATALOG 3 ")]
    [InlineData("1 0 2 CATALOG 3 x 9 ")]
    [InlineData("1 0 x 2 CATALOG 3 PAGES ")]
    public static void AListThatHasNotTwoEntriesForEachObjectIsNotReadAsBefore(string list)
    {
        list = list.Replace("CATALOG", $"{Catalog.Length + 1}", StringComparison.Ordinal).Replace("PAGES", $"{Catalog.Length + Pages.Length + 2}", StringComparison.Ordinal);
        var refused = Assert.Throws<PdfFormatException>(() => PdfDocument.Open(PackedWithList(list)));
        Assert.Contains("no document catalog", refused.Message);
    }

    [Theory]
    // The place of the page tree leads into the middle of it, where a name stands that could be read as an object.
    [InlineData("1 0", "2 MIDDLE", "3 x")]
    // The place of the catalog is two bytes on.
    [InlineData("1 2", "2 CATALOG", "3 x")]
    [InlineData("1 0", "2 x", "3 MIDDLE")]
    public static void ADamagedListIsUsedOnlyWhereTheObjectsStandWhereItsOtherEntriesSay(string catalog, string pages, string page)
    {
        // Damage that moved the data of the stream moves its objects away from their places. What is read at such
        // a place is something else than was saved, so nothing of the stream is used, as before.
        string middle = $"{Catalog.Length + 1 + Pages.IndexOf("/Pages", StringComparison.Ordinal)}";
        True(Pages.Contains("/Type /Pages", StringComparison.Ordinal), "the page tree says what it is");
        string list = ListOf(catalog, pages.Replace("MIDDLE", middle, StringComparison.Ordinal), page.Replace("MIDDLE", middle, StringComparison.Ordinal));
        var refused = Assert.Throws<PdfFormatException>(() => PdfDocument.Open(PackedWithList(list)));
        Assert.Contains("no document catalog", refused.Message);
    }

    [Theory]
    [InlineData("/More")]
    [InlineData("4 0 obj")]
    [InlineData(">>")]
    public static void ADamagedListIsNotUsedWhereSomethingStandsAfterTheLastObject(string after)
    {
        // The list has an entry for each object, and something stands behind the last of them: an object more
        // than the list knows, or the rest of one that damage has cut in two. Nothing of the stream is used.
        var refused = Assert.Throws<PdfFormatException>(() => PdfDocument.Open(PackedWithList(ListOf(page: "3 x"), after: after)));
        Assert.Contains("no document catalog", refused.Message);
        // With a list that is sound, the stream is read as it always was.
        Equal("200", Widths(PdfDocument.Open(PackedWithList(ListOf(), after: after))));
    }

    // ---- a warning about the trailer that was not true -------------------------------------------------

    [Theory]
    [InlineData(7)]
    [InlineData(60)]
    public static void ATrailerThatNamesTheCatalogIsNotSaidToBeDamagedWhenTheTableHasTheCatalogInAWrongPlace(int by)
    {
        // The catalog is not where the table says, so the objects are looked for. The trailer names it rightly.
        byte[] file = RawPdf.Build("/Root 1 0 R", Catalog, Pages, PageOf(200));
        string text = Text(file);
        int entry = text.IndexOf("0000000015 00000 n", StringComparison.Ordinal);
        True(entry > 0, "the catalog is at byte 15");
        file = Encoding.Latin1.GetBytes(text[..entry] + (15 + by).ToString("D10", CultureInfo.InvariantCulture) + text[(entry + 10)..]);
        var doc = PdfDocument.Open(file);
        Equal("200", Widths(doc));
        Assert.Equal([PdfWarningKind.CrossReferenceRebuilt], doc.Warnings.Select(w => w.Kind));
        Assert.StartsWith("Object 1 could not be read from the place the cross-reference table gives for it:", doc.Warnings[0].Message);
    }

    [Fact]
    public static void ATrailerThatDoesNotLeadToTheCatalogIsStillSaidToBeDamaged()
    {
        // It names the page tree, and the table has that in a wrong place: the catalog is another object.
        byte[] file = RawPdf.Build("/Root 2 0 R", Catalog, Pages, PageOf(200));
        string text = Text(file);
        int at = text.IndexOf("2 0 obj", StringComparison.Ordinal), entry = text.IndexOf(at.ToString("D10", CultureInfo.InvariantCulture) + " 00000 n", StringComparison.Ordinal);
        file = Encoding.Latin1.GetBytes(text[..entry] + (at + 9).ToString("D10", CultureInfo.InvariantCulture) + text[(entry + 10)..]);
        var doc = PdfDocument.Open(file);
        Equal("200", Widths(doc));
        Assert.Equal([PdfWarningKind.CrossReferenceRebuilt, PdfWarningKind.TrailerRepaired], doc.Warnings.Select(w => w.Kind));
        Assert.Equal("The trailer of the file does not lead to a document catalog (its /Root is missing or damaged). Object 1, which says it is a catalog, is used.", doc.Warnings[1].Message);
    }
}
