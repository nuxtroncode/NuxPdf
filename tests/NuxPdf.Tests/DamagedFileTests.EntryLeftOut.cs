using System.Diagnostics;
using System.Text;
using NuxPdf;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// NUXPDF-140. One damaged byte in the dictionary of a page lost the whole page: an object that cannot be read is
/// null. An object that is a dictionary and stands by itself is now read a second time, without the entry that
/// cannot be read, and a warning shows what was left out, whole. Where it cannot be told which entries are lost,
/// nothing is left out and the object is null as before: after a second fault, where a value stands in the place
/// of a name after an entry whose value is a name, where the dictionary or a string ends in the place of a value,
/// and where what would be passed over is too long to show. Damage that moves the end of the dictionary, the
/// dictionary of a stream, what says how the file is encrypted, the trailer and the objects in object streams
/// are read as before. A catalog is not read without what leads to its pages, nor a group of pages without its list.
/// </summary>
public static partial class DamagedFileTests
{
    private const string WholePage = "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 300] /Resources <</ProcSet [/PDF /Text]>> /Contents 4 0 R /Rotate 180>>";

    private static byte[] WithPage(string page) => RawPdf.Build("/Root 1 0 R", Catalog, Pages, page, Content);

    [Theory]
    // A value that is no value: the entry is left out.
    [InlineData("/Rotate 180", "/Rotate x80", "Rotate",
        "The entry /Rotate of the dictionary that starts at byte START in object 3 has a value that cannot be read: The word 'x80' at byte VALUE in object 3 is not a value a PDF can hold. The entry was left out: '/Rotate x80', up to byte END. The other entries are read.")]
    [InlineData("/Rotate 180", "/Rotate >80", "Rotate", null)]
    // In a dictionary inside the page's: that one is read without the entry, and the page has all of its own.
    [InlineData("[/PDF /Text]", "[/PDF nText]", "", null)]
    // The 'R' of a reference: its number was read as the value, and the rest is no name of an entry.
    [InlineData("/Contents 4 0 R", "/Contents 4 0 x", "Contents",
        "The dictionary that starts at byte START in object 3 has '0 x' at byte VALUE, where the name of an entry or the end of the dictionary should stand. It was passed over, up to byte END, and the entry before it, /Contents, was left out, because what was passed over can be the rest of its value. The other entries are read.")]
    // A byte that joins the first number of a reference to the name of its entry: the 'R' is not the name of the
    // next entry with the name after it as its value. The entry that was read with the other number is left out.
    [InlineData("/Parent 2 0 R", "/Parentx2 0 R", "Parent",
        "The dictionary that starts at byte START in object 3 has the word 'R' at byte VALUE, where the name of an entry should stand: the end of a reference whose beginning was not read as one. The entry before it, /Parentx2, was left out. The other entries are read.")]
    // What closes a string or an array after a value that is a name: the value was one that lost its beginning.
    // The page is one by the list it is in, and has its /Type again when it is shown.
    [InlineData("/Type /Page /Parent", "/Type /Page)/Parent", "", null)]
    // A digit of a reference that became a '/': the number before it and the name are both of that entry.
    [InlineData("/Contents 4 0 R", "/Contents 4 / R", "Contents", null)]
    // The '/' of a name: the word and the value after it are left out.
    [InlineData("/Rotate 180", "xRotate 180", "Rotate",
        "The dictionary that starts at byte START in object 3 has the word 'xRotate' at byte VALUE, where the name of an entry should stand. The entry was left out, with its value: 'xRotate 180', up to byte END. The other entries are read.")]
    [InlineData("/Rotate 180", "\0Rotate 180", "Rotate", null)]
    [InlineData("/Parent 2 0 R", "PParent 2 0 R", "Parent", null)]
    public static void APageWithOneEntryThatCannotBeReadIsReadWithoutThatEntry(string from, string to, string lost, string? message)
    {
        byte[] file = Edit(WithPage(WholePage), from, to);
        var doc = PdfDocument.Open(file);
        Equal("200", Widths(doc));
        var warning = Assert.Single(doc.Warnings);
        // NUXPDF-210. How the page is turned and what is on it are entries whose loss changes what it shows.
        bool matters = lost is "Rotate" or "Contents";
        Equal(matters ? PdfWarningKind.EntryLost : PdfWarningKind.ObjectRepaired, warning.Kind);
        Equal(3, warning.ObjectNumber);
        if (message != null)
        {
            int start = At(file, "<</Type /Page /Parent"), value = At(file, to) + (to[0] == '/' ? to.IndexOf(' ', StringComparison.Ordinal) + 1 : 0);
            if (lost == "Contents") value = At(file, "0 x");
            if (lost == "Parent") value = At(file, "R /MediaBox");
            int end = At(file, lost == "Contents" ? "/Rotate" : ">>\nendobj\n4 0 obj");
            Equal(message.Replace("START", $"{start}", StringComparison.Ordinal).Replace("VALUE", $"{value}", StringComparison.Ordinal).Replace("END", $"{end}", StringComparison.Ordinal)
                + (matters ? $" The object is page 1 of the document as the file was opened, which without this entry {(lost == "Rotate" ? "can be shown turned another way" : "is empty")}." : ""), warning.Message);
        }
        var page = doc.Pages[0].Dictionary;
        foreach (string key in new[] { "Type", "Parent", "MediaBox", "Resources", "Contents", "Rotate" })
            Equal(key != lost, page.ContainsKey(key), $"/{key} is there:");
        Equal(lost == "" ? 6 : 5, page.Entries.Count, "no entry that the file does not have:");
        // The entry that is lost is named in the warning.
        Assert.Contains(lost, warning.Message, StringComparison.Ordinal);
        if (to.Contains(")/", StringComparison.Ordinal)) Assert.Contains("has ')' at byte", warning.Message, StringComparison.Ordinal);
        if (to.Contains(")/", StringComparison.Ordinal)) Assert.Contains("and the entry before it, /Type, was left out", warning.Message, StringComparison.Ordinal);
        // Strict mode refuses, and what is saved needs no repair.
        Assert.Throws<PdfFormatException>(() => PdfDocument.Open(file, Strict).Pages.Count);
        Equal("200", Widths(Sound(doc.ToArray())));
    }

