using System.Text;
using NuxPdf;
using NuxPdf.IO;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// NUXPDF-192. Objects are added to a file after its own bytes, none of which changes: every object that was not named
/// is as it was, and whatever reads the file finds the new ones.
/// </summary>
public static class AppendedFileTests
{
    private static byte[] Document(bool packed, Action<PdfDocument>? change = null)
    {
        var doc = new PdfDocument { CompressObjects = packed };
        for (int i = 0; i < 3; i++) doc.AddPage().Graphics.DrawString("Page " + i, new PdfFont(PdfFontFace.Helvetica, 12), PdfColor.Black, 50, 50);
        doc.Info.Title = "Before";
        change?.Invoke(doc);
        return doc.ToArray();
    }

    private static PdfReader Read(byte[] file, string password = "") => new(file, password, new PdfWarningLog(strict: true));

    /// <summary>The file with an entry in its catalog that leads to a new dictionary and a new stream.</summary>
    private static byte[] Added(byte[] file, string password = "", Action<PdfReader, List<PdfRef>>? change = null)
    {
        var reader = Read(file, password);
        var root = (PdfRef)reader.Trailer["Root"]!;
        var stream = PdfStream.Create("the data"u8.ToArray());
        ((PdfDictionary)root.Value)["Added"] = new PdfRef(new PdfDictionary { ["Text"] = PdfString.FromText("the text"), ["Data"] = new PdfRef(stream) });
        var changed = new List<PdfRef> { root };
        change?.Invoke(reader, changed);
        var to = new MemoryStream();
        PdfOutput.Append(to, reader, changed);
        return to.ToArray();
    }

    private static byte[] AsWritten(PdfReader reader, int number)
    {
        var to = new MemoryStream();
        reader.GetRef(number).Value.Write(PdfOutput.ForComparing(to, reader));
        return to.ToArray();
    }

    public static TheoryData<string, byte[], string> Files => new()
    {
        { "a classic table", Document(packed: false), "" },
        { "a cross-reference stream", Document(packed: true), "" },
        { "AES-256", Document(packed: true, doc => doc.Security.Encrypt("user", "owner")), "user" },
        { "a file that does not end with a line", Document(packed: false).AsSpan().TrimEnd((byte)'\n').ToArray(), "" },
        { "an object of another generation", OfAGeneration(), "" },
    };

    /// <summary>A file whose object 3, the page, is of the second generation.</summary>
    private static byte[] OfAGeneration()
    {
        string file = Encoding.Latin1.GetString(RawPdf.Build("/Root 1 0 R", "<</Type /Catalog /Pages 2 0 R>>", "<</Type /Pages /Kids [3 1 R] /Count 1>>", "<</Type /Page /Parent 2 0 R /MediaBox [0 0 99 99] /Resources <<>>>>"));
        int at = file.IndexOf("3 0 obj", StringComparison.Ordinal);
        return Encoding.Latin1.GetBytes(file.Replace("3 0 obj", "3 1 obj").Replace($"{at:D10} 00000 n", $"{at:D10} 00001 n"));
    }

    [Theory]
    [MemberData(nameof(Files))]
    public static void WhatIsAddedComesAfterTheBytesOfTheFileAndNothingElseChanges(string what, byte[] before, string password)
    {
        byte[] after = Added(before, password);
        if (password.Length == 0) TestOutput.Record(after);
        True(after.AsSpan().StartsWith(before), what + ": the bytes of the file are not at the beginning");
        True(after[before.Length - 1] == '\n' || after[before.Length] == '\n', what + ": what is added begins on a line of its own");
        PdfReader old = Read(before, password), now = Read(after, password);
        int size = (int)((PdfNumber)old.Trailer["Size"]!).AsLong, root = ((PdfRef)old.Trailer["Root"]!).Number;
        for (int number = 1; number < size; number++)
            Equal(number != root, AsWritten(old, number).AsSpan().SequenceEqual(AsWritten(now, number)), $"{what}: object {number} is the same");
        var added = now.Trailer.GetDict("Root")!.GetDict("Added")!;
        Equal("the text", ((PdfString)added.Get("Text")!).ToText(), what);
        Equal("the data", Encoding.ASCII.GetString(((PdfStream)added.Get("Data")!).Decode()), what);
        Equal(old.LastTableIsStream, now.LastTableIsStream, what + ": a table of the same kind");
        Equal(old.LastTableAt, ((PdfNumber)now.Trailer["Prev"]!).AsLong, what + ": the table before");
        if (old.Trailer.GetArray("ID") is { } id)
            True(((PdfString)id[0]).Bytes.AsSpan().SequenceEqual(((PdfString)now.Trailer.GetArray("ID")![0]).Bytes), what + ": the first identifier");
        // Once more on top, and opened as a program does.
        byte[] twice = Added(after, password);
        True(twice.AsSpan().StartsWith(after), what + ": added to twice");
        Equal(PdfDocument.Open(before, password).Pages.Count, PdfDocument.Open(twice, new PdfOpenOptions { Password = password, Strict = true }).Pages.Count, what + ": pages");
    }

