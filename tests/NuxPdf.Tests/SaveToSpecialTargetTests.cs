using System.Diagnostics;
using System.Runtime.InteropServices;
using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

#pragma warning disable xUnit1051

/// <summary>
/// Saving to a path that leads to a pipe or a device, synchronously and asynchronously (NUXPDF-120): it is written
/// straight into, and never replaced by a file. On Windows see AsyncTests.OnWindowsADeviceAndANamedStreamOfAFileAreWrittenInto.
/// </summary>
public static class SaveToSpecialTargetTests
{
    private const string InChild = "NUXPDF_TEST_SAVE_TO_STDOUT";
    private static readonly TimeSpan MostTime = TimeSpan.FromMinutes(2);

    private static PdfDocument Drawn()
    {
        var doc = new PdfDocument();
        doc.Info.Title = "Drawn";
        doc.AddPage().Graphics.DrawString("Drawn on a page", new PdfFont(PdfFontFace.Helvetica, 12), PdfColor.Black, 72, 72);
        return doc;
    }

    private static Document Flow()
    {
        var doc = new Document { Title = "Flow" };
        doc.AddSection().AddParagraph("A flow document.");
        return doc;
    }

    private static Task Done(Action save) { save(); return Task.CompletedTask; }

    private static (string Name, Func<string, Task> Save, string Start)[] EverySave => new (string, Func<string, Task>, string)[]
    {
        ("PdfDocument.Save", path => Done(() => Drawn().Save(path)), "%PDF-"),
        ("PdfDocument.SaveAsync", path => Drawn().SaveAsync(path), "%PDF-"),
        ("Document.Save", path => Done(() => Flow().Save(path)), "%PDF-"),
        ("Document.SaveAsync", path => Flow().SaveAsync(path), "%PDF-"),
        ("Document.SaveRtf", path => Done(() => Flow().SaveRtf(path)), "{\\rtf"),
        ("Document.SaveRtfAsync", path => Flow().SaveRtfAsync(path), "{\\rtf"),
    };

    /// <summary>The two forms of the implementation, with its hooks for tests.</summary>
    private static (string Name, Func<string, Func<string, TargetKind>?, Action<string, string>?, Func<Stream, Stream>?, Task> Write)[] BothForms => new (string, Func<string, Func<string, TargetKind>?, Action<string, string>?, Func<Stream, Stream>?, Task>)[]
    {
        ("synchronous", (path, kindOf, move, wrap) => Done(() => PdfDocument.WriteFile(path, Content, wrap, null, kindOf, move))),
        ("asynchronous", (path, kindOf, move, wrap) => PdfDocument.WriteFileAsync(path, Content, CancellationToken.None, wrap, null, kindOf, move)),
    };

    private static readonly ReadOnlyMemory<byte>[] Content = { new byte[] { 1, 2, 3 }, new byte[] { 4, 5 } };

    [DllImport("libc", SetLastError = true)]
    private static extern int mkfifo([MarshalAs(UnmanagedType.LPUTF8Str)] string path, uint mode);

    private static void OnlyWithPipesByName() => Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no pipes and devices among the files of a folder.");

    private static string NewFolder() => Directory.CreateTempSubdirectory("nuxpdf-special-").FullName;

    private static string FilesIn(string folder) => string.Join(", ", Directory.GetFileSystemEntries(folder).Select(Path.GetFileName).Order(StringComparer.Ordinal));

    private static void MakePipe(string path) => Equal(0, mkfifo(path, 0x180 /* 0600 */), "making a pipe");

