using System.Globalization;
using System.Text;
using NuxPdf;
using Xunit;
using static TestSupport;

/// <summary>
/// NUXPDF-199. Rare damage that the work on NUXPDF-139 left: a list of an object stream in another order that
/// names one place twice, a last line that names the table of an earlier save with something else wrong as well,
/// a file that is cut off in an object of which it has an earlier version, a file for old and new readers that is
/// cut off exactly before its last table, and document information that is a bookmark.
/// </summary>
public static partial class DamagedFileTests
{
    // ---- a list of an object stream in another order names one place twice ------------------------------

    private const string RightTitle = "<</Title (Right)>>", OtherTitle = "<</Title (Other)>>";

    /// <summary>Where the objects of <see cref="PackedInAnotherOrder"/> start: the catalog, the page tree, the page, the document information, the other object with a title.</summary>
    private static int[] PackedStarts
    {
        get
        {
            string[] bodies = [Catalog, Pages, PageOf(200), RightTitle, OtherTitle];
            var starts = new int[5];
            for (int i = 1; i < 5; i++) starts[i] = starts[i - 1] + bodies[i - 1].Length + 1;
            return starts;
        }
    }

    /// <summary>
    /// A file whose objects are in an object stream, object 6: the catalog, the page tree, the page, the document
    /// information and one more object with a title. The list of the stream has them in another order than they
    /// stand in: the last two first.
    /// </summary>
    /// <param name="information">The place the list gives for the document information; null for where it starts.</param>
    /// <param name="other">The place the list gives for the other object with a title; null for where it starts.</param>
    /// <param name="catalog">The place the list gives for the catalog; null for where it starts.</param>
    /// <param name="tree">The place the list gives for the page tree; null for where it starts.</param>
    private static byte[] PackedInAnotherOrder(int? information = null, int? other = null, int? catalog = null, int? tree = null)
    {
        string[] bodies = [Catalog, Pages, PageOf(200), RightTitle, OtherTitle];
        int[] starts = PackedStarts;
        string list = string.Create(CultureInfo.InvariantCulture, $"4 {information ?? starts[3]} 5 {other ?? starts[4]} 1 {catalog ?? 0} 2 {tree ?? starts[1]} 3 {starts[2]} ");
        var text = new StringBuilder("%PDF-1.7\n");
        int streamAt = text.Length;
        text.Append(CultureInfo.InvariantCulture, $"6 0 obj\n{RawPdf.Stream($"/Type /ObjStm /N 5 /First {list.Length}", Encoding.Latin1.GetBytes(list + string.Join(" ", bodies)))}\nendobj\n");
        int table = text.Length;
        // Objects 1 to 3 are entries 2 to 4 of the stream, 4 and 5 are its entries 0 and 1, and 6 and 7 stand by themselves.
        byte[] rows = [0, 0, 0, 0, 2, 0, 6, 2, 2, 0, 6, 3, 2, 0, 6, 4, 2, 0, 6, 0, 2, 0, 6, 1, 1, (byte)(streamAt >> 8), (byte)streamAt, 0, 1, (byte)(table >> 8), (byte)table, 0];
        text.Append(CultureInfo.InvariantCulture, $"7 0 obj\n{RawPdf.Stream("/Type /XRef /W [1 2 1] /Size 8 /Root 1 0 R /Info 4 0 R", rows)}\nendobj\nstartxref\n{table}\n%%EOF\n");
        return Encoding.Latin1.GetBytes(text.ToString());
    }

    private static string NeitherOfTwoUsed(int number, int place) =>
        $"Object {number}, which is stored in object stream 6, could not be read and is treated as null, so what it held is missing from the document: The list of object stream 6, which says where each of its objects starts, gives byte {place} of its objects for this one. The objects of the stream stand one after the other, and the list gives that place for another of them too: a digit of the list is wrong. The list is not in the order of the objects, so which of the two starts there cannot be told, and neither is used.";

    [Fact]
    public static void InAListInAnotherOrderNeitherOfTwoEntriesThatNameOnePlaceIsUsed()
    {
        var sound = Sound(PackedInAnotherOrder());
        Equal("Right", sound.Info.Title);
        Equal("200", Widths(sound));

        // One digit of the list is wrong, and the place it gives for the document information is where the other
        // object with a title starts. That title was shown as the title of the document, without a word.
        int right = PackedStarts[3], other = PackedStarts[4];
        var doc = Repaired(PackedInAnotherOrder(information: other), Nothing, W(PdfWarningKind.ObjectUnreadable, NeitherOfTwoUsed(4, other), obj: 4));
        Equal(null, doc.Info.Title, "the title of another object is not shown:");
        Equal("200", Widths(doc));

        // The other way round: the place of the other object is that of the document information. Nothing in the
        // list tells which of the two is wrong: in a list of another order the entries next to them do not.
        doc = Repaired(PackedInAnotherOrder(other: right), Nothing, W(PdfWarningKind.ObjectUnreadable, NeitherOfTwoUsed(4, right), obj: 4));
        Equal(null, doc.Info.Title);
        Equal("200", Widths(doc));

    }

