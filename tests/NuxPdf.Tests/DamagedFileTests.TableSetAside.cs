using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using NuxPdf;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// NUXPDF-29. What stays and what is read again when the cross-reference table of a file is set aside and its
/// objects are found by reading through the file: while the file is being opened, everything the table led to is
/// read again; once the program has the document, what it saw stays as it saw it.
/// </summary>
public static partial class DamagedFileTests
{
    private const string Font = "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica>>";
    private const string PageWithFont = "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 300] /Resources <</Font <</F1 5 0 R>>>> /Contents 4 0 R";

    /// <summary>
    /// A file with a cross-reference table that has some objects as given up, and one at a place where it is not:
    /// asking for that one sets the table aside.
    /// </summary>
    private static byte[] WithRows(byte[] file, int[] givenUp, int? wrongPlace)
    {
        byte[] changed = (byte[])file.Clone();
        int table = Encoding.Latin1.GetString(file).LastIndexOf("xref\n0 ", StringComparison.Ordinal);
        int rows = Array.IndexOf(file, (byte)'\n', table + 5) + 1;
        foreach (int number in givenUp) Encoding.ASCII.GetBytes("0000000000 00001 f \n").CopyTo(changed, rows + number * 20);
        if (wrongPlace is { } moved)
        {
            int place = int.Parse(Encoding.ASCII.GetString(file, rows + moved * 20, 10), CultureInfo.InvariantCulture);
            Encoding.ASCII.GetBytes((place + 7).ToString("D10", CultureInfo.InvariantCulture)).CopyTo(changed, rows + moved * 20);
        }
        return changed;
    }

    private static string? FontOfPage(PdfDocument doc) => doc.Pages[0].Dictionary.GetDict("Resources")?.GetDict("Font")?.GetDict("F1")?.GetName("BaseFont");

    private static byte[] SavedTheSameEveryTime(PdfDocument doc)
    {
        doc.Reproducible = true;
        return doc.ToArray();
    }

    [Theory]
    [InlineData("seen")]
    [InlineData("set to null")]
    [InlineData("given a value")]
    [InlineData("not asked for")]
    public static void AnObjectTheFileGaveUpDoesNotComeBackOnceTheProgramHasSeenTheDocumentWithoutIt(string before)
    {
        // The table has object 7 as given up, so the catalog's /Extra is null. The font is not where the table
        // says: asking for it sets the table aside, and reading through the file finds object 7 again. The
        // program has seen the document without it by then, and so the document stays; it was read again, and
        // went into the saved file.
        string[] objects = ["<</Type /Catalog /Pages 2 0 R /Extra 7 0 R>>", Pages, PageWithFont + ">>", Content, Font, "null", "<</Secret (given up by the file)>>"];
        byte[] whole = RawPdf.Build("/Root 1 0 R", objects);
        byte[] file = WithRows(whole, givenUp: [7], wrongPlace: 5), soundTable = WithRows(whole, givenUp: [7], wrongPlace: null);

        var doc = PdfDocument.Open(file);
        var extra = Assert.IsType<PdfRef>(doc.Catalog.Entries["Extra"]);
        if (before != "not asked for") True(doc.Catalog.Get("Extra") is null, "the file gave object 7 up");
        if (before == "set to null") extra.Value = PdfNull.Instance;
        if (before == "given a value") extra.Value = new PdfString("mine"u8.ToArray());
        Equal(0, doc.Warnings.Count);
        Equal("Helvetica", FontOfPage(doc));
        Equal(PdfWarningKind.CrossReferenceRebuilt, Assert.Single(doc.Warnings).Kind);
        byte[] saved = TestOutput.Record(SavedTheSameEveryTime(doc));
        bool secret = PdfDocument.Open(saved, Strict).Catalog.Get("Extra") is PdfDictionary;
        switch (before)
        {
            case "seen" or "set to null":
                True(doc.Catalog.Get("Extra") is null, "the object is still null after the table was set aside");
                False(secret, "the saved file holds what the file had given up");
                // The same bytes as from the file whose table is sound, where nothing is read through.
                var sound = PdfDocument.Open(soundTable, Strict);
                True(sound.Catalog.Get("Extra") is null && FontOfPage(sound) == "Helvetica", "the file with the sound table");
                True(saved.AsSpan().SequenceEqual(SavedTheSameEveryTime(sound)), "the file is saved as the one with the sound table is");
                break;
            case "given a value":
                Equal("mine", Assert.IsType<PdfString>(doc.Catalog.Get("Extra")).ToText());
                False(secret, "the saved file holds what the file had given up");
                break;
            default:
                // Nobody has seen the object as null: it is what reading through the file finds, as before NUXPDF-29.
                True(doc.Catalog.Get("Extra") is PdfDictionary && secret, "an object that was not asked for before is what the file has");
                break;
        }
        Equal(1, PdfDocument.Open(saved, Strict).Pages.Count);
    }

