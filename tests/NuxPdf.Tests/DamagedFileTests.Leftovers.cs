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

    // ---- the last line names the table of an earlier save, and something else is wrong as well ----------

    [Theory]
    // A program wrote a comment between the table and the line.
    [InlineData("% written by a program\n", false)]
    [InlineData("  %one\r\n%two\n\n", false)]
    // The later save has its own line, and a line with the old number follows it, with a comment or without.
    [InlineData("", true)]
    [InlineData("% added\n", true)]
    public static void TheLastSaveIsReadWhenACommentOrItsOwnLineStandsBeforeTheLineOfTheSaveBeforeIt(string comment, bool ownLine)
    {
        byte[] first = SavedOnce;
        var (objects, table, right) = SaveAfter(first, 700);
        int at = first.Length + objects.Length;
        byte[] file = first.Then(objects + table + (ownLine ? right : "") + comment + Line(LastTableOf(first)));
        var doc = Repaired(file, Nothing, W(PdfWarningKind.CrossReferenceRebuilt, LineOfAnEarlierSave(LastTableOf(first), at), offset: at));
        Equal("700", Widths(doc));
        // With the right number in the last line the same file is sound.
        Equal("700", Widths(Sound(first.Then(objects + table + (ownLine ? right : "") + comment + right))));
    }

    private static string LaterTableNotUsed(int stated, int table, int named, string why) =>
        $"The line that says where the table of the last save is ('startxref') gives byte {stated}, and a later save follows the table that is there. The table of that later save, at byte {table}, names byte {named} for the table before it, and cannot be used: {why} Whether the objects of that save go with those of the table that the line names cannot be told, so they are not used: the document is shown as it was before that save.";

    [Fact]
    public static void ALaterTableThatCannotBeUsedIsToldOfWhenTheLineNamesTheTableOfAnEarlierSave()
    {
        // Three saves. The table of the second is damaged, and the line names the table of the first: the document
        // is shown as it was first, and nothing said so.
        byte[] twice = SavedTwice();
        byte[] damaged = Edit(twice, "xref\n3 1", "xrxf\n3 1");
        var (objects, table, _) = SaveAfter(twice, 900);
        int second = LastTableOf(twice), third = twice.Length + objects.Length, after = At(SavedOnce, "startxref");
        var doc = Repaired(damaged.Then(objects + table + Line(LastTableOf(SavedOnce))), Nothing,
            W(PdfWarningKind.LastSaveNotRead, LaterTableNotUsed(LastTableOf(SavedOnce), third, second, $"Byte {second}, where the table should be, has neither a table (the word 'xref') nor a cross-reference stream."), offset: after));
        Equal("300", Widths(doc));

        // The table of the third save names the first as the one before it, and the line names the second.
        var (_, past, _) = SaveAfter(twice, 900, trailer: $"/Size 4 /Root 1 0 R /Prev {LastTableOf(SavedOnce)}");
        doc = Repaired(twice.Then(objects + past + Line(second)), Nothing,
            W(PdfWarningKind.LastSaveNotRead, LaterTableNotUsed(second, third, LastTableOf(SavedOnce), "The tables it leads to, by the table before it that each table names, are not those that the line leads to."), offset: At(twice, "startxref\n" + second)));
        Equal("700", Widths(doc));

        // The trailer of the later table lost its /Root. With a right line the objects of such a file are looked
        // for, which can find fewer than the tables do, so that is not done for it: the earlier state is shown.
        var (_, nameless, _) = SaveAfter(SavedOnce, 700, trailer: "/Size 4 /Prev PREV");
        int first = LastTableOf(SavedOnce), later = SavedOnce.Length + objects.Length;
        doc = Repaired(SavedOnce.Then(objects + nameless + Line(first)), Nothing,
            W(PdfWarningKind.LastSaveNotRead, LaterTableNotUsed(first, later, first, "Its trailer does not name the document catalog (/Root)."), offset: At(SavedOnce, "startxref")));
        Equal("300", Widths(doc));

        // A later table that is damaged itself.
        var (_, broken, _) = SaveAfter(SavedOnce, 700, entry: "PLACE 00000 x ");
        doc = PdfDocument.Open(SavedOnce.Then(objects + broken + Line(LastTableOf(SavedOnce))));
        Equal("300", Widths(doc));
        Equal(PdfWarningKind.LastSaveNotRead, Assert.Single(doc.Warnings).Kind);
        Assert.Contains("that says neither 'n', for an object in use, nor 'f', for a free one.", doc.Warnings[0].Message, StringComparison.Ordinal);
    }

    [Fact]
    public static void WhereTheTableIsSetAsideAfterwardsALaterSaveWhoseTableCannotBeUsedIsToldOfAsAMix()
    {
        // The table of the second save has its page one byte from where it is. The third save names a place where
        // no table is as the table before it, so it is not used. Then the page is asked for, the table is set
        // aside and the objects are looked for: the page of the third save is the one that stands last.
        var (objects, table, line) = SaveAfter(SavedOnce, 700);
        string wrong = table.Replace(SavedOnce.Length.ToString("D10", CultureInfo.InvariantCulture), (SavedOnce.Length + 1).ToString("D10", CultureInfo.InvariantCulture), StringComparison.Ordinal);
        byte[] twice = SavedOnce.Then(objects + wrong + line);
        var (third, last, _) = SaveAfter(twice, 900, trailer: "/Size 4 /Root 1 0 R /Prev 15");
        var doc = PdfDocument.Open(twice.Then(third + last + line));
        Equal("900", Widths(doc));
        Assert.Equal([PdfWarningKind.CrossReferenceRebuilt, PdfWarningKind.CrossReferenceRebuilt], doc.Warnings.Select(w => w.Kind));
        int begins = twice.Length - line.Length;
        Assert.Equal(MixOfTwoStates(begins).Replace("the end of that later save is lost, with its table", "the table of that later save cannot be used", StringComparison.Ordinal), doc.Warnings[1].Message);
    }

    // ---- the file is cut off in an object that it has an earlier version of ----------------------------

    private static string EarlierVersionUsed(int number, int earlier, int later, string why) =>
        $"Object {number} is the last of the file, at byte {later}, and the file is cut off in it: {why} The object was saved before, and that earlier version of it, at byte {earlier}, is used. What the last save changed in it is missing from the document.";

    [Fact]
    public static void AnObjectTheFileIsCutOffInGivesWayToTheVersionOfItThatWasSavedBefore()
    {
        // The table of the first save cannot be read, so the objects are looked for, and of each the one that
        // stands last is used. The file is cut off in the page of the second save: that page cannot be read, and
        // the document had no page, although the page of the first save is whole.
        byte[] first = Edit(SavedOnce, " 65535 f ", " 65535 x ");
        string page = SaveAfter(first, 700).Objects;
        int whole = page.IndexOf(">>", StringComparison.Ordinal) + 2, earlier = At(first, "3 0 obj");
        var doc = Repaired(first.Then(page[..40]), Nothing,
            W(PdfWarningKind.CrossReferenceRebuilt, "The cross-reference table of the file, which says where each object is, could not be used: The table at byte " + LastTableOf(first) + " has an entry at byte " + At(first, "0000000000 65535 x") + " that says neither 'n', for an object in use, nor 'f', for a free one. The objects were found by reading through the whole file instead."),
            W(PdfWarningKind.CrossReferenceRebuilt, MixOfTwoStates(first.Length), offset: first.Length),
            W(PdfWarningKind.ObjectUnreadable, EarlierVersionUsed(3, earlier, first.Length, $"The data ends at byte {first.Length + 40} in object 3, where a value should stand: the file is cut off or the object is damaged."), obj: 3, offset: first.Length));
        Equal("300", Widths(doc));

        // Wherever the file is cut off in that page, the document has a page: the earlier one, or the later one
        // from where its dictionary is whole, as before. One place is as it was: after the first '<', which reads
        // as a string that is empty, so the page of the later save is no page.
        for (int length = "3 0 obj".Length; length <= page.Length; length++)
        {
            var cut = PdfDocument.Open(first.Then(page[..length]));
            if (length == "3 0 obj\n<".Length) { Equal(0, cut.Pages.Count); continue; }
            Equal(length < whole ? "300" : "700", Widths(cut), $"cut off after {length} bytes of the page:");
            Equal(length < whole, cut.Warnings.Any(w => w.Message.StartsWith("Object 3 is the last of the file", StringComparison.Ordinal)), $"the warning, cut off after {length} bytes of the page:");
        }
    }

    [Theory]
    // A later version that is damaged in the middle of the file.
    [InlineData("3 0 obj\n<</Type /Page /Parent 2 0 R /MediaBox [0 0 700 300) ) (>>\nendobj\n", true)]
    // The same as the last object of the file: it has its end, so the file is not cut off in it.
    [InlineData("3 0 obj\n<</Type /Page /Parent 2 0 R /MediaBox [0 0 700 300) ) (>>\nendobj\n", false)]
    // An object that is whole and empty is null: so a save gives an object up.
    [InlineData("3 0 obj\nendobj\n", true)]
    [InlineData("3 0 obj\nendobj\n", false)]
    [InlineData("3 0 obj endobj", false)]
    public static void AnObjectThatIsDamagedOrEmptyAndNotCutOffIsMissingAsBefore(string later, bool withTable)
    {
        // The page of the later save cannot be read. The page of the save before it is one that the later save
        // changed or took out, and it does not come back: a program is told that the page is missing.
        byte[] first = Edit(SavedOnce, " 65535 f ", " 65535 x ");
        var (_, table, line) = SaveAfter(first, 700);
        var doc = PdfDocument.Open(first.Then(later + (withTable ? table + line : "")));
        Equal(0, doc.Pages.Count);
        Assert.DoesNotContain(doc.Warnings, w => w.Message.Contains("earlier version", StringComparison.Ordinal));
        Assert.Contains(doc.Warnings, w => w.Kind == PdfWarningKind.ObjectUnreadable && w.ObjectNumber == 3);
    }

    [Fact]
    public static void AnObjectTheFileIsCutOffInThatHasNoEarlierVersionIsMissingAsBefore()
    {
        byte[] first = Edit(SavedOnce, " 65535 f ", " 65535 x ");
        // The page tree of the later save names a second page, and the file is cut off in that one.
        string tree = "2 0 obj\n<</Type /Pages /Kids [3 0 R 6 0 R] /Count 2>>\nendobj\n", cut = "6 0 obj\n<</Type /Page /Parent 2 0 R /Media";
        var doc = PdfDocument.Open(first.Then(tree + cut));
        Equal("300", Widths(doc));
        Assert.DoesNotContain(doc.Warnings, w => w.Message.Contains("earlier version", StringComparison.Ordinal));
        Assert.Contains(doc.Warnings, w => w.Kind == PdfWarningKind.ObjectUnreadable && w.ObjectNumber == 6);

        // An object with that number in the data of a stream is one of another file, a PDF that is attached
        // without being packed: it is no earlier version of the page.
        string attached = "5 0 obj\n" + RawPdf.Stream("", Encoding.ASCII.GetBytes("6 0 obj\n<</Type /Page /Parent 2 0 R /MediaBox [0 0 900 300]>>\nendobj\n")) + "\nendobj\n";
        doc = PdfDocument.Open(first.Then(attached + tree + cut));
        Equal("300", Widths(doc));
        Assert.DoesNotContain(doc.Warnings, w => w.Message.Contains("earlier version", StringComparison.Ordinal));
        // Outside of a stream the same object is the earlier version.
        doc = PdfDocument.Open(first.Then("6 0 obj\n<</Type /Page /Parent 2 0 R /MediaBox [0 0 900 300]>>\nendobj\n" + tree + cut));
        Equal("300 900", Widths(doc));
    }

    [Fact]
    public static void ManyVersionsOfAnObjectThatAreCutOffCostNoMoreThanReadingOneOfThem()
    {
        // One earlier version is tried, the last. Each of these reads to the end of the file for the end of its data.
        byte[] first = Edit(SavedOnce, " 65535 f ", " 65535 x ");
        string versions = string.Concat(Enumerable.Repeat("3 0 obj\n<</Length 9>>\nstream\nabc\n", 40_000));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var doc = PdfDocument.Open(first.Then(versions));
        Equal(0, doc.Pages.Count);
        InTime(clock.Elapsed < TimeSpan.FromSeconds(5), $"it took {clock.Elapsed.TotalSeconds:0.0} seconds");
    }

    // ---- a file for old and new readers is cut off exactly before its last table ------------------------

    [Fact]
    public static void AFileForOldAndNewReadersThatIsCutOffExactlyBeforeItsLastTableStillHasItsPages()
    {
        // The file ends with the first table and its line, as a whole file does, and that table has the page tree
        // as free: the document opened without pages. No file has its page tree as free, so the cross-reference
        // stream that the lost table named is looked for.
        byte[] whole = ForOldAndNewReaders(out int second, out int stream);
        var doc = Repaired(whole[..second], Nothing,
            W(PdfWarningKind.CrossReferenceRebuilt, $"The table of the file has object 2, which leads to the pages of the document, as free, and the cross-reference stream at byte {stream}, which no table names, lists it. A file written for old and new readers has such a stream and a last table of its own that names it: the file is cut off before that table. The stream was read for the objects that the tables have as free or do not have.", offset: stream));
        Equal("200", Widths(doc));

        // Without such a stream the file is one of the old kind that has no pages, as before.
        doc = PdfDocument.Open(Edit(whole[..second], "/Type /XRef", "/Type /XReg"));
        Equal(0, doc.Pages.Count);
        Equal(PdfWarningKind.PageTreeNodeSkipped, Assert.Single(doc.Warnings).Kind);
    }

    /// <summary>
    /// A file like <see cref="ForOldAndNewReaders"/> without its last table, with document information, object 6,
    /// that only the cross-reference stream lists, as it lists the page tree, 2, and the page, 3.
    /// </summary>
    /// <param name="tree">The object that the catalog names as the page tree.</param>
    /// <param name="treeInTable">Whether the page tree stands by itself as well, and the table has it.</param>
    private static byte[] CutOffBeforeItsLastTable(int tree, bool treeInTable)
    {
        var sb = new StringBuilder("%PDF-1.5\n");
        var at = new int[7];
        void Put(int number, string body) { at[number] = sb.Length; sb.Append(CultureInfo.InvariantCulture, $"{number} 0 obj\n{body}\nendobj\n"); }
        Put(1, Catalog.Replace("/Pages 2 0 R", $"/Pages {tree} 0 R", StringComparison.Ordinal));
        if (treeInTable) Put(2, Pages);
        string page = PageOf(200), list = $"2 0 3 {Pages.Length + 1} 6 {Pages.Length + page.Length + 2} ";
        Put(4, RawPdf.Stream($"/Type /ObjStm /N 3 /First {list.Length}", Encoding.Latin1.GetBytes($"{list}{Pages} {page} {RightTitle} ")));
        Put(5, RawPdf.Stream("/Type /XRef /Size 7 /W [1 2 1] /Index [2 2 6 1] /Root 1 0 R /Info 6 0 R", [2, 0, 4, 0, 2, 0, 4, 1, 2, 0, 4, 2]));
        int table = sb.Length;
        string Row(int number) => at[number] > 0 ? $"{at[number]:D10} 00000 n \n" : "0000000000 65535 f \n";
        sb.Append(CultureInfo.InvariantCulture, $"xref\n0 7\n0000000000 65535 f \n{Row(1)}{Row(2)}{Row(3)}{Row(4)}{Row(5)}{Row(6)}trailer\n<</Size 7 /Root 1 0 R /Info 6 0 R>>\nstartxref\n{table}\n%%EOF\n");
        return Encoding.Latin1.GetBytes(sb.ToString());
    }

    [Fact]
    public static void TheStreamOfALastTableThatIsCutOffIsReadOnlyForAPageTreeThatTheTableLacks()
    {
        // The file as the cure is for: the page tree, the page and the document information come from the stream.
        var doc = PdfDocument.Open(CutOffBeforeItsLastTable(2, treeInTable: false));
        Equal("200", Widths(doc));
        Equal("Right", doc.Info.Title);
        Equal(PdfWarningKind.CrossReferenceRebuilt, Assert.Single(doc.Warnings).Kind);

        // The table has the page tree. Nothing says then that the file is cut off, and a stream that no table
        // names is not read: the file is read as it was, without its page and its title.
        doc = PdfDocument.Open(CutOffBeforeItsLastTable(2, treeInTable: true));
        Equal(0, doc.Pages.Count);
        Equal(null, doc.Info.Title);
        Equal(PdfWarningKind.PageTreeNodeSkipped, Assert.Single(doc.Warnings).Kind);

        // The catalog names an object as the page tree that the stream does not have either. The stream was
        // read to find it, and what it lists is then not used, as before: nothing says that it belongs to the table.
        doc = PdfDocument.Open(CutOffBeforeItsLastTable(7, treeInTable: false));
        Equal(0, doc.Pages.Count);
        Equal(null, doc.Info.Title, "the title that only the stream leads to:");
        Assert.DoesNotContain(doc.Warnings, w => w.Kind == PdfWarningKind.CrossReferenceRebuilt);
    }

    // ---- the trailer names a bookmark as the document information --------------------------------------

    [Theory]
    // The only bookmark of its list, and one that has others before and after it.
    [InlineData("/First 6 0 R /Last 6 0 R /Count 1", "/Title (Only) /Parent 5 0 R", 1)]
    [InlineData("/First 7 0 R /Last 8 0 R /Count 3", "/Title (Only) /Parent 5 0 R /Prev 7 0 R /Next 8 0 R", 3)]
    public static void ABookmarkThatTheTrailerNamesAsTheDocumentInformationStaysABookmark(string list, string bookmark, int bookmarks)
    {
        // A digit of the trailer is wrong and leads to a bookmark. Its title was shown as the title of the
        // document, and saving left the bookmark out, as something that cannot be one.
        byte[] file = RawPdf.Build("/Root 1 0 R /Info 6 0 R", "<</Type /Catalog /Pages 2 0 R /Outlines 5 0 R>>", Pages, Page, Content,
            $"<</Type /Outlines {list}>>", $"<<{bookmark}>>", "<</Title (Before) /Parent 5 0 R /Next 6 0 R>>", "<</Title (After) /Parent 5 0 R /Prev 6 0 R>>");
        var doc = Repaired(file, Save,
            W(PdfWarningKind.TrailerRepaired, "The trailer of the file names as the document information (/Info) object 6, which is a bookmark: it names the list of bookmarks it is in (/Parent). The document was opened as one that has no document information: no title, author or dates. The bookmark stays a bookmark.", obj: 6));
        Equal(null, doc.Info.Title, "the title of the bookmark is not the title of the document:");
        Equal(bookmarks, doc.Outline.Items.Count, "bookmarks:");
        var saved = PdfDocument.Open(doc.ToArray(), Strict);
        Assert.Contains(saved.Outline.Items, item => item.Title == "Only");
        Equal(null, saved.Info.Title, "the title of the file that was saved:");
    }

    [Fact]
    public static void DocumentInformationWithAnEntryOfThatNameIsReadAsBefore()
    {
        // An entry /Parent that leads to no list of bookmarks this object is in: it is the information.
        byte[] file = RawPdf.Build("/Root 1 0 R /Info 5 0 R", Catalog, Pages, Page, Content, "<</Title (About) /Parent 1 0 R>>");
        Equal("About", Sound(file).Info.Title);
    }

    /// <summary>NUXPDF-322. A page with a list of pages in it is read as a page. Saved with that list, qpdf refuses the file.</summary>
    [Theory, InlineData("[]"), InlineData("[3 0 R]"), InlineData("[11]"), InlineData("5"), InlineData("null")]
    public static void APageKeepsNoListOfPages(string kids)
    {
        byte[] file = RawPdf.Build("/Root 1 0 R", Catalog, Pages, $"<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 300] /Contents 4 0 R /Kids {kids}>>", Content);
        foreach (var doc in new[] { PdfDocument.Open(file), PdfDocument.Merge(PdfDocument.Open(file)) })
        {
            var page = Assert.Single(PdfDocument.Open(doc.ToArray(), Strict).Pages).Dictionary;
            Assert.Equal("Page", page.GetName("Type"));
            Assert.False(page.ContainsKey("Kids"));
            Assert.True(page.ContainsKey("Contents"));
        }
    }

    /// <summary>NUXPDF-322. A group of pages that says that it is a page opened as one empty page, and a save dropped the pages it lists.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public static void AGroupThatSaysThatItIsAPageGivesItsPages(bool isTheRoot)
    {
        const string One = "<</Type /Page /MediaBox [0 0 200 300] /Contents 4 0 R>>", Group = "<</Type /Page /Count 2 /Kids [5 0 R 6 0 R]>>";
        byte[] file = isTheRoot ? RawPdf.Build("/Root 1 0 R", Catalog, Group, "null", Content, One, One.Replace("300", "400"))
            : RawPdf.Build("/Root 1 0 R", Catalog, Pages, Group, Content, One, One.Replace("300", "400"));
        foreach (var options in new[] { new PdfOpenOptions(), Strict })
        {
            var doc = PdfDocument.Open(file, options);
            Assert.Empty(doc.Warnings);
            foreach (var one in new[] { doc, PdfDocument.Open(doc.ToArray(), Strict), PdfDocument.Merge(doc) }) Assert.Equal([300.0, 400.0], one.Pages.Select(page => page.Height));
        }
    }

    /// <summary>A page that shows something stays a page. That the pages in its list are left out is said, and refused in strict mode.</summary>
    [Theory, InlineData("/Contents 4 0 R"), InlineData("/Annots []")]
    public static void APageWithAListOfOtherPagesSaysThatTheyAreLeftOut(string shows)
    {
        const string One = "<</Type /Page /MediaBox [0 0 200 400]>>";
        byte[] file = RawPdf.Build("/Root 1 0 R", Catalog, Pages, $"<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 300] {shows} /Kids [5 0 R 6 0 R]>>", Content, One, One);
        var doc = PdfDocument.Open(file);
        Assert.Equal(300, Assert.Single(doc.Pages).Height);
        var warning = Assert.Single(doc.Warnings);
        Assert.Equal(PdfWarningKind.PageTreeNodeSkipped, warning.Kind);
        Assert.Contains("is object 3, which says that it is a page (/Type) and has a list of other pages (/Kids) as well.", warning.Message);
        Assert.Throws<PdfFormatException>(() => PdfDocument.Open(file, Strict));
        Assert.Single(PdfDocument.Open(doc.ToArray(), Strict).Pages);
    }

    /// <summary>A blank page with a stray list of pages, or of a group, that say that they belong to another node: it stays a page, and they are as they were.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public static void ABlankPageWithAListOfPagesOfAnotherGroupStaysAPage(bool ofAGroup)
    {
        const string Blank = "<</Type /Page /MediaBox [0 0 100 100] /Rotate 90 /Parent 2 0 R /Kids [4 0 R 5 0 R]>>", One = "<</Type /Page /Parent 2 0 R>>";
        byte[] file = RawPdf.Build("/Root 1 0 R", Catalog, "<</Type /Pages /MediaBox [0 0 612 792] /Kids [3 0 R 4 0 R 5 0 R] /Count 3>>", Blank,
            ofAGroup ? "<</Type /Pages /Parent 2 0 R /Kids [6 0 R] /Count 1>>" : One, One, One.Replace("2 0 R", "4 0 R"));
        var doc = PdfDocument.Open(file);
        Assert.Equal("100 90, 612 0, 612 0", string.Join(", ", doc.Pages.Select(page => $"{page.Dictionary.GetArray("MediaBox")!.Number(2)} {page.Rotation}")));
        Assert.Equal(PdfWarningKind.PageTreeNodeSkipped, Assert.Single(doc.Warnings).Kind);
        Assert.Equal(3, PdfDocument.Open(doc.ToArray(), Strict).Pages.Count);
    }

    [Fact]
    public static void AnEntryThatIsNullIsNothingThatAPageShows()
    {
        const string One = "<</Type /Page /Parent 3 0 R /MediaBox [0 0 200 300]>>";
        Assert.Equal(2, PdfDocument.Open(RawPdf.Build("/Root 1 0 R", Catalog, Pages, "<</Type /Page /Parent 2 0 R /Contents null /Annots null /Kids [4 0 R 5 0 R]>>", One, One), Strict).Pages.Count);
    }

    [Theory, InlineData(""), InlineData("/Type /Cata ")]
    public static void TheSavedCatalogSaysThatItIsOne(string type)
    {
        byte[] file = RawPdf.Build("/Root 1 0 R", $"<<{type}/Pages 2 0 R /Lang (en)>>", Pages, "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 300] /Contents 4 0 R>>", Content);
        var catalog = PdfDocument.Open(PdfDocument.Open(file).ToArray(), Strict).Catalog;
        Assert.Equal("Catalog", catalog.GetName("Type"));
        Assert.True(catalog.ContainsKey("Lang"));
    }
}
