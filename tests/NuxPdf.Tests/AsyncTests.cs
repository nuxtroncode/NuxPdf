using System.Text;
using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

// The methods are called as an application calls them, mostly without a token: the default is part of what is
// tested. The tests about cancellation pass tokens of their own.
#pragma warning disable xUnit1051

/// <summary>
/// Asynchronous open and save (NUXPDF-37). ASP.NET Core refuses synchronous reads of a request body and synchronous
/// writes to a response body, so these tests read and write through <see cref="AsyncOnlyStream"/>, which refuses
/// them in the same way.
/// </summary>
public static partial class AsyncTests
{
    /// <summary>
    /// A stream that refuses synchronous I/O, as the request and response bodies of ASP.NET Core do when
    /// <c>AllowSynchronousIO</c> is false: every synchronous read, write, flush and copy throws
    /// <see cref="InvalidOperationException"/>, and so does a synchronous dispose while written data has not been
    /// flushed. It can be made unable to seek (its length then throws) and to give few bytes per read.
    /// </summary>
    private sealed class AsyncOnlyStream : Stream
    {
        private readonly Stream _inner;
        private readonly bool _canRead, _canWrite, _canSeek;
        private readonly int _bytesPerRead;
        private int _unflushed;

        public AsyncOnlyStream(Stream? inner = null, bool canRead = true, bool canWrite = true, bool canSeek = true, int bytesPerRead = int.MaxValue)
        {
            _inner = inner ?? new MemoryStream();
            (_canRead, _canWrite, _canSeek, _bytesPerRead) = (canRead, canWrite, canSeek, bytesPerRead);
        }

        public static AsyncOnlyStream Holding(byte[] data, bool canSeek = true, int bytesPerRead = int.MaxValue) =>
            new(new MemoryStream(data, writable: false), canWrite: false, canSeek: canSeek, bytesPerRead: bytesPerRead);

        /// <summary>Called after each write with the number of bytes written so far.</summary>
        public Action<long>? AfterWrite { get; init; }
        /// <summary>Called after the flush.</summary>
        public Action? AfterFlush { get; init; }
        /// <summary>How long each write takes.</summary>
        public TimeSpan WriteDelay { get; init; }
        public long Written { get; private set; }
        public int Writes { get; private set; }
        public int Reads { get; private set; }
        public int Flushes { get; private set; }
        public byte[] ToArray() => ((MemoryStream)_inner).ToArray();

        private static InvalidOperationException Refused(string what) =>
            new($"Synchronous operations are disallowed. Call {what}Async or set AllowSynchronousIO to true instead.");

        public override bool CanRead => _canRead;
        public override bool CanWrite => _canWrite;
        public override bool CanSeek => _canSeek;
        public override long Length => _canSeek ? _inner.Length : throw new NotSupportedException("This stream does not know its length.");
        public override long Position
        {
            get => _canSeek ? _inner.Position : throw new NotSupportedException("This stream cannot seek.");
            set { if (!_canSeek) throw new NotSupportedException("This stream cannot seek."); _inner.Position = value; }
        }
        public override long Seek(long offset, SeekOrigin origin) => _canSeek ? _inner.Seek(offset, origin) : throw new NotSupportedException("This stream cannot seek.");
        public override void SetLength(long value) => throw new NotSupportedException();

        public override int Read(byte[] buffer, int offset, int count) => throw Refused("Read");
        public override int Read(Span<byte> buffer) => throw Refused("Read");
        public override int ReadByte() => throw Refused("Read");
        public override void Write(byte[] buffer, int offset, int count) => throw Refused("Write");
        public override void Write(ReadOnlySpan<byte> buffer) => throw Refused("Write");
        public override void WriteByte(byte value) => throw Refused("Write");
        public override void Flush() => throw Refused("Flush");
        public override void CopyTo(Stream destination, int bufferSize) => throw Refused("CopyTo");

        /// <summary>Called after each read with the number of reads so far.</summary>
        public Action<int>? AfterRead { get; init; }
        /// <summary>
        /// Does not look at the token it is given, as many streams do not: then only the library's own checks
        /// between chunks can stop it.
        /// </summary>
        public bool IgnoresToken { get; init; }
        /// <summary>Every token the stream was given, by ReadAsync, WriteAsync or FlushAsync.</summary>
        public List<(string Call, CancellationToken Token)> Tokens { get; } = new();

        private void Given(string call, CancellationToken token)
        {
            lock (Tokens) Tokens.Add((call, token));
            if (!IgnoresToken) token.ThrowIfCancellationRequested();
        }

        /// <summary>
        /// Which calls return before their work is done: the call ("ReadAsync", "WriteAsync" or "FlushAsync") and how
        /// many of that kind there have been, counting this one. The others complete at once. Unset, reads and writes
        /// return before their work is done and flushes complete at once.
        /// </summary>
        public Func<string, int, bool>? SuspendsAt { get; init; }
        private int _readCalls, _writeCalls, _flushCalls;

        // Returns to the caller before the work is done, without a synchronization context of its own, so the tests
        // that look for posts to one see only what the library posts.
        private async ValueTask Later(string call, int n, TimeSpan delay)
        {
            if (delay > TimeSpan.Zero) await Task.Delay(delay).ConfigureAwait(false);
            else if (SuspendsAt?.Invoke(call, n) ?? call != "FlushAsync") await Task.Run(static () => { }).ConfigureAwait(false);
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (!_canRead) throw new NotSupportedException("This stream cannot be read.");
            Given("ReadAsync", cancellationToken);
            await Later("ReadAsync", ++_readCalls, TimeSpan.Zero).ConfigureAwait(false);
            int read = await _inner.ReadAsync(buffer[..Math.Min(buffer.Length, _bytesPerRead)], CancellationToken.None).ConfigureAwait(false);
            Reads++;
            AfterRead?.Invoke(Reads);
            return read;
        }

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (!_canWrite) throw new NotSupportedException("This stream cannot be written to.");
            Given("WriteAsync", cancellationToken);
            await Later("WriteAsync", ++_writeCalls, WriteDelay).ConfigureAwait(false);
            if (!IgnoresToken) cancellationToken.ThrowIfCancellationRequested();
            await _inner.WriteAsync(buffer, CancellationToken.None).ConfigureAwait(false);
            Writes++;
            Written += buffer.Length;
            _unflushed += buffer.Length;
            AfterWrite?.Invoke(Written);
        }

