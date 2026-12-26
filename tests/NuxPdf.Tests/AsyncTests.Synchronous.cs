using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

#pragma warning disable xUnit1051

// Save(path) and SaveRtf(path) follow the rule of SaveAsync(path) (NUXPDF-120). What holds for both is tested in
// AsyncTests.Files.cs, for both; here is what is particular to the synchronous methods.
public static partial class AsyncTests
{
    /// <summary>The three synchronous methods, with the hook that wraps the file, and a check of the file they made. Each writes more than one chunk.</summary>
    private static (string Name, Action<string, Func<Stream, Stream>?> Save, Func<byte[], bool> IsWhole)[] SynchronousSaves()
    {
        PdfDocument large = Large();
        Document flow = Flow(paragraphs: 3000);
        large.Reproducible = true;
        byte[] pdf = large.ToArray(), rtf = System.Text.Encoding.ASCII.GetBytes(flow.ToRtf());
        int pages = flow.Render().Pages.Count;
        return new (string, Action<string, Func<Stream, Stream>?>, Func<byte[], bool>)[]
        {
            ("PdfDocument.Save", large.SaveToFile, file => file.AsSpan().SequenceEqual(pdf)),
            ("Document.Save", flow.SaveToFile, file => file.AsSpan().TrimEnd("\r\n"u8).EndsWith("%%EOF"u8) && PdfDocument.Open(file).Pages.Count == pages),
            ("Document.SaveRtf", flow.SaveRtfToFile, file => file.AsSpan().SequenceEqual(rtf)),
        };
    }