    [Theory]
    // A bracket more or less, a string or a comment that takes the rest: where the dictionary ends is no longer known.
    [InlineData("[0 0 200 300]", "[0 0 200 300 ")]
    [InlineData("/Rotate 180", "/Rotate (80")]
    [InlineData("/Rotate 180", "/Rotate %80")]
    [InlineData("/Rotate 180>>", "/Rotate 180>x")]
    [InlineData("[0 0 200 300]", "<0 0 200 300]")]
    // Two entries: that is more than one damaged byte makes.
    [InlineData("/Type /Page /Parent 2 0 R /MediaBox", "/Type x /Parent x /MediaBox")]
    // A '/' too many: every name after it is read as the value of the one before it, with no fault, until a value
    // stands where a name should. Which entries are lost cannot be told.
    [InlineData("/Type /Page /Parent", "//Type /Page /Parent")]
    [InlineData("/Contents 4 0 R", "/Contents/4 0 R")]
    // An 'R' after a number whose entry has no name: the reference had two numbers, and the entry before has the other.
    [InlineData("/Contents 4 0 R", "/Contents 1/ 0 R")]
    // What opens a string of hexadecimal digits and is none: where it ends is not known, and it would take entries with it.
    [InlineData("/MediaBox [0 0 200 300]", "<MediaBox [0 0 200 300]")]
    // What closes a string or an array, or the end of the dictionary, where a value should stand.
    [InlineData("/Rotate 180", "/Rotate )80")]
    [InlineData("[0 0 200 300]", "/0 0 200 300]")]
    [InlineData("/Rotate 180>>", "/Rotate    >>")]
    // More than a warning can show.
    [InlineData("/Rotate 180", "/Rotate x80 111111111 222222222 333333333 444444444 555555555 666666666 777777777 888888888")]
    public static void AnObjectWithOtherDamageIsNullAsBefore(string from, string to)
    {
        var doc = PdfDocument.Open(Edit(WithPage(WholePage), from, to));
        Equal(0, doc.Pages.Count);
        True(doc.Warnings.Any(w => w.Kind == PdfWarningKind.ObjectUnreadable && w.ObjectNumber == 3), "the page could not be read, and that is said");
        Assert.DoesNotContain(doc.Warnings, w => w.Message.Contains("The other entries are read.", StringComparison.Ordinal));
    }

