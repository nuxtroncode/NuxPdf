using Microsoft.Win32.SafeHandles;
using NuxPdf;
using Xunit;
using static TestSupport;

#pragma warning disable xUnit1051

// Saving to a path on Linux and macOS (NUXPDF-120): which file a link leads to, and permission bits that cannot be changed.
// Both forms of a save are tested, as in AsyncTests.Files.cs. Files are told by their content, never by the text of a
// resolved path: on macOS the folder for temporary files is itself reached through a link.
public static partial class AsyncTests
{
    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    private static UnixFileMode Mode(string octal) => (UnixFileMode)Convert.ToInt32(octal, 8);

    /// <summary>The two forms of the implementation, writing five bytes, with the hooks these tests need.</summary>
    private static (string Name, Func<string, Action<SafeFileHandle, UnixFileMode>?, Action<string, string>?, Func<Stream, Stream>?, Task> Write)[] BothForms
    {
        get
        {
            ReadOnlyMemory<byte>[] content = [new byte[] { 1, 2, 3 }, new byte[] { 4, 5 }];
            return
            [
                ("synchronous", (path, setMode, move, wrap) => { PdfDocument.WriteFile(path, content, wrap, move: move, setMode: setMode); return Task.CompletedTask; }),
                ("asynchronous", (path, setMode, move, wrap) => PdfDocument.WriteFileAsync(path, content, CancellationToken.None, wrap, move: move, setMode: setMode)),
            ];
        }
    }

    // ---- which file a link leads to ------------------------------------------------------------------

