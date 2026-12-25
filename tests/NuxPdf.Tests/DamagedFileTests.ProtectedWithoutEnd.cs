using System.Text;
using NuxPdf;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// NUXPDF-109. A protected file that lost its trailer no longer says that it is protected, and its objects are found
/// all the same. Its strings and streams show what it is: all of them are noise, where those of a plain file that
/// lost its end are what they were. Such a file is refused; a plain one opens as before; and where the two cannot be
/// told apart for certain, a warning says that the file may be protected.
/// </summary>
public static partial class DamagedFileTests
{
    private const string TrailerLostOfAProtectedFile = "The file has lost its trailer, which says whether a file is protected with a password, and what is left of it shows that it is: ";
    private const string CannotBeOpened = ". That is what encryption leaves of them. What is needed to decrypt the file was in the trailer, so the file cannot be opened, with its password or without.";
    private const string MayHaveAPassword = "The file may be protected with a password. It has lost its trailer, which would say so, and ";
    private const string IfItIs = ", as encryption leaves them. If the file is protected, its text and the data of its streams are noise, and it cannot be read without its trailer.";
    private const string NoiseStrings = "the dates and document information of the one object that has them are noise, not text";
    private const string NoiseStream = "the one stream whose first bytes can be judged does not begin as its data must";
    private const string BothStrings = "the dates and document information of both objects that have them are noise, not text";
    private const string BothStreams = "none of the 2 streams whose first bytes can be judged begins as its data must";

    /// <summary>The file up to its last cross-reference table, which is one that is written as text.</summary>
    private static byte[] BeforeItsLastTable(byte[] whole)
    {
        int table = Text(whole).LastIndexOf("\nxref\n", StringComparison.Ordinal);
        True(table > 0, "the file has a table that is written as text");
        return whole[..(table + 1)];
    }

    private static string RefusalOf(byte[] file, string password = "") => Assert.Throws<PdfFormatException>(() => PdfDocument.Open(file, password)).Message;

    /// <summary>
    /// The message that a protected file which is encrypted anew on each run is refused with. Chance decides in
    /// one run of many thousand: an encrypted string can begin with the mark of Unicode text, and encrypted data
    /// can be packed data to its end. Such a file opens with a warning, or is refused with another count of what
    /// was judged. Where the first file is not refused with the message that is expected, a second one is made,
    /// and that one has to be: nothing but that message passes.
    /// </summary>
    private static void IsRefusedWith(string expected, Func<byte[]> make, string password = "")
    {
        string first;
        try { PdfDocument.Open(make(), password); first = "opened"; }
        catch (PdfFormatException e) { first = e.Message; }
        if (first != expected) Assert.Equal(expected, RefusalOf(make(), password));
    }

    /// <summary>What the warnings of a file that lost its table and its trailer are, and nothing else.</summary>
    private static readonly PdfWarningKind[] RebuiltAndNoMore = [PdfWarningKind.CrossReferenceRebuilt, PdfWarningKind.TrailerRepaired];

    private static string PageText(string text) => RawPdf.Stream("", Encoding.Latin1.GetBytes($"BT /F1 12 Tf 20 20 Td ({text}) Tj ET"));

    /// <summary>Bytes that are the same on every run and look like what encryption makes.</summary>
    private static byte[] Noise(int length, int seed = 1)
    {
        var noise = new byte[length];
        new Random(seed).NextBytes(noise);
        // Not the two bytes that packed data begins with, by any chance.
        noise[0] = 0xC7;
        return noise;
    }

    // ---- protected files -----------------------------------------------------------------------------------

    [Theory]
    [MemberData(nameof(ProtectionKeptTests.KindNames), MemberType = typeof(ProtectionKeptTests))]
    public static void AFileOfEachKindOfProtectionThatLostItsEndIsRefused(string kind)
    {
        // Written from the standard, with the encryption dictionary in the trailer, and saved by this library.
        byte[] Saved()
        {
            var opened = PdfDocument.Open(ProtectionKeptTests.ProtectedFile(kind), "owner");
            opened.CompressObjects = false;
            return opened.ToArray();
        }
        Throws<PdfPasswordException>(() => PdfDocument.Open(Saved(), "wrong"));
        foreach (Func<byte[]> whole in new Func<byte[]>[] { () => ProtectionKeptTests.ProtectedFile(kind), Saved })
        {
            byte[] cut = BeforeItsLastTable(whole());
            False(Text(cut).Contains("/Encrypt"), "nothing says that it is protected");
            foreach (string password in new[] { "", "user", "owner" })
                IsRefusedWith(TrailerLostOfAProtectedFile + NoiseStrings + ", and " + NoiseStream + CannotBeOpened, () => BeforeItsLastTable(whole()), password);
            Assert.Throws<PdfFormatException>(() => PdfDocument.Open(cut, new PdfOpenOptions { Password = "owner", Strict = true }));
        }
    }

    [Theory]
    [InlineData("AES-128")]
    [InlineData("RC4 128, version 4")]
    [InlineData("AES-256, revision 5")]
    [InlineData("AES-256, revision 6")]
    public static void AProtectedFileThatLeavesItsMetadataReadableIsKnownByItsStrings(string kind)
    {
        // The metadata begins as XML does, and that says nothing: such a file encrypts everything else. The strings
        // of one object are all there is to judge. One object alone is never certain: the file opens, and the
        // warning says what it may be.
        byte[] cut = BeforeItsLastTable(ProtectionKeptTests.ProtectedFile(kind, encryptMetadata: false));
        Assert.Contains("<x:xmpmeta", Text(cut));
        Assert.Equal(MayHaveAPassword + NoiseStrings + IfItIs, PdfDocument.Open(cut, "owner").Warnings[^1].Message);
        // With a second object that has such strings, a bookmark for one, it is certain.
        byte[] two = cut.Then($"90 0 obj\n<</Title {RawPdf.Hex(Noise(24, 3))}>>\nendobj\n");
        Assert.Equal(TrailerLostOfAProtectedFile + BothStrings + CannotBeOpened, RefusalOf(two, "owner"));
    }

    // A file that NuxPdf saved with a password and that lost its table: the encrypted metadata happens to begin with '<'.
    private const string ProtectedWithMetadataThatBeginsLikeXml =
        "JVBERi0xLjcKJeLjz9MKMSAwIG9iago8PC9UeXBlIC9DYXRhbG9nIC9QYWdlcyAzIDAgUiAvTWV0YWRhdGEgNCAwIFI+PgplbmRvYmoKMiAwIG9iago8PC9U" +
        "aXRsZSA8QjY1QUE4QzE4Q0EyMjE2NUI4MEU4MUU2RUVGNEIwMzAyRDkxNzg0ODE4MDFBM0E5RjQzMTNBNEY5NzhCNkU2NTRFRkExRkQ0REMyOEFDQUVGRkY4" +
        "MzNDNkY0QTQyREVCPiAvQXV0aG9yIDxDMjgzNTM4QkEzMURDRjZFQTQyRkRFMzA0NDFFQUE1MTQxN0E0QzlEMEIyRjMxMTYyNEEzNzIyNTMwQzU4MjVEPiAv" +
        "TW9kRGF0ZSA8Rjk1NkNCQjQ5MURERTcyMTRFODk5NEE0QzQ5ODFFQzAwQUFFMDQzRTFCNTU2N0YxQTY3OUI0NkY0MzA3RUZGMTQzODY0MzZFMkI4QkYzNzY0" +
        "QUE5QkYxMEU0OURBODg5Pj4+CmVuZG9iagozIDAgb2JqCjw8L1R5cGUgL1BhZ2VzIC9Db3VudCAxIC9LaWRzIFs1IDAgUl0+PgplbmRvYmoKNCAwIG9iago8" +
        "PC9UeXBlIC9NZXRhZGF0YSAvU3VidHlwZSAvWE1MIC9MZW5ndGggMTc2Pj4Kc3RyZWFtCjx0csGM6WLAN/t3VOM/7q3ENmSrgfQedIDB/Mkp0vT8r3NlqTdj" +
        "x3R2fYYdczAB8wkkNl03jyU/MAUorOTefOLHCpDpxAd7InCmSrAWUqnCBP61pXe8zCAt4jwlH1XIpGFYCLUeGU+RaA7ZH9bz/VaDdmYyWFmmkuTIep1QKTuR" +
        "GAlV14fmez69AHv+PmMZm8L5ghjJx5uPdWsriK74Q0f9I1G5yGDWxi5cQrWafyItCmVuZHN0cmVhbQplbmRvYmoKNSAwIG9iago8PC9UeXBlIC9QYWdlIC9Q" +
        "YXJlbnQgMyAwIFIgL01lZGlhQm94IFswIDAgMzAwIDIwMF0gL0NvbnRlbnRzIDYgMCBSIC9SZXNvdXJjZXMgPDwvRm9udCA8PC9GMSA3IDAgUj4+Pj4+Pgpl" +
        "bmRvYmoKNiAwIG9iago8PC9MZW5ndGggODA+PgpzdHJlYW0KoJSRpwdbHTewQtFfmkO4xdqT5JcVFKoc2jDpCotHriO4J/F89b0vPfFC9e0m8PXCy+Fi3B93" +
        "CVTJZ4ARfmaeHBr8nCqex2GXT4lrVd2xrvMKZW5kc3RyZWFtCmVuZG9iago3IDAgb2JqCjw8L1R5cGUgL0ZvbnQgL1N1YnR5cGUgL1R5cGUxIC9CYXNlRm9u" +
        "dCAvSGVsdmV0aWNhPj4KZW5kb2JqCg==";