    [Theory]
    // The catalog without what leads to its pages, and the pages without their list: the document would open empty.
    [InlineData(true, "/Pages 2 0 R", "/Pages 2 0 x")]
    [InlineData(true, "/Pages 2 0 R", "/Pagesx2 0 R")]
    [InlineData(true, "/Pages 2 0 R", "xPages 2 0 R")]
    [InlineData(false, "/Kids [3 0 R]", "/Kids x3 0 R]")]
    [InlineData(false, "/Kids [3 0 R]", "xKids [3 0 R]")]
    public static void ACatalogOrAGroupOfPagesIsNotReadWithoutWhatLeadsToThePages(bool catalog, string from, string to)
    {
        byte[] file = RawPdf.Build("/Root 1 0 R", catalog ? Catalog.Replace(from, to, StringComparison.Ordinal) : Catalog, catalog ? Pages : Pages.Replace(from, to, StringComparison.Ordinal), Page, Content);
        PdfDocument doc;
        try { doc = PdfDocument.Open(file); }
        catch (PdfFormatException) { return; }
        // The objects are looked for, as they were before: no entry is left out to open the file without its pages.
        Assert.DoesNotContain(doc.Warnings, w => w.Message.Contains("The other entries are read.", StringComparison.Ordinal));
        Assert.Contains(doc.Warnings, w => w.Kind is PdfWarningKind.CrossReferenceRebuilt or PdfWarningKind.ObjectUnreadable);
    }

    [Theory]
    // Another entry of the two is left out as that of any dictionary is, and the pages are there.
    [InlineData(true, "/Type /Catalog", "/Type xCatalog")]
    [InlineData(false, "/Count 1", "/Count x")]
    public static void ACatalogOrAGroupOfPagesIsReadWithoutAnotherEntry(bool catalog, string from, string to)
    {
        byte[] file = RawPdf.Build("/Root 1 0 R", catalog ? Catalog.Replace(from, to, StringComparison.Ordinal) : Catalog, catalog ? Pages : Pages.Replace(from, to, StringComparison.Ordinal), Page, Content);
        var doc = PdfDocument.Open(file);
        Equal(1, doc.Pages.Count);
        Assert.Contains(doc.Warnings, w => w.Kind == PdfWarningKind.ObjectRepaired && w.ObjectNumber == (catalog ? 1 : 2));
    }

    [Fact]
    public static void ADictionaryIsNotEndedByWhatStandsInTheObjectAfterIt()
    {
        // The page lost its end, and the object after it is nothing but the end of a dictionary. What is passed
        // over stops at the word that ends the object.
        byte[] file = RawPdf.Build("/Root 1 0 R", Catalog, Pages, "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 300] /Rotate x80", ">>");
        var doc = PdfDocument.Open(file);
        Equal(0, doc.Pages.Count);
        Assert.DoesNotContain(doc.Warnings, w => w.Message.Contains("The other entries are read.", StringComparison.Ordinal));
    }