    [Fact]
    public static void AFieldTheFileGaveUpDoesNotComeBackIntoAFormThatWasRead()
    {
        string widget = "<</Type /Annot /Subtype /Widget /FT /Tx /T ({0}) /V ({1}) /Rect [10 {2} 100 {3}] /P 3 0 R>>";
        byte[] whole = RawPdf.Build("/Root 1 0 R",
            "<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [6 0 R 7 0 R] /DA (/Helv 10 Tf 0 g) /DR <</Font <</Helv 5 0 R>>>>>>>>", Pages,
            PageWithFont + " /Annots [6 0 R 7 0 R]>>", Content, Font, string.Format(widget, "first", "one", 10, 30), string.Format(widget, "second", "two", 40, 60));
        var doc = PdfDocument.Open(WithRows(whole, givenUp: [7], wrongPlace: 5));
        Equal("first=one", string.Join(";", doc.Form!.Fields.Select(f => f.Name + "=" + f.Value)), "the fields before the table is set aside:");
        Equal("Helvetica", FontOfPage(doc));
        Equal(PdfWarningKind.CrossReferenceRebuilt, Assert.Single(doc.Warnings).Kind);
        Equal("first=one", string.Join(";", doc.Form!.Fields.Select(f => f.Name + "=" + f.Value)), "the fields after it:");
        // Not kept for qpdf: the form still names the field that was given up, as in the file it came from.
        byte[] saved = SavedTheSameEveryTime(doc);
        Equal("first", string.Join(";", PdfDocument.Open(saved, Strict).Form!.Fields.Select(f => f.Name)), "the fields of the saved file:");
        True(saved.AsSpan().SequenceEqual(SavedTheSameEveryTime(Open(WithRows(whole, givenUp: [7], wrongPlace: null)))), "the file is saved as the one with the sound table is");

        static PdfDocument Open(byte[] soundTable)
        {
            var sound = PdfDocument.Open(soundTable, Strict);
            Equal(1, sound.Form!.Fields.Count);
            Equal("Helvetica", FontOfPage(sound));
            return sound;
        }
    }