    /// <summary>
    /// Makes a pipe, saves while a reader has it open, and returns what the reader got. A save that replaces the pipe
    /// leaves the reader waiting: it is then given up.
    /// </summary>
    /// <remarks>
    /// Each save has a pipe of its own. A test beside this one that starts a program holds, from the moment the new process
    /// is there until the program runs in it, a copy of every open file, and so of the reader of the save before. In the
    /// same pipe that copy lets the next save write and end before its own reader is there, which then waits for ever.
    /// The reader has a thread of its own, so that it does not wait for the threads that all tests share.
    /// </remarks>
    private static async Task<byte[]> ReadWhile(string pipe, Func<Task> save)
    {
        File.Delete(pipe);
        MakePipe(pipe);
        var reading = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        new Thread(() =>
        {
            try { reading.SetResult(File.ReadAllBytes(pipe)); }
            catch (Exception e) { reading.SetException(e); }
        }) { IsBackground = true }.Start();
        await Task.Run(save).WaitAsync(MostTime);
        return await reading.Task.WaitAsync(TimeSpan.FromSeconds(20));
    }

    [Fact]
    public static async Task APipeIsWrittenIntoAndItsReaderGetsTheDocument()
    {
        OnlyWithPipesByName();
        string folder = NewFolder(), pipe = Path.Combine(folder, "pipe"), link = Path.Combine(folder, "link");
        try
        {
            File.CreateSymbolicLink(link, "pipe");
            foreach (var (name, save, start) in EverySave)
                foreach (string path in new[] { pipe, link })
                {
                    byte[] got = await ReadWhile(pipe, () => save(path));
                    True(System.Text.Encoding.Latin1.GetString(got).StartsWith(start, StringComparison.Ordinal), $"{name}: the reader got the document, {got.Length} bytes");
                    if (start == "%PDF-") Equal(1, PdfDocument.Open(got).Pages.Count, $"{name}: and all of it");
                    if (OperatingSystem.IsLinux()) Equal(TargetKind.Other, UnixFilePlacement.KindOf(pipe), $"{name}: the pipe is still a pipe");
                }
            Equal("link, pipe", FilesIn(folder), "the files in the folder");
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    /// <summary>What macOS does for every file, and Linux where the system does not say what a path leads to: the target is opened to see.</summary>
    [Fact]
    public static async Task WhereTheSystemDoesNotSayWhatATargetIsItIsOpenedToSee()
    {
        OnlyWithPipesByName();
        string folder = NewFolder(), pipe = Path.Combine(folder, "pipe"), file = Path.Combine(folder, "file");
        try
        {
            foreach (var (name, write) in BothForms)
            {
                static TargetKind NotSaid(string path) => TargetKind.Unknown;
                void NoMove(string from, string to) => Assert.Fail($"{name}: '{to}' would have been replaced");

                byte[] got = await ReadWhile(pipe, () => write(pipe, NotSaid, NoMove, null));
                Equal("1, 2, 3, 4, 5", string.Join(", ", got), $"{name}: what the reader of the pipe got");
                await write("/dev/null", NotSaid, NoMove, null);

                // An ordinary file is not touched by the look: a save that fails leaves it as it was, and one that works replaces it.
                File.WriteAllBytes(file, new byte[100]);
                await Assert.ThrowsAsync<IOException>(() => write(file, NotSaid, null, _ => throw new IOException("full")));
                Equal(100L, new FileInfo(file).Length, $"{name}: the file after a save that failed");
                await write(file, NotSaid, null, null);
                Equal(5L, new FileInfo(file).Length, $"{name}: the file after a save");

                // One that cannot be opened is not replaced: a socket, here.
                string socket = Path.Combine(folder, "s");
                using (var listener = new System.Net.Sockets.Socket(System.Net.Sockets.AddressFamily.Unix, System.Net.Sockets.SocketType.Stream, System.Net.Sockets.ProtocolType.Unspecified))
                {
                    listener.Bind(new System.Net.Sockets.UnixDomainSocketEndPoint(socket));
                    var refused = await Assert.ThrowsAsync<IOException>(() => write(socket, NotSaid, NoMove, null));
                    True(refused.Message.Contains($"whether '{socket}' is an ordinary file", StringComparison.Ordinal) && refused.Message.Contains("Save(stream)", StringComparison.Ordinal), $"{name}: the message says why and what to do: " + refused.Message);
                    // Where the system says what it is, the attempt to open it fails, and it is not replaced either.
                    if (OperatingSystem.IsLinux()) await Assert.ThrowsAnyAsync<IOException>(() => write(socket, null, NoMove, null));
                }
                File.Delete(socket);
                Equal("file, pipe", FilesIn(folder), $"{name}: the files in the folder");
            }
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    /// <summary>Under /dev an ordinary file is written into where the system does not say what it is, and loses all it held.</summary>
    [Fact]
    public static async Task AFileUnderDevThatIsWrittenIntoKeepsNothingOfALongerOne()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() && Directory.Exists("/dev/shm"), "Only Linux has /dev/shm.");
        string path = "/dev/shm/nuxpdf-test-" + Path.GetRandomFileName();
        try
        {
            foreach (var (name, write) in BothForms)
            {
                File.WriteAllBytes(path, new byte[100]);
                await write(path, _ => TargetKind.Unknown, (_, _) => Assert.Fail("a rename"), null);
                Equal("1, 2, 3, 4, 5", string.Join(", ", File.ReadAllBytes(path)), $"{name}: the file");
            }
        }
        finally { File.Delete(path); }
    }

    /// <summary>
    /// Where the system does not say what a target is, the path that the links lead to decides whether it is under
    /// /dev, not the path that was given: /dev/stdout can lead to an ordinary file, and a link elsewhere to a device.
    /// </summary>
    [Fact]
    public static async Task WhetherATargetIsUnderDevIsAskedOfThePathThatTheLinksLeadTo()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() && Directory.Exists("/dev/shm") && Directory.Exists("/dev/fd"), "Only Linux has /dev/shm, and links to open files under /dev/fd.");
        string folder = NewFolder(), file = Path.Combine(folder, "file"), link = Path.Combine(folder, "link"), shared = "/dev/shm/nuxpdf-test-" + Path.GetRandomFileName();
        try
        {
            File.CreateSymbolicLink(link, shared);
            foreach (var (name, write) in BothForms)
            {
                File.WriteAllBytes(file, new byte[100]);
                int moves = 0;
                using (var open = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete))
                {
                    await write($"/dev/fd/{open.SafeFileHandle.DangerousGetHandle()}", _ => TargetKind.Unknown, (from, to) => { moves++; File.Move(from, to, overwrite: true); }, null);
                    Equal(100L, open.Length, $"{name}: the old file, still open, was not written into");
                }
                Equal((1, 5L), (moves, new FileInfo(file).Length), $"{name}: a file that /dev/fd leads to is replaced");

                File.WriteAllBytes(shared, new byte[100]);
                await write(link, _ => TargetKind.Unknown, (_, _) => Assert.Fail("a rename"), null);
                Equal(5L, new FileInfo(shared).Length, $"{name}: a file under /dev that a link leads to is written into");
            }
        }
        finally { File.Delete(shared); Directory.Delete(folder, recursive: true); }
    }

    /// <summary>A target that is written straight into is as it was when the save is cancelled before the first write.</summary>
    [Fact]
    public static async Task ACancellationBeforeTheFirstWriteDoesNotEmptyTheTarget()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() && Directory.Exists("/dev/shm"), "Only Linux has /dev/shm.");
        string path = "/dev/shm/nuxpdf-test-" + Path.GetRandomFileName();
        try
        {
            File.WriteAllBytes(path, new byte[100]);
            using var cancel = new CancellationTokenSource();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => PdfDocument.WriteFileAsync(path, Content, cancel.Token, opened => { cancel.Cancel(); return opened; }, kindOf: _ => TargetKind.Unknown));
            Equal(100L, new FileInfo(path).Length, "the target");
        }
        finally { File.Delete(path); }
    }

    /// <summary>A link to a pipe that has no name, as /dev/stdout is one, where the system does not say what it is.</summary>
    [Fact]
    public static async Task APipeWithoutANameIsWrittenIntoWhereTheSystemDoesNotSayWhatItIs()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "The links to open files are under /proc, which Linux has.");
        foreach (var (name, write) in BothForms)
        {
            using var reader = new System.IO.Pipes.AnonymousPipeServerStream(System.IO.Pipes.PipeDirection.In);
            await write($"/proc/self/fd/{reader.ClientSafePipeHandle.DangerousGetHandle()}", _ => TargetKind.Unknown, (_, _) => Assert.Fail("a rename"), null);
            reader.DisposeLocalCopyOfClientHandle();
            var got = new MemoryStream();
            await reader.CopyToAsync(got).WaitAsync(MostTime);
            Equal("1, 2, 3, 4, 5", string.Join(", ", got.ToArray()), $"{name}: what came through the pipe");
        }
    }

    [Fact]
    public static async Task TheNullDeviceTakesASaveAndStaysADevice()
    {
        OnlyWithPipesByName();
        foreach (var (name, save, _) in EverySave)
        {
            await save("/dev/null");
            Equal(0, File.ReadAllBytes("/dev/null").Length, $"{name}: the null device is as it was");
        }
        // An administrator could replace it, and this account cannot: so that it is not tried is looked at by itself.
        foreach (var (name, write) in BothForms)
            await write("/dev/null", null, (_, to) => Assert.Fail($"{name}: '{to}' would have been replaced"), null);
    }

    [Fact]
    public static async Task ADeviceThatIsFullGivesTheError()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Only Linux has /dev/full, which refuses every write.");
        foreach (var (name, save, _) in EverySave)
            True((await Assert.ThrowsAnyAsync<IOException>(() => save("/dev/full"))).Message.Contains("/dev/full", StringComparison.Ordinal), $"{name}: the message names the device");
    }

    /// <summary>A pipe that takes the place of the target while the document is written is not replaced either.</summary>
    [Fact]
    public static async Task APipeThatAppearsDuringASaveIsNotReplaced()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Only on Linux is the target looked at again before the rename.");
        string folder = NewFolder(), path = Path.Combine(folder, "report.pdf");
        try
        {
            foreach (bool existed in new[] { false, true })
                foreach (var (name, write) in BothForms)
                {
                    if (existed) File.WriteAllBytes(path, new byte[10]);
                    var refused = await Assert.ThrowsAsync<IOException>(() => write(path, null, null, file => { File.Delete(path); MakePipe(path); return file; }));
                    True(refused.Message.Contains($"'{path}' was not replaced", StringComparison.Ordinal), $"{name}: the message says so: " + refused.Message);
                    Equal(TargetKind.Other, UnixFilePlacement.KindOf(path), $"{name}: the pipe is still there");
                    Equal("report.pdf", FilesIn(folder), $"{name}: the temporary file is gone");
                    File.Delete(path);
                }
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    /// <summary>
    /// Opening a pipe waits for a reader. An asynchronous save does not hold up its caller with that, and a
    /// cancellation ends it.
    /// </summary>
    [Fact]
    public static async Task AnAsynchronousSaveToAPipeWithoutAReaderCanBeCancelled()
    {
        OnlyWithPipesByName();
        string folder = NewFolder(), pipe = Path.Combine(folder, "pipe");
        try
        {
            MakePipe(pipe);
            using var cancel = new CancellationTokenSource();
            Task saving = null!;
            await Task.Run(() => { saving = Drawn().SaveAsync(pipe, cancel.Token); }).WaitAsync(MostTime);
            True(!saving.IsCompleted, "the save waits for a reader");
            cancel.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => saving.WaitAsync(MostTime));
            // What was left behind is let go of by a reader, which finds nothing written.
            Equal(0, (await Task.Run(() => File.ReadAllBytes(pipe)).WaitAsync(MostTime)).Length, "nothing was written to the pipe");
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    /// <summary>In a process of its own whose standard output is a pipe, /dev/stdout gets one save of each kind.</summary>
    [Fact]
    public static async Task StandardOutputThatIsAPipeGetsTheDocument()
    {
        OnlyWithPipesByName();
        if (Environment.GetEnvironmentVariable(InChild) is { Length: > 0 })
        {
            foreach (var (_, save, _) in EverySave) await save("/dev/stdout");
            return;
        }
        string assembly = typeof(SaveToSpecialTargetTests).Assembly.Location, host = Environment.ProcessPath!;
        var start = new ProcessStartInfo(host) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = System.Text.Encoding.Latin1 };
        if (Path.GetFileNameWithoutExtension(host).Equals("dotnet", StringComparison.OrdinalIgnoreCase)) { start.ArgumentList.Add("exec"); start.ArgumentList.Add(assembly); }
        foreach (string argument in new[] { "-method", $"{nameof(SaveToSpecialTargetTests)}.{nameof(StandardOutputThatIsAPipeGetsTheDocument)}", "-noLogo", "-noColor" })
            start.ArgumentList.Add(argument);
        start.Environment[InChild] = "1";
        using var child = Process.Start(start)!;
        var output = child.StandardOutput.ReadToEndAsync();
        var errors = child.StandardError.ReadToEndAsync();
        bool ended = child.WaitForExit(MostTime);
        if (!ended) child.Kill(entireProcessTree: true);
        string said = await output;
        True(ended && child.ExitCode == 0 && said.Contains("Failed: 0"), "the other process ran the test, and it passed: " + said + await errors);
        Equal(4, said.Split("%PDF-").Length - 1, "PDF files on standard output");
        Equal(4, said.Split("%%EOF").Length - 1, "and their ends");
        Equal(2, said.Split("{\\rtf").Length - 1, "RTF files on standard output");
    }

    /// <summary>/dev/stdout, when it leads to an ordinary file, follows the rule for files. A link under /proc stands for it here.</summary>
    [Fact]
    public static async Task ALinkToAnOpenFileFollowsTheRuleForFiles()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "The links to open files are under /proc, which Linux has.");
        string folder = NewFolder(), path = Path.Combine(folder, "out.pdf");
        try
        {
            foreach (var (name, save, start) in EverySave)
            {
                File.WriteAllBytes(path, new byte[100_000]);
                using var open = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
                string link = $"/proc/self/fd/{open.SafeFileHandle.DangerousGetHandle()}";
                await save(link);
                Equal(100_000L, open.Length, $"{name}: the old file is as it was");
                True(File.ReadAllText(path, System.Text.Encoding.Latin1).StartsWith(start, StringComparison.Ordinal), $"{name}: a new file has its name");

                // Deleted, the file has no name that a new one could be given: it is written into, and nothing is made.
                File.Delete(path);
                open.SetLength(0);
                using var nameless = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
                nameless.SetLength(100_000);
                File.Delete(path);
                await save($"/proc/self/fd/{nameless.SafeFileHandle.DangerousGetHandle()}");
                True(nameless.Length is > 0 and < 100_000, $"{name}: the open file has the new content alone, {nameless.Length} bytes");
                Equal("", FilesIn(folder), $"{name}: the files in the folder");
            }
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    /// <summary>
    /// A single file that is mounted cannot be replaced. Mounting takes an administrator, so the error of the system
    /// is put in here: its number is the one Linux and macOS give for it.
    /// </summary>
    [Fact]
    public static async Task AMountedFileIsLeftAsItWasAndTheErrorSaysWhatToDo()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "The number of the error is one of Linux and macOS.");
        string folder = NewFolder(), path = Path.Combine(folder, "out.pdf");
        try
        {
            File.WriteAllBytes(path, new byte[10]);
            foreach (var (name, write) in BothForms)
            {
                var refused = await Assert.ThrowsAsync<IOException>(() => write(path, null, (_, _) => throw new IOException("Device or resource busy", 16), null));
                True(refused.Message.Contains($"The file '{path}' could not be replaced", StringComparison.Ordinal), $"{name}: the message names the file: " + refused.Message);
                True(refused.Message.Contains("mounted into a container", StringComparison.Ordinal) && refused.Message.Contains("Save(stream)", StringComparison.Ordinal), $"{name}: and says what to do: " + refused.Message);
                Equal(16, refused.HResult, $"{name}: the number of the error is kept");
                Equal(10L, new FileInfo(path).Length, $"{name}: the file is as it was");
                Equal("out.pdf", FilesIn(folder), $"{name}: the temporary file is gone");
            }
        }
        finally { Directory.Delete(folder, recursive: true); }
    }
}