    // A plain file cut off inside the protected PDF it attaches: the encrypted content of the page happens to begin with the two bytes of packed data.
    private const string ProtectedWithContentThatBeginsLikePackedData =
        "JVBERi0xLjcKJeLjz9MKMSAwIG9iago8PC9UeXBlIC9DYXRhbG9nIC9QYWdlcyA0IDAgUj4+CmVuZG9iago5MDAgMCBvYmoKPDwvVHlwZSAvRW1iZWRkZWRG" +
        "aWxlIC9MZW5ndGggMjQ0ND4+CnN0cmVhbQolUERGLTEuNwol4uPP0woxIDAgb2JqCjw8L1R5cGUgL0NhdGFsb2cgL1BhZ2VzIDMgMCBSIC9NZXRhZGF0YSA0" +
        "IDAgUiAvRXh0ZW5zaW9ucyA8PC9BREJFIDw8L0Jhc2VWZXJzaW9uIC8xLjcgL0V4dGVuc2lvbkxldmVsIDg+Pj4+Pj4KZW5kb2JqCjIgMCBvYmoKPDwvUHJv" +
        "ZHVjZXIgPDM1QzIwMEM1M0Q0NDBFRUIzRkJCNDRGMzA1Rjg3MzU4NUZGMjNERkQwMTQ3RjI1RkQ4NDRDREFBQkU0RUJCQUM+IC9DcmVhdGlvbkRhdGUgPDhB" +
        "NjY4QzdCRTc2REUyQ0E3NjJGQUU0QzMwOTlEQjM3RDMzREMyMjIxNDE0NUYxRUE2NkY2ODExM0M3NjU1NzM3QUQ1OUM0RUNGQTdGRTFGQzE5MjY5NkMxNjNG" +
        "QUU4Mz4gL01vZERhdGUgPEI0QTk4RUNFMUUxNEI5RENGOEFFRjA3QjBCMkZDQTIwRTg3M0UyQzMyMjdCQzFBRkQzOUM2OTU5QzYwNDg2RjUxRDYyMzZDQzNF" +
        "RjJDRjM2QzA1QkYzNjU3NUVERTkyRj4+PgplbmRvYmoKMyAwIG9iago8PC9UeXBlIC9QYWdlcyAvQ291bnQgMSAvS2lkcyBbNSAwIFJdPj4KZW5kb2JqCjQg" +
        "MCBvYmoKPDwvVHlwZSAvTWV0YWRhdGEgL1N1YnR5cGUgL1hNTCAvTGVuZ3RoIDYyND4+CnN0cmVhbQrtJOUwtY2gh83LhgiTbGui+wb7PL4N/4V4okiFR5Tr" +
        "8UwRUsDmvCcWHEYap0vcRp0m3t+ChAW22ey0hkjsniJci6Xs2NV9Cd5NAcLf7J3y22Puh9wEsCP4WVjjzqExmA+TqbclN75PmWRaEBt/XuUV1PtqJjbwZJAL" +
        "qP4pfZspLIKNnMpEVNeQNQTOdJe8CqmiWQlMfCWmNxCW1sg4Dlu1diQRQ5IG6G5O59iuliY3CcQz5k4okzr0NfNLieCjITtDKMCksg2qWWURipJdsjHS+HTs" +
        "t1vS+qQ0su7oOlLtWZqn+2hIAcLj9oSPD7bSdhJP6vv2ndHp0ifsQ0/WW5hD0CraSEACu9D8JqwRFFyoCKNab6o+DY/n0mtPhxOFjf03ZP28Q3wm4ro6nn6U" +
        "tOaAL/h4IJqqvJ88bW7idMNuq8ArvWAw6XIheG1KeJtiQj9Xdm0nl/didDo7QrXBRqUBaxKGRkV7zQBdK7hOg14u2M0yrgyUQsFu5U3ys6ZX6OoPKsLCr1rA" +
        "BPsSO4Vv8xK8jCSQiIP+n9LMgb7YUm3gbv2BXyBceEZBlqEP+9DYx+cvmZbZj21tLD4hcjNb09rVuknKqH4nNsbLJvgxhZ3iv+8Ab5THu5si7mH/vyVsa2bW" +
        "74QBH2Tt/L4PldRZdF0uqqEMn7/4DLcoz1Umok86rQP5Scd1DCDOIogFXymx+jjzhJK/8bskORGLS9LktY3XazOXINlbUA8Atyc/1x+zvNGKBMonWdk0Q4xZ" +
        "sYZLSf6g99umEJcRZ9d6YhcouxnB6JyX2/H6GfWjG1VkvoK67yZ2VKw/GN9LYkINgRmm+UsKZW5kc3RyZWFtCmVuZG9iago1IDAgb2JqCjw8L1R5cGUgL1Bh" +
        "Z2UgL01lZGlhQm94IFswIDAgNjEyIDc5Ml0gL1Jlc291cmNlcyA8PC9Gb250IDw8L1ViRjEgNiAwIFI+Pj4+IC9Db250ZW50cyBbNyAwIFJdIC9QYXJlbnQg" +
        "MyAwIFI+PgplbmRvYmoKNiAwIG9iago8PC9UeXBlIC9Gb250IC9TdWJ0eXBlIC9UeXBlMSAvQmFzZUZvbnQgL0hlbHZldGljYSAvRW5jb2RpbmcgL1dpbkFu" +
        "c2lFbmNvZGluZz4+CmVuZG9iago3IDAgb2JqCjw8L0ZpbHRlciAvRmxhdGVEZWNvZGUgL0xlbmd0aCA5Nj4+CnN0cmVhbQpo3lPvXi/V1pnpqPppgOZ7neUD" +
        "l0KzzgGRLKxi0TQD3lGigCFUVquMqIJ5yDFB8a17qWKwVotUxkUPk+04ktYqsMJkT0slnJLr6p5YhBINU0TGu3Detf7gTWvgpeuuFMEKZW5kc3RyZWFtCmVu" +
        "ZG9iago=";

    // The same, where an encrypted string of the document information happens to begin with the mark of UTF-16.
    private const string ProtectedWithAStringThatBeginsWithAUnicodeMark =
        "JVBERi0xLjcKJeLjz9MKMSAwIG9iago8PC9UeXBlIC9DYXRhbG9nIC9QYWdlcyA0IDAgUj4+CmVuZG9iago5MDAgMCBvYmoKPDwvVHlwZSAvRW1iZWRkZWRG" +
        "aWxlIC9MZW5ndGggMjQ0ND4+CnN0cmVhbQolUERGLTEuNwol4uPP0woxIDAgb2JqCjw8L1R5cGUgL0NhdGFsb2cgL1BhZ2VzIDMgMCBSIC9NZXRhZGF0YSA0" +
        "IDAgUiAvRXh0ZW5zaW9ucyA8PC9BREJFIDw8L0Jhc2VWZXJzaW9uIC8xLjcgL0V4dGVuc2lvbkxldmVsIDg+Pj4+Pj4KZW5kb2JqCjIgMCBvYmoKPDwvUHJv" +
        "ZHVjZXIgPEZGRkVFQzMyMTE3MUJEQ0VBRTE1OUMxNERFM0I3MDMxNDM0MUVGN0RBQTg2M0NFQzFFOUNGM0M4NzBDRjJGQkI+IC9DcmVhdGlvbkRhdGUgPDJE" +
        "RjY5RDk2QjA0QzRENDQ5NDFDQjdDRjkxNjA4ODRBMTQ4RkIxODg1NkU4QkU3NEQxQTVDNUVGNzdDOTAzMkIzNTNGQUVBQzZGMjc1Qjk5MjJFQkI1RTk2MDkx" +
        "RUJCQT4gL01vZERhdGUgPDM4Mjg2Qjc1M0NCQzU0NDNCQTBGRUM4ODgwRDQ1RDBGRkE3N0Y3NDg5ODMzQzFDNzc0RUJFRDg4QjkwNUQxRkQxMTZCNjRFQ0U2" +
        "Qjc2RkRBRTUyNDVDQzYzRENGRkFDRj4+PgplbmRvYmoKMyAwIG9iago8PC9UeXBlIC9QYWdlcyAvQ291bnQgMSAvS2lkcyBbNSAwIFJdPj4KZW5kb2JqCjQg" +
        "MCBvYmoKPDwvVHlwZSAvTWV0YWRhdGEgL1N1YnR5cGUgL1hNTCAvTGVuZ3RoIDYyND4+CnN0cmVhbQqLE3+bSXCC8pSmJBYttKgsyYy0RIdNzUJ0zhnM0lVz" +
        "TFT4xvVXfNlORRqgmRRv2RhP2EKXZsNl/EliRt2Xf/MrvqjQI2kGBu9lfgEKOmvg2teOdv1iuOUuu2gpYiZncLcoCvj2zPvXNHLzlXieB1BzEMmAJxRnxQKY" +
        "D/7mpumCqfONssi7UT/m5qb1jr+Fm72/KwoCpePBiZbvJrRqcAXLXHZeCM+A8Wnz5+EnE9sPBtAQUrYsApLrkNk822ZJlmpM8voacvSyL17t9y+pYpDoMoz1" +
        "aQc+VSf3w9v6SVUONeYO1el9yLrAIvebHO4oatAiAfkWY/yI9ODCOgNN5cQsc3Ve8tsr0UWwEH9JU66i3xrqK4heRWOn3KnSzgH+okKU9cEfgx29ayaw4On4" +
        "d+KVwxcbjofUYXDWHWwarzmdOkpndKkWZN03UtvLjiyH7JGZfBbqRpCaICuXxjmECgyxfDNHc8NIfe3TBj2+FSxC3bkA/VWMN/6E1iQyt1HcmexPrOV92278" +
        "sKnjIeVOvHCuieK6s4wHGwV02zyO+SL8CTwH6FeBZvvm/ZbxXNZsAqfu2OnRY7HV2pfIQUkrzqAgSpTDZgF3SJTirourKt6/Uo6Wu5KsIINOqbuvHg8B0OsB" +
        "mbPFrydBZBReLzYJq87+Hy+5b/qay4HntjPEuVEHLgVX6vrRAcZ0/x/hNQV9Kg84I5RxFvADBS5wxT+U2ci1qmJT/Oa/py2r8XfrSudslbEI/hITpYuncLBa" +
        "GZ0MbxSpLVIdDTeQTxKTohybF5bWVeKwMNNBoaJgvqDXSJBbiA4klYGzjWozYxRxMZqGC60KZW5kc3RyZWFtCmVuZG9iago1IDAgb2JqCjw8L1R5cGUgL1Bh" +
        "Z2UgL01lZGlhQm94IFswIDAgNjEyIDc5Ml0gL1Jlc291cmNlcyA8PC9Gb250IDw8L1ViRjEgNiAwIFI+Pj4+IC9Db250ZW50cyBbNyAwIFJdIC9QYXJlbnQg" +
        "MyAwIFI+PgplbmRvYmoKNiAwIG9iago8PC9UeXBlIC9Gb250IC9TdWJ0eXBlIC9UeXBlMSAvQmFzZUZvbnQgL0hlbHZldGljYSAvRW5jb2RpbmcgL1dpbkFu" +
        "c2lFbmNvZGluZz4+CmVuZG9iago3IDAgb2JqCjw8L0ZpbHRlciAvRmxhdGVEZWNvZGUgL0xlbmd0aCA5Nj4+CnN0cmVhbQqcp4uXwIMBAXCyGf1K+dj1wYPM" +
        "sIXkCJQcY2VDIjjmNehg2nErXWoHIuPcLAeLHsBVN93k+gOdYI9qgkPkzYZWBKwEb+OjsmRcbQMDXDU7UfikJxba+XXfFJJmv99kINMKZW5kc3RyZWFtCmVu" +
        "ZG9iago=";

    [Fact]
    public static void EncryptedDataThatBeginsAsPackedDataDoesIsNoiseAllTheSame()
    {
        // One stream of noise in two thousand begins with the two bytes that say how data is packed. It was taken
        // for sound, beside the metadata that is noise: as many sound as noise says nothing, and the file opened
        // with a warning for its document information. What follows the two bytes does not unpack.
        Assert.Equal(TrailerLostOfAProtectedFile + NoiseStrings + ", and " + BothStreams + CannotBeOpened, RefusalOf(Convert.FromBase64String(ProtectedWithContentThatBeginsLikePackedData)));
        // The rule by itself: two objects with noise for strings, and a stream that begins right and goes on as noise.
        string strings = $"<</Title {RawPdf.Hex(Noise(32, 7))}>>";
        (int, string)[] objects = [(1, "<</Type /Catalog /Pages 2 0 R>>"), (2, Pages), (3, PageOf(200)), (5, strings), (6, strings)];
        Assert.StartsWith(TrailerLostOfAProtectedFile, RefusalOf(WithoutTable([.. objects, (4, RawPdf.Stream("/Filter /FlateDecode", [0x68, 0xDE, .. Noise(90, 4)]))])));
        // In a file that has no noise besides, data that is wrong after its start is damage, as it was before.
        string damaged = RawPdf.Stream("/Filter /FlateDecode", [0x68, 0xDE, .. Noise(90, 4)]);
        Assert.Equal(RebuiltAndNoMore, PdfDocument.Open(WithoutTable((1, "<</Type /Catalog /Pages 2 0 R>>"), (2, Pages), (3, PageOf(200)), (4, damaged), (5, damaged))).Warnings.Select(w => w.Kind));
        // A checksum that is wrong is damage: the data before it unpacks, and that is what is asked.
        byte[] wrongSum = Packed(Encoding.Latin1.GetBytes("BT /F1 12 Tf 20 20 Td (Readable page text that is long enough to be packed) Tj ET"));
        wrongSum[^1] ^= 0x55;
        string sum = RawPdf.Stream("/Filter /FlateDecode", wrongSum);
        Assert.Equal(MayHaveAPassword + NoiseStrings + IfItIs, SaidOfProtection(WithoutTable((1, "<</Type /Catalog /Pages 2 0 R>>"), (2, Pages), (3, PageOf(200)), (5, strings), (7, sum), (8, sum))));
        // Packed data that is sound stays sound, however long it is, and so does one that the file is cut off in.
        var text = new StringBuilder();
        var random = new Random(7);
        while (text.Length < 20_000) text.Append("BT (").Append(random.Next()).Append(") Tj ET\n");
        byte[] packed = Packed(Encoding.Latin1.GetBytes(text.ToString()));
        Assert.StartsWith(MayHaveAPassword, SaidOfProtection(WithoutTable([.. objects, (4, RawPdf.Stream("/Filter /FlateDecode", packed))])));
        Assert.StartsWith(MayHaveAPassword, SaidOfProtection(WithoutTable(objects).Then($"9 0 obj\n<</Filter /FlateDecode /Length 9000>>\nstream\n").Concat(packed[..300]).ToArray()));
    }