    [Fact]
    public static void OfTwoEntriesThatNameOnePlaceAGroupOfPagesIsUsedWhereItsPagesNameIt()
    {
        // The entry of another object names the place of the page tree. With neither of the two the document
        // would have no pages, which it had before. The object says it is a group of pages, and the page it
        // lists names object 2 as its group: that tells the two apart.
        int tree = PackedStarts[1];
        var doc = Repaired(PackedInAnotherOrder(other: tree), Nothing,
            W(PdfWarningKind.ObjectRepaired, $"The list of object stream 6, which says where each of its objects starts, gives byte {tree} of its objects for object 2 and for another object: a digit of the list is wrong, and which of the two starts there cannot be told by the list. The object that starts there says it is a group of pages (/Type /Pages), and the pages it lists name object 2 as the group they are in (/Parent), so it is used as that object.", obj: 2));
        Equal("200", Widths(doc));
        Equal("Right", doc.Info.Title);
        Equal("200", Widths(Sound(doc.ToArray())));
        // The other object is not used: here it is the document information.
        doc = PdfDocument.Open(PackedInAnotherOrder(information: tree));
        Equal("200", Widths(doc));
        Equal(null, doc.Info.Title, "a group of pages is not the document information:");
        Assert.Equal([PdfWarningKind.ObjectUnreadable, PdfWarningKind.ObjectRepaired], doc.Warnings.Select(w => w.Kind).Order());

        // The page names another object as its group: nothing tells the two apart, and neither is used.
        doc = PdfDocument.Open(Edit(PackedInAnotherOrder(other: tree), "/Parent 2 0 R", "/Parent 7 0 R"));
        Equal(0, doc.Pages.Count);
        Assert.Contains(doc.Warnings, w => w.Kind == PdfWarningKind.ObjectUnreadable && w.Message == NeitherOfTwoUsed(2, tree));
        Assert.DoesNotContain(doc.Warnings, w => w.Kind == PdfWarningKind.ObjectRepaired);
    }

    [Fact]
    public static void OfTwoEntriesThatNameOnePlaceTheCatalogIsUsedWhereTheObjectSaysItIsOne()
    {
        // The entry of another object names the place of the catalog. Without the catalog the file would be
        // refused, which it was not before. The trailer names object 1 as the catalog and the object says it is
        // one, so it is used, and that is said. The other object is not used.
        int other = PackedStarts[4];
        string start = "The list of object stream 6, which says where each of its objects starts, gives byte PLACE of its objects for object 1 and for another object: a digit of the list is wrong, and which of the two starts there cannot be told. The trailer names object 1 as the document catalog, and ";
        byte[] file = PackedInAnotherOrder(other: 0);
        var doc = Repaired(file, Nothing,
            W(PdfWarningKind.TrailerRepaired, start.Replace("PLACE", "0", StringComparison.Ordinal) + "the object that starts there says it is a catalog (/Type /Catalog), so it is used as that object.", obj: 1));
        Equal("200", Widths(doc));
        Equal("Right", doc.Info.Title);
        Equal("200", Widths(Sound(doc.ToArray())));
        var taken = PdfDocument.Open(PackedInAnotherOrder(information: 0));
        Equal("200", Widths(taken));
        Equal(null, taken.Info.Title, "the catalog is not the document information:");
        Assert.Equal([PdfWarningKind.TrailerRepaired, PdfWarningKind.ObjectUnreadable], taken.Warnings.Select(w => w.Kind));
        Assert.EndsWith("the list gives that place for object 1 too: a digit of the list is wrong. The list is not in the order of the objects, so which of the two starts there cannot be told, and this one is not used.", taken.Warnings[1].Message, StringComparison.Ordinal);

        // The entry of the catalog names the place of another object. The catalog then starts at the one place
        // that the list gives for no object, and the object there says it is one.
        file = PackedInAnotherOrder(catalog: other);
        doc = Repaired(file, Nothing,
            W(PdfWarningKind.TrailerRepaired, start.Replace("PLACE", $"{other}", StringComparison.Ordinal) + "the object that starts at byte 0, the one place in the stream that the list gives for no object, says it is a catalog (/Type /Catalog): that one is used as object 1.", obj: 1));
        Equal("200", Widths(doc));
        Equal("Right", doc.Info.Title);
        Equal("200", Widths(Sound(doc.ToArray())));

        // An object that does not say it is a catalog is not taken for one, at either place.
        foreach (byte[] without in new[] { PackedInAnotherOrder(catalog: other), PackedInAnotherOrder(other: 0) })
        {
            try { doc = PdfDocument.Open(Edit(without, "/Type /Catalog", "/Typx /Catalog")); }
            catch (PdfFormatException) { continue; }
            Assert.DoesNotContain(doc.Warnings, w => w.Kind == PdfWarningKind.TrailerRepaired && w.Message.Contains("is used as", StringComparison.Ordinal));
        }
    }