    /// <summary>Passes synchronous writes on, refuses asynchronous ones, and calls something after each write and flush.</summary>
    private sealed class SyncOnlyStream(Stream inner, Action<long> afterWrite, Action? afterFlush = null) : Stream
    {
        private long _written;
        public override void Write(ReadOnlySpan<byte> buffer) { inner.Write(buffer); afterWrite(_written += buffer.Length); }
        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));
        public override void Flush() { inner.Flush(); afterFlush?.Invoke(); }
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) => throw new InvalidOperationException("asynchronous");
        public override Task FlushAsync(CancellationToken cancellationToken) => throw new InvalidOperationException("asynchronous");
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }

    [Fact]
    public static void ASynchronousSaveThatFailsLeavesTheFileAsItWas()
    {
        using var folder = new Folder();
        string path = folder["report.pdf"];
        foreach (var (name, save, _) in SynchronousSaves())
            foreach (bool existed in new[] { true, false })
                foreach (string when in new[] { "before the first write", "after the first chunk", "after the last byte", "at the flush" })
                {
                    byte[] old = existed ? Existing(path) : Array.Empty<byte>();
                    long written = 0;
                    static void Fail() => throw new IOException("There is not enough space on the disk.");
                    var full = Assert.Throws<IOException>(() => save(path, file =>
                    {
                        if (when == "before the first write") Fail();
                        return new SyncOnlyStream(file, so =>
                        {
                            written = so;
                            if (when == "after the first chunk" || when == "after the last byte" && so % PdfDocument.ChunkSize != 0) Fail();
                        }, () => { if (when == "at the flush") Fail(); });
                    }));
                    Equal("There is not enough space on the disk.", full.Message, $"{name}, {when}");
                    True(when switch { "before the first write" => written == 0, "after the first chunk" => written == PdfDocument.ChunkSize, _ => written > PdfDocument.ChunkSize }, $"{name}, {when}: {written} bytes were written by then");
                    if (existed) Unchanged(path, old, $"{name}, {when}");
                    Equal(existed ? "report.pdf" : "", folder.Files, $"{name}, {when}: the files in the folder");
                    File.Delete(path);
                }
    }

    [Fact]
    public static void ASynchronousSaveMakesANewFileAndReplacesALongerOneWhole()
    {
        using var folder = new Folder();
        string path = folder["report.pdf"];
        foreach (var (name, save, isWhole) in SynchronousSaves())
        {
            foreach (bool existed in new[] { false, true })
            {
                if (existed) Existing(path, 5_000_000);
                string temporary = "";
                bool asynchronous = true;
                save(path, WhileEmpty(path, made => temporary = made) + (file => { asynchronous = ((FileStream)file).IsAsync; return file; }));
                True(!asynchronous, $"{name}: the file is open for synchronous writing");
                True(isWhole(File.ReadAllBytes(path)), $"{name}: exactly the bytes of the document (a file was there: {existed})");
                Equal("report.pdf", folder.Files, $"{name}: the files in the folder");
            }
            File.Delete(path);
        }
    }

    /// <summary>
    /// A synchronous save does all of its work on the thread of its caller. One that waited for work on another
    /// thread or in the caller's synchronization context could wait for ever.
    /// </summary>
    [Fact]
    public static void ASynchronousSaveRunsOnTheThreadOfItsCaller()
    {
        using var folder = new Folder();
        var before = SynchronizationContext.Current;
        var context = new RecordingContext();
        foreach (var (name, save, _) in SynchronousSaves())
            foreach (bool existed in new[] { false, true })
            {
                string path = folder[name + ".pdf"];
                int caller = Environment.CurrentManagedThreadId;
                var threads = new HashSet<int>();
                SynchronizationContext.SetSynchronizationContext(context);
                try { save(path, file => new SyncOnlyStream(file, _ => threads.Add(Environment.CurrentManagedThreadId), () => threads.Add(Environment.CurrentManagedThreadId))); }
                finally { SynchronizationContext.SetSynchronizationContext(before); }
                Equal(caller, threads.Single(), $"{name}: the thread that writes");
                True(File.Exists(path), $"{name}: the file is there when the call returns");
            }
        Equal(0, context.Posts, "work posted to the caller's synchronization context");
    }

    [Fact]
    public static void ASynchronousSaveOverTheFileThatWasOpenedWorksAgainAndAgain()
    {
        using var folder = new Folder();
        string path = folder["form.pdf"];
        File.Copy(Asset("form.pdf"), path);
        var doc = PdfDocument.Open(path);
        int pages = doc.Pages.Count;
        for (int round = 1; round <= 3; round++)
        {
            doc.AddPage().Graphics.DrawString($"Round {round}", new PdfFont(PdfFontFace.Helvetica, 12), PdfColor.Black, 72, 72);
            doc.Info.Title = $"Round {round}";
            doc.Save(path);
            var saved = PdfDocument.Open(path);
            Equal(pages + round, saved.Pages.Count, $"pages after round {round}");
            Equal($"Round {round}", saved.Info.Title);
        }
        Equal("form.pdf", folder.Files, "the files in the folder");
    }

    /// <summary>What is wrong with the document or the path is said before a file is touched.</summary>
    [Fact]
    public static void ASynchronousSaveThatIsRefusedTouchesNoFile()
    {
        using var folder = new Folder();
        string path = folder["report.pdf"];
        byte[] old = Existing(path);
        var locked = Drawn();
        locked.Security.Encrypt("user", "owner");
        var asUser = PdfDocument.Open(locked.ToArray(), "user");
        asUser.Info.Title = "Changed";   // without the owner password, anything but the values of form fields is refused
        Func<Stream, Stream> noFile = _ => throw new InvalidDataException("a file was made");
        Assert.Throws<PdfPasswordException>(() => asUser.SaveToFile(path, noFile));
        Assert.Throws<PdfPasswordException>(() => asUser.Save(path));
        var broken = Flow();
        broken.Sections.Add(null!);
        Assert.Throws<InvalidOperationException>(() => broken.SaveToFile(path, noFile));
        Assert.Throws<InvalidOperationException>(() => broken.SaveRtfToFile(path, noFile));
        Unchanged(path, old, "a save that was refused");
        Equal("report.pdf", folder.Files, "the files in the folder");

        // The path is looked at first, before the document is laid out.
        foreach (var save in new Action<string>[] { path => asUser.Save(path), path => broken.Save(path), path => broken.SaveRtf(path) })
        {
            Equal("path", Assert.Throws<ArgumentNullException>(() => save(null!)).ParamName, "a null path");
            Equal("path", Assert.Throws<ArgumentException>(() => save("")).ParamName, "an empty path");
        }
    }
}