    // A file with three pages that NuxPdf saved with a password and that lost its table: the encrypted content of
    // the second page unpacks, without the two bytes of its start, to one byte, and 93 bytes of it are left over.
    private const string ProtectedWithContentThatUnpacksToAnEndAtOnce =
        "JVBERi0xLjcKJeLjz9MKMSAwIG9iago8PC9UeXBlIC9DYXRhbG9nIC9QYWdlcyAzIDAgUiAvTWV0YWRhdGEgNCAwIFIgL0V4dGVuc2lvbnMgPDwvQURCRSA8" +
        "PC9CYXNlVmVyc2lvbiAvMS43IC9FeHRlbnNpb25MZXZlbCA4Pj4+Pj4+CmVuZG9iagoyIDAgb2JqCjw8L1Byb2R1Y2VyIDwxQ0EyRURCMUNFOUU4RTU1RDIx" +
        "QTcyOTdEMjBDMzZBMjExMkU4OTkyQzM1QTlEMjdEMDRBNkI0RDVFRjlGRDdGPiAvQ3JlYXRpb25EYXRlIDwxRkI0OTg2MTlEQTJGM0I0QUJENjNCMDhFQkQ5" +
        "NEIxQTlGOTZGMEExMUMwRDZEQThFODM2NzJDQ0Y5RDExNDEwMjg4RTNBNjMxM0U2NDg1RDdENUZCQUVENjlEODVFMzQ+IC9UaXRsZSA8NUVEMzJDODhBQkNE" +
        "MzJBQjI1MkM1RTYxNjlBNUExQzZEQzU4NUM4MzM5RDExRUM0RTU2RkQ3ODYxMzc1RTU3Nj4gL01vZERhdGUgPDRCNkY3MDg4QTUyRDYzM0RBNjcxQkVFMDkw" +
        "MTM4RTcyNDc1Q0FFNzc0QzY1M0VBQ0E3NEIxNUI1MjA3QTE4OTc4QkY3MzMxNUQxNzRERTM0NEI3MTYzMTBBMERENThBQT4+PgplbmRvYmoKMyAwIG9iago8" +
        "PC9UeXBlIC9QYWdlcyAvQ291bnQgMyAvS2lkcyBbNSAwIFIgNiAwIFIgNyAwIFJdPj4KZW5kb2JqCjQgMCBvYmoKPDwvVHlwZSAvTWV0YWRhdGEgL1N1YnR5" +
        "cGUgL1hNTCAvTGVuZ3RoIDcwND4+CnN0cmVhbQpa03jsVnzeALUT561F0UgZzt3HctdbIRgK29GKmPQPQCW+QTNVC+tj+g+IOXuR7nAsdJhnnGpbeHMPYwRS" +
        "mikVcsqjKbBH921qdLdbHqoJZESVwFNVximaZqwImVr5d/xzmDecD5bdwcMG5ywgHNlAKUjNUEm5/r2RpKDQQJxy8i7vrB3Z2CaKCbqg1CbqxcAwjT/10PlZ" +
        "NpS4ikr8xw6CCgjldC4IeohO6MOPFObxPV8N/Pnt2UyYzeNbf3yn0r2MM3jZmKCotYjbnO/6RoQwbLPflEn1I9dbPCEhO4u3avtVYkFignqjh4/6KNItWNzm" +
        "rBSst6+06wQa5b6sGgkF7r8Xlg2Llngp4xU4K7oXN+Y875nZbHhOUnTvpXIKE3j7vIRAsqyLZoCeUMVNDu2qhpZlKzRfbz3QqYsnzyoxUYPK6nGmXY+9Ukxm" +
        "XS9f1XMMzJfdcelVdtGRpYZDLFWNq95rlqfuF09z0F74g2Fig0cEQMjz4UHvHdPtzEnsQuuz6+puwBIHtqoiz6+GtTsBkzkLbnSJXZyj/XN1iMYjE8TRntXk" +
        "Hw2BVDOP1DojIF+TYuiRGFvcx/LrJdgQ64szWIgXU4DTbd6KOMMI3e6sRyQDZBwOPHFHlz/aXR9B9cLH+mFM4D69k552j2qDw2+vBQ64di1Ay/EejmCulSGD" +
        "Y+5G1kMyPw9DXu1ReX+W3vRTYbsJEply7paBplRYh0BasvqhlU9bbJoCK8Qj4ys4Z//sdk+G/eM7PjEUXouCEvinOdyHg7Oef3EjCiSqlnPovgNoMlkUjUM0" +
        "FbzC1ceEFaKCTqVLUX0erdyLMeEs9mQ24Ukt8wh+Nlf5g717g03p5p2KTQ4a6mZGiA7L6/QqmDe+4TX/NERT9DGbp3l4H+2iAksoqmI5evgIxMFeIcM1X8F6" +
        "CSY6XkF4OiY7HM+d/gplbmRzdHJlYW0KZW5kb2JqCjUgMCBvYmoKPDwvVHlwZSAvUGFnZSAvTWVkaWFCb3ggWzAgMCA2MTIgNzkyXSAvUmVzb3VyY2VzIDw8" +
        "L0ZvbnQgPDwvVWJGMSA4IDAgUj4+Pj4gL0NvbnRlbnRzIFs5IDAgUl0gL1BhcmVudCAzIDAgUj4+CmVuZG9iago2IDAgb2JqCjw8L1R5cGUgL1BhZ2UgL01l" +
        "ZGlhQm94IFswIDAgNjEyIDc5Ml0gL1Jlc291cmNlcyA8PC9Gb250IDw8L1ViRjEgOCAwIFI+Pj4+IC9Db250ZW50cyBbMTAgMCBSXSAvUGFyZW50IDMgMCBS" +
        "Pj4KZW5kb2JqCjcgMCBvYmoKPDwvVHlwZSAvUGFnZSAvTWVkaWFCb3ggWzAgMCA2MTIgNzkyXSAvUmVzb3VyY2VzIDw8L0ZvbnQgPDwvVWJGMSA4IDAgUj4+" +
        "Pj4gL0NvbnRlbnRzIFsxMSAwIFJdIC9QYXJlbnQgMyAwIFI+PgplbmRvYmoKOCAwIG9iago8PC9UeXBlIC9Gb250IC9TdWJ0eXBlIC9UeXBlMSAvQmFzZUZv" +
        "bnQgL0hlbHZldGljYSAvRW5jb2RpbmcgL1dpbkFuc2lFbmNvZGluZz4+CmVuZG9iago5IDAgb2JqCjw8L0ZpbHRlciAvRmxhdGVEZWNvZGUgL0xlbmd0aCA5" +
        "Nj4+CnN0cmVhbQrj/Ek2P0rcJmKXL2jKSUyukxbuNAy1goumcDIjvcMGh89jTx9+B8KFnSv0J/+TQU7w9OmfnCzeXHkC5m1tndl1rXnC8M6rgoHm3iX+OzZr" +
        "FZLf014fbuoXVonPEhpsrs0KZW5kc3RyZWFtCmVuZG9iagoxMCAwIG9iago8PC9GaWx0ZXIgL0ZsYXRlRGVjb2RlIC9MZW5ndGggOTY+PgpzdHJlYW0K8wT0" +
        "3abao/dCrX0l9t8yhDhuWDyMu/Uz4f5bu0QH6YXHebL5iLuBUwnqLPcOI+gqsru49rCWZooHyj7zAzez69XYi4xKBzbPYRTT1pCd8gdZawbsQVEMkHc2rEM4" +
        "+ko1CmVuZHN0cmVhbQplbmRvYmoKMTEgMCBvYmoKPDwvRmlsdGVyIC9GbGF0ZURlY29kZSAvTGVuZ3RoIDk2Pj4Kc3RyZWFtCjJw9B5tAF9d5MiCtkAasbsk" +
        "xeTdFy3r51/RfYGfq1m4FFv5M+aTinfXW7r49GDet4AruQLW2BfQzv9YMUIHqYR2UJ0xbE4NXTKNZu4rLP93+YuJIYtZqmxadgm2i8xeLAplbmRzdHJlYW0K" +
        "ZW5kb2JqCg==";

    [Fact]
    public static void EncryptedDataThatUnpacksToAnEndLongBeforeItsOwnIsNoiseAllTheSame()
    {
        // One short stream of noise in a hundred has nothing wrong in it as packed data without its start: a block
        // that says it is the last ends after a few bytes. It was taken for such data, and only three of the four
        // streams were counted. Packed data ends where the stream does.
        const string noneOfFour = "none of the 4 streams whose first bytes can be judged begins as its data must";
        Assert.Equal(TrailerLostOfAProtectedFile + NoiseStrings + ", and " + noneOfFour + CannotBeOpened, RefusalOf(Convert.FromBase64String(ProtectedWithContentThatUnpacksToAnEndAtOnce)));
        // The rule by itself: a last block that is not packed and holds one byte, and noise behind it.
        (int, string)[] objects = [(1, "<</Type /Catalog /Pages 2 0 R>>"), (2, Pages), (3, PageOf(200))];
        string early = RawPdf.Stream("/Filter /FlateDecode", [0x01, 0x01, 0x00, 0xFE, 0xFF, 0x41, .. Noise(80, 3)]);
        Assert.Equal(TrailerLostOfAProtectedFile + BothStreams + CannotBeOpened, RefusalOf(WithoutTable([.. objects, (4, early), (5, early)])));
        // Sound data without its start ends at its end: with its checksum of four bytes, without it, with a line
        // end after it, and with seven bytes after its end, which is the most. With eight it is none.
        byte[] whole = Packed(Encoding.Latin1.GetBytes("BT /F1 12 Tf 20 20 Td (Readable page text that is long enough to be packed) Tj ET"))[2..];
        byte[] bare = whole[..^4];
        foreach (byte[] data in new[] { whole, bare, [.. whole, 13, 10], [.. bare, 1, 2, 3, 4, 5, 6, 7] })
        {
            string sound = RawPdf.Stream("/Filter /FlateDecode", data);
            Assert.Equal(RebuiltAndNoMore, PdfDocument.Open(WithoutTable([.. objects, (4, sound), (5, sound)])).Warnings.Select(w => w.Kind));
        }
        string eight = RawPdf.Stream("/Filter /FlateDecode", [.. bare, 1, 2, 3, 4, 5, 6, 7, 8]);
        Assert.Equal(TrailerLostOfAProtectedFile + BothStreams + CannotBeOpened, RefusalOf(WithoutTable([.. objects, (4, eight), (5, eight)])));
    }