    /// <summary>
    /// A file whose objects are in an object stream, with a list in the reverse order of the objects. Object 1 is
    /// the catalog, and the trailer names it.
    /// </summary>
    /// <param name="objects">The objects as they stand: the number, the object, and the place the list gives for it where that is another than its own, as the number of the object whose place it is, or as a byte when negative.</param>
    private static byte[] PackedBackwards(params (int Number, string Body, int? Place)[] objects)
    {
        var starts = new Dictionary<int, int>();
        var data = new StringBuilder();
        foreach (var (number, body, _) in objects) { starts[number] = data.Length; data.Append(body).Append(' '); }
        var list = new StringBuilder();
        foreach (var (number, _, place) in objects.Reverse()) list.Append(CultureInfo.InvariantCulture, $"{number} {(place is null ? starts[number] : place < 0 ? -place : starts[place.Value])} ");
        int stream = objects.Max(o => o.Number) + 1;
        var text = new StringBuilder("%PDF-1.7\n");
        int streamAt = text.Length;
        text.Append(CultureInfo.InvariantCulture, $"{stream} 0 obj\n{RawPdf.Stream($"/Type /ObjStm /N {objects.Length} /First {list.Length}", Encoding.Latin1.GetBytes(list.ToString() + data))}\nendobj\n");
        int table = text.Length;
        var rows = new byte[(stream + 2) * 6];
        void Row(int number, int type, int a, int b) => new byte[] { (byte)type, (byte)(a >> 16), (byte)(a >> 8), (byte)a, (byte)(b >> 8), (byte)b }.CopyTo(rows, number * 6);
        for (int i = 0; i < objects.Length; i++) Row(objects[i].Number, 2, stream, objects.Length - 1 - i);
        Row(stream, 1, streamAt, 0);
        Row(stream + 1, 1, table, 0);
        text.Append(CultureInfo.InvariantCulture, $"{stream + 1} 0 obj\n{RawPdf.Stream($"/Type /XRef /W [1 3 2] /Size {stream + 2} /Root 1 0 R", rows)}\nendobj\nstartxref\n{table}\n%%EOF\n");
        return Encoding.Latin1.GetBytes(text.ToString());
    }

    [Fact]
    public static void AGroupOfPagesIsToldFromAnotherObjectOnlyByPagesThatAgreeAndAreWhereTheListSays()
    {
        const string tree = "<</Type /Pages /Kids [3 0 R 4 0 R] /Count 2>>", other = "<</Title (Other)>>";
        string Leaf(int width, int parent, string more = "") => $"<</Type /Page /Parent {parent} 0 R /MediaBox [0 0 {width} 300]{more}>>";
        bool Told(PdfDocument d) => d.Warnings.Any(w => w.Kind == PdfWarningKind.ObjectRepaired && w.Message.Contains("says it is a group of pages", StringComparison.Ordinal));
        // The entry of object 5 names the place of the page tree, and both pages name object 2 as their group.
        Equal("200 400", Widths(Sound(PackedBackwards((1, Catalog, null), (2, tree, null), (3, Leaf(200, 2), null), (4, Leaf(400, 2), null), (5, other, null)))));
        var doc = PdfDocument.Open(PackedBackwards((1, Catalog, null), (2, tree, null), (3, Leaf(200, 2), null), (4, Leaf(400, 2), null), (5, other, 2)));
        Equal("200 400", Widths(doc));
        True(Told(doc), "the group is used, and that is said");

        // One page names object 2 and the other object 5: they do not tell the two apart.
        doc = PdfDocument.Open(PackedBackwards((1, Catalog, null), (2, tree, null), (3, Leaf(200, 2), null), (4, Leaf(400, 5), null), (5, other, 2)));
        Equal(0, doc.Pages.Count);
        True(!Told(doc), "pages that disagree decide nothing");
        doc = PdfDocument.Open(PackedBackwards((1, Catalog, null), (2, tree, null), (3, Leaf(200, 5), null), (4, Leaf(400, 2), null), (5, other, 2)));
        True(!Told(doc), "pages that disagree decide nothing, in either order");

        // The entry of the second page names a place inside the first, where a dictionary stands that names
        // object 5. No object starts there, so it is no page of the group and has no say.
        string first = Leaf(200, 2, " /Old <</Parent 5 0 R>>");
        int inside = Catalog.Length + 1 + tree.Length + 1 + first.IndexOf("<</Parent 5", StringComparison.Ordinal);
        doc = PdfDocument.Open(PackedBackwards((1, Catalog, null), (2, tree, null), (3, first, null), (4, Leaf(400, 2), -inside), (5, other, 2)));
        Equal("200", Widths(doc));
        True(Told(doc), "the page that is where the list says decides");

        // An object that lists pages and does not say it is a group of pages is not taken for one.
        doc = PdfDocument.Open(PackedBackwards((1, Catalog, null), (2, tree.Replace("/Type /Pages", "/Typx /Pages", StringComparison.Ordinal), null), (3, Leaf(200, 2), null), (4, Leaf(400, 2), null), (5, other, 2)));
        Equal(0, doc.Pages.Count);
        True(!Told(doc), "what does not say it is a group of pages is none");
    }
}
