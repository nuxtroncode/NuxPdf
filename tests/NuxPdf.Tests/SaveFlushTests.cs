using System.Diagnostics;
using System.Runtime.InteropServices;
using NuxPdf;
using Xunit;
using static TestSupport;

#pragma warning disable xUnit1051

/// <summary>
/// A save to a path flushes the new content to the disk before it replaces a file (NUXPDF-120). An error that a file
/// system reports only then leaves the old file as it was. A file that was not there is not flushed.
/// </summary>
public static class SaveFlushTests
{
    private const string InChild = "NUXPDF_TEST_FSYNC_FAILS";
    private static readonly TimeSpan MostTime = TimeSpan.FromMinutes(2);
    private static readonly ReadOnlyMemory<byte>[] Content = [new byte[] { 1, 2, 3 }, new byte[] { 4, 5 }];

    private static (string Name, Func<string, Action<FileStream>?, CancellationToken, Task> Write)[] BothForms =>
    [
        ("synchronous", (path, flush, _) => { PdfDocument.WriteFile(path, Content, flushToDisk: flush); return Task.CompletedTask; }),
        ("asynchronous", (path, flush, token) => PdfDocument.WriteFileAsync(path, Content, token, flushToDisk: flush)),
    ];

    private static string NewFolder() => Directory.CreateTempSubdirectory("nuxpdf-flush-").FullName;

    private static string OnlyFileIn(string folder) => Path.GetFileName(Directory.GetFileSystemEntries(folder).Single());