    [Fact]
    public static void AnEncryptedStringThatBeginsWithAUnicodeMarkIsNoiseAllTheSame()
    {
        // Two strings of noise in 65,536 begin with the mark of UTF-16. One of them made the document information
        // an object whose strings read well, and beside that the two streams of noise were not certain.
        Assert.Equal(TrailerLostOfAProtectedFile + NoiseStrings + ", and " + BothStreams + CannotBeOpened, RefusalOf(Convert.FromBase64String(ProtectedWithAStringThatBeginsWithAUnicodeMark)));
    }

    [Fact]
    public static void EncryptedMetadataThatBeginsWithTheFirstCharacterOfXmlIsNoiseAllTheSame()
    {
        // It was taken for metadata left readable, which says nothing. The document information was then the one
        // object of noise, and the file opened with a warning where it has to be refused.
        byte[] file = Convert.FromBase64String(ProtectedWithMetadataThatBeginsLikeXml);
        Assert.Equal(TrailerLostOfAProtectedFile + NoiseStrings + ", and " + NoiseStream + CannotBeOpened, RefusalOf(file));
    }

    [Fact]
    public static void AProtectedFileWithTextAndPicturesIsRefusedByAllThatCanBeJudged()
    {
        // The content of three pages and the metadata.
        IsRefusedWith(TrailerLostOfAProtectedFile + NoiseStrings + ", and none of the 4 streams whose first bytes can be judged begins as its data must" + CannotBeOpened, () =>
        {
            var made = new PdfDocument { CompressObjects = false };
            made.Info.Title = "A title";
            var font = new PdfFont(PdfFontFace.Helvetica, 12);
            for (int i = 0; i < 3; i++) made.AddPage().Graphics.DrawString("Secret " + i, font, PdfColor.Black, 20, 20);
            made.Security.Encrypt("user", "owner");
            return BeforeItsLastTable(made.ToArray());
        }, "user");
    }

    [Theory]
    [MemberData(nameof(ProtectionKeptTests.KindNames), MemberType = typeof(ProtectionKeptTests))]
    public static void AProtectedFileThatWasSavedTwiceIsReadByTheTrailerOfItsFirstSave(string kind)
    {
        // A second save is added to the file: the page with another width, a table and a trailer. Without them
        // the trailer of the first save is found, which has all that the key is made from.
        byte[] first = ProtectionKeptTests.ProtectedFile(kind);
        string text = Text(first);
        int table = text.LastIndexOf("\nxref\n", StringComparison.Ordinal) + 1, trailer = text.LastIndexOf("trailer\n<<", StringComparison.Ordinal) + 10;
        string entries = text[trailer..text.LastIndexOf(">>\nstartxref", StringComparison.Ordinal)];
        string page = "3 0 obj\n<</Type /Page /Parent 2 0 R /MediaBox [0 0 700 200] /Contents 5 0 R /Resources <</Font <</F1 4 0 R>>>>>>\nendobj\n";
        byte[] both = first.Then($"{page}xref\n3 1\n{first.Length:D10} 00000 n \ntrailer\n<<{entries} /Prev {table}>>\nstartxref\n{first.Length + page.Length}\n%%EOF\n");
        Equal("700", Widths(PdfDocument.Open(both, "owner")));

        // Cut off before the table of the second save: the first save is whole, and it is the one that is read
        // (NUXPDF-110).
        byte[] cut = BeforeItsLastTable(both);
        var earlier = PdfDocument.Open(cut, "owner");
        Equal("300", Widths(earlier));
        Assert.Equal([PdfWarningKind.LastSaveNotRead], earlier.Warnings.Select(w => w.Kind));
        // The same without the line that leads to the table of the first save: the objects are looked for.
        byte[] rebuilt = Encoding.Latin1.GetBytes(Text(cut).Replace($"startxref\n{table}\n%%EOF\n", ""));
        foreach (byte[] file in new[] { cut, rebuilt })
        {
            var doc = PdfDocument.Open(file, "owner");
            Assert.Contains("Readable page text", ContentOf(doc.Pages[0]));
            True(doc.Security.WasEncrypted, "it is known to be protected");
            Throws<PdfPasswordException>(() => PdfDocument.Open(file));
            Throws<PdfPasswordException>(() => PdfDocument.Open(file, "wrong"));
        }
        var found = PdfDocument.Open(rebuilt, "user");
        Equal("700", Widths(found));
        Assert.Equal([PdfWarningKind.CrossReferenceRebuilt], found.Warnings.Select(w => w.Kind));

        // Without the trailer of the first save too, nothing is left that says so.
        Assert.StartsWith(TrailerLostOfAProtectedFile, RefusalOf(BeforeItsLastTable(cut), "owner"));
    }

    [Theory]
    [MemberData(nameof(ProtectionKeptTests.KindNames), MemberType = typeof(ProtectionKeptTests))]
    public static void WhereTheEncryptionDictionaryIsAnObjectTheFileOpensIfTheKeyNeedsNothingOfTheTrailer(string kind)
    {
        byte[] cut = BeforeItsLastTable(ProtectionKeptTests.ProtectedFile(kind, indirect: true));
        if (ProtectionKeptTests.RevisionOf(kind) >= 5)
        {
            var doc = PdfDocument.Open(cut, "owner");
            Assert.Contains("Readable page text", ContentOf(doc.Pages[0]));
            Assert.Equal(RebuiltAndNoMore, doc.Warnings.Select(w => w.Kind));
            Throws<PdfPasswordException>(() => PdfDocument.Open(cut));
        }
        // The key of the older methods is made with the file identifier, which went with the trailer.
        else Assert.Equal("The file is encrypted, and its end, which holds what is needed to decrypt it, is missing. The file cannot be opened.", RefusalOf(cut, "owner"));
    }

    [Fact]
    public static void AProtectedFileThatIsReadInPlaceOfTheFileItIsAttachedToIsRefusedToo()
    {
        // The file has no catalog of its own, so the attached one is read, and that one lost its trailer.
        IsRefusedWith(TrailerLostOfAProtectedFile + NoiseStrings + ", and " + BothStreams + CannotBeOpened, () =>
        {
            var made = new PdfDocument { CompressObjects = false };
            made.AddPage().Graphics.DrawString("Secret", new PdfFont(PdfFontFace.Helvetica, 12), PdfColor.Black, 20, 20);
            made.Security.Encrypt("user", "owner");
            return WithoutTable((900, RawPdf.Stream("/Type /EmbeddedFile", BeforeItsLastTable(made.ToArray()))));
        }, "user");
    }

    [Fact]
    public static void AFileThatIsCutOffInsideTheProtectedFileItAttachesIsRefusedToo()
    {
        // The stream that holds the attached file has no end, so where its data stops is not known, and its objects
        // are found like the file's own. They lost their trailer with the end of the file.
        byte[] Whole()
        {
            var made = new PdfDocument { CompressObjects = false };
            made.AddPage().Graphics.DrawString("Secret", new PdfFont(PdfFontFace.Helvetica, 12), PdfColor.Black, 20, 20);
            made.Security.Encrypt("user", "owner");
            return WithoutTable((1, "<</Type /Catalog /Pages 4 0 R>>"), (900, RawPdf.Stream("/Type /EmbeddedFile", made.ToArray())));
        }
        byte[] whole = Whole();
        // The document information, the metadata and the content of the page are noise.
        IsRefusedWith(TrailerLostOfAProtectedFile + NoiseStrings + ", and " + BothStreams + CannotBeOpened, () =>
        {
            byte[] file = Whole();
            return file[..(Encoding.Latin1.GetString(file).LastIndexOf("\nxref", StringComparison.Ordinal) + 1)];
        }, "user");
        // Where the attached file is whole, it says itself that it is protected, and its password is asked for.
        Assert.Throws<PdfPasswordException>(() => PdfDocument.Open(whole));
    }

    [Fact]
    public static void WhatStandsAroundAnAttachedFileThatIsReadInItsPlaceIsNotWhatIsJudged()
    {
        // The file has no catalog, and the strings of its one object are noise. The PDF attached to it is whole and
        // plain, and that is the one that is read.
        byte[] attached = RawPdf.Build("/Root 1 0 R", "<</Type /Catalog /Pages 2 0 R>>", Pages, PageOf(200));
        var doc = PdfDocument.Open(WithoutTable((5, $"<</Title {RawPdf.Hex(Noise(32, 7))} /ModDate {RawPdf.Hex(Noise(32, 8))}>>"), (900, RawPdf.Stream("/Type /EmbeddedFile", attached))));
        Equal("200", Widths(doc));
        Assert.DoesNotContain(doc.Warnings, w => w.Message.Contains("password", StringComparison.Ordinal));
    }

    [Fact]
    public static void AFileWithoutACatalogIsRefusedForThat()
    {
        // What NUXPDF-106 says of such a file stays what is said.
        var made = new PdfDocument { CompressObjects = false };
        made.AddPage();
        made.Security.Encrypt("user", "owner");
        byte[] cut = BeforeItsLastTable(made.ToArray());
        Assert.Equal(NoCatalog, RefusalOf(Encoding.Latin1.GetBytes(Text(cut).Replace("/Catalog", "/Katalog"))));
    }

    // ---- plain files ---------------------------------------------------------------------------------------

    public static TheoryData<string> PlainFilesWithoutEnd => new()
    {
        "saved by this library", "a protected file attached as it is", "a protected file attached and packed", "a protected file attached that lost its end",
        "the words of an encryption in its text", "one stream of noise among sound ones", "packed data without its first two bytes",
        "pictures, fonts and strings that are no text", "a stream that is cut off", "dates and titles as writers have them",
    };