        public override async Task FlushAsync(CancellationToken cancellationToken)
        {
            Given("FlushAsync", cancellationToken);
            await Later("FlushAsync", ++_flushCalls, TimeSpan.Zero).ConfigureAwait(false);
            await _inner.FlushAsync(CancellationToken.None).ConfigureAwait(false);
            Flushes++;
            _unflushed = 0;
            AfterFlush?.Invoke();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _unflushed > 0) throw Refused("Flush");
            base.Dispose(disposing);
        }

        public override async ValueTask DisposeAsync()
        {
            if (_unflushed > 0) await FlushAsync(CancellationToken.None);
            Dispose();
        }
    }

    // ---- documents ------------------------------------------------------------------------------

    private static readonly DateTimeOffset Fixed = new(2026, 12, 13, 9, 30, 0, TimeSpan.Zero);

    private static PdfDocument Drawn(string text = "Drawn on a page")
    {
        var doc = new PdfDocument();
        doc.Info.Title = "Drawn";
        doc.Info.CreationDate = Fixed;
        doc.Info.ModificationDate = Fixed;
        doc.AddPage().Graphics.DrawString(text, new PdfFont(PdfFontFace.Helvetica, 12), PdfColor.Black, 72, 72);
        return doc;
    }

    private static PdfDocument OpenedAndChanged()
    {
        var doc = PdfDocument.Open(File.ReadAllBytes(Asset("form.pdf")));
        doc.Info.Title = "Changed";
        doc.Info.ModificationDate = Fixed;
        doc.Pages[0].Graphics.DrawString("Stamped", new PdfFont(PdfFontFace.Helvetica, 20), PdfColor.Red, 100, 100);
        doc.AddPage().Graphics.DrawString("Added", new PdfFont(PdfFontFace.Helvetica, 12), PdfColor.Black, 72, 72);
        return doc;
    }

    private static Document Flow(string text = "A flow document", int paragraphs = 3)
    {
        var doc = new Document { Title = "Flow" };
        var section = doc.AddSection();
        section.AddHeading(text);
        for (int i = 0; i < paragraphs; i++) section.AddParagraph($"{text}, paragraph {i + 1}.");
        return doc;
    }

    /// <summary>
    /// A file of several hundred kilobytes: many chunks. Random digits do not compress much. Its dates are set, so
    /// that every save of it has the same length: a date is in a compressed part of the file, and a save a second
    /// later could otherwise be a byte longer or shorter.
    /// </summary>
    private static PdfDocument Large(string? mark = null)
    {
        var doc = new PdfDocument();
        doc.Info.CreationDate = Fixed;
        doc.Info.ModificationDate = Fixed;
        var font = new PdfFont(PdfFontFace.Helvetica, 8);
        var random = new Random(37);
        for (int p = 0; p < 60; p++)
        {
            var g = doc.AddPage().Graphics;
            if (p == 0 && mark is not null) g.DrawString(mark, font, PdfColor.Black, 20, 10);
            for (int line = 0; line < 80; line++)
            {
                var digits = new StringBuilder();
                for (int i = 0; i < 100; i++) digits.Append((char)('0' + random.Next(10)));
                g.DrawString(digits.ToString(), font, PdfColor.Black, 20, 20 + line * 9);
            }
        }
        return doc;
    }

    // ---- comparing two saves ----------------------------------------------------------------------

    private static string Latin1(byte[] file) => Encoding.Latin1.GetString(file);

    /// <summary>The file with the hexadecimal digits of its identifier made zeros: every save makes a new one.</summary>
    private static string WithoutIdentifier(byte[] file)
    {
        string text = Latin1(file);
        var id = Regex.Matches(text, @"/ID\s*\[\s*<([0-9A-Fa-f]+)>\s*<([0-9A-Fa-f]+)>\s*\]");
        True(id.Count >= 1, "the file has an identifier");
        foreach (Match match in id)
            foreach (string hex in new[] { match.Groups[1].Value, match.Groups[2].Value }.Distinct())
                text = text.Replace(hex, new string('0', hex.Length), StringComparison.Ordinal);
        return text;
    }

    private static string Dates(byte[] file)
    {
        var info = PdfDocument.Open(file).Info;
        return $"{info.CreationDate:O} {info.ModificationDate:O}";
    }

    /// <summary>
    /// Saves the same document synchronously and asynchronously and holds the files against each other, byte
    /// for byte apart from the identifier. A flow document gets the time of saving as its dates, to the second, so
    /// a pair of saves that falls on two sides of a second is made again.
    /// </summary>
    private static async Task SameAsSynchronous(Func<byte[]> saveSynchronously, Func<Task<byte[]>> saveAsynchronously, string what)
    {
        for (int attempt = 0; ; attempt++)
        {
            byte[] expected = saveSynchronously();
            byte[] actual = await saveAsynchronously();
            if (Dates(expected) != Dates(actual) && attempt < 5) continue;
            Equal(Dates(expected), Dates(actual), what + ": dates");
            Equal(expected.Length, actual.Length, what + ": length");
            True(WithoutIdentifier(expected) == WithoutIdentifier(actual), what + ": the asynchronous save writes the bytes of the synchronous one");
            return;
        }
    }

    private static byte[] Synchronous(Action<Stream> save)
    {
        var stream = new MemoryStream();
        save(stream);
        return stream.ToArray();
    }

    private static async Task<byte[]> Asynchronous(Func<Stream, Task> save)
    {
        var stream = new AsyncOnlyStream();
        await save(stream);
        True(stream.Writes >= 1 && stream.Flushes == 1, "written and flushed asynchronously");
        // Everything was flushed, so a synchronous dispose, which the stream refuses while data waits, works.
        stream.Dispose();
        return stream.ToArray();
    }

    // ---- the tests ---------------------------------------------------------------------------------

    [Fact]
    public static async Task TheTestStreamRefusesSynchronousIO()
    {
        // Otherwise the tests below would prove nothing.
        Throws<InvalidOperationException>(() => Drawn().Save(new AsyncOnlyStream()));
        Throws<InvalidOperationException>(() => Flow().Save(new AsyncOnlyStream()));
        Throws<InvalidOperationException>(() => PdfDocument.Open(AsyncOnlyStream.Holding(Drawn().ToArray())));
        Throws<InvalidOperationException>(() => AsyncOnlyStream.Holding(new byte[10]).CopyTo(new MemoryStream()));
        Throws<InvalidOperationException>(() => new AsyncOnlyStream().Flush());
        Throws<InvalidOperationException>(() => new AsyncOnlyStream().WriteByte(1));
        Throws<InvalidOperationException>(() => AsyncOnlyStream.Holding(new byte[10]).ReadByte());
        var unflushed = new AsyncOnlyStream();
        await unflushed.WriteAsync(new byte[3], TestContext.Current.CancellationToken);
        Throws<InvalidOperationException>(() => unflushed.Dispose());
        Throws<NotSupportedException>(() => _ = AsyncOnlyStream.Holding(new byte[10], canSeek: false).Length);
    }

    [Fact]
    public static async Task ANewDocumentIsSavedAsynchronouslyAsItIsSynchronously()
    {
        await SameAsSynchronous(() => Synchronous(s => Drawn().Save(s)), () => Asynchronous(s => Drawn().SaveAsync(s, TestContext.Current.CancellationToken)), "a new document");
        // A protected file has keys and salts of its own each time, so it is only checked to open.
        var protectedDoc = Drawn();
        protectedDoc.Security.Encrypt("open-me", "change-me", PdfPermissions.Print);
        var opened = PdfDocument.Open(await Asynchronous(s => protectedDoc.SaveAsync(s)), "change-me");
        True(opened.Security.WasEncrypted && opened.Security.HasOwnerAccess, "the protected file opens with its owner password");
    }

    [Fact]
    public static async Task AnOpenedAndChangedDocumentIsSavedAsynchronouslyAsItIsSynchronously()
    {
        await SameAsSynchronous(() => Synchronous(s => OpenedAndChanged().Save(s)), () => Asynchronous(s => OpenedAndChanged().SaveAsync(s)), "an opened and changed document");
        var back = PdfDocument.Open(await Asynchronous(s => OpenedAndChanged().SaveAsync(s)));
        Equal("Changed", back.Info.Title);
        Equal(3, back.Pages.Count, "the two pages of form.pdf and the one added");
        True(back.Form is { Fields.Count: > 0 }, "the form is still there");
    }

    [Fact]
    public static async Task AFlowDocumentIsSavedAsynchronouslyAsItIsSynchronously()
    {
        var doc = Flow();
        await SameAsSynchronous(() => Synchronous(doc.Save), () => Asynchronous(s => doc.SaveAsync(s)), "a flow document");
    }

    [Fact]
    public static async Task ALargeDocumentIsWrittenInChunks()
    {
        var doc = Large();
        doc.Info.CreationDate = Fixed;
        doc.Info.ModificationDate = Fixed;
        var stream = new AsyncOnlyStream();
        await doc.SaveAsync(stream);
        byte[] file = stream.ToArray();
        True(file.Length > 3 * PdfDocument.ChunkSize, $"the file is several chunks long: {file.Length} bytes");
        Equal((file.Length + PdfDocument.ChunkSize - 1) / PdfDocument.ChunkSize, stream.Writes, "one write for each chunk");
        Equal(WithoutIdentifier(doc.ToArray()), WithoutIdentifier(file), "the bytes of a synchronous save");
    }

    [Fact]
    public static async Task TheStreamStaysOpenAndEndsWhereTheFileEnds()
    {
        // As with Save(Stream): writing starts where the stream is, and the stream is not closed.
        byte[] before = Encoding.ASCII.GetBytes("before");
        foreach (bool synchronous in new[] { true, false })
        {
            var stream = new MemoryStream();
            stream.Write(before);
            if (synchronous) Drawn().Save(stream);
            else await Drawn().SaveAsync(stream);
            Equal(stream.Length, stream.Position, (synchronous ? "Save" : "SaveAsync") + ": the position is the end of the file");
            True(stream.CanWrite, "the stream is open");
            stream.Position = before.Length;
            Equal("Drawn", (await PdfDocument.OpenAsync(stream)).Info.Title);
            Equal(stream.Length, stream.Position, "OpenAsync reads to the end and leaves the stream there");
            True(stream.CanRead, "OpenAsync leaves the stream open");
        }
        var flow = new MemoryStream();
        await Flow().SaveAsync(flow);
        Equal(flow.Length, flow.Position, "a flow document: the position is the end of the file");
        True(flow.CanWrite, "a flow document: the stream is open");
    }

    [Theory]
    [InlineData(true, int.MaxValue)]
    [InlineData(false, int.MaxValue)]
    [InlineData(true, 1)]
    [InlineData(false, 1)]
    public static async Task OpenAsyncReadsAStreamThatRefusesSynchronousReads(bool canSeek, int bytesPerRead)
    {
        byte[] file = OpenedAndChanged().ToArray();
        var stream = AsyncOnlyStream.Holding(file, canSeek, bytesPerRead);
        var doc = await PdfDocument.OpenAsync(stream, cancellationToken: TestContext.Current.CancellationToken);
        Equal("Changed", doc.Info.Title);
        Equal(3, doc.Pages.Count, "the two pages of form.pdf and the one added");
        if (bytesPerRead == 1) Equal(file.Length + 1, stream.Reads, "one byte per read, and one read that finds the end");
    }

    [Fact]
    public static async Task OpenAsyncReadsAFile()
    {
        string path = Path.Combine(Path.GetTempPath(), "nuxpdf-async-" + Path.GetRandomFileName() + ".pdf");
        try
        {
            await OpenedAndChanged().SaveAsync(path);
            Equal("Changed", (await PdfDocument.OpenAsync(path)).Info.Title);
            // Saved over the file it was opened from, as Save(path) can.
            var doc = await PdfDocument.OpenAsync(path);
            doc.Info.Title = "Saved over itself";
            await doc.SaveAsync(path);
            Equal("Saved over itself", (await PdfDocument.OpenAsync(path)).Info.Title);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public static async Task AFlowDocumentAndItsRtfAreSavedToFiles()
    {
        string pdf = Path.Combine(Path.GetTempPath(), "nuxpdf-async-" + Path.GetRandomFileName() + ".pdf");
        string rtf = Path.ChangeExtension(pdf, ".rtf");
        try
        {
            var doc = Flow();
            await doc.SaveAsync(pdf);
            Equal("Flow", PdfDocument.Open(File.ReadAllBytes(pdf)).Info.Title);
            await doc.SaveRtfAsync(rtf);
            Equal(doc.ToRtf(), File.ReadAllText(rtf, Encoding.ASCII), "the RTF");
            doc.SaveRtf(pdf);   // the synchronous bytes, for comparison
            True(File.ReadAllBytes(pdf).AsSpan().SequenceEqual(File.ReadAllBytes(rtf)), "SaveRtfAsync writes the bytes of SaveRtf");
        }
        finally { File.Delete(pdf); File.Delete(rtf); }
    }

    [Fact]
    public static async Task ProtectedFilesOpenWithTheirPassword()
    {
        var doc = Drawn();
        doc.Security.Encrypt("open-me", "change-me", PdfPermissions.Print);
        byte[] file = TestOutput.Record(doc.ToArray(), "open-me");

        var user = await PdfDocument.OpenAsync(AsyncOnlyStream.Holding(file, canSeek: false), "open-me");
        True(user.Security.WasEncrypted && !user.Security.HasOwnerAccess, "the user password opens it without the owner's rights");
        var owner = await PdfDocument.OpenAsync(AsyncOnlyStream.Holding(file), "change-me");
        True(owner.Security.HasOwnerAccess, "the owner password gives the owner's rights");
        Equal("Drawn", owner.Info.Title);

        await Assert.ThrowsAsync<PdfPasswordException>(() => PdfDocument.OpenAsync(AsyncOnlyStream.Holding(file), "wrong"));
        await Assert.ThrowsAsync<PdfPasswordException>(() => PdfDocument.OpenAsync(AsyncOnlyStream.Holding(file)));
        // Opened with the user password, it may not be saved: as with Save, and before anything is written.
        var stream = new AsyncOnlyStream();
        await Assert.ThrowsAsync<PdfPasswordException>(() => user.SaveAsync(stream));
        Equal(0L, stream.Written, "bytes written");
    }

    [Fact]
    public static async Task DamageIsReportedAsItIsByOpen()
    {
        byte[] notAPdf = Encoding.ASCII.GetBytes("This is a text file that somebody named upload.pdf.");
        Throws<PdfFormatException>(() => PdfDocument.Open(new MemoryStream(notAPdf)));
        await Assert.ThrowsAsync<PdfFormatException>(() => PdfDocument.OpenAsync(AsyncOnlyStream.Holding(notAPdf, canSeek: false)));
    }

    // ---- cancellation -------------------------------------------------------------------------------

    private static CancellationToken Cancelled() => new(canceled: true);

    [Fact]
    public static async Task ATokenCancelledBeforeTheCallWritesAndReadsNothing()
    {
        var stream = new AsyncOnlyStream();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Drawn().SaveAsync(stream, Cancelled()));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => OpenedAndChanged().SaveAsync(stream, Cancelled()));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Flow().SaveAsync(stream, Cancelled()));
        Equal(0, stream.Writes, "writes");
        Equal(0, stream.Flushes, "flushes");

        var source = AsyncOnlyStream.Holding(Drawn().ToArray());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => PdfDocument.OpenAsync(source, cancellationToken: Cancelled()));
        Equal(0, source.Reads, "reads");

        // A file that is there is not touched, and one that is not is not made.
        string path = Path.Combine(Path.GetTempPath(), "nuxpdf-async-" + Path.GetRandomFileName() + ".pdf");
        string missing = path + ".missing";
        try
        {
            File.WriteAllText(path, "previous contents");
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Drawn().SaveAsync(path, Cancelled()));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Flow().SaveAsync(path, Cancelled()));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Flow().SaveRtfAsync(path, Cancelled()));
            Equal("previous contents", File.ReadAllText(path));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Drawn().SaveAsync(missing, Cancelled()));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => PdfDocument.OpenAsync(path, cancellationToken: Cancelled()));
            True(!File.Exists(missing), "no file is made");
        }
        finally { File.Delete(path); File.Delete(missing); }
    }

    [Fact]
    public static async Task ATokenCancelledWhileWritingStopsTheWriting()
    {
        var doc = Large();
        int total = doc.ToArray().Length;
        // The stream does not look at the token, so only the check between chunks can stop the writing. The token
        // is cancelled once the first chunk is in.
        foreach (bool streamChecksToken in new[] { false, true })
        {
            using var cancel = new CancellationTokenSource();
            var stream = new AsyncOnlyStream { IgnoresToken = !streamChecksToken, AfterWrite = _ => cancel.Cancel() };
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => doc.SaveAsync(stream, cancel.Token));
            Equal(1, stream.Writes, "writes");
            Equal((long)PdfDocument.ChunkSize, stream.Written, "bytes written: the first chunk and no more");
            True(stream.Written < total, "the file was not finished");
            Equal(0, stream.Flushes, "flushes");
        }

        // Cancelled once the last chunk is in: the flush is not done.
        using var atTheEnd = new CancellationTokenSource();
        var whole = new AsyncOnlyStream { IgnoresToken = true, AfterWrite = written => { if (written == total) atTheEnd.Cancel(); } };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => doc.SaveAsync(whole, atTheEnd.Token));
        Equal(0, whole.Flushes, "flushes after a cancel at the end");

        // Cancelled while a write is under way, the second: the stream stops it, and nothing more is written.
        using var during = new CancellationTokenSource();
        var slow = new AsyncOnlyStream { SuspendsAt = (call, n) => { if (call == "WriteAsync" && n == 2) during.Cancel(); return true; } };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => doc.SaveAsync(slow, during.Token));
        Equal((long)PdfDocument.ChunkSize, slow.Written, "bytes written when the second write was cancelled");
    }

    /// <summary>
    /// Opens a PDF from a stream. With <paramref name="known"/> the stream is read as one whose length is trusted,
    /// into one array, which OpenAsync does for a FileStream and a MemoryStream only; the tests cannot look into
    /// those, so they hand their own stream to the method that does that reading.
    /// </summary>
    private static Task<PdfDocument> OpenThrough(AsyncOnlyStream stream, bool known, long length, CancellationToken token)
    {
        return known ? Known() : PdfDocument.OpenAsync(stream, token);

        // Like OpenAsync, this goes on wherever the reading ends: a test that looks for what the library posts to
        // the caller's synchronization context is to see nothing of this helper there.
        async Task<PdfDocument> Known() => PdfDocument.Open(await PdfDocument.ReadAllAsync(stream, length, token).ConfigureAwait(false));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public static async Task ATokenCancelledWhileReadingStopsTheReading(bool known)
    {
        byte[] file = Large().ToArray();
        // The stream does not look at the token: the check between reads stops the reading after the first.
        using var cancel = new CancellationTokenSource();
        var ignoring = new AsyncOnlyStream(new MemoryStream(file, writable: false), canWrite: false, canSeek: known, bytesPerRead: 1000)
        {
            IgnoresToken = true,
            AfterRead = _ => cancel.Cancel(),
        };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => OpenThrough(ignoring, known, file.Length, cancel.Token));
        Equal(1, ignoring.Reads, "reads");

        // Cancelled from outside while a read is under way, the third: that read ends, and there is no fourth.
        // (Cancelling after the call has come back would race with the reading, which can be done by then.)
        using var outside = new CancellationTokenSource();
        var stream = new AsyncOnlyStream(new MemoryStream(file, writable: false), canWrite: false, canSeek: known, bytesPerRead: 1000)
        {
            SuspendsAt = (call, n) => { if (call == "ReadAsync" && n == 3) outside.Cancel(); return true; },
        };
        True(file.Length > 4000, "the file takes more than four reads");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => OpenThrough(stream, known, file.Length, outside.Token));
        Equal(3, stream.Reads, "reads when the token was cancelled during the third");

        // Cancelled when every byte the stream said it has is in: the read that makes sure of the end is not done.
        if (!known) return;
        using var atTheEnd = new CancellationTokenSource();
        int wholeReads = (file.Length + PdfDocument.ChunkSize - 1) / PdfDocument.ChunkSize;
        var whole = new AsyncOnlyStream(new MemoryStream(file, writable: false), canWrite: false) { IgnoresToken = true, AfterRead = reads => { if (reads == wholeReads) atTheEnd.Cancel(); } };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => OpenThrough(whole, known: true, file.Length, atTheEnd.Token));
        Equal(wholeReads, whole.Reads, "reads after a cancel at the end");
    }

    [Fact]
    public static async Task TheTokenIsPassedToTheStream()
    {
        using var source = new CancellationTokenSource();
        var token = source.Token;
        void AllAre(AsyncOnlyStream stream, string what, params string[] calls)
        {
            foreach (string call in calls) True(stream.Tokens.Any(given => given.Call == call), $"{what}: {call} was called");
            foreach (var (call, given) in stream.Tokens) True(given == token, $"{what}: {call} was given the caller's token");
        }

        var saved = new AsyncOnlyStream();
        await Large().SaveAsync(saved, token);
        AllAre(saved, "PdfDocument.SaveAsync", "WriteAsync", "FlushAsync");
        var flow = new AsyncOnlyStream();
        await Flow().SaveAsync(flow, token);
        AllAre(flow, "Document.SaveAsync", "WriteAsync", "FlushAsync");
        foreach (bool known in new[] { true, false })
        {
            var read = AsyncOnlyStream.Holding(saved.ToArray(), canSeek: known, bytesPerRead: 50000);
            await OpenThrough(read, known, saved.ToArray().Length, token);
            AllAre(read, "OpenAsync, length known " + known, "ReadAsync");
            True(read.Reads > 2, "several reads");
        }

        // The temporary file of a save to a path is opened for asynchronous writing, and gets the token too.
        string folder = Directory.CreateTempSubdirectory("nuxpdf-async-").FullName;
        try
        {
            AsyncOnlyStream? wrapped = null;
            bool isAsync = false;
            await Large().SaveToFileAsync(Path.Combine(folder, "a.pdf"), token, file =>
            {
                isAsync = file is FileStream { IsAsync: true };
                return wrapped = new AsyncOnlyStream(file, canRead: false, canSeek: false);
            });
            True(isAsync == AFileSaysThatItIsAsynchronous(), "the file is opened for asynchronous writing");
            AllAre(wrapped!, "SaveAsync(path)", "WriteAsync", "FlushAsync");
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    /// <summary>
    /// What <see cref="FileStream.IsAsync"/> says here of a file that was opened with <see cref="FileOptions.Asynchronous"/>.
    /// On Linux it is true with .NET 10 and false with .NET 11.
    /// </summary>
    private static bool AFileSaysThatItIsAsynchronous()
    {
        string path = Path.GetTempFileName();
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.None, 1, FileOptions.Asynchronous);
            return file.IsAsync;
        }
        finally { File.Delete(path); }
    }

    /// <summary>A synchronization context that counts what is posted to it, as the one of a UI thread would get it.</summary>
    private sealed class RecordingContext : SynchronizationContext
    {
        private int _posts;
        public int Posts => Volatile.Read(ref _posts);
        public override void Post(SendOrPostCallback d, object? state)
        {
            Interlocked.Increment(ref _posts);
            ThreadPool.QueueUserWorkItem(_ => d(state));
        }
        public override void Send(SendOrPostCallback d, object? state)
        {
            Interlocked.Increment(ref _posts);
            d(state);
        }
    }

    /// <summary>Starts a call with a context that records posts in place, and checks that nothing was posted to it.</summary>
    private static async Task NothingIsPosted(string what, Func<Task> call)
    {
        var context = new RecordingContext();
        var before = SynchronizationContext.Current;
        Task task;
        SynchronizationContext.SetSynchronizationContext(context);
        try { task = call(); }
        finally { SynchronizationContext.SetSynchronizationContext(before); }
        await task;
        Equal(0, context.Posts, what + ": continuations posted to the caller's synchronization context");
    }

    [Fact]
    public static async Task NoContinuationIsPostedToTheCallersSynchronizationContext()
    {
        // A stream that returns before its work is done only at one call, the n-th read or write or the flush: all
        // calls before it complete at once, on the caller's thread and context. So each await of the library is
        // the first to wait in one of these runs, and would post its continuation if it captured the context.
        byte[] file = Large().ToArray();
        int chunks = (file.Length + PdfDocument.ChunkSize - 1) / PdfDocument.ChunkSize;
        foreach (string call in new[] { "WriteAsync", "FlushAsync" })
            foreach (int n in new[] { 1, 2 })
            {
                await NothingIsPosted($"PdfDocument.SaveAsync, waiting at {call} {n}", () => Large().SaveAsync(new AsyncOnlyStream { SuspendsAt = (c, i) => c == call && i == n }));
                await NothingIsPosted($"Document.SaveAsync, waiting at {call} {n}", () => Flow().SaveAsync(new AsyncOnlyStream { SuspendsAt = (c, i) => c == call && i == n }));
            }
        foreach (bool known in new[] { true, false })
            for (int n = 1; n <= chunks + 2; n++)
            {
                int at = n;
                await NothingIsPosted($"OpenAsync, length known {known}, waiting at read {n}", () =>
                    OpenThrough(new AsyncOnlyStream(new MemoryStream(file, writable: false), canWrite: false, canSeek: known) { SuspendsAt = (c, i) => i == at }, known, file.Length, CancellationToken.None));
            }

        string folder = Directory.CreateTempSubdirectory("nuxpdf-async-").FullName;
        try
        {
            string pdf = Path.Combine(folder, "a.pdf"), rtf = Path.Combine(folder, "a.rtf");
            await NothingIsPosted("PdfDocument.SaveAsync(path)", () => Large().SaveAsync(pdf));
            await NothingIsPosted("PdfDocument.SaveAsync(path), over a file", () => Large().SaveAsync(pdf));
            await NothingIsPosted("Document.SaveAsync(path)", () => Flow().SaveAsync(pdf));
            await NothingIsPosted("Document.SaveRtfAsync(path)", () => Flow().SaveRtfAsync(rtf));
            await NothingIsPosted("OpenAsync(path)", () => PdfDocument.OpenAsync(pdf));
            foreach (string call in new[] { "WriteAsync", "FlushAsync" })
                await NothingIsPosted($"SaveAsync(path), waiting at {call}", () => Large().SaveToFileAsync(pdf, CancellationToken.None,
                    file => new AsyncOnlyStream(file, canRead: false, canSeek: false) { SuspendsAt = (c, i) => c == call && i == 1 }));

            // The wait between two tries of the rename, as the first wait of a save. That takes a target that is
            // not there when the save looks at it, so that nothing is read from it on another thread, a file that
            // takes its bytes at once, and a target that is there and open when the rename comes: only Windows
            // waits then. The second failed try lets go of the target.
            if (OperatingSystem.IsWindows())
            {
                string held = Path.Combine(folder, "held.pdf");
                FileStream? holder = null;
                int failedTries = 0;
                await NothingIsPosted("SaveAsync(path), waiting between two tries of the rename", () => PdfDocument.WriteFileAsync(held, new ReadOnlyMemory<byte>[] { new byte[10] }, CancellationToken.None,
                    wrap: _ =>
                    {
                        holder = new FileStream(held, FileMode.CreateNew, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                        return new AsyncOnlyStream { SuspendsAt = (_, _) => false };   // every write and the flush complete at once
                    },
                    afterFailedTry: (tried, _) =>
                    {
                        failedTries = tried;
                        if (tried == 2) holder!.Dispose();
                    }));
                Equal(2, failedTries, "tries of the rename that failed while the target was open");
            }
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    // ---- saving to a path -------------------------------------------------------------------------

    /// <summary>A folder of its own for a test, deleted afterwards.</summary>
    private sealed class Folder : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory("nuxpdf-async-").FullName;
        public string this[string name] => System.IO.Path.Combine(Path, name);
        /// <summary>The names of the files in the folder, in order.</summary>
        public string Files => string.Join(", ", Directory.GetFileSystemEntries(Path).Select(System.IO.Path.GetFileName).Order(StringComparer.Ordinal));
        public void Dispose()
        {
            foreach (string file in Directory.GetFiles(Path, "*", SearchOption.AllDirectories))
            {
                // A read-only file cannot be deleted on Windows. A link to a file that is not there has no attributes to set.
                try { File.SetAttributes(file, FileAttributes.Normal); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
            Directory.Delete(Path, recursive: true);
        }
    }

    private static readonly DateTime LongAgo = new(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);

    /// <summary>A file that is there before the save: these bytes, written long ago.</summary>
    private static byte[] Existing(string path, int length = 1000)
    {
        var bytes = new byte[length];
        new Random(length).NextBytes(bytes);
        File.WriteAllBytes(path, bytes);
        File.SetLastWriteTimeUtc(path, LongAgo);
        return bytes;
    }

    private static void Unchanged(string path, byte[] bytes, string what)
    {
        True(File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes), what + ": the file keeps its bytes");
        Equal(LongAgo, File.GetLastWriteTimeUtc(path), what + ": the file keeps its time");
    }

    private static Func<Stream, Stream> AfterChunk(int chunk, Action act) => file =>
        new AsyncOnlyStream(file, canRead: false, canSeek: false) { AfterWrite = written => { if (written == (long)chunk * PdfDocument.ChunkSize) act(); } };

    [Fact]
    public static async Task ASaveToAFileThatIsCancelledWhileWritingLeavesTheFileAsItWas()
    {
        using var folder = new Folder();
        var doc = Large();
        foreach (bool existed in new[] { true, false })
        {
            string path = folder["report.pdf"];
            byte[] before = existed ? Existing(path) : Array.Empty<byte>();
            using var cancel = new CancellationTokenSource();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => doc.SaveToFileAsync(path, cancel.Token, AfterChunk(1, cancel.Cancel)));
            if (existed) Unchanged(path, before, "cancelled after the first chunk");
            Equal(existed ? "report.pdf" : "", folder.Files, "the files in the folder");
            if (existed) File.Delete(path);
        }

        // Cancelled when all of it has been written, before it takes the place of the file.
        byte[] old = Existing(folder["report.pdf"]);
        int total = doc.ToArray().Length;
        using var atTheEnd = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => doc.SaveToFileAsync(folder["report.pdf"], atTheEnd.Token,
            file => new AsyncOnlyStream(file, canRead: false, canSeek: false) { AfterWrite = written => { if (written == total) atTheEnd.Cancel(); } }));
        Unchanged(folder["report.pdf"], old, "cancelled at the end");
        Equal("report.pdf", folder.Files, "the files in the folder");
    }

    [Fact]
    public static async Task ASaveToAFileThatFailsWhileWritingLeavesTheFileAsItWas()
    {
        using var folder = new Folder();
        byte[] old = Existing(folder["report.pdf"]);
        var full = await Assert.ThrowsAsync<IOException>(() => Large().SaveToFileAsync(folder["report.pdf"], CancellationToken.None,
            AfterChunk(2, () => throw new IOException("There is not enough space on the disk."))));
        Equal("There is not enough space on the disk.", full.Message);
        Unchanged(folder["report.pdf"], old, "a failed write");
        Equal("report.pdf", folder.Files, "the files in the folder");
    }

    [Fact]
    public static async Task ASaveToAFileReplacesItWhole()
    {
        using var folder = new Folder();
        var doc = Large();
        doc.Info.CreationDate = Fixed;
        doc.Info.ModificationDate = Fixed;
        int length = doc.ToArray().Length;
        Existing(folder["report.pdf"], 3 * length);   // longer than the new file
        await doc.SaveAsync(folder["report.pdf"]);
        byte[] saved = File.ReadAllBytes(folder["report.pdf"]);
        Equal(length, saved.Length, "exactly the new bytes: nothing of the longer file is left at the end");
        Equal(WithoutIdentifier(doc.ToArray()), WithoutIdentifier(saved), "the bytes of the document");
        Equal("report.pdf", folder.Files, "the files in the folder: no temporary file is left");
        True(File.GetLastWriteTimeUtc(folder["report.pdf"]) > LongAgo, "the file was written");

        // Into a folder that had no file of the name: the same.
        await doc.SaveAsync(folder["new.pdf"]);
        await Flow().SaveRtfAsync(folder["new.rtf"]);
        Equal("new.pdf, new.rtf, report.pdf", folder.Files, "the files in the folder");
    }

    // ---- arguments ----------------------------------------------------------------------------------

    [Fact]
    public static async Task ANullStreamOrPathIsRefused()
    {
        var opened = PdfDocument.Open(File.ReadAllBytes(Asset("form.pdf")));
        // Save(Stream) of an opened file reports this as a damaged source today (NUXPDF-27); SaveAsync does not.
        Equal("stream", (await Assert.ThrowsAsync<ArgumentNullException>(() => opened.SaveAsync((Stream)null!))).ParamName);
        Equal("stream", (await Assert.ThrowsAsync<ArgumentNullException>(() => Drawn().SaveAsync((Stream)null!))).ParamName);
        Equal("stream", (await Assert.ThrowsAsync<ArgumentNullException>(() => Flow().SaveAsync((Stream)null!))).ParamName);
        Equal("stream", (await Assert.ThrowsAsync<ArgumentNullException>(() => PdfDocument.OpenAsync((Stream)null!))).ParamName);
        Equal("path", (await Assert.ThrowsAsync<ArgumentNullException>(() => Drawn().SaveAsync((string)null!))).ParamName);
        Equal("path", (await Assert.ThrowsAsync<ArgumentNullException>(() => Flow().SaveAsync((string)null!))).ParamName);
        Equal("path", (await Assert.ThrowsAsync<ArgumentNullException>(() => Flow().SaveRtfAsync(null!))).ParamName);
        Equal("path", (await Assert.ThrowsAsync<ArgumentNullException>(() => PdfDocument.OpenAsync((string)null!))).ParamName);

        // An empty path is refused by the call itself, before any work, as null is.
        var empty = new Func<Task>[] { () => Drawn().SaveAsync(""), () => Flow().SaveAsync(""), () => Flow().SaveRtfAsync(""), () => PdfDocument.OpenAsync(""), () => PdfDocument.OpenAsync("", "pw") };
        foreach (var call in empty)
        {
            var refused = ThrownAtTheCall(call);
            Equal(typeof(ArgumentException), refused?.GetType(), "an empty path, at the call");
            Equal("path", ((ArgumentException)refused!).ParamName, "an empty path");
        }
        foreach (var call in new Func<Task>[] { () => Drawn().SaveAsync((string)null!), () => Flow().SaveAsync((string)null!), () => PdfDocument.OpenAsync((string)null!) })
            Equal(typeof(ArgumentNullException), ThrownAtTheCall(call)?.GetType(), "a null path, at the call");

        // What a call throws before it returns its task, or null.
        static Exception? ThrownAtTheCall(Func<Task> call)
        {
            try { _ = call(); return null; }
            catch (Exception e) { return e; }
        }
    }

    [Fact]
    public static async Task EveryWayOfCallingOpenAsyncWorks()
    {
        var doc = Drawn();
        doc.Security.Encrypt("pw", "owner", PdfPermissions.Print);
        byte[] locked = doc.ToArray(), plain = Drawn().ToArray();
        using var source = new CancellationTokenSource();
        var ct = source.Token;
        AsyncOnlyStream Plain() => AsyncOnlyStream.Holding(plain);
        AsyncOnlyStream Locked() => AsyncOnlyStream.Holding(locked);
        async Task GotToken(Func<AsyncOnlyStream, Task<PdfDocument>> open, bool withToken, string what)
        {
            var stream = Plain();
            Equal("Drawn", (await open(stream)).Info.Title, what);
            True(stream.Tokens.Count > 0 && stream.Tokens.All(given => (given.Token == ct) == withToken), what + (withToken ? ": the token reached the stream" : ": no token"));
        }

        await GotToken(s => PdfDocument.OpenAsync(s), false, "OpenAsync(s)");
        await GotToken(s => PdfDocument.OpenAsync(s, ""), false, "OpenAsync(s, \"\")");
        await GotToken(s => PdfDocument.OpenAsync(s, "", ct), true, "OpenAsync(s, \"\", ct)");
        await GotToken(s => PdfDocument.OpenAsync(s, ct), true, "OpenAsync(s, ct)");
        await GotToken(s => PdfDocument.OpenAsync(s, cancellationToken: ct), true, "OpenAsync(s, cancellationToken: ct)");
        await GotToken(s => PdfDocument.OpenAsync(s, password: "", cancellationToken: ct), true, "OpenAsync(s, password: \"\", cancellationToken: ct)");
        // default is a token here, not a password: the overload without optional parameters is the better one.
        await GotToken(s => PdfDocument.OpenAsync(s, default), false, "OpenAsync(s, default)");
        // The password goes where it should.
        Equal("Drawn", (await PdfDocument.OpenAsync(Locked(), "pw")).Info.Title);
        Equal("Drawn", (await PdfDocument.OpenAsync(Locked(), "pw", ct)).Info.Title);
        await Assert.ThrowsAsync<PdfPasswordException>(() => PdfDocument.OpenAsync(Locked(), ct));
        await Assert.ThrowsAsync<PdfPasswordException>(() => PdfDocument.OpenAsync(Locked(), default));

        using var folder = new Folder();
        string plainPath = folder["plain.pdf"], lockedPath = folder["locked.pdf"];
        File.WriteAllBytes(plainPath, plain);
        File.WriteAllBytes(lockedPath, locked);
        Equal("Drawn", (await PdfDocument.OpenAsync(plainPath)).Info.Title);
        Equal("Drawn", (await PdfDocument.OpenAsync(plainPath, "")).Info.Title);
        Equal("Drawn", (await PdfDocument.OpenAsync(plainPath, "", ct)).Info.Title);
        Equal("Drawn", (await PdfDocument.OpenAsync(plainPath, ct)).Info.Title);
        Equal("Drawn", (await PdfDocument.OpenAsync(plainPath, cancellationToken: ct)).Info.Title);
        Equal("Drawn", (await PdfDocument.OpenAsync(plainPath, password: "", cancellationToken: ct)).Info.Title);
        Equal("Drawn", (await PdfDocument.OpenAsync(plainPath, default)).Info.Title);
        Equal("Drawn", (await PdfDocument.OpenAsync(lockedPath, "pw")).Info.Title);
        Equal("Drawn", (await PdfDocument.OpenAsync(lockedPath, "pw", ct)).Info.Title);
        await Assert.ThrowsAsync<PdfPasswordException>(() => PdfDocument.OpenAsync(lockedPath, ct));
        // A token that is cancelled reaches the path forms too.
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => PdfDocument.OpenAsync(plainPath, new CancellationToken(canceled: true)));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => PdfDocument.OpenAsync(Plain(), new CancellationToken(canceled: true)));
    }

    // ---- open with options (NUXPDF-90) --------------------------------------------------------------

    /// <summary>A file that lost its end, as an upload can: it opens with a repair, and strict options refuse it.</summary>
    private static byte[] CutOff()
    {
        byte[] whole = Drawn().ToArray();
        return whole[..Encoding.Latin1.GetString(whole).LastIndexOf("startxref", StringComparison.Ordinal)];
    }

    [Fact]
    public static async Task OpenAsyncTakesOptionsAsOpenDoes()
    {
        var strict = new PdfOpenOptions { Strict = true };
        byte[] cutOff = CutOff();
        using var folder = new Folder();
        string path = folder["cut-off.pdf"];
        File.WriteAllBytes(path, cutOff);

        // Strict: the file that needs repair is refused, with the message Open gives.
        string refused = Assert.Throws<PdfFormatException>(() => PdfDocument.Open(cutOff, strict)).Message;
        Equal(refused, (await Assert.ThrowsAsync<PdfFormatException>(() => PdfDocument.OpenAsync(AsyncOnlyStream.Holding(cutOff, canSeek: false), strict))).Message, "from a stream");
        Equal(refused, (await Assert.ThrowsAsync<PdfFormatException>(() => PdfDocument.OpenAsync(path, strict))).Message, "from a path");
        // Not strict: repaired, and the repair is listed, as Open lists it.
        var lenient = new PdfOpenOptions();
        var repaired = await PdfDocument.OpenAsync(AsyncOnlyStream.Holding(cutOff), lenient);
        Equal(PdfDocument.Open(cutOff, lenient).Warnings.Count, repaired.Warnings.Count, "warnings of the repaired file");
        True(repaired.Warnings.Count > 0 && repaired.Pages.Count == 1, "the file is repaired and the repair is listed");

        // The limit on what compressed data unpacks to stays with the file, as with Open.
        var tight = new PdfOpenOptions { MaxDecodedSize = 1 };
        byte[] plain = Drawn().ToArray();
        string tooLarge = Assert.Throws<PdfFormatException>(() => ContentOf(PdfDocument.Open(plain, tight).Pages[0])).Message;
        True(tooLarge.Contains("PdfOpenOptions.MaxDecodedSize", StringComparison.Ordinal), "the limit is named: " + tooLarge);
        Equal(tooLarge, (await Assert.ThrowsAsync<PdfFormatException>(async () => ContentOf((await PdfDocument.OpenAsync(AsyncOnlyStream.Holding(plain), tight)).Pages[0]))).Message, "from a stream");
        File.WriteAllBytes(folder["plain.pdf"], plain);
        Equal(tooLarge, (await Assert.ThrowsAsync<PdfFormatException>(async () => ContentOf((await PdfDocument.OpenAsync(folder["plain.pdf"], tight)).Pages[0]))).Message, "from a path");
        // And a limit the file keeps to opens it.
        Equal(ContentOf(PdfDocument.Open(plain).Pages[0]), ContentOf((await PdfDocument.OpenAsync(folder["plain.pdf"], new PdfOpenOptions { MaxDecodedSize = 1 << 20 })).Pages[0]), "the content under a limit it keeps to");

        // The password, from the options.
        var doc = Drawn();
        doc.Security.Encrypt("pw", "owner", PdfPermissions.Print);
        byte[] locked = doc.ToArray();
        Equal("Drawn", (await PdfDocument.OpenAsync(AsyncOnlyStream.Holding(locked), new PdfOpenOptions { Password = "pw", Strict = true })).Info.Title);
        await Assert.ThrowsAsync<PdfPasswordException>(() => PdfDocument.OpenAsync(AsyncOnlyStream.Holding(locked), strict));
    }

    [Fact]
    public static async Task OpenAsyncWithOptionsTakesTheTokenAndRefusesWhatOpenRefuses()
    {
        var options = new PdfOpenOptions { Strict = true };
        byte[] plain = Drawn().ToArray();
        using var source = new CancellationTokenSource();
        var stream = AsyncOnlyStream.Holding(plain);
        Equal("Drawn", (await PdfDocument.OpenAsync(stream, options, source.Token)).Info.Title);
        True(stream.Tokens.Count > 0 && stream.Tokens.All(given => given.Token == source.Token), "the token reached the stream");
        var unread = AsyncOnlyStream.Holding(plain);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => PdfDocument.OpenAsync(unread, options, new CancellationToken(canceled: true)));
        Equal(0, unread.Reads, "reads after a cancelled token");
        using var folder = new Folder();
        File.WriteAllBytes(folder["plain.pdf"], plain);
        Equal("Drawn", (await PdfDocument.OpenAsync(folder["plain.pdf"], options, source.Token)).Info.Title);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => PdfDocument.OpenAsync(folder["plain.pdf"], options, new CancellationToken(canceled: true)));

        // Null, at the call, as Open refuses it; the stream or the path is named first.
        static Exception? AtTheCall(Func<Task> call)
        {
            try { _ = call(); return null; }
            catch (Exception e) { return e; }
        }
        Equal("options", (AtTheCall(() => PdfDocument.OpenAsync(AsyncOnlyStream.Holding(plain), (PdfOpenOptions)null!)) as ArgumentNullException)?.ParamName, "null options with a stream");
        Equal("options", (AtTheCall(() => PdfDocument.OpenAsync(folder["plain.pdf"], (PdfOpenOptions)null!)) as ArgumentNullException)?.ParamName, "null options with a path");
        Equal("options", Assert.Throws<ArgumentNullException>(() => PdfDocument.Open(plain, (PdfOpenOptions)null!)).ParamName, "and Open");
        Equal("stream", (AtTheCall(() => PdfDocument.OpenAsync((Stream)null!, options)) as ArgumentNullException)?.ParamName, "a null stream");
        Equal("path", (AtTheCall(() => PdfDocument.OpenAsync((string)null!, options)) as ArgumentNullException)?.ParamName, "a null path");
        Equal("path", (AtTheCall(() => PdfDocument.OpenAsync("", options)) as ArgumentException)?.ParamName, "an empty path");
    }

    [Fact]
    public static async Task AStreamThatCannotBeUsedIsRefused()
    {
        var readOnly = AsyncOnlyStream.Holding(new byte[10]);
        var writeOnly = new AsyncOnlyStream(canRead: false);
        var closed = new MemoryStream();
        closed.Dispose();
        foreach (var (stream, name) in new (Stream, string)[] { (readOnly, "a stream that cannot be written"), (closed, "a closed stream") })
        {
            var refused = await Assert.ThrowsAsync<ArgumentException>(() => Drawn().SaveAsync(stream));
            Equal("stream", refused.ParamName, name);
            True(refused.Message.Contains("cannot be written", StringComparison.Ordinal), name + ": the message says why: " + refused.Message);
            await Assert.ThrowsAsync<ArgumentException>(() => OpenedAndChanged().SaveAsync(stream));
            await Assert.ThrowsAsync<ArgumentException>(() => Flow().SaveAsync(stream));
        }
        foreach (var (stream, name) in new Stream[] { writeOnly, closed }.Zip(new[] { "a stream that cannot be read", "a closed stream" }))
        {
            var refused = await Assert.ThrowsAsync<ArgumentException>(() => PdfDocument.OpenAsync(stream));
            Equal("stream", refused.ParamName, name);
            True(refused.Message.Contains("cannot be read", StringComparison.Ordinal), name + ": the message says why: " + refused.Message);
        }
        Equal(0, readOnly.Reads, "nothing was read");
    }

    // ---- threads ----------------------------------------------------------------------------------

    [Fact]
    public static void SixteenThreadsMakeSaveAndReopenDocumentsAtOnce()
    {
        const int threads = 16, each = 3;
        using var start = new Barrier(threads);
        var failures = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var workers = Enumerable.Range(0, threads).Select(thread => new Thread(() =>
        {
            start.SignalAndWait();
            try { Work(thread).GetAwaiter().GetResult(); }
            catch (Exception e) { failures.Enqueue($"thread {thread}: {e}"); }
        })).ToList();
        workers.ForEach(worker => worker.Start());
        workers.ForEach(worker => worker.Join());
        True(failures.IsEmpty, string.Join("\n", failures));

        static async Task Work(int thread)
        {
            for (int turn = 0; turn < each; turn++)
            {
                string mark = $"Thread {thread} turn {turn}";
                var flow = Flow(mark, paragraphs: 5 + thread);
                flow.Font = PdfFontFamily.Helvetica;
                var stream = new AsyncOnlyStream();
                await flow.SaveAsync(stream);
                var back = await PdfDocument.OpenAsync(AsyncOnlyStream.Holding(stream.ToArray(), canSeek: false));
                True(ContentOf(back.Pages[0]).Contains($"({mark}, paragraph {5 + thread}.)", StringComparison.Ordinal), mark + ": its own last paragraph");
                for (int other = 0; other < threads; other++)
                    if (other != thread) True(!ContentOf(back.Pages[0]).Contains($"Thread {other} turn", StringComparison.Ordinal), mark + $": nothing of thread {other}");

                var drawn = Drawn(mark);
                var direct = new AsyncOnlyStream();
                await drawn.SaveAsync(direct);
                var reopened = await PdfDocument.OpenAsync(AsyncOnlyStream.Holding(direct.ToArray(), bytesPerRead: 997));
                True(ContentOf(reopened.Pages[0]).Contains($"({mark})", StringComparison.Ordinal), mark + ": the drawn document");
                reopened.AddPage();
                var again = new AsyncOnlyStream();
                await reopened.SaveAsync(again);
                Equal(2, (await PdfDocument.OpenAsync(AsyncOnlyStream.Holding(again.ToArray()))).Pages.Count, mark + ": pages after reopening and adding one");
            }
        }
    }
}