    /// <summary>
    /// A link whose text has "..", reached through a link to a folder. The text counts from the folder the link is
    /// in, not from the one it was reached by; there, another file lies at the place a reader of the text alone finds.
    /// </summary>
    [Theory]
    [InlineData("app/current", "releases/5", "app/releases/5/out.pdf", "../../shared/out.pdf", "app/shared/out.pdf", "shared/out.pdf")]
    [InlineData("l/dirlink", "deep/real", "l/deep/real/out.pdf", "../other.pdf", "l/deep/other.pdf", "l/other.pdf")]
    public static async Task ALinkThatIsReachedThroughALinkedFolderLeadsToTheFileTheSystemFinds(string folderLink, string toFolder, string fileLink, string toFile, string right, string wrong)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "The links are made as Linux and macOS have them.");
        using var folder = new Folder();
        string given = Path.Combine(folder[folderLink], "out.pdf");
        foreach (string file in new[] { fileLink, right, wrong }) Directory.CreateDirectory(Path.GetDirectoryName(folder[file])!);
        Directory.CreateSymbolicLink(folder[folderLink], toFolder);
        File.CreateSymbolicLink(folder[fileLink], toFile);
        byte[] decoy = Existing(folder[wrong], 700);
        string before = string.Join("\n", Directory.GetFileSystemEntries(folder.Path, "*", SearchOption.AllDirectories).Append(folder[right]).Distinct().Order(StringComparer.Ordinal));
        foreach (var (name, save) in EverySave)
            foreach (bool existed in new[] { true, false })
            {
                if (existed) Existing(folder[right], 200_000);
                else File.Delete(folder[right]);
                await save(given);
                byte[] saved = File.ReadAllBytes(folder[right]);
                True(saved.Length is > 100 and < 200_000 && (saved.AsSpan().StartsWith("%PDF-"u8) || saved.AsSpan().StartsWith("{\\rtf"u8)), $"{name}: the file the system finds is the new one, whole (a file was there: {existed})");
                True(File.ReadAllBytes(given).AsSpan().SequenceEqual(saved), $"{name}: and it is read through the links");
                Unchanged(folder[wrong], decoy, $"{name}: the other file");
                True(new FileInfo(folder[fileLink]).LinkTarget == toFile && new DirectoryInfo(folder[folderLink]).LinkTarget == toFolder, $"{name}: the links are as they were");
                Equal(before, string.Join("\n", Directory.GetFileSystemEntries(folder.Path, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)), $"{name}: the files in all the folders");
            }
    }

    [Fact]
    public static async Task ALinkIsFollowedThroughAFolderThatMayNotBeListed()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix file modes do not exist on Windows.");
        if (OperatingSystem.IsWindows()) return;
        using var folder = new Folder();
        Directory.CreateDirectory(folder["closed/inner"]);
        File.CreateSymbolicLink(folder["closed/link.pdf"], "inner/../inner/real.pdf");
        Existing(folder["closed/inner/real.pdf"]);
        File.SetUnixFileMode(folder["closed"], UnixFileMode.UserExecute);   // to enter, not to list
        try { foreach (var (_, save) in EverySave) await save(folder["closed/link.pdf"]); await Drawn().SaveAsync(folder["closed/link.pdf"]); }
        finally { File.SetUnixFileMode(folder["closed"], OwnerOnly | UnixFileMode.UserExecute); }
        Equal("Drawn", TitleOf(folder["closed/inner/real.pdf"]));
        True(new FileInfo(folder["closed/link.pdf"]).LinkTarget is not null, "the link is still a link");
    }

    [Fact]
    public static async Task LinksThatLeadNowhereAreRefusedAndMakeNoFile()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "The links are made as Linux and macOS have them.");
        using var folder = new Folder();
        File.CreateSymbolicLink(folder["one.pdf"], "two.pdf");
        File.CreateSymbolicLink(folder["two.pdf"], "one.pdf");
        File.CreateSymbolicLink(folder["missing.pdf"], "missing/../report.pdf");       // by its text alone: report.pdf
        File.CreateSymbolicLink(folder["file.pdf"], "report.pdf/../report.pdf");
        File.CreateSymbolicLink(folder["nowhere.pdf"], "missing/new.pdf");
        File.CreateSymbolicLink(folder["slash.pdf"], "report.pdf/");                   // both ask for a folder
        File.CreateSymbolicLink(folder["dot.pdf"], "report.pdf/.");
        byte[] old = Existing(folder["report.pdf"]);
        string files = folder.Files;
        foreach (var (name, save) in EverySave)
        {
            True((await Assert.ThrowsAsync<IOException>(() => save(folder["one.pdf"]))).Message.Contains($"'{folder["one.pdf"]}'", StringComparison.Ordinal), $"{name}: links in a circle; the message names the path");
            foreach (string link in new[] { "missing.pdf", "file.pdf", "nowhere.pdf", "slash.pdf", "dot.pdf" })
                await Assert.ThrowsAsync<DirectoryNotFoundException>(() => save(folder[link]));
            Unchanged(folder["report.pdf"], old, name);
            Equal(files, folder.Files, $"{name}: the files in the folder");
        }
    }

    /// <summary>The text of a link under /proc to a file that was deleted ends with " (deleted)". A file can have that name.</summary>
    [Fact]
    public static async Task ALinkToADeletedFileDoesNotLeadToAFileThatHasTheTextAsItsName()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "The links to open files are under /proc, which Linux has.");
        using var folder = new Folder();
        byte[] decoy = Existing(folder["report.pdf (deleted)"]);
        foreach (var (name, save) in EverySave)
        {
            using var open = new FileStream(folder["report.pdf"], FileMode.CreateNew, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
            File.Delete(folder["report.pdf"]);
            await save($"/proc/self/fd/{open.SafeFileHandle.DangerousGetHandle()}");
            True(open.Length > 0, $"{name}: the open file was written");
            Unchanged(folder["report.pdf (deleted)"], decoy, $"{name}: the file that has the text as its name");
            Equal("report.pdf (deleted)", folder.Files, $"{name}: the files in the folder");
        }
    }

    // ---- permission bits that cannot be changed --------------------------------------------------------

    /// <summary>
    /// A file system that gives every file one mode and lets nobody change it. What it shows for the temporary file
    /// is set by the hook, which then refuses, or says nothing, as some of these file systems do.
    /// </summary>
    [Theory]
    [InlineData("777", "777", null)]      // everything open to everybody, as before
    [InlineData("644", "644", null)]
    [InlineData("664", "600", null)]      // narrower than it was
    [InlineData("600", "700", null)]      // more for the owner alone, who is the one that saves
    [InlineData("600", "644", "")]        // others could read what they could not
    [InlineData("600", "660", "")]        // the group alone could
    [InlineData("640", "644", "")]
    [InlineData("644", "666", "")]
    public static async Task WhereTheModeCannotBeChangedTheFileIsSavedUnlessItWouldBeOpenToMore(string old, string shown, string? refusedWith)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix file modes do not exist on Windows.");
        if (OperatingSystem.IsWindows()) return;
        using var folder = new Folder();
        string path = folder["report.pdf"];
        foreach (var (name, write) in BothForms)
            foreach (bool says in new[] { true, false })
            {
                byte[] before = Existing(path);
                File.SetUnixFileMode(path, Mode(old));
                bool written = false;
                void Refuse(SafeFileHandle file, UnixFileMode mode)
                {
                    if (OperatingSystem.IsWindows()) return;
                    File.SetUnixFileMode(file, Mode(shown));
                    if (says) throw new UnauthorizedAccessException("Operation not permitted");
                }
                var thrown = await Thrown(() => write(path, Refuse, null, file => { written = true; return file; }));
                if (refusedWith is null)
                {
                    Equal(null, thrown, $"{name}: 0{old} where every file is 0{shown}");
                    Equal(5L, new FileInfo(path).Length, $"{name}: the file is the new one");
                    Equal(Mode(shown), File.GetUnixFileMode(path), $"{name}: with the mode the file system gives");
                }
                else
                {
                    Equal(typeof(UnauthorizedAccessException), thrown?.GetType(), $"{name}: 0{old} where every file is 0{shown}");
                    True(thrown!.Message.Contains($"The permissions of '{path}' could not be kept, and nothing was saved", StringComparison.Ordinal) && thrown.Message.Contains("Save(stream)", StringComparison.Ordinal), $"{name}: the message names the file and says what to do: " + thrown.Message);
                    True(!written, $"{name}: no content was written to a file that is open to more");
                    Unchanged(path, before, name);
                }
                Equal("report.pdf", folder.Files, $"{name}: the files in the folder");
            }
    }

    /// <summary>The mode can be set while the file is empty, and not after its content is written.</summary>
    [Fact]
    public static async Task AModeThatCannotBeSetAtTheEndLeavesTheFileNarrowerAndIsNoFailure()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix file modes do not exist on Windows.");
        if (OperatingSystem.IsWindows()) return;
        using var folder = new Folder();
        string path = folder["report.pdf"];
        foreach (var (name, write) in BothForms)
            foreach (string end in new[] { "600", "666" })
            {
                byte[] old = Existing(path);
                File.SetUnixFileMode(path, Mode("644"));
                int calls = 0;
                var thrown = await Thrown(() => write(path, (file, mode) =>
                {
                    if (OperatingSystem.IsWindows()) return;
                    if (++calls == 1) { File.SetUnixFileMode(file, mode); return; }
                    File.SetUnixFileMode(file, Mode(end));
                    throw new IOException("Operation not supported");
                }, null, null));
                if (end == "600")
                {
                    Equal(null, thrown, name);
                    Equal(OwnerOnly, File.GetUnixFileMode(path), $"{name}: the mode after the save");
                    Equal(5L, new FileInfo(path).Length, $"{name}: the file is the new one");
                }
                else
                {
                    Equal(typeof(UnauthorizedAccessException), thrown?.GetType(), $"{name}: a file that ends up open to more");
                    True(thrown!.Message.Contains($"'{path}'", StringComparison.Ordinal), $"{name}: the message names the file: " + thrown.Message);
                    Unchanged(path, old, name);
                }
                Equal("report.pdf", folder.Files, $"{name}: the files in the folder");
            }
    }

    // ---- the temporary file and the rename ----------------------------------------------------------------

    [Fact]
    public static async Task TheTemporaryFileIsOpenToItsOwnerOnlyFromItsFirstMoment()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix file modes do not exist on Windows.");
        if (OperatingSystem.IsWindows()) return;
        using var folder = new Folder();
        string path = folder["report.pdf"];
        Existing(path);
        File.SetUnixFileMode(path, Mode("666"));
        File.WriteAllBytes(folder["fresh"], [1]);
        Assert.SkipWhen(File.GetUnixFileMode(folder["fresh"]) == OwnerOnly, "Every new file is 0600 here (the mask of the process), so there is nothing to see.");
        foreach (var (name, write) in BothForms)
        {
            var made = new List<UnixFileMode>();
            await write(path, (file, mode) => { if (!OperatingSystem.IsWindows()) { made.Add(File.GetUnixFileMode(file)); File.SetUnixFileMode(file, mode); } }, null, null);
            Equal(OwnerOnly, made[0], $"{name}: the mode before any mode is set");
        }
    }

    [Fact]
    public static void TheTemporaryFileIsNeverOneThatIsThere()
    {
        using var folder = new Folder();
        string path = folder["nuxpdf-0000000000000000.tmp"];
        byte[] old = Existing(path);
        foreach (bool asynchronous in new[] { false, true })
            Assert.Throws<IOException>(() => new FileStream(path, PdfDocument.NewFile(asynchronous, ownerOnly: true)).Dispose());
        Unchanged(path, old, "a file that has the name");
    }

    [Fact]
    public static async Task ARenameThatIsDeniedRemovesTheTemporaryFile()
    {
        using var folder = new Folder();
        string path = folder["report.pdf"];
        byte[] old = Existing(path);
        foreach (var (name, write) in BothForms)
            foreach (Exception denied in new Exception[] { new UnauthorizedAccessException("Denied."), new IOException("Broken.") })
            {
                if (OperatingSystem.IsWindows() && denied is UnauthorizedAccessException) continue;   // there it can mean that the file is in use, and is tried again
                var thrown = await Thrown(() => write(path, null, (_, _) => throw denied, null));
                Equal(denied.GetType(), thrown?.GetType(), name);
                True(thrown!.Message.Contains($"'{path}'", StringComparison.Ordinal), $"{name}: the message names the file: " + thrown.Message);
                Unchanged(path, old, name);
                Equal("report.pdf", folder.Files, $"{name}: the files in the folder");
            }
    }

    [Fact]
    public static void WhatAPathLeadsToIsNotKnownForErrorsOtherThanNotFound()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Only Linux is asked.");
        if (!OperatingSystem.IsLinux()) return;
        using var folder = new Folder();
        Existing(folder["report.pdf"]);
        Directory.CreateDirectory(folder["closed"]);
        Existing(folder["closed/report.pdf"]);
        File.CreateSymbolicLink(folder["circle"], "circle");
        Equal(TargetKind.File, UnixFilePlacement.KindOf(folder["report.pdf"]), "a file");
        Equal(TargetKind.Folder, UnixFilePlacement.KindOf(folder["closed"]), "a folder");
        Equal(TargetKind.Nothing, UnixFilePlacement.KindOf(folder["missing.pdf"]), "nothing");
        Equal(TargetKind.Nothing, UnixFilePlacement.KindOf(folder["report.pdf/a.pdf"]), "nothing, below a file");
        Equal(TargetKind.Unknown, UnixFilePlacement.KindOf(folder["circle"]), "a link in a circle");
        Equal(TargetKind.Unknown, UnixFilePlacement.KindOf(folder[new string('n', 300)]), "a name that is too long");
        if (Environment.IsPrivilegedProcess) return;   // may enter every folder
        File.SetUnixFileMode(folder["closed"], UnixFileMode.None);
        try { Equal(TargetKind.Unknown, UnixFilePlacement.KindOf(folder["closed/report.pdf"]), "a file in a folder that may not be entered"); }
        finally { File.SetUnixFileMode(folder["closed"], OwnerOnly | UnixFileMode.UserExecute); }
    }
}