    private static byte[] PlainWithoutEnd(string what)
    {
        var made = new PdfDocument { CompressObjects = false };
        made.AddPage().Graphics.DrawString("Secret", new PdfFont(PdfFontFace.Helvetica, 12), PdfColor.Black, 20, 20);
        byte[] plain = made.ToArray();
        made.Security.Encrypt("user", "owner");
        byte[] secret = made.ToArray();
        (int, string)[] document = [(1, "<</Type /Catalog /Pages 2 0 R>>"), (2, Pages), (3, PageOf(200, " /Contents 4 0 R")), (4, PageText("Readable"))];
        byte[] bare = Packed(Encoding.Latin1.GetBytes("BT /F1 12 Tf (Readable) Tj ET"))[2..];
        return what switch
        {
            "saved by this library" => BeforeItsLastTable(plain),
            "a protected file attached as it is" => WithoutTable([.. document, (9, RawPdf.Stream("/Type /EmbeddedFile", secret))]),
            "a protected file attached and packed" => WithoutTable([.. document, (9, RawPdf.Stream("/Type /EmbeddedFile /Filter /FlateDecode", Packed(secret)))]),
            "a protected file attached that lost its end" => WithoutTable([.. document, (9, RawPdf.Stream("/Type /EmbeddedFile", BeforeItsLastTable(secret)))]),
            "the words of an encryption in its text" => WithoutTable([.. document[..3], (4, PageText("/Encrypt 9 0 R /Filter /Standard trailer << /Encrypt 9 0 R >>")),
                (5, "<</Title (/Encrypt <</Filter /Standard /V 5 /R 6>>) /Subject (/Filter /Standard)>>"), (6, "(/Encrypt 5 0 R /Filter /Standard)")]),
            "one stream of noise among sound ones" => WithoutTable([.. document, (5, PageText("More")), (6, RawPdf.Stream("/Filter /FlateDecode", Noise(80)))]),
            // Some writers get the two bytes wrong, and such data is unpacked. Without them it is not, and no noise either.
            "packed data without its first two bytes" => WithoutTable([.. document[..3], (4, RawPdf.Stream("/Filter /FlateDecode", [0x58, 0x01, .. bare])), (5, RawPdf.Stream("/Filter /FlateDecode", bare)),
                (6, RawPdf.Stream("/Filter /FlateDecode", [0xC7, 0x01, .. bare]))]),
            "pictures, fonts and strings that are no text" => WithoutTable([.. document, (5, RawPdf.Stream("/Type /XObject /Subtype /Image /Width 4 /Height 5 /BitsPerComponent 8 /ColorSpace /DeviceGray", Noise(20))),
                (6, RawPdf.Stream("/Length1 64", Noise(64, 2))), (7, $"<</Type /Sig /Contents {RawPdf.Hex(Noise(40, 3))} /Lookup {RawPdf.Hex(Noise(48, 4))} /T {RawPdf.Hex(Noise(20, 5))}>>"),
                (8, $"[/Indexed /DeviceRGB 3 {RawPdf.Hex(Noise(12, 6))}]"), (9, $"<</Producer {RawPdf.Hex(0xE9, 0x74, 0xE9, 0x20, 0x93, 0xFA, 0x96, 0x7B)} /Title ()>>")]),
            "a stream that is cut off" => WithoutTable([.. document]).Then($"5 0 obj\n<</Filter /FlateDecode /Length 400>>\nstream\n{Text(Noise(100))}"),
            "dates and titles as writers have them" => WithoutTable([.. document, (5, "<</CreationDate (D:20240102030405+01'00') /ModDate (2 January 2024) /Title <FEFF00E90074> /Author <EFBBBFC3A9> /Subject (x) /Keywords ()>>"),
                (6, $"<</CreationDate (20240102) /Title {RawPdf.Hex(0x1B, 0x24, 0x42, 0x46, 0x7C, 0x4B, 0x5C)}>>")]),
            _ => throw new ArgumentException(what),
        };
    }

    [Theory]
    [MemberData(nameof(PlainFilesWithoutEnd))]
    public static void AFileThatWasNeverProtectedAndLostItsEndOpensAsBefore(string what)
    {
        var doc = PdfDocument.Open(PlainWithoutEnd(what));
        Equal(1, doc.Pages.Count);
        // Data that has no proper start is told of when it is unpacked, as it was before.
        Assert.Equal(RebuiltAndNoMore, doc.Warnings.Select(w => w.Kind));
        Assert.DoesNotContain(doc.Warnings, w => w.Message.Contains("password", StringComparison.Ordinal));
        string content = ContentOf(doc.Pages[0]);
        True(content.Contains("Tj"), "the content of the page is read: " + content);
        False(doc.Security.WasEncrypted, "it is not taken for a protected file");
        // And it is saved as a file that opens.
        Equal(1, PdfDocument.Open(doc.ToArray()).Pages.Count);
    }

    [Fact]
    public static void AnUnusedObjectThatLooksLikeAnEncryptionDictionaryIsTakenAsBefore()
    {
        // NUXPDF-106 takes such an object for what says how the file is encrypted, when the trailer is lost. That is
        // not changed here: the strings and streams of the file are looked at only where nothing says so.
        (int, string)[] document = [(1, "<</Type /Catalog /Pages 2 0 R>>"), (2, Pages), (3, PageOf(200, " /Contents 4 0 R")), (4, PageText("Readable"))];
        Assert.Equal("The file is encrypted, and its end, which holds what is needed to decrypt it, is missing. The file cannot be opened.",
            RefusalOf(WithoutTable([.. document, (5, "<</Filter /Standard /V 1 /R 2 /O (o) /U (u) /P -4>>")])));
        // With a trailer the object is nothing.
        var doc = PdfDocument.Open(WithoutTable([.. document, (5, "<</Filter /Standard /V 1 /R 2 /O (o) /U (u) /P -4>>")]).Then("trailer\n<</Root 1 0 R /Size 6>>\n"));
        Assert.Contains("Readable", ContentOf(doc.Pages[0]));
    }

    // ---- where it is not certain ---------------------------------------------------------------------------

    [Theory]
    [InlineData("one stream of noise beside strings that read well", "the one stream whose first bytes can be judged does not begin as its data must")]
    [InlineData("noise in the strings of one object beside streams that read well", NoiseStrings)]
    [InlineData("more streams of noise than sound ones", "3 of the 4 streams whose first bytes can be judged do not begin as their data must")]
    [InlineData("more objects with noise for strings than with text", "the dates and document information of 2 of the 3 objects that have them are noise, not text")]
    public static void WhereItIsNotCertainTheFileOpensAndAWarningSaysThatItMayBeProtected(string what, string found)
    {
        string noise = RawPdf.Stream("/Filter /FlateDecode", Noise(80)), strings = $"<</Title {RawPdf.Hex(Noise(32, 7))} /CreationDate {RawPdf.Hex(Noise(32, 8))}>>";
        (int, string)[] document = [(1, "<</Type /Catalog /Pages 2 0 R>>"), (2, Pages), (3, PageOf(200, " /Contents 4 0 R"))];
        byte[] file = what switch
        {
            "one stream of noise beside strings that read well" => WithoutTable([.. document, (4, noise), (5, "<</Title (A title) /Producer (A program)>>")]),
            "noise in the strings of one object beside streams that read well" => WithoutTable([.. document, (4, PageText("Readable")), (5, strings)]),
            "more streams of noise than sound ones" => WithoutTable([.. document, (4, PageText("Readable")), (5, noise), (6, noise), (7, noise)]),
            _ => WithoutTable([.. document, (4, RawPdf.Stream("", Noise(60))), (5, strings), (6, strings), (7, "<</Title (A title)>>")]),
        };
        var doc = PdfDocument.Open(file);
        Equal("200", Widths(doc));
        Assert.Equal([(PdfWarningKind.CrossReferenceRebuilt, TableLost), (PdfWarningKind.TrailerRepaired, TrailerLost(1)), (PdfWarningKind.TrailerRepaired, MayHaveAPassword + found + IfItIs)],
            doc.Warnings.Select(w => (w.Kind, w.Message)));
        // Strict reading refuses the file for its table, as it does any file that needs a rebuild.
        Assert.Equal(TableLost + StrictAdvice, Assert.Throws<PdfFormatException>(() => PdfDocument.Open(file, Strict)).Message);
    }

    [Theory]
    [InlineData("AES-128")]
    [InlineData("AES-256, revision 6")]
    public static void AFileThatEncryptsItsStringsAndNotItsStreamsGetsTheWarning(string kind)
    {
        // The content of its page reads well, and the strings of the one object that has any do not: one object can be damaged.
        byte[] cut = BeforeItsLastTable(ProtectionKeptTests.ProtectedFile(kind, encryptStreams: false));
        var doc = PdfDocument.Open(cut);
        Assert.Equal(MayHaveAPassword + NoiseStrings + IfItIs, doc.Warnings[^1].Message);
        Assert.Contains("Readable page text", ContentOf(doc.Pages[0]));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(40)]
    public static void NoiseOfOneKindBesideSoundOnesOfTheOtherKindIsNotCertain(int count)
    {
        // The content of the page reads well. Refusing a good file is worse than a warning, so the file opens,
        // however many objects have noise for strings: a writer can have an encoding of its own for them.
        string strings = $"<</Title {RawPdf.Hex(Noise(32, 7))}>>";
        (int, string)[] objects = [(1, "<</Type /Catalog /Pages 2 0 R>>"), (2, Pages), (3, PageOf(200, " /Contents 4 0 R")), (4, PageText("Readable")), .. Enumerable.Range(5, count).Select(n => (n, strings))];
        var doc = PdfDocument.Open(WithoutTable(objects));
        Equal("200", Widths(doc));
        string found = count == 1 ? NoiseStrings : count == 2 ? BothStrings : "the dates and document information of all 40 objects that have them are noise, not text";
        Assert.Equal(MayHaveAPassword + found + IfItIs, doc.Warnings[^1].Message);
    }

    [Theory]
    // As much noise as sound in the other kind says nothing either way.
    [InlineData(2, 1, 1, "warning")]
    [InlineData(2, 3, 2, "refused")]
    [InlineData(2, 2, 1, "refused")]
    [InlineData(2, 1, 2, "warning")]
    [InlineData(2, 0, 1, "warning")]
    [InlineData(1, 0, 0, "warning")]
    [InlineData(1, 1, 0, "refused")]
    public static void NoiseOfOneKindIsCertainWhereTheOtherKindHasNothingSoundOrMoreNoise(int noiseStrings, int noiseStreams, int soundStreams, string verdict)
    {
        var objects = new List<(int, string)> { (1, "<</Type /Catalog /Pages 2 0 R>>"), (2, Pages), (3, PageOf(200)) };
        for (int i = 0; i < noiseStrings; i++) objects.Add((objects.Count + 1, $"<</Title {RawPdf.Hex(Noise(32, 7))}>>"));
        for (int i = 0; i < noiseStreams; i++) objects.Add((objects.Count + 1, RawPdf.Stream("/Filter /FlateDecode", Noise(80))));
        for (int i = 0; i < soundStreams; i++) objects.Add((objects.Count + 1, PageText("Readable")));
        byte[] file = WithoutTable([.. objects]);
        if (verdict == "refused") Assert.StartsWith(TrailerLostOfAProtectedFile, RefusalOf(file));
        else Assert.StartsWith(MayHaveAPassword, PdfDocument.Open(file).Warnings[^1].Message);
    }

    [Theory]
    [InlineData(16, 1, "refused")]
    [InlineData(15, 1, "warning")]
    [InlineData(32, 2, "refused")]
    [InlineData(31, 2, "warning")]
    [InlineData(2, 2, "plain")]
    [InlineData(3, 3, "plain")]
    public static void HowManyAreNoiseAndHowManyAreSoundDecides(int noise, int sound, string verdict)
    {
        // Sixteen of noise to one that is sound is what chance and a little damage account for in a protected
        // file. As many sound ones as noise is damage in a plain file, and nothing is said.
        var objects = new List<(int, string)> { (1, "<</Type /Catalog /Pages 2 0 R>>"), (2, Pages), (3, PageOf(200)) };
        for (int i = 0; i < noise; i++) objects.Add((objects.Count + 1, RawPdf.Stream("/Filter /DCTDecode", Noise(40, i + 1))));
        for (int i = 0; i < sound; i++) objects.Add((objects.Count + 1, RawPdf.Stream("/Filter /DCTDecode", [0xFF, 0xD8, 0xFF, 0xE0, 0, 16, 0x4A, 0x46])));
        byte[] file = WithoutTable([.. objects]);
        if (verdict == "refused") Assert.StartsWith(TrailerLostOfAProtectedFile, RefusalOf(file));
        else if (verdict == "warning") Assert.StartsWith(MayHaveAPassword + $"{noise} of the {noise + sound} streams", PdfDocument.Open(file).Warnings[^1].Message);
        else Assert.Equal(RebuiltAndNoMore, PdfDocument.Open(file).Warnings.Select(w => w.Kind));
    }