/// <summary>
/// A save to a relative path while the current directory changes. The current directory belongs to the whole
/// process, so this runs with the guide samples, which nothing else runs beside.
/// </summary>
[Collection(GuideCollection.Name)]
public static class AsyncCurrentDirectoryTests
{
    private static PdfDocument Pages20()
    {
        var doc = new PdfDocument();
        var font = new PdfFont(PdfFontFace.Helvetica, 8);
        var random = new Random(37);
        for (int p = 0; p < 20; p++)
        {
            var g = doc.AddPage().Graphics;
            for (int line = 0; line < 80; line++)
                g.DrawString(string.Concat(Enumerable.Range(0, 100).Select(_ => (char)('0' + random.Next(10)))), font, PdfColor.Black, 20, 20 + line * 9);
        }
        return doc;
    }

    private static Document Flow()
    {
        var doc = new Document { Title = "Flow" };
        var section = doc.AddSection();
        for (int i = 0; i < 40; i++) section.AddParagraph($"Paragraph {i + 1} of a flow document.");
        return doc;
    }

    /// <summary>The three methods that save to a path, each with the hook that wraps the file, and how its file starts.</summary>
    public static TheoryData<string> SavesToAPath => new() { "PdfDocument.SaveAsync", "Document.SaveAsync", "Document.SaveRtfAsync" };

