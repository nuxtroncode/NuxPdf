using System.Diagnostics;
using System.Text;
using NuxPdf;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// NUXPDF-140. One damaged byte in the dictionary of a page lost the whole page: an object that cannot be read is
/// null. An object that is a dictionary and stands by itself is now read a second time, without the entry that
/// cannot be read, and a warning says what was left out. Damage that moves the end of the dictionary, the
/// dictionary of a stream, what says how the file is encrypted, the trailer and the objects in object streams
/// are read as before.
/// </summary>
public static partial class DamagedFileTests
{
    private const string WholePage = "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 300] /Resources <</ProcSet [/PDF /Text]>> /Contents 4 0 R /Rotate 180>>";

    private static byte[] WithPage(string page) => RawPdf.Build("/Root 1 0 R", Catalog, Pages, page, Content);

    [Theory]
    // A value that is no value: the entry is left out.
    [InlineData("/Rotate 180", "/Rotate x80", "Rotate",
        "The entry /Rotate of the dictionary that starts at byte START in object 3 has a value that cannot be read: The word 'x80' at byte VALUE in object 3 is not a value a PDF can hold. The entry was left out, up to byte END. The other entries are read.")]
    [InlineData("/Rotate 180", "/Rotate )80", "Rotate", null)]
    // In a dictionary inside the page's: that one is read without the entry, and the page has all of its own.
    [InlineData("[/PDF /Text]", "[/PDF nText]", "", null)]
    // The 'R' of a reference: its number was read as the value, and the rest is no name of an entry.
    [InlineData("/Contents 4 0 R", "/Contents 4 0 x", "Contents",
        "The dictionary that starts at byte START in object 3 has something at byte VALUE that is neither the name of an entry nor its end. It was passed over up to byte END, and the entry before it, /Contents, was left out, because what was passed over looks like the rest of its value. The other entries are read.")]
    // The '/' of a name: the word and the value after it are left out.
    [InlineData("/Rotate 180", "xRotate 180", "Rotate",
        "The dictionary that starts at byte START in object 3 has the word 'xRotate' at byte VALUE, where the name of an entry should stand. The entry was left out, with its value, up to byte END. The other entries are read.")]
    [InlineData("/Rotate 180", "\0Rotate 180", "Rotate", null)]
    [InlineData("/Parent 2 0 R", "PParent 2 0 R", "Parent", null)]
    public static void APageWithOneEntryThatCannotBeReadIsReadWithoutThatEntry(string from, string to, string lost, string? message)
    {
        byte[] file = Edit(WithPage(WholePage), from, to);
        var doc = PdfDocument.Open(file);
        Equal("200", Widths(doc));
        var warning = Assert.Single(doc.Warnings);
        Equal(PdfWarningKind.ObjectRepaired, warning.Kind);
        Equal(3, warning.ObjectNumber);
        if (message != null)
        {
            int start = At(file, "<</Type /Page /Parent"), value = At(file, to) + (to[0] == '/' ? to.IndexOf(' ', StringComparison.Ordinal) + 1 : 0);
            if (lost == "Contents") value = At(file, "0 x");
            int end = At(file, lost == "Contents" ? "/Rotate" : ">>\nendobj\n4 0 obj");
            Equal(message.Replace("START", $"{start}", StringComparison.Ordinal).Replace("VALUE", $"{value}", StringComparison.Ordinal).Replace("END", $"{end}", StringComparison.Ordinal), warning.Message);
        }
        var page = doc.Pages[0].Dictionary;
        foreach (string key in new[] { "Type", "Parent", "MediaBox", "Resources", "Contents", "Rotate" })
            Equal(key != lost, page.ContainsKey(key), $"/{key} is there:");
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
    // Three entries: that is more than one damaged byte makes.
    [InlineData("/Type /Page /Parent 2 0 R /MediaBox", "/Type x /Parent x /MediaBox x /MediaBox")]
    public static void AnObjectWithOtherDamageIsNullAsBefore(string from, string to)
    {
        var doc = PdfDocument.Open(Edit(WithPage(WholePage), from, to));
        Equal(0, doc.Pages.Count);
        True(doc.Warnings.Any(w => w.Kind == PdfWarningKind.ObjectUnreadable && w.ObjectNumber == 3), "the page could not be read, and that is said");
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
        // Two are left out, and at the third the object is given up: nothing is done for each of the others.
        string many = "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 300] " + string.Concat(Enumerable.Range(0, 400_000).Select(i => $"/K{i} ) ")) + ">>";
        byte[] file = WithPage(many);
        var clock = Stopwatch.StartNew();
        var doc = PdfDocument.Open(file);
        Equal(0, doc.Pages.Count);
        InTime(clock.Elapsed < TimeSpan.FromSeconds(5), $"it took {clock.Elapsed.TotalSeconds:0.0} seconds");
        Assert.DoesNotContain(doc.Warnings, w => w.Kind == PdfWarningKind.ObjectRepaired);
    }
}