    [Fact]
    public static void PackedMetadataThatReadsWellSaysNothing()
    {
        // A protected file can leave its metadata readable, packed or not: it is not counted beside two streams of noise.
        string noise = RawPdf.Stream("/Filter /FlateDecode", Noise(80));
        string metadata = RawPdf.Stream("/Type /Metadata /Subtype /XML /Filter /FlateDecode", Packed(Encoding.Latin1.GetBytes("<?xpacket begin='' id='W5M0MpCehiHzreSzNTczkc9d'?><x:xmpmeta xmlns:x='adobe:ns:meta/'/>")));
        byte[] file = WithoutTable((1, "<</Type /Catalog /Pages 2 0 R /Metadata 6 0 R>>"), (2, Pages), (3, PageOf(200)), (4, noise), (5, noise), (6, metadata));
        Assert.Equal(TrailerLostOfAProtectedFile + BothStreams + CannotBeOpened, RefusalOf(file));
    }

    [Fact]
    public static void DataThatUnpacksWithoutItsStartAndThenGoesWrongIsNoise()
    {
        // A hundred thousand zero bytes, packed without the two bytes of the start, and after them a block of a
        // kind that does not exist: much comes out before the damage, and it is no packed data all the same.
        using var packed = new MemoryStream();
        using var z = new System.IO.Compression.DeflateStream(packed, System.IO.Compression.CompressionLevel.Optimal, leaveOpen: true);
        z.Write(new byte[100_000]);
        z.Flush();
        Assert.InRange(packed.Length, 20, 400);
        byte[] wrong = [.. packed.ToArray(), 0x06, .. Noise(40)];
        string stream = RawPdf.Stream("/Filter /FlateDecode", wrong);
        byte[] file = WithoutTable((1, "<</Type /Catalog /Pages 2 0 R>>"), (2, Pages), (3, PageOf(200)), (4, stream), (5, stream));
        Assert.Equal(TrailerLostOfAProtectedFile + BothStreams + CannotBeOpened, RefusalOf(file));
        // The same data, cut off before what is wrong, is sound.
        string whole = RawPdf.Stream("/Filter /FlateDecode", packed.ToArray());
        file = WithoutTable((1, "<</Type /Catalog /Pages 2 0 R>>"), (2, Pages), (3, PageOf(200)), (4, whole), (5, whole));
        Assert.Equal(RebuiltAndNoMore, PdfDocument.Open(file).Warnings.Select(w => w.Kind));
    }

    // ---- the stream that the file is cut off in ---------------------------------------------------------------

    /// <summary>A plain document, a whole stream if one is given, and then a stream of which the file has only the start.</summary>
    private static byte[] CutOffInAStream(string entries, byte[] start, string? before = null)
    {
        (int, string)[] objects = [(1, "<</Type /Catalog /Pages 2 0 R>>"), (2, Pages), (3, PageOf(200))];
        if (before != null) objects = [.. objects, (4, before)];
        return WithoutTable(objects).Then($"9 0 obj\n<<{entries} /Length 5000000>>\nstream\n").Concat(start).ToArray();
    }

    private static string? SaidOfProtection(byte[] file) =>
        PdfDocument.Open(file).Warnings.Select(w => w.Message).SingleOrDefault(m => m.Contains("password", StringComparison.Ordinal));

    [Theory]
    [InlineData(3)]
    [InlineData(40)]
    [InlineData(600)]
    [InlineData(3000)]
    public static void PackedDataThatStopsWhereTheFileIsCutOffIsNoNoise(int left)
    {
        // Text that packs to some thousand bytes. What is left of it has nothing wrong in it, with the two bytes
        // of its start or without them, however little that is and whether anything comes out of it or not.
        var text = new StringBuilder();
        var random = new Random(7);
        while (text.Length < 20_000) text.Append("BT (").Append(random.Next()).Append(") Tj ET\n");
        byte[] packed = Packed(Encoding.Latin1.GetBytes(text.ToString()));
        True(packed.Length > 3200, $"{packed.Length} bytes");
        Assert.Null(SaidOfProtection(CutOffInAStream("/Filter /FlateDecode", packed[..left])));
        Assert.Null(SaidOfProtection(CutOffInAStream("/Filter /FlateDecode", packed[2..(left + 2)])));
        Assert.Null(SaidOfProtection(CutOffInAStream("/Filter /FlateDecode", [0x58, 0x09, .. packed[2..(left + 2)]])));
        // Beside a whole stream of noise it is still no second one.
        string noise = RawPdf.Stream("/Filter /FlateDecode", Noise(80));
        Assert.Equal(MayHaveAPassword + NoiseStream + IfItIs, SaidOfProtection(CutOffInAStream("/Filter /FlateDecode", packed[2..(left + 2)], noise)));
    }

    [Theory]
    [InlineData("/Filter /FlateDecode", 600)]
    [InlineData("/Filter /FlateDecode", 60)]
    [InlineData("/Filter /DCTDecode", 60)]
    [InlineData("/Filter /ASCII85Decode", 60)]
    public static void TheStreamThatAFileIsCutOffInIsJudgedByTheStartOfItsData(string entries, int left)
    {
        // One object alone gets the warning, and beside a whole stream of noise it is the second: the file is refused.
        Assert.Equal(MayHaveAPassword + NoiseStream + IfItIs, SaidOfProtection(CutOffInAStream(entries, Noise(left, 5))));
        Assert.Equal(TrailerLostOfAProtectedFile + BothStreams + CannotBeOpened, RefusalOf(CutOffInAStream(entries, Noise(left, 5), RawPdf.Stream("/Filter /FlateDecode", Noise(80)))));
        // Its strings count as those of any object.
        string title = $" /Title {RawPdf.Hex(Noise(32, 7))}";
        Assert.Equal(MayHaveAPassword + NoiseStrings + IfItIs, SaidOfProtection(CutOffInAStream("/Filter /LZWDecode" + title, Noise(left, 5))));
        Assert.Equal(TrailerLostOfAProtectedFile + NoiseStrings + ", and " + NoiseStream + CannotBeOpened, RefusalOf(CutOffInAStream(entries + title, Noise(left, 5))));
    }

    [Fact]
    public static void AProtectedFileThatIsCutOffInItsSecondStreamIsRefused()
    {
        // The encryption differs from run to run, and once in a hundred runs the start of a stream of noise has
        // nothing in it that is wrong for packed data. So it is made anew, a few times at the most.
        var said = new List<string>();
        for (int attempt = 0; attempt < 6; attempt++)
        {
            var made = new PdfDocument { CompressObjects = false };
            var font = new PdfFont(PdfFontFace.Helvetica, 12);
            var random = new Random(attempt);
            for (int i = 0; i < 3; i++)
            {
                var graphics = made.AddPage().Graphics;
                for (int line = 0; line < 400; line++) graphics.DrawString("Secret " + random.Next(), font, PdfColor.Black, 20, 20 + line);
            }
            made.Security.Encrypt("user", "owner");
            string whole = Text(made.ToArray());
            var streams = System.Text.RegularExpressions.Regex.Matches(whole, @"(?<!end)stream\r?\n");
            True(streams.Count >= 3, "the file has the content of three pages");
            int second = streams[1].Index + streams[1].Length;
            True(streams[2].Index - second > 1500, "the second stream is long");
            // The document information comes before it, and the first stream. The one the file is cut off in is the second.
            byte[] cut = Encoding.Latin1.GetBytes(whole[..(second + 700)]);
            string refusal = RefusalOf(cut, "user");
            Assert.StartsWith(TrailerLostOfAProtectedFile, refusal);
            said.Add(refusal);
            if (refusal == TrailerLostOfAProtectedFile + NoiseStrings + ", and " + BothStreams + CannotBeOpened) return;
        }
        Assert.Fail(string.Join("\n", said));
    }

    [Fact]
    public static void AStreamOfManyMegabytesThatTheFileIsCutOffInCostsNoMoreToJudgeThanAnother()
    {
        // Only the start of its data is looked at. A stream that is packed in a way of which nothing can be said is not judged at all.
        byte[] data = Noise(16 << 20, 3);
        byte[] judged = CutOffInAStream("/Filter /FlateDecode", data), other = CutOffInAStream("/Filter /LZWDecode", data);
        Assert.NotNull(SaidOfProtection(judged));
        Assert.Null(SaidOfProtection(other));
        double ratio = ThreadCpu.Ratio(() => PdfDocument.Open(judged), () => PdfDocument.Open(other));
        InTime(ratio < 1.5, $"judged, it took {ratio:0.00} times as long");
    }

    [Fact]
    public static void OnlyTheFirstStreamsWithoutTheirStartAreUnpackedOnTrial()
    {
        // Sixty-four are tried. Where nearly all of those are noise, the rest are taken to be noise too, whatever
        // they are: a file built to cost much is not unpacked stream by stream.
        string noise = RawPdf.Stream("/Filter /FlateDecode", Noise(80)), bare = RawPdf.Stream("/Filter /FlateDecode", Packed(Encoding.Latin1.GetBytes("BT (Readable) Tj ET"))[2..]);
        var objects = new List<(int, string)> { (1, "<</Type /Catalog /Pages 2 0 R>>"), (2, Pages), (3, PageOf(200)) };
        for (int i = 0; i < 64; i++) objects.Add((objects.Count + 1, noise));
        for (int i = 0; i < 100; i++) objects.Add((objects.Count + 1, bare));
        Assert.Equal(TrailerLostOfAProtectedFile + "none of the 164 streams whose first bytes can be judged begins as its data must" + CannotBeOpened, RefusalOf(WithoutTable([.. objects])));
        // The other way round, the first are sound and nothing is taken for granted of the rest.
        objects.RemoveRange(3, 164);
        for (int i = 0; i < 64; i++) objects.Add((objects.Count + 1, bare));
        for (int i = 0; i < 100; i++) objects.Add((objects.Count + 1, noise));
        Assert.Equal(RebuiltAndNoMore, PdfDocument.Open(WithoutTable([.. objects])).Warnings.Select(w => w.Kind));
    }

    // ---- what is looked at ---------------------------------------------------------------------------------

