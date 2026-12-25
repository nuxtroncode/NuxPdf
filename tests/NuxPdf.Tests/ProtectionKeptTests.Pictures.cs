using System.Text;
using NuxPdf;
using NuxPdf.Objects;
using NuxPdf.Imaging;
using Xunit;
using static TestSupport;

/// <summary>Pictures with a palette in protected files (NUXPDF-68).</summary>
public static partial class ProtectionKeptTests
{
    [Fact]
    public static void NoPalettePictureTakesMoreRoomInAProtectedFileThanItDidBefore()
    {
        // The palette of a picture is a string, and AES makes a string longer; it also fills data up to sixteen bytes. The
        // pictures are those that can only just be held with their palette, and those that just cannot. Each is put into a
        // file without protection, one NuxPdf protects, and one it opened with every kind of protection it keeps, also where the
        // strings are protected in another way than the data; and into the same file with the picture as it was before.
        var files = new List<(string Name, Func<PdfDocument> Open)>
        {
            ("no protection", () => new PdfDocument()),
            ("protected by NuxPdf", () => { var doc = new PdfDocument(); doc.Security.Encrypt(User, Owner); return doc; }),
        };
        void Kept(string name, byte[] file) => files.Add((name, () => PdfDocument.Open(file, Owner)));
        foreach (var kind in Kinds) Kept(kind.Name, Protected(kind));
        Kept("strings by AES, data by RC4", Protected(KindNamed("RC4 128, version 4"), new Options(StringsBy: "AESV2")));
        Kept("strings by RC4, data by AES", Protected(KindNamed("AES-128"), new Options(StringsBy: "V2")));
        Kept("strings by AES, data as it is", Protected(KindNamed("AES-128"), new Options(EncryptStreams: false)));

        var least = files.ToDictionary(file => file.Name, _ => long.MaxValue);
        int own = 0;
        foreach (var (what, png, isOwn) in PalettePictureTests.AtTheEdge())
        {
            var image = PdfImage.FromBytes(png);
            var before = PngReader.Read(png, PdfImageOptions.Default, asBefore: true);
            foreach (var (name, open) in files)
            {
                var doc = open();
                var page = doc.AddPage(new PageSize(300, 300));
                page.Graphics.DrawImage(image, 0, 0, 300, 200);
                long now = PictureObject(doc.ToArray());
                var stream = (PdfStream)page.Dictionary.GetDict("Resources")!.GetDict("XObject")!.Entries.Values.Single().Resolve();
                Equal(isOwn, stream.Dictionary.Get("ColorSpace") is PdfArray, $"{name}, {what}: which of the two forms");
                if (!isOwn) continue;
                own++;
                stream.RawData = before.Pixels;
                stream.Dictionary.Set("ColorSpace", "DeviceRGB");
                stream.Dictionary.Set("BitsPerComponent", 8L);
                stream.Dictionary.Remove("DecodeParms");
                long saved = PictureObject(doc.ToArray()) - now;
                True(saved >= 0, $"{name}, {what}: {-saved} bytes larger than before");
                least[name] = Math.Min(least[name], saved);
            }
        }
        // What is asked for is what the worst case takes, and no more. There one byte is saved, or none where AES fills the
        // data up; and 64 more where the strings are not longer. (With data by AES and strings that are not, smaller pictures
        // come out up to fifteen bytes below that.)
        least["strings by RC4, data by AES"] = Math.Max(least["strings by RC4, data by AES"], 64);
        Equal("65 0 65 65 65 0 0 0 1 64 1", string.Join(" ", files.Select(file => least[file.Name])), "the least that is saved");
        True(own > 300, $"sanity: {own} files");
    }

    /// <summary>
    /// How long the one picture of a saved file is there: from its number to the end of its data. (Not the file: its
    /// date and the places of its objects are compressed, and come to a few bytes more or fewer.)
    /// </summary>
    internal static long PictureObject(byte[] file)
    {
        int words = file.AsSpan().IndexOf("/Subtype /Image"u8), start = file.AsSpan(0, words).LastIndexOf(" 0 obj"u8), data = words + file.AsSpan(words).IndexOf("stream\n"u8);
        string length = Encoding.Latin1.GetString(file, words, data - words).Split("/Length ")[1].Split('>', ' ')[0];
        return data - start + int.Parse(length, System.Globalization.CultureInfo.InvariantCulture);
    }
}