    private static (Func<string, CancellationToken, Func<Stream, Stream>, Task> Save, string Start) SaveNamed(string name) => name switch
    {
        "PdfDocument.SaveAsync" => ((path, token, wrap) => Pages20().SaveToFileAsync(path, token, wrap), "%PDF-"),
        "Document.SaveAsync" => ((path, token, wrap) => Flow().SaveToFileAsync(path, token, wrap), "%PDF-"),
        "Document.SaveRtfAsync" => ((path, token, wrap) => Flow().SaveRtfToFileAsync(path, token, wrap), "{\\rtf"),
        _ => throw new ArgumentException(name),
    };

    [Theory]
    [MemberData(nameof(SavesToAPath))]
    public static async Task ASaveToARelativePathStaysInTheFolderItStartedIn(string method)
    {
        var (save, start) = SaveNamed(method);
        string a = Directory.CreateTempSubdirectory("nuxpdf-async-a-").FullName, b = Directory.CreateTempSubdirectory("nuxpdf-async-b-").FullName;
        string before = Directory.GetCurrentDirectory();
        try
        {
            File.WriteAllText(Path.Combine(b, "out.pdf"), "the file in B");
            Directory.SetCurrentDirectory(a);
            using var cancel = new CancellationTokenSource();
            // After the first chunk, the current directory becomes B and the save is cancelled.
            Func<Stream, Stream> wrap = file => new MovingStream(file, () => { Directory.SetCurrentDirectory(b); cancel.Cancel(); });
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => save("out.pdf", cancel.Token, wrap));
            Directory.SetCurrentDirectory(before);
            Equal("the file in B", File.ReadAllText(Path.Combine(b, "out.pdf")), "the file of that name in the other folder is untouched");
            Equal(1, Directory.GetFileSystemEntries(b).Length, "nothing else is in the other folder");
            Equal(0, Directory.GetFileSystemEntries(a).Length, "nothing is left in the folder the save started in");

            // Not cancelled, the file goes to A, where the save started.
            Directory.SetCurrentDirectory(a);
            await save("out.pdf", CancellationToken.None, file => new MovingStream(file, () => Directory.SetCurrentDirectory(b)));
            Directory.SetCurrentDirectory(before);
            Equal("out.pdf", string.Join(", ", Directory.GetFileSystemEntries(a).Select(Path.GetFileName)), "the files in A");
            True(File.ReadAllText(Path.Combine(a, "out.pdf"), Encoding.Latin1).StartsWith(start, StringComparison.Ordinal), "the file is in A");
            Equal("the file in B", File.ReadAllText(Path.Combine(b, "out.pdf")), "the file in B is untouched");
            Equal(1, Directory.GetFileSystemEntries(b).Length, "nothing else is in B");

            // Over a file that is there, in A, the same.
            Directory.SetCurrentDirectory(a);
            File.WriteAllText("out.pdf", "the file in A");
            await save("out.pdf", CancellationToken.None, file => new MovingStream(file, () => Directory.SetCurrentDirectory(b)));
            Directory.SetCurrentDirectory(before);
            True(File.ReadAllText(Path.Combine(a, "out.pdf"), Encoding.Latin1).StartsWith(start, StringComparison.Ordinal), "the file in A was replaced");
            Equal("the file in B", File.ReadAllText(Path.Combine(b, "out.pdf")), "the file in B is untouched");
        }
        finally
        {
            Directory.SetCurrentDirectory(before);
            Directory.Delete(a, recursive: true);
            Directory.Delete(b, recursive: true);
        }
    }

    /// <summary>Passes writes on, and does something once, after the first.</summary>
    internal sealed class MovingStream(Stream inner, Action afterFirstWrite) : Stream
    {
        private Action? _once = afterFirstWrite;
        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await inner.WriteAsync(buffer, cancellationToken).ConfigureAwait(false);
            Interlocked.Exchange(ref _once, null)?.Invoke();
        }
        public override Task FlushAsync(CancellationToken cancellationToken) => inner.FlushAsync(cancellationToken);
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() => throw new InvalidOperationException("synchronous");
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new InvalidOperationException("synchronous");
    }
}