    [Theory]
    // Packed with Flate: the two bytes it begins with, or data that unpacks without them.
    [InlineData("/Filter /FlateDecode", "78 9C 03 00 00 00 00 01", null)]
    [InlineData("/Filter [/FlateDecode]", "48 0D 03 00 00 00 00 01", null)]
    [InlineData("/Filter /Fl", "C7 9C 03 00 11 22 33 44 55 66 77 88 99 AA BB CC DD EE FF 10 20 30 40 50 60 70 80 90 A0 B0 C0 D0", "noise")]
    [InlineData("/Filter /FlateDecode", "78 9D 03 00 11 22 33 44 55 66 77 88 99 AA BB CC DD EE FF 10 20 30 40 50 60 70 80 90 A0 B0 C0 D0", "noise")]
    [InlineData("/Filter /FlateDecode", "78 BB 03 00 11 22 33 44 55 66 77 88 99 AA BB CC DD EE FF 10 20 30 40 50 60 70 80 90 A0 B0 C0 D0", "noise")]
    [InlineData("/Filter /FlateDecode", "88 1C 03 00 11 22 33 44 55 66 77 88 99 AA BB CC DD EE FF 10 20 30 40 50 60 70 80 90 A0 B0 C0 D0", "noise")]
    // A space, a line end or a zero byte too many before the data, up to four of them, is a habit of some writers.
    [InlineData("/Filter /FlateDecode", "0A 78 9C 03 00 11 22 33 44 55 66 77 88 99 AA BB CC DD EE FF 10 20 30 40 50 60 70 80 90 A0 B0 C0 D0", null)]
    [InlineData("/Filter /FlateDecode", "0D 0A 20 00 78 9C 03 00 11 22 33 44 55 66 77 88 99 AA BB CC DD EE FF 10 20 30 40 50 60 70 80 90 A0 B0 C0 D0", null)]
    [InlineData("/Filter /FlateDecode", "0D 0A 20 00 09 78 9C 03 00 11 22 33 44 55 66 77 88 99 AA BB CC DD EE FF 10 20 30 40 50 60 70 80 90 A0 B0 C0 D0", "noise")]
    // Data that begins to unpack without its first two bytes and then goes wrong is noise all the same.
    [InlineData("/Filter /FlateDecode", "00 05 00 FA FF 68 65 6C 6C 6F 06 11 22 33 44 55 66 77 88 99 AA BB CC DD EE FF 10 20 30 40 50 60 70 80 90 A0 B0 C0 D0", "noise")]
    // Text where a picture should be is damage too.
    [InlineData("/Filter /DCTDecode", "4E 6F 20 70 69 63 74 75 72 65 20 68 65 72 65 2E 20 20", null)]
    // The names are read as the parser reads them, whatever way they are spelled, and words in a string or a comment are none.
    [InlineData("/F#69lter /Fl#61teDecode", "C7 9C 03 00 11 22 33 44 55 66 77 88 99 AA BB CC DD EE FF 10 20 30 40 50 60 70 80 90 A0 B0 C0 D0", "noise")]
    [InlineData("/Note (/Filter /FlateDecode) % /Filter /FlateDecode\n", "C7 9C 03 00 11 22 33 44 55 66 77 88 99 AA BB CC DD EE FF 10 20 30 40 50 60 70 80 90 A0 B0 C0 D0", null)]
    [InlineData("/Type /XR#65f /W [1 1 1] /Size 1 /Filter /FlateDecode", "C7 9C 03 00 00 00 00 01", null)]
    // Text where packed data should be is damage, and no encryption.
    [InlineData("/Filter /FlateDecode", "2F 4D 65 64 69 61 42 6F 78 20 5B 30 20 30 5D 20 20", null)]
    [InlineData("/Filter /FlateDecode", "C7", null)]
    // A picture begins with FF D8.
    [InlineData("/Filter /DCTDecode", "FF D8 FF E0 00 10 4A 46", null)]
    [InlineData("/Filter /DCT", "C7 D8 FF E0 00 10 4A 46", "noise")]
    // Packed as text.
    [InlineData("/Filter [/ASCII85Decode /FlateDecode]", "47 61 72 22 5B 30 60 5F 7E 3E", null)]
    [InlineData("/Filter /A85", "C7 61 72 22 5B 30 60 5F 7E 3E", "noise")]
    [InlineData("/Filter /ASCIIHexDecode", "34 38 36 35 36 43 36 43 36 46 3E", null)]
    [InlineData("/Filter /AHx", "34 38 36 35 36 43 C7 43 36 46 3E", "noise")]
    // Metadata that is not packed begins as XML does.
    [InlineData("/Type /Metadata /Subtype /XML", "EF BB BF 3C 3F 78 70 61 63 6B 65 74", null)]
    [InlineData("/Type /Metadata /Subtype /XML", "FE FF 00 3C 00 3F 00 78 00 70", null)]
    [InlineData("/Type /Metadata /Subtype /XML", "C7 BB BF 3C 3F 78 70 61 63 6B 65 74", "noise")]
    // One byte in 256 of noise is the '<' that XML begins with: the seven bytes after it have to read as text too.
    [InlineData("/Type /Metadata /Subtype /XML", "3C C7 11 22 33 44 55 66 77 88 99 AA", "noise")]
    [InlineData("/Type /Metadata /Subtype /XML", "EF BB BF 3C 3F 78 70 61 63 6B C7 74", "noise")]
    [InlineData("/Type /Metadata /Subtype /XML", "3C 3F 78 70 61 63 6B 65 C7 11 22 33", null)]
    [InlineData("/Type /Metadata /Subtype /XML", "FF FE 3C 00 3F 00 78 00 70 00 61 00", null)]
    // Nothing can be said of these: a way of packing with no fixed start, a stream that names its own encryption,
    // one that is not packed and no text, a cross-reference stream, also one that lost its type.
    [InlineData("/Filter /LZWDecode", "C7 0B 60 50 22 0C 0C 85 01", null)]
    [InlineData("/Filter [/Crypt /FlateDecode] /DecodeParms [<</Name /Identity>> null]", "C7 9C 03 00 00 00 00 01", null)]
    [InlineData("", "C7 9C 03 00 00 00 00 01 C7 9C 03 00 00 00 00 01", null)]
    [InlineData("/Type /XRef /W [1 1 1] /Size 1 /Filter /FlateDecode", "C7 9C 03 00 00 00 00 01", null)]
    [InlineData("/Type /XRex /W [1 1 1] /Size 1 /Filter /FlateDecode", "C7 9C 03 00 00 00 00 01", null)]
    public static void AStreamIsNoiseWhenItDoesNotBeginAsItsDataMust(string entries, string data, string? verdict)
    {
        // The streams that can be judged in a file that has nothing else to go by: one, and the same twice.
        byte[] bytes = Convert.FromHexString(data.Replace(" ", ""));
        byte[] one = WithoutTable((1, "<</Type /Catalog /Pages 2 0 R>>"), (2, Pages), (3, PageOf(200)), (4, RawPdf.Stream(entries, bytes)));
        byte[] two = one.Then($"5 0 obj\n{RawPdf.Stream(entries, bytes)}\nendobj\n");
        if (verdict == "noise")
        {
            // One object alone is never certain.
            Assert.Equal(MayHaveAPassword + NoiseStream + IfItIs, PdfDocument.Open(one).Warnings[^1].Message);
            Assert.Equal(TrailerLostOfAProtectedFile + BothStreams + CannotBeOpened, RefusalOf(two));
        }
        else
        {
            Assert.Equal(RebuiltAndNoMore, PdfDocument.Open(one).Warnings.Select(w => w.Kind));
            Assert.Equal(RebuiltAndNoMore, PdfDocument.Open(two).Warnings.Select(w => w.Kind));
        }
    }

    [Theory]
    // A date is something a person can read.
    [InlineData("/CreationDate (D:20240102)", null)]
    [InlineData("/ModDate (Tuesday)", null)]
    [InlineData("/ModDate <C7112233445566778899AABBCCDDEEFF>", "noise")]
    [InlineData("/CreationDate <E974E920939396>", "noise")]
    // A text: Unicode with its mark, or printable characters. One that has control characters is none.
    [InlineData("/Title <FEFF00410042>", null)]
    // After a mark, what follows counts as text only if it is text in that encoding: whole characters, and none
    // that no text has. Where it is not, nothing is said, and the string is no noise either.
    [InlineData("/Title <FFFE410042003DD800DE>", null)]
    [InlineData("/Title <FEFF03A903BC03B503B303B1>", null)]
    [InlineData("/Title <EFBBBF52C3A973756DC3A9>", null)]
    [InlineData("/Producer <FFFEEC321171BDCEAE159C14DE3B70314341EF7DAA863CEC1E9CF3C870CF2FBB>", null)]
    [InlineData("/Title <FEFF0041D83D0042C7112233>", null)]
    [InlineData("/Title <FEFF00410001E000C7112233>", null)]
    [InlineData("/Title <EFBBBF52C3C373756D01C711>", null)]
    [InlineData("/Title <FEFF004100420043C7>", null)]
    [InlineData("/Title <FEFF004100420043D83D>", null)]
    [InlineData("/Title <EFBBBF5201C3A973756DC3A9>", null)]
    // What writers leave after a mark: a zero at the end, the bullet of a symbol font, control characters of
    // their own, and what is no character at all.
    [InlineData("/Title <FEFF004100420000>", null)]
    [InlineData("/Title <FFFE410042000000>", null)]
    [InlineData("/Title <FEFFF0B700200041>", null)]
    [InlineData("/Title <FEFF0041000B0042000C00080043001B>", null)]
    [InlineData("/Title <FEFF004100850042009F>", null)]
    [InlineData("/Title <FEFF00410042FFFF>", null)]
    [InlineData("/Title <FEFF0041DC000042>", null)]
    [InlineData("/Title <EFBBBF4142EF82B700>", null)]
    [InlineData("/Author (An author)", null)]
    [InlineData("/Producer <C7112233440066778899AABBCCDDEEFF>", "noise")]
    // A control character alone can be a line break or a tab of the writer's own: noise has bytes above the printable ones too.
    [InlineData("/Keywords <41420143>", null)]
    [InlineData("/Title (1.\vIntroduction)", null)]
    [InlineData("/Title <4142C70143>", "noise")]
    // Unicode without its mark: every other byte is zero, which noise never is. A zero byte at the end is the writer's.
    [InlineData("/Title <0043006800610070007400650072>", null)]
    [InlineData("/Title <4300680061007000740065007200>", null)]
    [InlineData("/Title (Chapter one\\000)", null)]
    [InlineData("/Title (Chapter one\0\0) /Author (An author\\000)", null)]
    [InlineData("/Title <005200E900730075006D00E9>", null)]
    [InlineData("/Title <52E973756DE900>", null)]
    [InlineData("/Title <52E973756DE90100>", "noise")]
    // Characters above the printable ones can be text in an encoding the writer took: nothing is said.
    [InlineData("/Subject <E974E920939396>", null)]
    [InlineData("/Title <1B2442467C4B5C1B2842>", null)]
    // The character for 'escape' is no control character here, also beside bytes above the printable ones.
    [InlineData("/Title <1B2849B1B2B3B4B5>", null)]
    [InlineData("/Creator <C7>", null)]
    [InlineData("/Title ()", null)]
    // The keys are read as the parser reads them, and a key in a string or a comment is none.
    [InlineData("/ModD#61te <C7112233445566778899AABBCCDDEEFF>", "noise")]
    [InlineData("/Note (/ModDate <C7112233445566778899AABBCCDDEEFF>) % /ModDate <C711>\n", null)]
    // Other strings are not looked at: they can be anything.
    [InlineData("/Contents <C7112233440066778899AABBCCDDEEFF> /T <0001020304050607> /ID [<0001> <0203>]", null)]
    // One string that reads well shows that the strings of the object are not encrypted.
    [InlineData("/Title (A title) /ModDate <C7112233440066778899AABBCCDDEEFF>", null)]
    public static void TheStringsOfAnObjectAreNoiseWhenADateOrATextIsNone(string entries, string? verdict)
    {
        TheStringsAre(entries, verdict);
    }