    [Fact]
    public static void WhatWasSaidOfAnObjectTheTableHadInTheWrongPlaceGoesWithTheTable()
    {
        // The table has the catalog as the fourth object of the object stream, where a list is, and the stream
        // gives that place another number. That is warned of, and the list is used as object 1. It is no
        // dictionary, so the table is set aside, and the catalog is read from where the stream has it: nothing
        // is used "as object 1 all the same" any more, and the warning that said so is taken back.
        byte[] file = ModernFile(
            new[] { (4, Content), (7, ObjectStream(false, (1, Catalog), (2, Pages), (3, Page), (6, "[1 2 3]"))) },
            new[] { (1, 7, 0), (2, 7, 1), (3, 7, 2), (6, 7, 3) }, damageTable: rows => rows[1 * 7 + 6] = 3);
        var doc = PdfDocument.Open(file);
        Equal("Catalog", doc.Catalog.GetName("Type"));
        Equal(1, doc.Pages.Count);
        var warning = Assert.Single(doc.Warnings);
        Assert.Equal("The cross-reference table of the file, which says where each object is, could not be used: The trailer it leads to does not name the document catalog (/Root). The objects were found by reading through the whole file instead.", warning.Message);
        // In strict mode the first thing that needs repair refuses the file, and that is the place in the stream.
        Assert.StartsWith("The cross-reference table has object 1 as entry 3 of object stream 7, counted from 0, and the stream gives the number 6 for that entry.",
            Assert.Throws<PdfFormatException>(() => PdfDocument.Open(file, Strict)).Message);

        // Once the file is open the object stays what it was, and so does what was said of it: here the page
        // tree is used where the table has the list.
        byte[] later = ModernFile(
            new[] { (4, Content), (7, ObjectStream(false, (1, Catalog), (2, Pages), (3, Page.Replace(">>", " /Odd 6 0 R>>")), (6, "[1 2 3]"))) },
            new[] { (1, 7, 0), (2, 7, 1), (3, 7, 2), (6, 7, 3) }, damageTable: rows => { rows[6 * 7 + 6] = 1; rows[4 * 7 + 4]++; });
        doc = PdfDocument.Open(later);
        var page = doc.Pages[0].Dictionary;
        True(page.Get("Odd") is PdfDictionary, "object 6 is what the table has it as");
        Equal(Drawn, Encoding.ASCII.GetString(Unpacked(doc)));
        Equal("ObjectRepaired, CrossReferenceRebuilt", string.Join(", ", doc.Warnings.Select(w => w.Kind)), "warnings:");
        Assert.EndsWith("It is used as object 6 all the same.", doc.Warnings[0].Message);
        True(page.Get("Odd") is PdfDictionary, "and it stays that");
    }