    [Fact]
    public static async Task TheNewContentIsFlushedBeforeAFileIsReplacedAndNotForANewFile()
    {
        string folder = NewFolder(), path = Path.Combine(folder, "report.pdf");
        try
        {
            foreach (var (name, write) in BothForms)
            {
                var flushed = new List<(long NewLength, long OldLength)>();
                void Flush(FileStream file) { flushed.Add((file.Length, new FileInfo(path).Length)); file.Flush(flushToDisk: true); }
                await write(path, Flush, default);
                Equal(0, flushed.Count, $"{name}: flushes for a new file");
                File.WriteAllBytes(path, new byte[100]);
                await write(path, Flush, default);
                Equal((5L, 100L), flushed.Single(), $"{name}: all of the new content is flushed while the old file is still there");
                Equal(5L, new FileInfo(path).Length, $"{name}: the file after the save");
                File.Delete(path);
            }
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public static async Task AnErrorOfTheFlushLeavesTheOldFile()
    {
        string folder = NewFolder(), path = Path.Combine(folder, "report.pdf");
        try
        {
            File.WriteAllBytes(path, new byte[100]);
            foreach (var (name, write) in BothForms)
            {
                var failed = await Assert.ThrowsAsync<IOException>(() => write(path, _ => throw new IOException("Input/output error", 5), default));
                Equal(5, failed.HResult, $"{name}: the error is the one of the flush");
                Equal(100L, new FileInfo(path).Length, $"{name}: the old file");
                Equal("report.pdf", OnlyFileIn(folder), $"{name}: the temporary file is gone");
            }
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    /// <summary>
    /// The flush does not hold up the caller, and a cancellation during it leaves the old file. The writes end at once,
    /// as they may, so the save is still on the thread of the caller when it comes to the flush.
    /// </summary>
    [Fact]
    public static async Task AnAsynchronousSaveIsNotHeldUpByTheFlushAndCanBeCancelledDuringIt()
    {
        string folder = NewFolder(), path = Path.Combine(folder, "report.pdf");
        using var flushing = new ManualResetEventSlim();
        using var goOn = new ManualResetEventSlim();
        try
        {
            File.WriteAllBytes(path, new byte[100]);
            using var cancel = new CancellationTokenSource();
            Task saving = null!;
            // The call returns while the flush is held up.
            await Task.Run(() => { saving = PdfDocument.WriteFileAsync(path, Content, cancel.Token, wrap: file => new EndsAtOnce(file), flushToDisk: file =>
            {
                flushing.Set();
                goOn.Wait(MostTime);
                file.Flush(flushToDisk: true);
            }); }).WaitAsync(MostTime / 2);
            True(flushing.Wait(MostTime), "the flush has begun");
            True(!saving.IsCompleted, "the save waits for the flush");
            cancel.Cancel();
            goOn.Set();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => saving.WaitAsync(MostTime));
            Equal(100L, new FileInfo(path).Length, "the old file");
            Equal("report.pdf", OnlyFileIn(folder), "the temporary file is gone");
        }
        finally { goOn.Set(); Directory.Delete(folder, recursive: true); }
    }

    /// <summary>Writes to a file on the calling thread, also when asked to write asynchronously.</summary>
    private sealed class EndsAtOnce(Stream file) : MemoryStream
    {
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) { file.Write(buffer.Span); return ValueTask.CompletedTask; }
        public override Task FlushAsync(CancellationToken cancellationToken) { file.Flush(); return Task.CompletedTask; }
    }

    /// <summary>
    /// The system's own fsync fails, in a process of its own: Linux can be told to answer a call of a process with an
    /// error (seccomp). So the call is really made, for a file that is replaced alone, and .NET passes its error on.
    /// </summary>
    [Fact]
    public static async Task AnErrorThatTheSystemReportsWhenItWritesToTheDiskLeavesTheOldFile()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() && RuntimeInformation.ProcessArchitecture == Architecture.X64, "The calls are told apart by their numbers on Linux for x64.");
        if (Environment.GetEnvironmentVariable(InChild) is { Length: > 0 } folder)
        {
            const int fsync = 74, inputOutputError = 5;
            AnswerWithAnError(fsync, inputOutputError);
            string path = Path.Combine(folder, "report.pdf");
            foreach (var (name, write) in BothForms)
            {
                await write(path, null, default);
                Equal(5L, new FileInfo(path).Length, $"{name}: a new file is not flushed, so it is saved");
                File.WriteAllBytes(path, new byte[100]);
                var failed = await Assert.ThrowsAsync<IOException>(() => write(path, null, default));
                Equal(inputOutputError, failed.HResult, $"{name}: the number of the error: " + failed.Message);
                Equal(100L, new FileInfo(path).Length, $"{name}: the old file");
                Equal("report.pdf", OnlyFileIn(folder), $"{name}: the temporary file is gone");
                File.Delete(path);
            }
            return;
        }
        folder = NewFolder();
        try
        {
            string assembly = typeof(SaveFlushTests).Assembly.Location, host = Environment.ProcessPath!;
            var start = new ProcessStartInfo(host) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
            if (Path.GetFileNameWithoutExtension(host).Equals("dotnet", StringComparison.OrdinalIgnoreCase)) { start.ArgumentList.Add("exec"); start.ArgumentList.Add(assembly); }
            foreach (string argument in new[] { "-method", $"{nameof(SaveFlushTests)}.{nameof(AnErrorThatTheSystemReportsWhenItWritesToTheDiskLeavesTheOldFile)}", "-noLogo", "-noColor" })
                start.ArgumentList.Add(argument);
            start.Environment[InChild] = folder;
            using var child = Process.Start(start)!;
            var output = child.StandardOutput.ReadToEndAsync();
            var errors = child.StandardError.ReadToEndAsync();
            bool ended = child.WaitForExit(MostTime);
            if (!ended) child.Kill(entireProcessTree: true);
            string said = await output + await errors;
            True(ended && child.ExitCode == 0 && said.Contains("Total: 1,") && said.Contains("Failed: 0") && said.Contains("Skipped: 0"), "the other process ran the test, and it passed: " + said);
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    /// <summary>From now on, a system call fails with this error in every thread of this process.</summary>
    private static void AnswerWithAnError(uint call, uint error)
    {
        // Load the number of the call; if it is this one answer with the error, otherwise allow it.
        Instruction[] program = [new(0x20, 0, 0, 0), new(0x15, 0, 1, call), new(0x06, 0, 0, 0x00050000 | error), new(0x06, 0, 0, 0x7FFF0000)];
        var pinned = GCHandle.Alloc(program, GCHandleType.Pinned);
        try
        {
            var filter = new Filter { Length = (ushort)program.Length, Program = pinned.AddrOfPinnedObject() };
            const int noNewPrivileges = 38, seccomp = 317, setFilter = 1, everyThread = 1;
            Equal(0, prctl(noNewPrivileges, 1, 0, 0, 0), "prctl");
            Equal(0L, syscall(seccomp, setFilter, everyThread, ref filter), "seccomp");
        }
        finally { pinned.Free(); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Instruction(ushort Code, byte IfTrue, byte IfFalse, uint Value);

    [StructLayout(LayoutKind.Sequential)]
    private struct Filter { public ushort Length; public IntPtr Program; }

    [DllImport("libc", SetLastError = true)]
    private static extern int prctl(int option, nuint a, nuint b, nuint c, nuint d);

    [DllImport("libc", SetLastError = true)]
    private static extern long syscall(long number, nuint operation, nuint flags, ref Filter filter);
}