    [Theory]
    [InlineData("<FEFF004100420000>")]
    [InlineData("<FFFE410042000000>")]
    [InlineData("<FEFFF0B700200041>")]
    [InlineData("<FEFF0041000B0042>")]
    [InlineData("<FEFF0041000C0042>")]
    [InlineData("<FEFF004100080042>")]
    [InlineData("<FEFF0041001B0042>")]
    [InlineData("<FEFF004100850042>")]
    [InlineData("<FEFF00410042FFFF>")]
    [InlineData("<FEFF0041D83D0042>")]
    [InlineData("<FEFF00410042D83D>")]
    [InlineData("<FEFF004100420043C7>")]
    [InlineData("<EFBBBF4142EF82B7>")]
    [InlineData("<EFBBBF41420143C3>")]
    public static void TextWithAMarkThatIsNoStrictTextSaysNothingEitherWay(string text)
    {
        (int, string)[] document = [(1, "<</Type /Catalog /Pages 2 0 R>>"), (2, Pages), (3, PageOf(200))];
        string marked = $"<</Title {text}>>", noise = $"<</Title {RawPdf.Hex(Noise(32, 7))}>>";
        // By itself, in one object and in two, it is a plain file, and beside one object of noise it is one that
        // may be protected, as it is without the marked text: it is no noise.
        Assert.Equal(RebuiltAndNoMore, PdfDocument.Open(WithoutTable([.. document, (4, marked)])).Warnings.Select(w => w.Kind));
        Assert.Equal(RebuiltAndNoMore, PdfDocument.Open(WithoutTable([.. document, (4, marked), (5, marked)])).Warnings.Select(w => w.Kind));
        Assert.Equal(MayHaveAPassword + NoiseStrings + IfItIs, SaidOfProtection(WithoutTable([.. document, (4, marked), (5, marked), (6, noise)])));
        // And it is no text that reads well: beside two streams of noise the file is refused, as it is without it.
        // Text that is text after its mark makes such a file one that may be protected.
        string stream = RawPdf.Stream("/Filter /FlateDecode", Noise(80));
        Assert.Equal(TrailerLostOfAProtectedFile + BothStreams + CannotBeOpened, RefusalOf(WithoutTable([.. document, (4, marked), (5, stream), (6, stream)])));
        Assert.Equal(MayHaveAPassword + BothStreams + IfItIs, SaidOfProtection(WithoutTable([.. document, (4, "<</Title <FEFF004100420043>>>"), (5, stream), (6, stream)])));
    }

    private static void TheStringsAre(string entries, string? verdict)
    {
        byte[] one = WithoutTable((1, "<</Type /Catalog /Pages 2 0 R>>"), (2, Pages), (3, PageOf(200)), (4, $"<<{entries}>>"));
        byte[] two = one.Then($"5 0 obj\n<<{entries}>>\nendobj\n");
        if (verdict == "noise")
        {
            // One object alone is never certain.
            Assert.Equal(MayHaveAPassword + NoiseStrings + IfItIs, PdfDocument.Open(one).Warnings[^1].Message);
            Assert.Equal(TrailerLostOfAProtectedFile + BothStrings + CannotBeOpened, RefusalOf(two));
        }
        else
        {
            Assert.Equal(RebuiltAndNoMore, PdfDocument.Open(one).Warnings.Select(w => w.Kind));
            Assert.Equal(RebuiltAndNoMore, PdfDocument.Open(two).Warnings.Select(w => w.Kind));
        }
    }

    [Theory]
    // Headings as some writers have them, with a line break of their own and letters above the printable ones.
    [InlineData("(1.\vIntroduction)", "(2.\vMethods)", null)]
    [InlineData("<312E0B52E973756DE9>", "<322E0B4DE974686F646573>", "both objects that have them")]
    [InlineData("<0043006800610070007400650072>", "<00540077006F>", null)]
    [InlineData("(Chapter one\\000)", "(An author\\000)", null)]
    public static void APlainFileWithBookmarksInAnEncodingOfItsWritersOpens(string first, string second, string? warned)
    {
        // The content of the page is packed and sound. Whatever the titles of the bookmarks look like, the file opens.
        byte[] file = WithoutTable((1, "<</Type /Catalog /Pages 2 0 R /Outlines 5 0 R>>"), (2, Pages), (3, PageOf(200, " /Contents 4 0 R")), (4, PageText("Readable")),
            (5, "<</Type /Outlines /First 6 0 R /Last 7 0 R /Count 2>>"), (6, $"<</Title {first} /Parent 5 0 R /Next 7 0 R>>"), (7, $"<</Title {second} /Parent 5 0 R /Prev 6 0 R>>"));
        var doc = PdfDocument.Open(file);
        Equal("200", Widths(doc));
        Assert.Contains("Readable", ContentOf(doc.Pages[0]));
        if (warned is null) Assert.Equal(RebuiltAndNoMore, doc.Warnings.Select(w => w.Kind));
        else Assert.Equal(MayHaveAPassword + "the dates and document information of " + warned + " are noise, not text" + IfItIs, doc.Warnings[^1].Message);
    }

    [Fact]
    public static void AFewPrintableCharactersAreNoTextThatShowsAnything()
    {
        // Three bytes of an encrypted string are printable once in thirty times. Beside a text that reads well, one
        // stream of noise would be uncertain.
        string noise = RawPdf.Stream("/Filter /FlateDecode", Noise(80));
        (int, string)[] document = [(1, "<</Type /Catalog /Pages 2 0 R>>"), (2, Pages), (3, PageOf(200)), (4, noise), (6, noise)];
        Assert.Equal(TrailerLostOfAProtectedFile + BothStreams + CannotBeOpened, RefusalOf(WithoutTable([.. document, (5, "<</Title (abc) /ModDate (D:2)>>")])));
        Assert.Equal(MayHaveAPassword + BothStreams + IfItIs, PdfDocument.Open(WithoutTable([.. document, (5, "<</Title (abcd)>>")])).Warnings[^1].Message);
    }

    [Theory]
    [InlineData("trailer")]
    [InlineData("trailer without a catalog")]
    [InlineData("cross-reference stream")]
    public static void WhereATrailerIsLeftItIsWhatSaysWhetherTheFileIsProtected(string how)
    {
        // Noise in a file whose trailer names no encryption is damage, whatever it looks like.
        byte[] file = WithoutTable((1, "<</Type /Catalog /Pages 2 0 R>>"), (2, Pages), (3, PageOf(200)), (4, RawPdf.Stream("/Filter /FlateDecode", Noise(80))),
            (5, $"<</Title {RawPdf.Hex(Noise(32, 7))} /CreationDate {RawPdf.Hex(Noise(32, 8))}>>"));
        file = how switch
        {
            "trailer" => file.Then("trailer\n<</Root 1 0 R /Size 6>>\n"),
            "trailer without a catalog" => file.Then("trailer\n<</Size 6 /Info 5 0 R>>\n"),
            _ => file.Then($"6 0 obj\n{RawPdf.Stream("/Type /XRef /W [1 2 1] /Size 7 /Root 1 0 R", new byte[28])}\nendobj\n"),
        };
        var doc = PdfDocument.Open(file);
        Equal("200", Widths(doc));
        Assert.DoesNotContain(doc.Warnings, w => w.Message.Contains("password", StringComparison.Ordinal));
    }

    // ---- files made to cost much -----------------------------------------------------------------------------

    [Theory]
    [InlineData("streams of noise")]
    [InlineData("streams of noise and a few that are sound by chance")]
    [InlineData("streams that unpack without their start")]
    [InlineData("objects with noise for strings")]
    [InlineData("objects that look like encryption dictionaries")]
    [InlineData("attached files, each in the one before")]
    public static void ManyThingsThatLookProtectedTakeNoMoreThanTheFileIsLong(string what)
    {
        const int count = 60_000;
        string noise = Text(Noise(40)), bare = Text(Packed(Encoding.Latin1.GetBytes("BT (Readable) Tj ET"))[2..]);
        string document = Text(WithoutTable((1, "<</Type /Catalog /Pages 2 0 R>>"), (2, Pages), (3, PageOf(200))));
        var file = new StringBuilder(document);
        // The streams and strings of the files in the data of a stream are not those of this file.
        string? expected = what.StartsWith("attached", StringComparison.Ordinal) ? null : TrailerLostOfAProtectedFile;
        switch (what)
        {
            case "streams of noise":
            case "streams of noise and a few that are sound by chance":
                // Only the first of them are unpacked on trial, and the others are taken to be the same: beside a
                // thousand times as many, thirty that begin as packed data are chance.
                for (int i = 0; i < count; i++) file.Append($"{i + 10} 0 obj\n<</Filter /FlateDecode /Length 40>>\nstream\n{noise}\nendstream\nendobj\n");
                for (int i = 0; i < (what.EndsWith("chance", StringComparison.Ordinal) ? 30 : 0); i++) file.Append($"{i + count + 10} 0 obj\n{RawPdf.Stream("/Filter /FlateDecode", [0x78, 0x9C, .. Noise(40)])}\nendobj\n");
                break;
            case "streams that unpack without their start":
                for (int i = 0; i < count; i++) file.Append($"{i + 10} 0 obj\n<</Filter /FlateDecode /Length {bare.Length}>>\nstream\n{bare}\nendstream\nendobj\n");
                expected = null;
                break;
            case "objects with noise for strings":
                for (int i = 0; i < count; i++) file.Append($"{i + 10} 0 obj\n<</Title <C7112233440066778899AABBCCDDEEFF> /ModDate <C7112233440066778899AABBCCDDEEFF>>>\nendobj\n");
                break;
            case "objects that look like encryption dictionaries":
                for (int i = 0; i < count; i++) file.Append($"{i + 10} 0 obj\n<</Filter /Standard /V 5 /R 6 /O (o) /U (u) /P -4>>\nendobj\n");
                expected = "The file is encrypted";
                break;
            default:
                // 400 files, each a protected one that lost its end and holds the next in the data of a stream.
                string inner = "";
                for (int i = 0; i < 400; i++)
                    inner = $"{i + 10} 0 obj\n<</Title <C7112233440066778899AABBCCDDEEFF>>>\nendobj\n{i + 1000} 0 obj\n{RawPdf.Stream("/Type /EmbeddedFile", Encoding.Latin1.GetBytes(inner))}\nendobj\n";
                file.Append(inner);
                break;
        }
        byte[] bytes = Encoding.Latin1.GetBytes(file.ToString());
        string? refusal = Bounded(bytes, 40 + 60 * bytes.Length / (1 << 20));
        if (expected is null) Assert.Null(refusal);
        else Assert.StartsWith(expected, refusal);
    }

    [Fact]
    public static void LookingAtStringsAndStreamsTakesLittleBesideTheRebuild()
    {
        // The same file with and without a trailer: with one, nothing is judged.
        var made = new StringBuilder(Text(WithoutTable((1, "<</Type /Catalog /Pages 2 0 R>>"), (2, Pages), (3, PageOf(200)))));
        byte[] packed = Packed(Encoding.Latin1.GetBytes("BT /F1 12 Tf 20 20 Td (Readable) Tj ET"));
        for (int i = 0; i < 2000; i++)
            made.Append($"{2 * i + 10} 0 obj\n<</Title (A title) /CreationDate (D:20240102030405) /Producer (A program)>>\nendobj\n{2 * i + 11} 0 obj\n{RawPdf.Stream("/Filter /FlateDecode", packed)}\nendobj\n");
        byte[] without = Encoding.Latin1.GetBytes(made.ToString()), with = without.Then("trailer\n<</Root 1 0 R /Size 5000>>\n");
        Equal("200", Widths(PdfDocument.Open(without)));
        double ratio = ThreadCpu.Ratio(() => PdfDocument.Open(without), () => PdfDocument.Open(with));
        InTime(ratio < 1.25, $"it took {ratio:0.00} times as long as with a trailer");
    }
}