    [Fact]
    public static void AnObjectStreamThatNeedsItselfIsReadOnceWhenTheTableIsSetAsideForIt()
    {
        // The object stream that holds the catalog gives its own number for its length, and the table has it a
        // few bytes from where it is. So the table is set aside while the stream is being read, and the stream
        // is read again, by whoever was reading it. It must not be let go meanwhile: then it would be asked for
        // again from within itself.
        string header = "1 0 2 32 3 72 ", held = Catalog + " " + Pages + " " + Page + " ";
        string stream = $"<</Type /ObjStm /N 3 /First {header.Length} /Length 5 0 R>>\nstream\n{header}{held}\nendstream";
        byte[] file = ModernFile(new[] { (4, Content), (5, stream) }, new[] { (1, 5, 0), (2, 5, 1), (3, 5, 2) }, damageTable: rows => rows[5 * 7 + 4] += 3);
        var doc = PdfDocument.Open(file);
        Equal(1, doc.Pages.Count);
        Equal(Drawn, Encoding.ASCII.GetString(Unpacked(doc)));
        Equal("CrossReferenceRebuilt 5 | StreamLengthRepaired 5", string.Join(" | ", doc.Warnings.Select(w => w.Kind + " " + w.ObjectNumber)), "warnings:");
        Equal(1, PdfDocument.Open(TestOutput.Record(doc.ToArray()), Strict).Pages.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void TheGenerationOfAnObjectIsComparedAnewAfterTheTableIsSetAside(bool newerHasAnother)
    {
        // The catalog is asked for first. The table has it in object stream 5, at a place the stream does not
        // have, so the table is set aside; before that the stream was unpacked, and for that its list of
        // filters, object 6, was read from where the table has it: an older object 6. Reading through the
        // file finds the catalog, which stands by itself, and the newer object 6, which nothing reads until
        // the program asks. What was noted of the older one must not be held against references to the newer
        // one, and not for them either.
        //   newerHasAnother: the older is "6 0 obj", the newer "6 2 obj". References ask for generation 0, which
        //     fits the older one and not the newer: that has to be said.
        //   otherwise: the older is "6 3 obj", the newer "6 0 obj". References that ask for 0 are right.
        string length = "[]";
        string older = newerHasAnother ? "6 0 obj" : "6 3 obj", newer = newerHasAnother ? "6 2 obj" : "6 0 obj";
        string stream = $"<</N 1 /First 4 /Length 15 /Filter 6 {(newerHasAnother ? 0 : 3)} R>>\nstream\n9 0 (in stream)\nendstream";
        var sb = new StringBuilder("%PDF-1.7\n%âãÏÓ\n");
        var places = new Dictionary<int, int>();
        void Add(int number, string head, string body)
        {
            places[number] = sb.Length;
            sb.Append(head).Append('\n').Append(body).Append("\nendobj\n");
        }
        Add(6, older, length);
        Add(1, "1 0 obj", "<</Type /Catalog /Pages 2 0 R /Extra 6 0 R>>");
        Add(2, "2 0 obj", Pages);
        Add(3, "3 0 obj", "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 300] /Contents 4 0 R /Again 6 0 R>>");
        Add(4, "4 0 obj", RawPdf.Stream("/Later 6 0 R", Encoding.ASCII.GetBytes(Drawn)));
        Add(5, "5 0 obj", stream);
        int olderAt = places[6];
        Add(6, newer, length);
        places[6] = olderAt;
        var rows = new byte[8 * 7];
        rows[5] = rows[6] = 0xFF;
        foreach (var (number, place) in places)
        {
            rows[number * 7] = 1;
            BinaryPrimitives.WriteUInt32BigEndian(rows.AsSpan(number * 7 + 1), (uint)place);
        }
        // The catalog as the tenth object of a stream that holds one.
        rows[1 * 7] = 2;
        BinaryPrimitives.WriteUInt32BigEndian(rows.AsSpan(1 * 7 + 1), 5);
        rows[1 * 7 + 6] = 9;
        int table = sb.Length;
        rows[7 * 7] = 1;
        BinaryPrimitives.WriteUInt32BigEndian(rows.AsSpan(7 * 7 + 1), (uint)table);
        sb.Append("7 0 obj\n").Append(RawPdf.Stream("/Type /XRef /Size 8 /W [1 4 2] /Root 1 0 R", rows)).Append("\nendobj\nstartxref\n").Append(table).Append("\n%%EOF\n");
        byte[] file = Encoding.Latin1.GetBytes(sb.ToString());

        var doc = PdfDocument.Open(file);
        Assert.Contains("The table has it as entry 9 of object stream 5, counted from 0, and that stream holds 1 objects.", doc.Warnings[0].Message);
        // The catalog's reference is followed first, the page's after the object was read.
        Equal("CrossReferenceRebuilt", string.Join(", ", doc.Warnings.Select(w => w.Kind)), "warnings on opening:");
        True(doc.Catalog.Get("Extra") is PdfArray { Count: 0 }, "the catalog's reference leads to the list");
        True(doc.Pages[0].Dictionary.Get("Again") is PdfArray { Count: 0 }, "the page's reference leads to the list");
        string expected = "CrossReferenceRebuilt" + (newerHasAnother ? ", ObjectRepaired" : "");
        Equal(expected, string.Join(", ", doc.Warnings.Select(w => w.Kind)), "warnings once the object was read: " + string.Join(" / ", doc.Warnings.Select(w => w.Message)));
        // The content of the page is read only now, and with it a reference that is met after the object was read.
        True(Assert.IsType<PdfStream>(doc.Pages[0].Dictionary.Get("Contents")).Dictionary.Get("Later") is PdfArray { Count: 0 }, "the reference of the content leads to the list");
        // The catalog was being read when the table was set aside. The trailer names it rightly, and nothing is said of the trailer (NUXPDF-110).
        Equal(expected, string.Join(", ", doc.Warnings.Select(w => w.Kind)), "warnings: " + string.Join(" / ", doc.Warnings.Select(w => w.Message)));
        if (newerHasAnother)
            Assert.StartsWith("A reference in the file asks for object 6 with generation 0, and the file has that object with generation 2.", doc.Warnings[1].Message);
    }
}