    [Fact]
    public static void AChangedObjectKeepsItsGeneration()
    {
        byte[] before = OfAGeneration();
        byte[] after = Added(before, change: (reader, changed) =>
        {
            var page = (PdfRef)reader.Trailer.GetDict("Root")!.GetDict("Pages")!.GetArray("Kids")!.Items[0];
            ((PdfDictionary)page.Value).Set("Rotate", 90L);
            changed.Add(page);
            changed.Add((PdfRef)reader.Trailer.GetDict("Root")!["Pages"]!);
        });
        string added = Encoding.Latin1.GetString(after)[before.Length..];
        True(added.Contains("\n3 1 obj\n") && added.Contains("[3 1 R]") && added.Contains(" 00001 n \n"), added);
        Equal(90, PdfDocument.Open(after, new PdfOpenOptions { Strict = true }).Pages[0].Rotation, "the page:");
    }

    private static string Refused(byte[] file, string password = "") => Assert.Throws<PdfNotSupportedException>(() => Added(file, password)).Message;

    private static byte[] Replaced(byte[] file, string from, string to)
    {
        string text = Encoding.Latin1.GetString(file);
        Assert.Contains(from, text);
        Equal(from.Length, to.Length, "the length of what is replaced");
        return Encoding.Latin1.GetBytes(text.Replace(from, to));
    }

    [Fact]
    public static void AFileWhoseTableCannotBeBuiltOnIsRefused()
    {
        string[] objects = ["<</Type /Catalog /Pages 2 0 R>>", "<</Type /Pages /Kids [3 0 R] /Count 1>>", "<</Type /Page /Parent 2 0 R /MediaBox [0 0 99 99]>>", "(hidden)"];
        byte[] file = RawPdf.Build("/Root 1 0 R", objects);
        Added(file);
        Assert.Contains("(/Size)", Refused(Replaced(file, "/Size 5", "/Sizf 5")));
        // The number of a new object could be that of one which the file hides.
        Assert.Contains("it has an object 4", Refused(Replaced(file, "/Size 5", "/Size 4")));
        Assert.Contains("more objects than the format allows", Refused(RawPdf.Build("/Root 1 0 R /Size 8388608", objects)));
    }

    /// <summary>What is added has to be protected as the file is, and an object of another generation or an attachment under another filter would not be.</summary>
    [Fact]
    public static void AProtectionThatCannotBeWrittenIsRefused()
    {
        string file = Encoding.Latin1.GetString(Document(packed: false, doc => doc.Security.Encrypt("", "owner")));
        Assert.Contains("attachments go by another crypt filter", Refused(Encoding.Latin1.GetBytes(file.Replace("/Length 256", "/EFF /Identity").Replace("/AuthEvent /DocOpen", "/AuthEvent /DocOp"))));
        int number = ((PdfRef)Read(Encoding.Latin1.GetBytes(file)).Trailer["Root"]!).Number, at = file.IndexOf($"\n{number} 0 obj", StringComparison.Ordinal) + 1;
        string other = file.Replace($"\n{number} 0 obj", $"\n{number} 1 obj").Replace($"{at:D10} 00000 n", $"{at:D10} 00001 n").Replace($"/Root {number} 0 R", $"/Root {number} 1 R");
        Assert.Contains("generation 1", Refused(Encoding.Latin1.GetBytes(other)));
    }

    [Fact]
    public static void RoomIsInOnePlace()
    {
        var room = new PdfRoom(5);
        var to = new MemoryStream();
        var output = PdfOutput.ForComparing(to, Read(Document(packed: false)));
        room.Write(output);
        Equal("     ", Encoding.ASCII.GetString(to.ToArray()));
        Equal(0L, room.At);
        Assert.Throws<InvalidOperationException>(() => room.Write(output));
    }

    [Fact]
    public static void ADamagedFileIsReadStrictlyAndSoNotAddedTo()
    {
        byte[] file = Document(packed: false);
        foreach (byte[] damaged in new[] { file[..^40], [.. "junk\n"u8, .. file], Replaced(file, "startxref", "startxxxx"),
            RawPdf.Build("/Root <</Type /Catalog /Pages 1 0 R>>", "<</Type /Pages /Kids [2 0 R] /Count 1>>", "<</Type /Page /Parent 1 0 R /MediaBox [0 0 99 99]>>") })
            Assert.Throws<PdfFormatException>(() => Added(damaged));
    }

    [Fact]
    public static void WhatTheFileDoesNotKnowIsNotWritten()
    {
        byte[] file = Document(packed: false);
        PdfRef foreign = (PdfRef)Read(file).Trailer["Root"]!;
        Assert.Throws<InvalidOperationException>(() => Added(file, change: (_, changed) => changed.Add(foreign)));
        // An object of another file, met on the way.
        Assert.ThrowsAny<Exception>(() => Added(file, change: (reader, _) => reader.Trailer.GetDict("Root")!["Other"] = foreign));
    }
}