    [Fact]
    public static void TheDictionaryOfAStreamIsNotReadWithoutAnEntry()
    {
        // It may be the entry that says how the data is packed, and the data would be shown as it stands.
        string packed = RawPdf.Stream("/Filter /FlateDecode", Deflated(Drawn));
        byte[] file = RawPdf.Build("/Root 1 0 R", Catalog, Pages, Page, packed.Replace("/Filter /FlateDecode", "/Filter xFlateDecode", StringComparison.Ordinal));
        var doc = PdfDocument.Open(file);
        doc.ToArray();
        Assert.Equal([PdfWarningKind.CrossReferenceRebuilt, PdfWarningKind.ObjectUnreadable], doc.Warnings.Select(w => w.Kind).Take(2));
        Assert.DoesNotContain(doc.Warnings, w => w.Kind == PdfWarningKind.ObjectRepaired);
    }

    [Theory]
    [InlineData("/Rotate x80")]
    [InlineData("/Rotate 180")]
    public static void TheWordStreamRightAfterTheEndOfAnObjectMakesItNoStream(string rotate)
    {
        // The object has ended, so it is a dictionary, with an entry left out as without one: reading it without
        // the entry took the word for the start of its data, and what came of that was no dictionary.
        byte[] file = WithPage(WholePage.Replace("/Rotate 180", rotate, StringComparison.Ordinal) + "\nendobjstream\nabc\nendstream");
        var doc = PdfDocument.Open(file);
        Equal("200", Widths(doc));
        Equal(rotate == "/Rotate 180" ? "" : "EntryLost", string.Join(",", doc.Warnings.Select(w => w.Kind)));
        Equal(rotate == "/Rotate 180", doc.Pages[0].Dictionary.ContainsKey("Rotate"));
        Equal("200", Widths(Sound(doc.ToArray())));
    }

    [Fact]
    public static void WhatSaysHowAFileIsEncryptedIsNotReadWithoutAnEntry()
    {
        // Without the entry that names the filter of its streams, they would be handed out as they stand: noise.
        var protection = new RawPdf.Rc4Protection("", "owner", encryptMetadata: true);
        string encryption = protection.TrailerEntries[(protection.TrailerEntries.IndexOf("/Encrypt ", StringComparison.Ordinal) + 9)..];
        string id = protection.TrailerEntries[..protection.TrailerEntries.IndexOf("/Encrypt ", StringComparison.Ordinal)];
        byte[] Made(string dictionary) => RawPdf.Build($"/Root 1 0 R {id}/Encrypt 6 0 R", Catalog, Pages, Page,
            RawPdf.Stream("", protection.Encrypt(4, Encoding.ASCII.GetBytes(Drawn))), "<</Note (x)>>", dictionary);
        Equal(Drawn + "\n", ContentOf(PdfDocument.Open(Made(encryption)).Pages[0]));
        var refused = Assert.ThrowsAny<PdfException>(() => PdfDocument.Open(Made(encryption.Replace("/StmF /StdCF", "/StmF xStdCF", StringComparison.Ordinal))));
        True(refused is PdfFormatException or PdfPasswordException, refused.GetType().Name + ": " + refused.Message);
    }

    [Fact]
    public static void ADictionaryWithVeryManyEntriesThatCannotBeReadCostsNoMoreThanReadingItTwice()
    {
        // One is left out, and at the second the object is given up: nothing is done for each of the others.
        string many = "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 300] " + string.Concat(Enumerable.Range(0, 400_000).Select(i => $"/K{i} ) ")) + ">>";
        byte[] file = WithPage(many);
        var clock = Stopwatch.StartNew();
        var doc = PdfDocument.Open(file);
        Equal(0, doc.Pages.Count);
        InTime(clock.Elapsed < TimeSpan.FromSeconds(5), $"it took {clock.Elapsed.TotalSeconds:0.0} seconds");
        Assert.DoesNotContain(doc.Warnings, w => w.Kind == PdfWarningKind.ObjectRepaired);
    }
}
