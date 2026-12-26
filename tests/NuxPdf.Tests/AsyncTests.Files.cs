using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

#pragma warning disable xUnit1051

// Saving to a path (NUXPDF-37, and the synchronous methods with NUXPDF-120): the file is written under a temporary name beside the target and renamed over the
// target with one call, File.Move with overwrite, on every system. What that call does differs between Windows and
// the others, so many of these tests are for one of them; CI runs both.
public static partial class AsyncTests
{
    /// <summary>What a call throws, or null.</summary>
    private static async Task<Exception?> Thrown(Func<Task> call)
    {
        try { await call(); return null; }
        catch (Exception e) { return e; }
    }

    private static string TitleOf(string path) => PdfDocument.Open(File.ReadAllBytes(path)).Info.Title ?? "";

    /// <summary>The one temporary file of a save in a folder, by the pattern of its name.</summary>
    private static string TemporaryIn(string folder) => Directory.GetFiles(folder, "nuxpdf-*.tmp").Single();

    /// <summary>
    /// For a save with a hook: looks at the temporary file when it has been made and nothing is written to it yet.
    /// What a save gives the new file, it has to give it by then. The temporary file is beside the target.
    /// </summary>
    private static Func<Stream, Stream> WhileEmpty(string target, Action<string> look) => file =>
    {
        Equal(0L, file.Length, "the temporary file is empty when the writing starts");
        look(TemporaryIn(Path.GetDirectoryName(target)!));
        return file;
    };

    private const int InUse = unchecked((int)0x80070020);

    // ---- the temporary file ------------------------------------------------------------------------

    [Fact]
    public static async Task TheTemporaryFileIsBesideTheTargetUnderAShortNameOfItsOwn()
    {
        using var folder = new Folder();
        // 255 characters is the longest name a folder takes, on NTFS and on ext4: the temporary name must not be made from it.
        string longest = new string('n', 251) + ".pdf";
        var temporaries = new List<string>();
        foreach (string name in new[] { "report.pdf", longest })
            foreach (bool existed in new[] { false, true })
            {
                string temporary = "", beside = "";
                await Drawn().SaveToFileAsync(folder[name], CancellationToken.None, WhileEmpty(folder[name], made => { temporary = made; beside = folder.Files; }));
                Equal(folder.Path, Path.GetDirectoryName(temporary), "the temporary file is in the folder of the target");
                True(Regex.IsMatch(Path.GetFileName(temporary), "^nuxpdf-[0-9a-f]{16}\\.tmp$"), "the temporary file is named nuxpdf-, 16 hexadecimal digits, .tmp: " + Path.GetFileName(temporary));
                True(beside.Contains(Path.GetFileName(temporary), StringComparison.Ordinal), "it is there while the save runs: " + beside);
                True(!File.Exists(temporary), "it is gone after the save");
                Equal("Drawn", TitleOf(folder[name]));
                temporaries.Add(temporary);
            }
        Equal(4, temporaries.Distinct().Count(), "every save has a temporary name of its own");
        Equal(longest + ", report.pdf", folder.Files, "the files in the folder");

        // A flow document and its RTF go the same way.
        string flowTemporary = "", rtfTemporary = "";
        await Flow().SaveToFileAsync(folder[longest], CancellationToken.None, WhileEmpty(folder[longest], made => flowTemporary = made));
        await Flow().SaveRtfToFileAsync(folder["report.pdf"], CancellationToken.None, WhileEmpty(folder["report.pdf"], made => rtfTemporary = made));
        foreach (string temporary in new[] { flowTemporary, rtfTemporary })
            True(Path.GetDirectoryName(temporary) == folder.Path && Regex.IsMatch(Path.GetFileName(temporary), "^nuxpdf-[0-9a-f]{16}\\.tmp$"), "a flow document: " + temporary);
        Equal("Flow", TitleOf(folder[longest]));
        Equal(longest + ", report.pdf", folder.Files, "the files in the folder");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]   // Windows makes a file that is to have rules of its own in another way
    public static async Task NobodyElseCanOpenTheTemporaryFileWhileItIsWritten(bool overAFileWithRulesOfItsOwn)
    {
        using var folder = new Folder();
        if (overAFileWithRulesOfItsOwn)
        {
            Assert.SkipUnless(OperatingSystem.IsWindows(), "Access rules are a matter of Windows.");
            if (!OperatingSystem.IsWindows()) return;
            Existing(folder["report.pdf"]);
            var info = new FileInfo(folder["report.pdf"]);
            var more = info.GetAccessControl();
            more.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null), FileSystemRights.Read, AccessControlType.Allow));
            info.SetAccessControl(more);
        }
        Exception? reading = null, writing = null;
        bool asynchronous = false;
        await Large().SaveToFileAsync(folder["report.pdf"], CancellationToken.None, file =>
        {
            asynchronous = ((FileStream)file).IsAsync;
            string temporary = TemporaryIn(folder.Path);
            return new AsyncOnlyStream(file, canRead: false, canSeek: false)
            {
                AfterWrite = written =>
                {
                    if (written != PdfDocument.ChunkSize) return;
                    // After the first chunk: a part of the file is there, and nobody else gets at it.
                    try { new FileStream(temporary, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete).Dispose(); } catch (Exception e) { reading = e; }
                    try { new FileStream(temporary, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete).Dispose(); } catch (Exception e) { writing = e; }
                },
            };
        });
        True(reading is IOException, "opening the temporary file for reading while it is written fails: " + (reading?.GetType().Name ?? "it worked"));
        True(writing is IOException, "opening it for writing fails: " + (writing?.GetType().Name ?? "it worked"));
        True(asynchronous == AFileSaysThatItIsAsynchronous(), "the temporary file is open for asynchronous writing");
    }

    // ---- what the new file takes over from the old one -------------------------------------------------

    [Theory]
    [InlineData(FileAttributes.Hidden)]
    [InlineData(FileAttributes.System)]
    [InlineData(FileAttributes.Hidden | FileAttributes.System)]
    public static async Task OnWindowsAHiddenOrSystemFileIsReplacedAndKeepsTheAttribute(FileAttributes attribute)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Hidden and System are attributes of Windows; see AFileKeepsItsPermissions for Linux and macOS.");
        using var folder = new Folder();
        string path = folder["marked.pdf"];
        Existing(path);
        File.SetAttributes(path, File.GetAttributes(path) | attribute);
        var before = File.GetAttributes(path);
        FileAttributes whileEmpty = 0;
        await Drawn().SaveToFileAsync(path, CancellationToken.None, WhileEmpty(path, temporary => whileEmpty = File.GetAttributes(temporary)));
        Equal(attribute, whileEmpty & (FileAttributes.Hidden | FileAttributes.System), "the temporary file has the attribute before any content is written");
        Equal(before, File.GetAttributes(path), "the attributes of the file after the save");
        Equal("Drawn", TitleOf(path));
        foreach (var (name, save) in EverySave)
        {
            await save(path);
            Equal(before, File.GetAttributes(path), $"the attributes after {name}");
        }
        Equal("marked.pdf", folder.Files, "the files in the folder");
    }

    [Fact]
    public static async Task OnWindowsTheFileKeepsItsCreationTimeAndLosesWhatIsNotCarriedOver()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Creation times that can be set, alternate data streams and the attribute are matters of Windows.");
        using var folder = new Folder();
        string path = folder["old.pdf"];
        var born = new DateTime(2019, 6, 7, 8, 9, 10, DateTimeKind.Utc);
        Existing(path);
        File.SetCreationTimeUtc(path, born);
        // "Not content indexed" is an attribute a folder hands down to new files. The old file gets the opposite of that.
        File.WriteAllBytes(folder["fresh.bin"], new byte[1]);
        var handedDown = File.GetAttributes(folder["fresh.bin"]) & FileAttributes.NotContentIndexed;
        File.SetAttributes(path, (File.GetAttributes(path) & ~FileAttributes.NotContentIndexed) | (handedDown ^ FileAttributes.NotContentIndexed));
        File.WriteAllText(path + ":note", "a second stream of the file");
        File.SetLastWriteTimeUtc(path, LongAgo);
        True(File.Exists(path + ":note") && (File.GetAttributes(path) & FileAttributes.NotContentIndexed) != handedDown, "the old file has a stream and an attribute that a new file would not have");

        // Save does the same as SaveAsync, which is looked at more closely below.
        Drawn().Save(path);
        Equal(handedDown, File.GetAttributes(path) & FileAttributes.NotContentIndexed, "Save: \"not content indexed\" is as the folder gives it to a new file");
        Equal(born, File.GetCreationTimeUtc(path), "Save keeps the creation time");
        True(!File.Exists(path + ":note"), "Save does not carry the alternate data stream over");
        File.SetAttributes(path, (File.GetAttributes(path) & ~FileAttributes.NotContentIndexed) | (handedDown ^ FileAttributes.NotContentIndexed));
        File.WriteAllText(path + ":note", "a second stream of the file");
        File.SetLastWriteTimeUtc(path, LongAgo);

        DateTime whileEmpty = default;
        await Drawn().SaveToFileAsync(path, CancellationToken.None, WhileEmpty(path, temporary => whileEmpty = File.GetCreationTimeUtc(temporary)));
        Equal(born, whileEmpty, "the temporary file has the creation time before any content is written");
        Equal(born, File.GetCreationTimeUtc(path), "the creation time of the file after the save");
        True(File.GetLastWriteTimeUtc(path) > LongAgo, "the file was written");
        True(!File.Exists(path + ":note"), "the alternate data stream is not carried over");
        Equal(handedDown, File.GetAttributes(path) & FileAttributes.NotContentIndexed, "\"not content indexed\" is as the folder gives it to a new file");

        // Where there was no file, the file is as new as it is.
        var start = DateTime.UtcNow;
        await Drawn().SaveAsync(folder["new.pdf"]);
        True(File.GetCreationTimeUtc(folder["new.pdf"]) >= start.AddSeconds(-2), "a file that was not there is created now");
    }

    [Fact]
    public static async Task OnWindowsTheIntegrityLabelOfAFileIsNotCarriedOver()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Integrity labels are a matter of Windows.");
        using var folder = new Folder();
        string path = folder["low.pdf"];
        Existing(path);
        // The label "low" lets programs that run with low integrity, a browser's sandbox for one, write the file.
        // It is no access rule: Windows keeps it in a second list, beside the audit rules. icacls sets and shows it,
        // and marks it with "(NW)". An account may lower the label of a file of its own.
        static (int ExitCode, string Output) Icacls(string arguments)
        {
            using var run = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "icacls.exe"), arguments) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true })!;
            string output = run.StandardOutput.ReadToEnd();
            run.WaitForExit();
            return (run.ExitCode, output);
        }
        static bool Labelled(string file) => Icacls($"\"{file}\"").Output.Contains("(NW)", StringComparison.Ordinal);
        var set = Icacls($"\"{path}\" /setintegritylevel L");
        Assert.SkipUnless(set.ExitCode == 0 && Labelled(path), "The label could not be set here: " + set.Output);

        await Drawn().SaveAsync(path);
        True(!Labelled(path), "the new file has no label of its own, like any new file");
        True(Icacls($"\"{path}\" /setintegritylevel L").ExitCode == 0 && Labelled(path), "the label is set again");
        Drawn().Save(path);
        True(!Labelled(path), "nor after Save");
        Equal("Drawn", TitleOf(path));
    }

    [Fact]
    public static async Task AFileKeepsItsPermissions()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix file modes do not exist on Windows; see OnWindowsAHiddenOrSystemFileIsReplacedAndKeepsTheAttribute and OnWindowsAFileWithAccessRulesOfItsOwnKeepsThem.");
        if (OperatingSystem.IsWindows()) return;
        using var folder = new Folder();
        string path = folder["private.pdf"];
        Existing(path);
        const UnixFileMode ownerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        const UnixFileMode everyone = ownerOnly | UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.OtherRead | UnixFileMode.OtherWrite;
        foreach (var (mode, what) in new[] { (ownerOnly, "0600"), (everyone, "0666, whatever the mask of the process"), (ownerOnly | UnixFileMode.UserExecute | UnixFileMode.GroupRead, "0740") })
        {
            File.SetUnixFileMode(path, mode);
            UnixFileMode whileEmpty = 0, withContent = 0;
            await Drawn().SaveToFileAsync(path, CancellationToken.None, AtFirstContent(path, temporary => { if (!OperatingSystem.IsWindows()) withContent = File.GetUnixFileMode(temporary); }, temporary => { if (!OperatingSystem.IsWindows()) whileEmpty = File.GetUnixFileMode(temporary); }));
            Equal(ownerOnly, whileEmpty, $"the temporary file for a file that was {what} is 0600 before any content is written");
            Equal(ownerOnly, withContent, $"and still 0600 once it has content ({what})");
            // The file is this account's, in its own group: on Linux the group is kept, so the permission bits are.
            // On macOS the group is not looked at, so the group and everyone else get only what both had (0740 becomes 0700).
            UnixFileMode expected = OperatingSystem.IsLinux() ? mode : UnixFilePlacement.ModeFor(mode, groupKept: false);
            Equal(expected, File.GetUnixFileMode(path), $"a file that was {what} has that mode after the save on Linux, and the reduced one on macOS");
            Equal("Drawn", TitleOf(path));
            foreach (var (name, save) in EverySave)
            {
                File.SetUnixFileMode(path, mode);
                await save(path);
                Equal(expected, File.GetUnixFileMode(path), $"and after {name} ({what})");
            }
        }
        Equal("private.pdf", folder.Files, "the files in the folder");
    }

    /// <summary>
    /// For a save with a hook: looks at the temporary file while it is empty, and again once the first chunk is in
    /// it. Until the content is written the temporary file may be open to nobody but its owner.
    /// </summary>
    private static Func<Stream, Stream> AtFirstContent(string target, Action<string> look, Action<string>? whileEmpty = null) => file =>
    {
        string temporary = TemporaryIn(Path.GetDirectoryName(target)!);
        Equal(0L, file.Length, "the temporary file is empty when the writing starts");
        whileEmpty?.Invoke(temporary);
        return new AsyncCurrentDirectoryTests.MovingStream(file, () => { True(new FileInfo(temporary).Length > 0, "the temporary file has content"); look(temporary); });
    };

    /// <summary>The group ids of this process, from the "Groups:" line of /proc/self/status, and its own.</summary>
    private static uint[] GroupsOfThisProcess()
    {
        string line = File.ReadLines("/proc/self/status").Single(l => l.StartsWith("Groups:", StringComparison.Ordinal));
        return line["Groups:".Length..].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(uint.Parse).ToArray();
    }

    [Fact]
    public static async Task OnLinuxAFileOfTheAccountsOwnGroupKeepsItsGroupAndMode()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Groups are looked up and given on Linux only; elsewhere the access of the group and of everyone else is reduced to what both had (see WhenTheGroupIsNotKeptTheGroupAndEveryoneElseGetOnlyWhatBothHad).");
        if (!OperatingSystem.IsLinux()) return;
        using var folder = new Folder();
        string path = folder["finance.pdf"];
        Existing(path);
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead);
        uint? group = UnixFilePlacement.GroupOf(path);
        True(group is not null, "statx reads the group of a file here");
        await Drawn().SaveAsync(path);
        Equal(group, UnixFilePlacement.GroupOf(path), "the group after the save");
        Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead, File.GetUnixFileMode(path), "0640 after the save");
        Equal("Drawn", TitleOf(path));
    }

    [Fact]
    public static async Task OnLinuxAFileInAnotherGroupOfTheAccountKeepsThatGroup()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Groups are looked up and given on Linux only.");
        if (!OperatingSystem.IsLinux()) return;
        using var folder = new Folder();
        string path = folder["finance.pdf"];
        Existing(path);
        uint own = UnixFilePlacement.GroupOf(path) ?? throw new InvalidOperationException("statx reads no group here");
        uint[] others = GroupsOfThisProcess().Where(g => g != own).ToArray();
        Assert.SkipWhen(others.Length == 0, "This account is a member of one group only, so no file of its own can have another group.");
        uint second = others[0];
        Equal(0, UnixFilePlacement.ChangeGroup(path, second), $"chown to group {second}, of which the account is a member");
        const UnixFileMode mode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.GroupWrite;
        File.SetUnixFileMode(path, mode);
        uint? groupWithContent = null;
        UnixFileMode modeWithContent = 0;
        await Drawn().SaveToFileAsync(path, CancellationToken.None, AtFirstContent(path, temporary => { if (OperatingSystem.IsLinux()) { groupWithContent = UnixFilePlacement.GroupOf(temporary); modeWithContent = File.GetUnixFileMode(temporary); } }));
        Equal(own, groupWithContent, "the temporary file is made in the account's own group");
        Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, modeWithContent, "so it is 0600 while it has content and that group");
        Equal(second, UnixFilePlacement.GroupOf(path), "the group after the save is the old file's");
        Equal(mode, File.GetUnixFileMode(path), "0660 after the save");
        Equal("Drawn", TitleOf(path));
    }

    [Theory]
    [InlineData("660", "600")]
    [InlineData("664", "644")]
    [InlineData("640", "600")]
    [InlineData("604", "600")]
    [InlineData("606", "600")]
    [InlineData("646", "644")]
    [InlineData("755", "755")]
    [InlineData("600", "600")]
    [InlineData("666", "666")]
    [InlineData("777", "777")]
    [InlineData("750", "700")]
    [InlineData("1660", "1600")]
    [InlineData("6755", "755")]
    public static void WhenTheGroupIsNotKeptTheGroupAndEveryoneElseGetOnlyWhatBothHad(string old, string fallback)
    {
        var oldMode = (UnixFileMode)Convert.ToInt32(old, 8);
        Equal((UnixFileMode)Convert.ToInt32(fallback, 8), UnixFilePlacement.ModeFor(oldMode, groupKept: false), $"0{old} with a group that is not the old one");
        // With the old group the permission bits and the sticky bit are kept; set-user-ID and set-group-ID never are.
        Equal(oldMode & ~(UnixFileMode.SetUser | UnixFileMode.SetGroup), UnixFilePlacement.ModeFor(oldMode, groupKept: true), $"0{old} with its own group");
    }

    [Fact]
    public static void AGroupThatCannotBeReadGivesTheNarrowerMode()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix file modes do not exist on Windows.");
        if (OperatingSystem.IsWindows()) return;
        using var folder = new Folder();
        string temporary = folder["nuxpdf-0000000000000000.tmp"];
        File.WriteAllBytes(temporary, [1]);
        File.SetUnixFileMode(temporary, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        if (OperatingSystem.IsLinux()) Equal((uint?)null, UnixFilePlacement.GroupOf(folder["gone.pdf"]), "statx fails for a file that is not there");
        using (var file = File.OpenHandle(temporary, FileMode.Open, FileAccess.Write))
            UnixFilePlacement.MatchGroupThenMode(file, folder["gone.pdf"], (UnixFileMode)Convert.ToInt32("660", 8));
        Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(temporary), "0660 whose group is not known becomes 0600, and nothing is thrown");
    }

    [Fact]
    public static void AGroupThatCannotBeGivenGivesTheNarrowerMode()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix file modes do not exist on Windows.");
        if (OperatingSystem.IsWindows()) return;
        using var folder = new Folder();
        string temporary = folder["nuxpdf-0000000000000000.tmp"];
        File.WriteAllBytes(temporary, [1]);
        var old = (UnixFileMode)Convert.ToInt32("664", 8);
        foreach (var (given, expected) in new[] { (false, "644"), (true, "664") })
        {
            File.SetUnixFileMode(temporary, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            using (var file = File.OpenHandle(temporary, FileMode.Open, FileAccess.Write))
                UnixFilePlacement.MatchGroupThenMode(file, folder["old.pdf"], old, keepGroup: (_, _) => given);
            Equal((UnixFileMode)Convert.ToInt32(expected, 8), File.GetUnixFileMode(temporary), given ? "0664 whose group was given stays 0664" : "0664 whose group could not be given becomes 0644");
        }
    }

    [Fact]
    public static void AFileThatStaysOpenToAnotherGroupIsRefused()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix file modes do not exist on Windows.");
        if (OperatingSystem.IsWindows()) return;
        using var folder = new Folder();
        string temporary = folder["nuxpdf-0000000000000000.tmp"];
        File.WriteAllBytes(temporary, [1]);
        var mode = (UnixFileMode)Convert.ToInt32("640", 8);
        File.SetUnixFileMode(temporary, mode);
        using var file = File.OpenHandle(temporary, FileMode.Open, FileAccess.Write);
        // The mode is the old one, and the group is not: other people could read it. With the old group it is as it was.
        Assert.Throws<UnauthorizedAccessException>(() =>
        {
            if (!OperatingSystem.IsWindows()) UnixFilePlacement.MatchGroupThenMode(file, folder["old.pdf"], mode, keepGroup: (_, _) => false, setMode: (_, _) => { });
        });
        UnixFilePlacement.MatchGroupThenMode(file, folder["old.pdf"], mode, keepGroup: (_, _) => true, setMode: (_, _) => { });
    }

    [Fact]
    public static void WhereTheOldModeIsRefusedTheNarrowerOneIsTried()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix file modes do not exist on Windows.");
        if (OperatingSystem.IsWindows()) return;
        using var folder = new Folder();
        string temporary = folder["nuxpdf-0000000000000000.tmp"];
        File.WriteAllBytes(temporary, [1]);
        File.SetUnixFileMode(temporary, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        UnixFileMode wide = (UnixFileMode)Convert.ToInt32("664", 8), narrow = (UnixFileMode)Convert.ToInt32("644", 8);
        using (var file = File.OpenHandle(temporary, FileMode.Open, FileAccess.Write))
            UnixFilePlacement.MatchGroupThenMode(file, folder["old.pdf"], wide, keepGroup: (_, _) => true, setMode: (open, mode) =>
            {
                if (OperatingSystem.IsWindows()) return;
                if (mode == wide) throw new UnauthorizedAccessException("Operation not permitted");
                File.SetUnixFileMode(open, mode);
            });
        Equal(narrow, File.GetUnixFileMode(temporary), "0664 is refused, 0644 is not");
    }

    [Fact]
    public static void TheGroupAndModeGoToTheOpenFileNotToWhatItsNameLeadsTo()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix file modes do not exist on Windows.");
        if (OperatingSystem.IsWindows()) return;
        using var folder = new Folder();
        string temporary = folder["nuxpdf-0000000000000000.tmp"], other = folder["other.pdf"], moved = folder["moved.tmp"];
        File.WriteAllBytes(temporary, [1]);
        File.WriteAllBytes(other, [2]);
        File.SetUnixFileMode(temporary, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        File.SetUnixFileMode(other, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        using (var file = File.OpenHandle(temporary, FileMode.Open, FileAccess.Write))
        {
            // Someone who may write the folder puts a link to another file of the saver's under the temporary name.
            File.Move(temporary, moved);
            File.CreateSymbolicLink(temporary, other);
            UnixFilePlacement.MatchGroupThenMode(file, other, (UnixFileMode)Convert.ToInt32("666", 8));
        }
        Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(other), "the file the name now leads to is as it was");
        Equal((UnixFileMode)Convert.ToInt32("666", 8), File.GetUnixFileMode(moved), "the open file got the mode");
    }

    [SupportedOSPlatform("windows")]
    private static SecurityIdentifier Me => WindowsIdentity.GetCurrent().User!;

    /// <summary>The access rules of a file, entry by entry and in their order, and whether it inherits.</summary>
    [SupportedOSPlatform("windows")]
    private static string RulesOf(string path)
    {
        var security = new FileInfo(path).GetAccessControl(AccessControlSections.Access);
        var entries = security.GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>()
            .Select(rule => $"{rule.AccessControlType} {rule.IdentityReference} {rule.FileSystemRights} ({(rule.IsInherited ? "inherited" : "its own")})");
        return "inheritance " + (security.AreAccessRulesProtected ? "off" : "on") + "\n" + string.Join("\n", entries);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static async Task OnWindowsAFileWithAccessRulesOfItsOwnKeepsThem(bool inheritanceOff)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Access rules are a matter of Windows; see AFileKeepsItsPermissions for Linux and macOS.");
        if (!OperatingSystem.IsWindows()) return;
        using var folder = new Folder();
        string path = folder["rules.pdf"];
        Existing(path);
        var info = new FileInfo(path);
        if (inheritanceOff)
        {
            // Nothing from the folder: this account alone, and one group that may read.
            var alone = new FileSecurity();
            alone.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            alone.AddAccessRule(new FileSystemAccessRule(Me, FileSystemRights.FullControl, AccessControlType.Allow));
            alone.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), FileSystemRights.Read, AccessControlType.Allow));
            info.SetAccessControl(alone);
        }
        else
        {
            // What the folder gives, and two entries of the file's own: one that denies and one that allows.
            var more = info.GetAccessControl();
            more.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinGuestsSid, null), FileSystemRights.Write, AccessControlType.Deny));
            more.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null), FileSystemRights.Read, AccessControlType.Allow));
            info.SetAccessControl(more);
        }
        string before = RulesOf(path);
        File.WriteAllBytes(folder["fresh.bin"], new byte[1]);
        True(before != RulesOf(folder["fresh.bin"]), "the file has other rules than a new file in the folder gets:\n" + before);
        Equal(2, Regex.Matches(before, "its own").Count, "entries of its own");

        string whileEmpty = "";
        await Large().SaveToFileAsync(path, CancellationToken.None, WhileEmpty(path, temporary => { if (OperatingSystem.IsWindows()) whileEmpty = RulesOf(temporary); }));
        Equal(before, whileEmpty, "the temporary file has the rules of the target before any content is written");
        Equal(before, RulesOf(path), "the rules of the file after the save");
        True(File.ReadAllBytes(path).AsSpan().StartsWith("%PDF-"u8), "the file is the new one");
        foreach (var (name, save) in EverySave)
        {
            await save(path);
            Equal(before, RulesOf(path), $"the rules after {name}");
        }
        Equal("fresh.bin, rules.pdf", folder.Files, "the files in the folder");
    }

    [Fact]
    public static async Task OnWindowsAFileWithInheritanceOffKeepsItsEntriesAsTheyAreMarked()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Access rules are a matter of Windows.");
        if (!OperatingSystem.IsWindows()) return;
        using var folder = new Folder();
        string path = folder["marked.pdf"];
        // Inheritance is off, and the entries are still marked as inherited: a file that was made with a copy of
        // another file's rules is like that. No entry is counted as the file's own, and the rules are its own all
        // the same, because nothing comes from the folder.
        using (new FileInfo(path).Create(FileMode.CreateNew, FileSystemRights.Write, FileShare.None, 1, FileOptions.None, FileRules($"D:P(A;ID;FA;;;{Me.Value})(A;ID;FR;;;BU)"))) { }
        Existing(path);
        string before = RulesOf(path);
        True(before.StartsWith("inheritance off", StringComparison.Ordinal) && Regex.Matches(before, "\\(inherited\\)").Count == 2 && !before.Contains("its own", StringComparison.Ordinal), "inheritance is off and both entries are marked as inherited:\n" + before);

        foreach (var (name, save) in SavesWithAHook)
        {
            string whileEmpty = "";
            await save(path, WhileEmpty(path, temporary => { if (OperatingSystem.IsWindows()) whileEmpty = RulesOf(temporary); }));
            Equal(before, whileEmpty, $"{name}: the temporary file when the writing starts");
            Equal(before, RulesOf(path), $"{name}: the rules of the file after the save, marks included");
        }
    }

    [Fact]
    public static async Task OnWindowsAFileWithoutRulesOfItsOwnHasTheRulesOfItsFolder()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Access rules are a matter of Windows.");
        if (!OperatingSystem.IsWindows()) return;
        using var folder = new Folder();
        string path = folder["plain.pdf"];
        Existing(path);
        string before = RulesOf(path);
        True(!before.Contains("its own", StringComparison.Ordinal) && before.StartsWith("inheritance on", StringComparison.Ordinal), "the file only inherits:\n" + before);
        True(PdfDocument.RulesOf(path).MadeWith is null, "the new file is made as the folder makes a file");
        foreach (var (name, save) in SavesWithAHook)
        {
            string whileEmpty = "";
            await save(path, WhileEmpty(path, temporary => { if (OperatingSystem.IsWindows()) whileEmpty = RulesOf(temporary); }));
            Equal(before, whileEmpty, $"{name}: the temporary file when the writing starts");
            // It goes on inheriting: what the folder gives from now on, the file gets.
            Equal(before, RulesOf(path), $"{name}: the rules of the file after the save");
        }
    }

    /// <summary>Who may do what with a file: its entries in their order, without whether each is inherited.</summary>
    [SupportedOSPlatform("windows")]
    private static string WhoMay(string path) =>
        string.Join("\n", RulesOf(path).Split('\n').Skip(1).Select(entry => entry[..entry.LastIndexOf(" (", StringComparison.Ordinal)]));

    /// <summary>
    /// Makes a folder that gives what is made in it rules of the folder's own choosing, and nothing from above.
    /// </summary>
    /// <param name="markedAsInherited">Rules that are set on a folder that exists are marked as inherited
    /// automatically, and so are those of the files made in it; Windows then reports a file that is moved in as one
    /// that inherits. Rules that a folder is made with are not marked, and Windows reports the same moved file as
    /// one with rules of its own. Both kinds of folder exist.</param>
    [SupportedOSPlatform("windows")]
    private static string FolderWithRules(string path, bool markedAsInherited, params FileSystemAccessRule[] forWhatIsMadeInIt)
    {
        var rules = new DirectorySecurity();
        rules.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        foreach (var rule in forWhatIsMadeInIt) rules.AddAccessRule(rule);
        if (markedAsInherited) Directory.CreateDirectory(path).SetAccessControl(rules);
        else rules.CreateDirectory(path);
        return path;
    }

    [SupportedOSPlatform("windows")]
    private static FileSystemAccessRule Allowing(IdentityReference who, FileSystemRights rights, bool alsoOnTheFolder = true) =>
        new(who, rights, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, alsoOnTheFolder ? PropagationFlags.None : PropagationFlags.InheritOnly, AccessControlType.Allow);

    private static (string Name, Func<string, Func<Stream, Stream>, Task> Save)[] SavesWithAHook => new (string, Func<string, Func<Stream, Stream>, Task>)[]
    {
        ("PdfDocument.SaveAsync", (path, hook) => Drawn().SaveToFileAsync(path, CancellationToken.None, hook)),
        ("Document.SaveAsync", (path, hook) => Flow().SaveToFileAsync(path, CancellationToken.None, hook)),
        ("Document.SaveRtfAsync", (path, hook) => Flow().SaveRtfToFileAsync(path, CancellationToken.None, hook)),
        ("PdfDocument.Save", (path, hook) => { Drawn().SaveToFile(path, hook); return Task.CompletedTask; }),
        ("Document.Save", (path, hook) => { Flow().SaveToFile(path, hook); return Task.CompletedTask; }),
        ("Document.SaveRtf", (path, hook) => { Flow().SaveRtfToFile(path, hook); return Task.CompletedTask; }),
    };

    /// <summary>The six methods that save to a path, as a caller calls them: the asynchronous ones, then the synchronous ones.</summary>
    private static (string Name, Func<string, Task> Save)[] EverySave => new (string, Func<string, Task>)[]
    {
        ("PdfDocument.SaveAsync", path => Drawn().SaveAsync(path)),
        ("Document.SaveAsync", path => Flow().SaveAsync(path)),
        ("Document.SaveRtfAsync", path => Flow().SaveRtfAsync(path)),
        ("PdfDocument.Save", path => { Drawn().Save(path); return Task.CompletedTask; }),
        ("Document.Save", path => { Flow().Save(path); return Task.CompletedTask; }),
        ("Document.SaveRtf", path => { Flow().SaveRtf(path); return Task.CompletedTask; }),
    };

    /// <summary>Writes into a file in place, as the messages of a refused save advise.</summary>
    private static void SaveInPlace(string path)
    {
        using var stream = new FileStream(path, FileMode.Truncate, FileAccess.Write);
        Drawn().Save(stream);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public static async Task OnWindowsAFileMovedInFromAFolderWithOtherRulesIsOpenToTheSameAccountsAfterASave(bool intoTheWiderFolder, bool markedAsInherited)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Access rules are a matter of Windows.");
        if (!OperatingSystem.IsWindows()) return;
        using var folder = new Folder();
        // What is made in "wide", everyone may read; what is made in "tight", only this account.
        var everyone = new SecurityIdentifier(WellKnownSidType.WorldSid, null);
        string wide = FolderWithRules(folder["wide"], markedAsInherited, Allowing(Me, FileSystemRights.FullControl), Allowing(everyone, FileSystemRights.ReadAndExecute));
        string tight = FolderWithRules(folder["tight"], markedAsInherited, Allowing(Me, FileSystemRights.FullControl));
        string start = Path.Combine(intoTheWiderFolder ? tight : wide, "report.pdf"), there = intoTheWiderFolder ? wide : tight;
        string path = Path.Combine(there, "report.pdf"), fresh = Path.Combine(there, "fresh.bin");
        Existing(start);

        // A move within a volume leaves a file the entries that its old folder gave it.
        File.Move(start, path);
        File.WriteAllBytes(fresh, new byte[1]);
        string before = WhoMay(path), asMoved = RulesOf(path);
        True(before != WhoMay(fresh), "a new file in the folder is open to other accounts than the moved one:\n" + WhoMay(fresh));
        Equal(!intoTheWiderFolder, before.Contains(everyone.Value, StringComparison.Ordinal), "everyone may read the file before the save");
        Equal(intoTheWiderFolder, WhoMay(fresh).Contains(everyone.Value, StringComparison.Ordinal), "everyone may read a new file in the folder");
        // Where the rules of the folders are marked as inherited automatically, Windows reports the moved file as one
        // that only inherits. Elsewhere it compares the file with its new folder and reports what does not fit as
        // rules of the file's own.
        bool onlyInherits = asMoved.StartsWith("inheritance on", StringComparison.Ordinal) && !asMoved.Contains("its own", StringComparison.Ordinal);
        if (markedAsInherited) True(onlyInherits, "Windows reports the moved file as one that only inherits:\n" + asMoved);

        // That the folder gives other rules is seen before a file is made: the temporary file is made with the rules
        // it is to have, and has those of its folder at no time.
        True(PdfDocument.RulesOf(path).MadeWith is FileSecurity, "the temporary file is made with rules");
        True(PdfDocument.RulesOf(fresh).MadeWith is null, "and for a file that has what the folder gives, like any file");

        foreach (var (name, save) in SavesWithAHook)
        {
            string whoWhileEmpty = "?", rulesWhileEmpty = "?";
            await save(path, WhileEmpty(path, temporary =>
            {
                if (!OperatingSystem.IsWindows()) return;
                whoWhileEmpty = WhoMay(temporary);
                rulesWhileEmpty = RulesOf(temporary);
            }));
            Equal(before, whoWhileEmpty, $"{name}: who may open the temporary file when the writing starts");
            Equal(before, WhoMay(path), $"{name}: who may open the file after the save");
            string after = RulesOf(path);
            // A file that only inherits what its folder does not give: nothing but entries of the file's own can
            // hold that, so every entry is its own afterwards and it inherits no more. A file that Windows reports
            // with rules of its own keeps just those.
            if (onlyInherits) True(after.StartsWith("inheritance off", StringComparison.Ordinal) && !after.Contains("(inherited)", StringComparison.Ordinal), $"{name}: every entry is the file's own after the save, and inheritance is off:\n" + after);
            else Equal(asMoved, after, $"{name}: the rules of the file after the save");
            Equal(after, rulesWhileEmpty, $"{name}: the temporary file had just these rules when the writing started");
        }
        True(File.ReadAllText(path, Encoding.Latin1).StartsWith("{\\rtf", StringComparison.Ordinal), "the file is the one that was saved last");
        Equal("fresh.bin, report.pdf", string.Join(", ", Directory.GetFiles(there).Select(Path.GetFileName).Order(StringComparer.Ordinal)), "the files in the folder");
    }

    [Fact]
    public static async Task OnWindowsAFileWithAnEntryForAnotherAccountThanItsFolderWouldGiveKeepsThatEntry()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Access rules are a matter of Windows.");
        if (!OperatingSystem.IsWindows()) return;
        using var folder = new Folder();
        // "shared" gives whoever makes a file there the right to change it, as shared folders often do. The file
        // here has that right for another account, as a file has that another account made there. It is brought
        // about with a move, because a test has one account.
        var users = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null);
        var creator = new SecurityIdentifier(WellKnownSidType.CreatorOwnerSid, null);
        string theirs = FolderWithRules(folder["theirs"], markedAsInherited: true, Allowing(Me, FileSystemRights.FullControl), Allowing(users, FileSystemRights.Modify));
        string shared = FolderWithRules(folder["shared"], markedAsInherited: true, Allowing(Me, FileSystemRights.FullControl), Allowing(creator, FileSystemRights.Modify, alsoOnTheFolder: false));
        string path = Path.Combine(shared, "report.pdf"), fresh = Path.Combine(shared, "fresh.bin");
        Existing(Path.Combine(theirs, "report.pdf"));
        File.Move(Path.Combine(theirs, "report.pdf"), path);
        File.WriteAllBytes(fresh, new byte[1]);
        string before = WhoMay(path), asMoved = RulesOf(path);
        True(before.Contains($"Allow {users.Value} Modify", StringComparison.Ordinal), "the file has the entry for the other account:\n" + before);
        // "The creator" of a file is its owner: this account, or the administrators' group where this account runs
        // with the rights of an administrator, as it does in CI.
        var owner = (SecurityIdentifier)new FileInfo(fresh).GetAccessControl(AccessControlSections.Owner).GetOwner(typeof(SecurityIdentifier))!;
        True(!WhoMay(fresh).Contains(users.Value, StringComparison.Ordinal) && WhoMay(fresh).Contains($"Allow {owner.Value} Modify", StringComparison.Ordinal), $"a new file has it for its owner, {owner.Value}, and not for the other account:\n" + WhoMay(fresh));
        bool onlyInherits = asMoved.StartsWith("inheritance on", StringComparison.Ordinal) && !asMoved.Contains("its own", StringComparison.Ordinal);
        True(onlyInherits, "Windows reports the file as one that only inherits:\n" + asMoved);

        // Which account "the creator" of a new file will be is not worked out beforehand: the new file is made like
        // any file, compared, and given the entries of the old one while it is empty.
        True(PdfDocument.RulesOf(path).MadeWith is null, "the new file is made as the folder makes a file");
        foreach (var (name, save) in SavesWithAHook)
        {
            string whoWhileEmpty = "?", rulesWhileEmpty = "?";
            long lengthThen = -1;
            await save(path, WhileEmpty(path, temporary =>
            {
                if (!OperatingSystem.IsWindows()) return;
                whoWhileEmpty = WhoMay(temporary);
                rulesWhileEmpty = RulesOf(temporary);
                lengthThen = new FileInfo(temporary).Length;
            }));
            Equal(0L, lengthThen, $"{name}: nothing is written yet when the look is taken");
            Equal(before, whoWhileEmpty, $"{name}: who may open the temporary file when the writing starts");
            Equal(before, WhoMay(path), $"{name}: who may open the file after the save");
            string after = RulesOf(path);
            True(after.StartsWith("inheritance off", StringComparison.Ordinal) && !after.Contains("(inherited)", StringComparison.Ordinal), $"{name}: every entry is the file's own after the save, and inheritance is off:\n" + after);
            Equal(after, rulesWhileEmpty, $"{name}: the temporary file had just these rules when the writing started");
        }
        Equal("fresh.bin, report.pdf", string.Join(", ", Directory.GetFiles(shared).Select(Path.GetFileName).Order(StringComparer.Ordinal)), "the files in the folder");
    }

    [SupportedOSPlatform("windows")]
    private static FileSecurity FileRules(string sddl)
    {
        var rules = new FileSecurity();
        rules.SetSecurityDescriptorSddlForm(sddl, AccessControlSections.Access);
        return rules;
    }

    [SupportedOSPlatform("windows")]
    private static DirectorySecurity FolderRules(string sddl)
    {
        var rules = new DirectorySecurity();
        rules.SetSecurityDescriptorSddlForm(sddl, AccessControlSections.Access);
        return rules;
    }

    [Fact]
    public static void OnWindowsWhatAFolderGivesANewFileIsToldFromItsEntries()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Access rules are a matter of Windows.");
        if (!OperatingSystem.IsWindows()) return;
        string me = Me.Value;
        static bool Other(string file, string folder) => OperatingSystem.IsWindows() && PdfDocument.FolderGivesOtherRules(FileRules(file), FolderRules(folder));

        string gives = $"D:P(A;OICI;FA;;;{me})(A;OICI;0x1200a9;;;WD)";
        True(!Other($"D:AI(A;ID;FA;;;{me})(A;ID;0x1200a9;;;WD)", gives), "a file with what the folder gives");
        True(!Other($"D:AI(A;ID;0x1200a9;;;WD)(A;ID;FA;;;{me})", gives), "the same entries in another order: not surely other");
        True(Other($"D:AI(A;ID;FA;;;{me})", gives), "an entry fewer than the folder gives");
        True(Other($"D:AI(A;ID;FA;;;{me})(A;ID;0x1200a9;;;WD)(A;ID;FR;;;BU)", gives), "an entry more");
        True(Other($"D:AI(A;ID;FA;;;{me})(A;ID;FR;;;WD)", gives), "other rights for an account");
        True(Other($"D:AI(A;ID;FA;;;{me})(D;ID;0x1200a9;;;WD)", gives), "an entry that denies where the folder allows");
        True(Other($"D:AI(A;ID;FA;;;{me})(A;ID;0x1200a9;;;BU)", gives), "the rights for another account");

        // Entries of the folder that do not pass to files, and ones that pass to files only.
        True(!Other($"D:AI(A;ID;FA;;;{me})", $"D:P(A;OICI;FA;;;{me})(A;CI;0x1200a9;;;WD)(A;;FR;;;BU)"), "an entry for subfolders and one for the folder itself give a file nothing");
        True(Other($"D:AI(A;ID;FA;;;{me})(A;ID;0x1200a9;;;WD)", $"D:P(A;OICI;FA;;;{me})(A;CI;0x1200a9;;;WD)"), "so a file that has such an entry has it from elsewhere");
        True(!Other($"D:AI(A;ID;FA;;;{me})(A;ID;FR;;;BU)", $"D:P(A;OICI;FA;;;{me})(A;OIIO;FR;;;BU)"), "an entry for files only passes");

        // Rights named in general are written out for a file.
        True(!Other($"D:AI(A;ID;FA;;;{me})(A;ID;0x1200a9;;;WD)(A;ID;FW;;;BU)", $"D:P(A;OICIIO;GA;;;{me})(A;OICIIO;GRGX;;;WD)(A;OICIIO;GW;;;BU)"), "all, read and execute, write");
        True(Other($"D:AI(A;ID;FA;;;{me})(A;ID;FR;;;WD)(A;ID;FW;;;BU)", $"D:P(A;OICIIO;GA;;;{me})(A;OICIIO;GRGX;;;WD)(A;OICIIO;GW;;;BU)"), "read is not read and execute");
        True(!Other($"D:AI(A;ID;FA;;;{me})(A;ID;FR;;;WD)(A;ID;FX;;;BU)", $"D:P(A;OICIIO;GA;;;{me})(A;OICIIO;GR;;;WD)(A;OICIIO;GX;;;BU)"), "read alone, execute alone");

        // An entry for "the creator" becomes one for the account that makes the file, whichever that is.
        True(!Other($"D:AI(A;ID;FA;;;{me})(A;ID;0x1301bf;;;BU)", $"D:P(A;OICI;FA;;;{me})(A;OICIIO;0x1301bf;;;CO)"), "an entry that the creator may have got");
        True(Other($"D:AI(A;ID;FA;;;{me})(A;ID;FR;;;BU)", $"D:P(A;OICI;FA;;;{me})(A;OICIIO;0x1301bf;;;CO)"), "but not with other rights");
        True(Other($"D:AI(A;ID;FA;;;{me})", $"D:P(A;OICI;FA;;;{me})(A;OICIIO;FR;;;CO)"), "and a creator's entry that the file has for nobody");
    }

    [Fact]
    public static void OnWindowsAFileThatAFolderMadeIsNotTakenForOneWithOtherRules()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Access rules are a matter of Windows.");
        if (!OperatingSystem.IsWindows()) return;
        using var folder = new Folder();
        string me = Me.Value;
        // What Windows itself gives a new file in folders with rules of several kinds: rights named in general and
        // for "the creator", entries for subfolders only, for files only and for this level only, a denying entry.
        // To take such a file for one with other rules than its folder gives would stop it inheriting for nothing.
        var kinds = new (string Name, string? Rules)[]
        {
            ("as-the-temporary-folder", null),
            ("general-and-creator", $"D:P(A;OICI;FA;;;{me})(A;OICIIO;GA;;;CO)(A;OICIIO;GRGX;;;WD)"),
            ("general-one-by-one", $"D:P(A;OICI;FA;;;{me})(A;OICIIO;GR;;;WD)(A;OICIIO;GX;;;BU)(A;OICIIO;GW;;;BG)"),
            ("subfolders-or-files-only", $"D:P(A;OICI;FA;;;{me})(A;CI;0x1200a9;;;WD)(A;OIIO;FR;;;BU)"),
            ("this-level-only", $"D:P(A;OICINP;FA;;;{me})(A;OINP;FR;;;WD)"),
            ("denying", $"D:P(D;OICI;WD;;;BG)(A;OICI;FA;;;{me})(A;OICI;0x1301bf;;;BU)"),
        };
        string tight = FolderWithRules(folder["tight"], markedAsInherited: true, Allowing(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), FileSystemRights.FullControl), Allowing(Me, FileSystemRights.Modify));
        foreach (var (name, rules) in kinds)
        {
            var made = Directory.CreateDirectory(folder[name]);
            if (rules is not null) made.SetAccessControl(FolderRules(rules));
            string fresh = Path.Combine(made.FullName, "fresh.bin"), moved = Path.Combine(made.FullName, "moved.bin");
            File.WriteAllBytes(fresh, new byte[1]);
            string has = new FileInfo(fresh).GetAccessControl(AccessControlSections.Access).GetSecurityDescriptorSddlForm(AccessControlSections.Access);
            string gives = made.GetAccessControl(AccessControlSections.Access).GetSecurityDescriptorSddlForm(AccessControlSections.Access);
            True(!PdfDocument.FolderGivesOtherRules(new FileInfo(fresh).GetAccessControl(AccessControlSections.Access), made.GetAccessControl(AccessControlSections.Access)), $"{name}: a file that the folder made has what the folder gives; the file {has}, the folder {gives}");
            True(PdfDocument.RulesOf(fresh).MadeWith is null, $"{name}: and the file that replaces it is made like any file");

            // A file from a folder that gives the system everything and this account less has what none of these give.
            File.WriteAllBytes(Path.Combine(tight, "moved.bin"), new byte[1]);
            File.Move(Path.Combine(tight, "moved.bin"), moved);
            True(PdfDocument.FolderGivesOtherRules(new FileInfo(moved).GetAccessControl(AccessControlSections.Access), made.GetAccessControl(AccessControlSections.Access)), $"{name}: a file moved in has other rules; the folder {gives}");
        }
    }

    [Fact]
    public static async Task OnWindowsASaveThatCannotKeepTheRulesOfTheFileWritesNothing()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Access rules are a matter of Windows.");
        if (!OperatingSystem.IsWindows()) return;
        using var folder = new Folder();
        // In "locked", the owner of a file may not give it other permissions: the entry for "owner rights" takes
        // away what an owner may otherwise always do. Files can be made, written, renamed and deleted there.
        const FileSystemRights most = FileSystemRights.FullControl & ~(FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership);
        string tight = FolderWithRules(folder["tight"], markedAsInherited: true, Allowing(Me, FileSystemRights.FullControl));
        string locked = FolderWithRules(folder["locked"], markedAsInherited: true, Allowing(Me, most), Allowing(new SecurityIdentifier("S-1-3-4"), most, alsoOnTheFolder: false));
        string path = Path.Combine(locked, "report.pdf"), fresh = Path.Combine(locked, "fresh.bin");
        byte[] old = Existing(Path.Combine(tight, "report.pdf"));
        File.Move(Path.Combine(tight, "report.pdf"), path);
        File.WriteAllBytes(fresh, new byte[1]);
        string before = RulesOf(path);
        True(WhoMay(path) != WhoMay(fresh), "a new file in the folder is open to other accounts than the moved one:\n" + WhoMay(fresh));
        True(before.StartsWith("inheritance on", StringComparison.Ordinal) && !before.Contains("its own", StringComparison.Ordinal), "Windows reports the moved file as one that only inherits:\n" + before);
        var open = new FileSecurity();
        open.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        open.AddAccessRule(new FileSystemAccessRule(Me, FileSystemRights.FullControl, AccessControlType.Allow));
        try { new FileInfo(fresh).SetAccessControl(open); Assert.Skip("This account can change the permissions of a file in that folder all the same (it uses a privilege), so there is nothing to test."); }
        catch (UnauthorizedAccessException) { }

        foreach (var (name, save) in SavesWithAHook)
        {
            bool handedOn = false;
            var refused = await Thrown(() => save(path, file => { handedOn = true; return file; }));
            Equal(typeof(UnauthorizedAccessException), refused?.GetType(), $"{name}: a save whose new file cannot be given the rules of the old one");
            True(refused!.Message.StartsWith($"The permissions (access rules) of '{path}' could not be kept, and nothing was saved: the new file could not be given them", StringComparison.Ordinal), "the message says what could not be done: " + refused.Message);
            True(refused.Message.Contains("the right to change the permissions of a new file in that folder", StringComparison.Ordinal), "which right it takes: " + refused.Message);
            True(refused.Message.Contains("Save(stream) or SaveAsync(stream)", StringComparison.Ordinal), "and how to write in place instead: " + refused.Message);
            True(refused.InnerException is UnauthorizedAccessException, "what Windows said is kept: " + refused.InnerException?.GetType().Name);
            True(!handedOn, $"{name}: the file was not handed on for writing: no content was written");
            Unchanged(path, old, "the file");
            Equal(before, RulesOf(path), "the rules of the file");
            Equal("fresh.bin, report.pdf", string.Join(", ", Directory.GetFiles(locked).Select(Path.GetFileName).Order(StringComparer.Ordinal)), "the files in the folder: the temporary file is gone");
        }

        // What the message advises works, and touches no rules.
        SaveInPlace(path);
        Equal(before, RulesOf(path), "the rules of the file after a save into it");
        Equal("Drawn", TitleOf(path));
    }

    [Fact]
    public static void OnWindowsRulesThatTheNewFileDoesNotTakeAsTheyWereGivenAreRefused()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Access rules are a matter of Windows.");
        if (!OperatingSystem.IsWindows()) return;
        using var folder = new Folder();
        static FileSecurity Rules(string sddl)
        {
            var rules = new FileSecurity();
            if (OperatingSystem.IsWindows()) rules.SetSecurityDescriptorSddlForm(sddl, AccessControlSections.Access);
            return rules;
        }

        // Rules that a file takes: they are given to it, with nothing from the folder.
        string taken = folder["taken.tmp"];
        using (var file = new FileStream(taken, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            PdfDocument.KeepRules(file, Rules($"D:AI(A;ID;FR;;;WD)(A;ID;FA;;;{Me.Value})"), folder["report.pdf"]);
            Equal($"Allow S-1-1-0 Read, Synchronize\nAllow {Me.Value} FullControl", WhoMay(taken), "who may open the file");
            True(RulesOf(taken).StartsWith("inheritance off", StringComparison.Ordinal) && !RulesOf(taken).Contains("(inherited)", StringComparison.Ordinal), "as rules of its own:\n" + RulesOf(taken));
            // And a file that has them already is left alone.
            PdfDocument.KeepRules(file, new FileInfo(taken).GetAccessControl(AccessControlSections.Access), folder["report.pdf"]);
        }

        // Windows stores a "generic read" as the rights it stands for. What the file then has is not what it was
        // given, and the save does not go on with rules it did not ask for.
        string changed = folder["changed.tmp"];
        using (var file = new FileStream(changed, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            var generic = Rules($"D:P(A;;GR;;;WD)(A;;FA;;;{Me.Value})");
            var refused = Assert.Throws<UnauthorizedAccessException>(() => { if (OperatingSystem.IsWindows()) PdfDocument.KeepRules(file, generic, folder["report.pdf"]); });
            True(refused.Message.StartsWith($"The permissions (access rules) of '{folder["report.pdf"]}' could not be kept, and nothing was saved: the new file did not take them as they were given.", StringComparison.Ordinal), "the message says what happened: " + refused.Message);
            True(refused.Message.Contains("Save(stream) or SaveAsync(stream)", StringComparison.Ordinal), "and how to write in place instead: " + refused.Message);
            Equal(0L, file.Length, "nothing was written");
        }
    }

    [Fact]
    public static void OnWindowsRulesAreAlikeOnlyWhenEveryEntryAndTheInheritanceAre()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Access rules are a matter of Windows.");
        if (!OperatingSystem.IsWindows()) return;
        static FileSecurity Rules(string sddl)
        {
            var rules = new FileSecurity();
            if (OperatingSystem.IsWindows()) rules.SetSecurityDescriptorSddlForm(sddl, AccessControlSections.Access);
            return rules;
        }
        string me = Me.Value;
        var inherited = Rules($"D:AI(A;ID;FR;;;WD)(A;ID;FA;;;{me})");
        True(PdfDocument.SameRules(inherited, Rules($"D:AI(A;ID;FR;;;WD)(A;ID;FA;;;{me})")), "the same rules");
        True(PdfDocument.SameRules(inherited, Rules($"D:(A;ID;FR;;;WD)(A;ID;FA;;;{me})")), "the mark \"inherited automatically\" on the list is not looked at: a file that is made with rules does not have it");
        foreach (var (other, what) in new[]
        {
            ($"D:AI(A;ID;FA;;;WD)(A;ID;FA;;;{me})", "other rights in one entry"),
            ($"D:AI(D;ID;FR;;;WD)(A;ID;FA;;;{me})", "an entry that denies where the other allows"),
            ($"D:AI(A;ID;FR;;;BU)(A;ID;FA;;;{me})", "an entry for another account"),
            ($"D:AI(A;ID;FA;;;{me})", "an entry fewer"),
            ($"D:AI(A;ID;FR;;;WD)(A;ID;FA;;;{me})(A;ID;FR;;;BU)", "an entry more"),
            ($"D:AI(A;;FR;;;WD)(A;ID;FA;;;{me})", "an entry of its own where the other inherits it"),
            ($"D:PAI(A;ID;FR;;;WD)(A;ID;FA;;;{me})", "inheritance off"),
            ("D:AI", "no entry"),
        })
        {
            True(!PdfDocument.SameRules(inherited, Rules(other)), what + ": not alike");
            True(!PdfDocument.SameRules(Rules(other), inherited), what + ": not alike, the other way round");
        }

        // As rules of a file's own: the same accounts and rights, no entry inherited, inheritance off.
        var own = PdfDocument.AsRulesOfItsOwn(inherited);
        True(PdfDocument.SameRules(own, Rules($"D:P(A;;FR;;;WD)(A;;FA;;;{me})")), "as rules of its own: " + own.GetSecurityDescriptorSddlForm(AccessControlSections.Access));
        True(own.AreAccessRulesProtected, "inheritance is off");
        True(PdfDocument.SameRules(PdfDocument.AsRulesOfItsOwn(own), own), "and again: the same");
        // An entry that denies stays where it is, also when Windows would sort it elsewhere: the order decides who gets in.
        var denying = Rules($"D:AI(A;;FA;;;{me})(D;ID;FR;;;WD)(A;ID;FR;;;BU)");
        // Windows writes some accounts with two letters, the first administrator of a machine for one, which is the
        // account in CI. So what is expected is written by Windows too.
        Equal(Rules($"D:P(A;;FA;;;{me})(D;;FR;;;WD)(A;;FR;;;BU)").GetSecurityDescriptorSddlForm(AccessControlSections.Access), PdfDocument.AsRulesOfItsOwn(denying).GetSecurityDescriptorSddlForm(AccessControlSections.Access), "an allowing entry of its own before an inherited denying one");
        True(PdfDocument.AsRulesOfItsOwn(denying).GetSecurityDescriptorSddlForm(AccessControlSections.Access).EndsWith(")(D;;FR;;;WD)(A;;FR;;;BU)", StringComparison.Ordinal), "the denying entry is the second of three: " + PdfDocument.AsRulesOfItsOwn(denying).GetSecurityDescriptorSddlForm(AccessControlSections.Access));
    }

    [Fact]
    public static async Task OnWindowsAFileThatInheritsNothingAndAllowsNothingDoesNotGetWiderRules()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Access rules are a matter of Windows.");
        if (!OperatingSystem.IsWindows()) return;
        using var folder = new Folder();
        string path = folder["closed.pdf"];
        byte[] old = Existing(path);
        var info = new FileInfo(path);
        // Inheritance off and no entry: nobody may open the file. Its owner may still read and change the rules.
        var nobody = new FileSecurity();
        nobody.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        info.SetAccessControl(nobody);
        Exception? outcome;
        try
        {
            string before = RulesOf(path);
            Equal("inheritance off\n", before, "the rules of the file");
            Equal(typeof(UnauthorizedAccessException), Assert.ThrowsAny<Exception>(() => File.ReadAllBytes(path)).GetType(), "reading the file");
            string whileEmpty = "?";
            outcome = await Thrown(() => Drawn().SaveToFileAsync(path, CancellationToken.None, WhileEmpty(path, temporary => { if (OperatingSystem.IsWindows()) whileEmpty = RulesOf(temporary); })));
            Equal(before, whileEmpty, "the temporary file has no entry either, before any content is written");
            Equal(before, RulesOf(path), "the rules of the file after the save");
        }
        finally
        {
            // Open again, to look at it and to clear up.
            var open = new FileSecurity();
            open.SetAccessRuleProtection(isProtected: false, preserveInheritance: false);
            new FileInfo(path).SetAccessControl(open);
        }
        // Windows does not rename a file that this account may not open at all: the save fails and leaves the file. What it must not do is put a file with the wider rules of the folder in its place; that
        // the rules are the same was looked at above. (An account with more privileges may get the rename done.)
        if (outcome is null) Equal("Drawn", TitleOf(path));
        else
        {
            Equal(typeof(IOException), outcome.GetType(), "a save over a file that nobody may open");
            Unchanged(path, old, "the file");
        }
        Equal("closed.pdf", folder.Files, "the files in the folder");
    }

    [Fact]
    public static async Task OnWindowsAFileWhoseRulesCannotBeReadIsNotReplaced()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Access rules are a matter of Windows.");
        if (!OperatingSystem.IsWindows()) return;
        using var folder = new Folder();
        string path = folder["closed.pdf"];
        byte[] old = Existing(path);
        // Opened while it can be: this is how the test reads the file afterwards.
        using var reader = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        // This account may write and delete the file, and may not read its rules. The entry for "owner rights"
        // takes away what the owner of a file may otherwise always do, which is to read its rules.
        const FileSystemRights most = FileSystemRights.FullControl & ~FileSystemRights.ReadPermissions;
        var closed = new FileSecurity();
        closed.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        closed.AddAccessRule(new FileSystemAccessRule(Me, most, AccessControlType.Allow));
        closed.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier("S-1-3-4"), most, AccessControlType.Allow));
        new FileInfo(path).SetAccessControl(closed);
        try { new FileInfo(path).GetAccessControl(AccessControlSections.Access); Assert.Skip("This account can read the rules of the file all the same (it uses a privilege), so there is nothing to test."); }
        catch (UnauthorizedAccessException) { }

        foreach (var (name, save) in EverySave)
        {
            var refused = await Thrown(() => save(path));
            Equal(typeof(IOException), refused?.GetType(), $"{name}: a file whose rules cannot be read");
            True(refused!.Message.Contains($"The access rules of '{path}' could not be read", StringComparison.Ordinal), "the message says what could not be done: " + refused.Message);
            True(refused.Message.Contains("nothing was saved", StringComparison.Ordinal) && refused.Message.Contains("Save(stream) or SaveAsync(stream)", StringComparison.Ordinal), "and how to write in place instead: " + refused.Message);
            True(refused.InnerException is UnauthorizedAccessException, "what Windows said is kept: " + refused.InnerException?.GetType().Name);
            Equal("closed.pdf", folder.Files, "the files in the folder: nothing was made");
        }

        var now = new byte[old.Length + 1];
        Equal(old.Length, reader.ReadAtLeast(now, now.Length, throwOnEndOfStream: false), "the length of the file");
        True(now.AsSpan(0, old.Length).SequenceEqual(old), "a file whose rules cannot be read keeps its bytes");
        Equal(LongAgo, File.GetLastWriteTimeUtc(path), "and the time it was written");
    }

    // ---- targets that are refused ------------------------------------------------------------------

    [Fact]
    public static async Task AReadOnlyFileAndAFolderAreRefused()
    {
        using var folder = new Folder();

        // Read-only: the attribute on Windows; no permission to write on Linux and macOS, where a rename would replace the file all the same.
        string readOnly = folder["read-only.pdf"];
        byte[] old = Existing(readOnly);
        var modes = OperatingSystem.IsWindows()
            ? new UnixFileMode[] { 0 }
            : new[] { UnixFileMode.UserRead | UnixFileMode.GroupRead | UnixFileMode.OtherRead, UnixFileMode.UserRead, UnixFileMode.None };
        foreach (var mode in modes)
        {
            if (OperatingSystem.IsWindows()) File.SetAttributes(readOnly, FileAttributes.ReadOnly);
            else File.SetUnixFileMode(readOnly, mode);
            foreach (var (name, save) in EverySave)
            {
                var actual = await Thrown(() => save(readOnly));
                Equal(typeof(UnauthorizedAccessException), actual?.GetType(), $"{name} to a read-only file ({mode})");
                // Said at the first look at the file, before anything is written anywhere.
                Equal($"Access to the path '{readOnly}' is denied: the file is read-only.", actual!.Message, "the message names the file and says why");
                Equal(Path.GetFileName(readOnly), folder.Files, "the files in the folder");
            }
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(readOnly, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            True(File.ReadAllBytes(readOnly).AsSpan().SequenceEqual(old), $"a read-only file keeps its bytes ({mode})");
        }

        // A folder.
        Directory.CreateDirectory(folder["folder.pdf"]);
        foreach (var (name, save) in EverySave)
        {
            var actual = await Thrown(() => save(folder["folder.pdf"]));
            Equal(typeof(UnauthorizedAccessException), actual?.GetType(), $"{name} to a folder");
            Equal($"Access to the path '{folder["folder.pdf"]}' is denied: it is a folder.", actual!.Message, "the message names it and says why");
        }

        // A folder that does not exist: found when the temporary file is made, after the document is made.
        string nowhere = Path.Combine(folder["missing"], "a.pdf");
        True(Drawn().SaveAsync(nowhere).IsFaulted, "SaveAsync does not throw at the call");
        foreach (var (name, save) in EverySave)
        {
            var missing = await Thrown(() => save(nowhere));
            Equal(typeof(DirectoryNotFoundException), missing?.GetType(), $"{name} to a missing folder");
            // The system names the file it could not make, which is the temporary one; the caller knows the target.
            Equal($"Could not find a part of the path '{nowhere}'.", missing!.Message, $"{name}: the message names the target");
        }

        Equal("folder.pdf, read-only.pdf", folder.Files, "the files in the folder: no temporary file is left");
    }

    [Fact]
    public static async Task AFolderThatAllowsNoNewFileGivesAnErrorThatSaysWhatIsNeeded()
    {
        using var folder = new Folder();
        string path = folder["report.pdf"];
        byte[] old = Existing(path);
        Assert.SkipWhen(!OperatingSystem.IsWindows() && Environment.IsPrivilegedProcess, "An administrator on Linux may create files in any folder.");
        Action allowAgain = ForbidNewFilesIn(folder.Path);
        try
        {
            foreach (var (name, save, to) in EverySave.SelectMany(each => new[] { (each.Name, each.Save, path), (each.Name, each.Save, folder["other.pdf"]) }))
            {
                var refused = await Thrown(() => save(to));
                Equal(typeof(UnauthorizedAccessException), refused?.GetType(), $"{name}: a folder in which no file can be created");
                True(refused!.Message.Contains($"No file can be created in the folder '{folder.Path}'", StringComparison.Ordinal), "the message names the folder: " + refused.Message);
                True(refused.Message.Contains("needs to create a file in that folder", StringComparison.Ordinal), "and says what the method needs: " + refused.Message);
                True(refused.Message.Contains("Save(stream) or SaveAsync(stream)", StringComparison.Ordinal), "and how to write in place instead: " + refused.Message);
                Unchanged(path, old, "a file in such a folder");
            }
            // What the message advises writes into the file that is there, and needs nothing from the folder.
            SaveInPlace(path);
            Equal("Drawn", TitleOf(path));
        }
        finally { allowAgain(); }
        Equal("report.pdf", folder.Files, "the files in the folder");
    }

    /// <summary>Takes away this account's right to create files in a folder. Returns what gives it back.</summary>
    private static Action ForbidNewFilesIn(string folder)
    {
        if (!OperatingSystem.IsWindows())
        {
            var mode = File.GetUnixFileMode(folder);
            File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserExecute);
            return () => { if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(folder, mode); };
        }
        return Deny(folder, FileSystemRights.CreateFiles);
    }

    /// <summary>Adds a rule to a file or folder that denies this account something. Returns what takes the rule off again.</summary>
    [SupportedOSPlatform("windows")]
    private static Action Deny(string path, FileSystemRights rights)
    {
        var rule = new FileSystemAccessRule(Me, rights, AccessControlType.Deny);
        if (Directory.Exists(path))
        {
            var directory = new DirectoryInfo(path);
            var security = directory.GetAccessControl();
            security.AddAccessRule(rule);
            directory.SetAccessControl(security);
            return () => { var now = directory.GetAccessControl(); now.RemoveAccessRule(rule); directory.SetAccessControl(now); };
        }
        var file = new FileInfo(path);
        var rules = file.GetAccessControl();
        rules.AddAccessRule(rule);
        file.SetAccessControl(rules);
        return () => { var now = file.GetAccessControl(); now.RemoveAccessRule(rule); file.SetAccessControl(now); };
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public static async Task ATemporaryFileThatCannotBeRemovedIsNamedInTheError(bool overAFile)
    {
        using var folder = new Folder();
        string path = folder["report.pdf"];
        byte[] old = overAFile ? Existing(path) : Array.Empty<byte>();
        Assert.SkipWhen(!OperatingSystem.IsWindows() && Environment.IsPrivilegedProcess, "An administrator on Linux may rename and delete files in any folder.");
        string temporary = "";
        var putBack = new List<Action>();
        Exception? failed;
        try
        {
            // Once the temporary file is there, this account loses the right to rename or delete it: the rename
            // fails, and so does the tidying up. (On Windows that takes a rule on the file and one on its folder.)
            failed = await Thrown(() => Drawn().SaveToFileAsync(path, CancellationToken.None, WhileEmpty(path, made =>
            {
                temporary = made;
                if (OperatingSystem.IsWindows())
                {
                    putBack.Add(Deny(made, FileSystemRights.Delete));
                    putBack.Add(Deny(folder.Path, FileSystemRights.DeleteSubdirectoriesAndFiles));
                }
                else putBack.Add(ForbidNewFilesIn(folder.Path));
            })));
        }
        finally { foreach (var undo in putBack) undo(); }

        // Windows cannot tell this from a file that is in use, tries for a second and reports an IOException.
        Equal(OperatingSystem.IsWindows() ? typeof(IOException) : typeof(UnauthorizedAccessException), failed?.GetType(), "a save whose temporary file can be neither renamed nor deleted");
        True(failed!.Message.Contains($"The temporary file '{temporary}' could not be removed", StringComparison.Ordinal), "the message names the temporary file: " + failed.Message);
        True(failed.InnerException is IOException or UnauthorizedAccessException, "the first failure is kept: " + failed.InnerException?.GetType().Name);
        if (overAFile) Unchanged(path, old, "the target");
        else
        {
            True(!File.Exists(path), "no file is made");
            // Where no file is, none is "in use": the message says what was refused.
            if (OperatingSystem.IsWindows())
                True(failed.Message.Contains($"No file could be put at '{path}'", StringComparison.Ordinal) && failed.Message.Contains("No file was made.", StringComparison.Ordinal), "the message says what did not happen: " + failed.Message);
        }
        True(File.Exists(temporary), "the temporary file is still there");
        File.Delete(temporary);
        Equal(overAFile ? "report.pdf" : "", folder.Files, "the files in the folder");
    }

    [Fact]
    public static async Task ACancelledSaveWhoseTemporaryFileCannotBeRemovedNamesItToo()
    {
        using var folder = new Folder();
        string path = folder["report.pdf"];
        byte[] old = Existing(path);
        Assert.SkipWhen(!OperatingSystem.IsWindows() && Environment.IsPrivilegedProcess, "An administrator on Linux may delete files in any folder.");
        string temporary = "";
        var putBack = new List<Action>();
        using var cancel = new CancellationTokenSource();
        Exception? cancelled;
        try
        {
            // Once the temporary file is there, this account loses the right to delete it; when all of it is written, the save is cancelled.
            cancelled = await Thrown(() => Large().SaveToFileAsync(path, cancel.Token, file =>
            {
                temporary = TemporaryIn(folder.Path);
                if (OperatingSystem.IsWindows())
                {
                    putBack.Add(Deny(temporary, FileSystemRights.Delete));
                    putBack.Add(Deny(folder.Path, FileSystemRights.DeleteSubdirectoriesAndFiles));
                }
                else putBack.Add(ForbidNewFilesIn(folder.Path));
                return new AsyncOnlyStream(file, canRead: false, canSeek: false) { AfterFlush = cancel.Cancel };
            }));
        }
        finally { foreach (var undo in putBack) undo(); }

        True(cancelled is OperationCanceledException, "the save was cancelled: " + (cancelled?.GetType().Name ?? "no exception"));
        Equal(cancel.Token, ((OperationCanceledException)cancelled!).CancellationToken, "the token of the exception");
        True(cancelled.Message.Contains($"The temporary file '{temporary}' could not be removed", StringComparison.Ordinal), "the message names the temporary file: " + cancelled.Message);
        True(cancelled.InnerException is OperationCanceledException, "the cancellation itself is kept: " + cancelled.InnerException?.GetType().Name);
        Unchanged(path, old, "the target");
        True(File.Exists(temporary), "the temporary file is still there");
        File.Delete(temporary);
        Equal("report.pdf", folder.Files, "the files in the folder");
    }

    [Fact]
    public static async Task OnWindowsAFileThisAccountMayNotReplaceIsReportedAsAFileInUse()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "On Linux and macOS the folder alone decides; see AFolderThatAllowsNoNewFileGivesAnErrorThatSaysWhatIsNeeded.");
        if (!OperatingSystem.IsWindows()) return;
        using var folder = new Folder();
        string path = folder["report.pdf"];
        byte[] old = Existing(path);
        // Replacing a file is deleting it: that takes the right to delete the file, or to delete in its folder.
        var putBack = new List<Action> { Deny(folder.Path, FileSystemRights.DeleteSubdirectoriesAndFiles), Deny(path, FileSystemRights.Delete) };
        File.SetLastWriteTimeUtc(path, LongAgo);
        Exception? refused;
        try
        {
            // What the message advises writes into the file and deletes nothing.
            SaveInPlace(path);
            Equal("Drawn", TitleOf(path));
            File.WriteAllBytes(path, old);
            File.SetLastWriteTimeUtc(path, LongAgo);
            refused = await Thrown(() => Flow().SaveAsync(path));
        }
        finally
        {
            putBack.Reverse();
            foreach (var undo in putBack) undo();
        }
        Equal(typeof(IOException), refused?.GetType(), "a save over a file this account may not delete");
        Equal(InUse, refused!.HResult, "the number of the error");
        True(refused.Message.Contains($"The file '{path}' is in use", StringComparison.Ordinal) && refused.Message.Contains("this account may not replace it", StringComparison.Ordinal), "the message names the file and both causes: " + refused.Message);
        Unchanged(path, old, "the target");
        // The temporary file got the rules of the target, so it cannot be deleted either, and the message names it.
        string left = TemporaryIn(folder.Path);
        True(refused.Message.Contains($"The temporary file '{left}' could not be removed", StringComparison.Ordinal), "the message names the temporary file: " + refused.Message);
        File.Delete(left);
        Equal("report.pdf", folder.Files, "the files in the folder");
    }

    [Fact]
    public static async Task OnWindowsADeviceAndANamedStreamOfAFileAreWrittenInto()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows has devices by name and named streams of a file; see SaveToSpecialTargetTests for pipes and devices on Linux and macOS.");
        using var folder = new Folder();
        string path = folder["report.pdf"], stream = path + ":notes";
        byte[] old = Existing(path);
        foreach (var (name, save) in EverySave)
        {
            // No file can be renamed to a stream of another file: the stream is written, over a longer one too.
            File.WriteAllBytes(stream, new byte[100_000]);
            await save(stream);
            True(File.ReadAllBytes(stream).Length is > 0 and < 100_000, $"{name}: only the new content is in the stream");
            True(name.Contains("Rtf", StringComparison.Ordinal) || TitleOf(stream).Length > 0, $"{name}: the stream holds the document");
            True(File.ReadAllBytes(path).AsSpan().SequenceEqual(old), $"{name}: the file itself keeps its bytes");
            // A stream that is not there yet.
            await save(path + ":" + name);
            True(File.Exists(path + ":" + name), $"{name}: the stream was made");
            // The device that takes everything written to it and keeps nothing.
            await save("NUL");
            await save(@"\\.\NUL");
        }
        Equal("report.pdf", folder.Files, "the files in the folder");
    }

    [Theory]
    [InlineData(@"\\.\NUL", true)]
    [InlineData(@"\\.\COM1", true)]
    [InlineData(@"\\.\pipe\name", true)]
    [InlineData(@"\\?\pipe\name", true)]
    [InlineData(@"\\.\C:", true)]                            // the drive itself
    [InlineData(@"\\server\pipe\name", true)]
    [InlineData(@"\\server\PIPE\folder\name", true)]
    [InlineData(@"\\?\UNC\server\pipe\name", true)]
    [InlineData(@"\\server\mailslot\name", true)]
    [InlineData(@"C:\folder\report.pdf:notes", true)]
    [InlineData(@"\\server\share\report.pdf:notes", true)]
    [InlineData(@"\\?\C:\folder\report.pdf:notes", true)]
    [InlineData(@"C:\folder\report.pdf", false)]
    [InlineData(@"C:\server\pipe\name", false)]
    [InlineData(@"\\server\share\pipe\name", false)]
    [InlineData(@"\\?\C:\pipe\name\report.pdf", false)]
    [InlineData(@"\\server\share\report.pdf", false)]
    [InlineData(@"\\?\C:\folder\report.pdf", false)]
    [InlineData(@"\\.\C:\folder\report.pdf", false)]
    [InlineData(@"\\?\UNC\server\share\report.pdf", false)]
    [InlineData(@"\\?\Volume{0c1f9d2e-0000-0000-0000-100000000000}\report.pdf", false)]
    public static void OnWindowsADeviceOrANamedStreamIsToldByItsPath(string fullPath, bool expected) =>
        Equal(expected, PdfDocument.IsDeviceOrStream(fullPath), fullPath);

    // ---- a file that is in use ---------------------------------------------------------------------

    [Theory]
    [InlineData(FileShare.ReadWrite | FileShare.Delete)]   // a reader that lets everybody do everything
    [InlineData(FileShare.Read)]                           // File.OpenRead
    [InlineData(FileShare.None)]                           // a viewer that shares nothing
    public static async Task OnWindowsAFileThatIsOpenSomewhereIsNotReplaced(FileShare sharing)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows refuses to rename a file over one that is open; see OnLinuxAndMacOSAFileThatIsOpenIsReplaced.");
        using var folder = new Folder();
        string path = folder["report.pdf"];
        byte[] old = Existing(path);
        using (var reader = new FileStream(path, FileMode.Open, FileAccess.Read, sharing))
        {
            foreach (var (name, save) in EverySave)
            {
                var refused = await Thrown(() => save(path));
                // That the tries are spread over about one second is not measured here: a timer may end a wait early or
                // late. The waits are in TheTriesTakeAboutOneSecondInAll, and the message below counts the tries made.
                Equal(typeof(IOException), refused?.GetType(), $"{name} over a file that is open");
                Equal(InUse, refused!.HResult, "the number of the error is the one for a file in use");
                True(refused.Message.Contains($"The file '{path}' is in use", StringComparison.Ordinal), "the message names the file and says it is in use: " + refused.Message);
                True(refused.Message.Contains($"Tried {PdfDocument.PlacementWaits.Length + 1} times", StringComparison.Ordinal), "and how often it was tried: " + refused.Message);
                True(refused.InnerException is UnauthorizedAccessException, "what Windows said is kept: " + refused.InnerException?.GetType().Name);
                Equal("report.pdf", folder.Files, "the files in the folder: the temporary file was removed");
            }
            var first = new byte[old.Length];
            reader.ReadExactly(first);
            True(first.AsSpan().SequenceEqual(old), "the reader reads the old file");
        }
        Unchanged(path, old, "a file that was open");
        // Once it is closed, the same save works.
        await Drawn().SaveAsync(path);
        Equal("Drawn", TitleOf(path));
    }

    [Fact]
    public static async Task OnLinuxAndMacOSAFileThatIsOpenIsReplaced()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows refuses; see OnWindowsAFileThatIsOpenSomewhereIsNotReplaced.");
        using var folder = new Folder();
        string path = folder["report.pdf"];
        byte[] old = Existing(path);
        using var reader = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var half = new byte[old.Length / 2];
        reader.ReadExactly(half);
        await Drawn().SaveAsync(path);
        Flow().Save(path);
        // The reader has the old file, which has no name any more, and reads it to its end.
        var rest = new byte[old.Length - half.Length];
        reader.ReadExactly(rest);
        Equal(0, reader.Read(new byte[1]), "the old file ends where it ended");
        True(half.Concat(rest).SequenceEqual(old), "a program that had the file open goes on reading the old content");
        Equal("Flow", TitleOf(path));
        Equal("report.pdf", folder.Files, "the files in the folder");
    }

    [Fact]
    public static async Task OnWindowsTheRenameIsTriedAgainWhileAFileIsInUse()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only on Windows does an open file stop the rename; see TheRenameIsNotTriedAgainForWhatDoesNotPass.");
        using var folder = new Folder();
        string target = folder["report.pdf"], temporary = folder["finished.tmp"];
        byte[] old = Existing(target);
        byte[] fresh = Drawn().ToArray();

        // The target is open, and is closed when the rename has failed three times: the fourth try works.
        File.WriteAllBytes(temporary, fresh);
        var failures = new List<Exception>();
        var reader = new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        await PdfDocument.PlaceAsync(temporary, target, CancellationToken.None, (tried, e) =>
        {
            Equal(failures.Count + 1, tried, "the tries are counted from one");
            failures.Add(e);
            if (tried == 3) reader.Dispose();
        });
        Equal(3, failures.Count, "tries that failed before the one that worked");
        True(failures.All(e => e is UnauthorizedAccessException), "Windows says \"access denied\" for a target that is open: " + string.Join(", ", failures.Select(e => e.GetType().Name)));
        True(File.ReadAllBytes(target).AsSpan().SequenceEqual(fresh), "the file is the new one");
        Equal("report.pdf", folder.Files, "the files in the folder");

        // Another program has the temporary file open and does not let it be renamed, as a virus scanner may for a moment.
        old = Existing(target);
        File.WriteAllBytes(temporary, fresh);
        failures.Clear();
        var scanner = new FileStream(temporary, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        await PdfDocument.PlaceAsync(temporary, target, CancellationToken.None, (tried, e) => { failures.Add(e); if (tried == 2) scanner.Dispose(); });
        Equal(2, failures.Count, "tries that failed while the temporary file was held");
        True(failures.All(e => e is IOException && e.HResult == InUse), "Windows says the file is in use: " + string.Join(", ", failures.Select(e => $"{e.GetType().Name} 0x{e.HResult:X8}")));
        True(File.ReadAllBytes(target).AsSpan().SequenceEqual(fresh), "the file is the new one");

        // Held for good: after the last wait and one more try it gives up, and nothing has changed.
        old = Existing(target);
        File.WriteAllBytes(temporary, fresh);
        int tries = 0;
        using (new FileStream(temporary, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            var gaveUp = await Thrown(() => PdfDocument.PlaceAsync(temporary, target, CancellationToken.None, (tried, _) => tries = tried));
            Equal(typeof(IOException), gaveUp?.GetType(), "a temporary file that stays in use");
            Equal(InUse, gaveUp!.HResult, "the number of the error");
            True(gaveUp.Message.Contains($"'{target}' could not be replaced", StringComparison.Ordinal) && gaveUp.Message.Contains($"the temporary file '{temporary}' is in use", StringComparison.Ordinal), "the message names both files: " + gaveUp.Message);
        }
        Equal(PdfDocument.PlacementWaits.Length + 1, tries, "one try more than there are waits");
        Unchanged(target, old, "the target");

        // Cancelled while it waits for the next try: it stops there.
        using var cancel = new CancellationTokenSource();
        tries = 0;
        using (new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => PdfDocument.PlaceAsync(temporary, target, cancel.Token, (tried, _) => { tries = tried; if (tried == 2) cancel.Cancel(); }));
        Equal(2, tries, "tries before the cancellation was seen");
        Unchanged(target, old, "the target after a cancelled rename");
        True(File.Exists(temporary), "the rename itself removes nothing; the save that called it does");

        // The wait itself ends with the cancellation; it is not sat out. Cancelled as the longest wait begins, the
        // call ends as a cancelled wait ends, with a TaskCanceledException that carries the token. Had the wait run
        // to its end, the check before the next try would have thrown the plain OperationCanceledException.
        using var late = new CancellationTokenSource();
        tries = 0;
        Exception? ended;
        using (new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            ended = await Thrown(() => PdfDocument.PlaceAsync(temporary, target, late.Token, (tried, _) => { tries = tried; if (tried == PdfDocument.PlacementWaits.Length) late.Cancel(); }));
        Equal(typeof(TaskCanceledException), ended?.GetType(), "a rename that is cancelled as it begins to wait");
        Equal(late.Token, ((OperationCanceledException)ended!).CancellationToken, "the token of the cancellation");
        Equal(PdfDocument.PlacementWaits.Length, tries, "tries before the cancellation");
        Unchanged(target, old, "the target after a rename cancelled in its last wait");
    }

    [Fact]
    public static async Task TheRenameIsNotTriedAgainForWhatDoesNotPass()
    {
        using var folder = new Folder();
        string temporary = folder["finished.tmp"];
        byte[] fresh = Drawn().ToArray();
        int tries = 0;
        void Count(int tried, Exception e) => tries = tried;

        // A read-only target, on Windows: "access denied", which is also what an open file gives; it is told apart.
        if (OperatingSystem.IsWindows())
        {
            string readOnly = folder["read-only.pdf"];
            byte[] old = Existing(readOnly);
            File.SetAttributes(readOnly, FileAttributes.ReadOnly);
            File.WriteAllBytes(temporary, fresh);
            var denied = await Thrown(() => PdfDocument.PlaceAsync(temporary, readOnly, CancellationToken.None, Count));
            Equal(typeof(UnauthorizedAccessException), denied?.GetType(), "a rename over a read-only file");
            True(denied!.Message.Contains($"Access to the path '{readOnly}' is denied", StringComparison.Ordinal), "the message names the file, which Windows does not: " + denied.Message);
            Equal(0, tries, "tries that were counted as \"in use\"");
            Unchanged(readOnly, old, "the read-only file");
        }

        // A folder where the file should go.
        Directory.CreateDirectory(folder["folder.pdf"]);
        File.WriteAllBytes(temporary, fresh);
        var refused = await Thrown(() => PdfDocument.PlaceAsync(temporary, folder["folder.pdf"], CancellationToken.None, Count));
        True(refused is IOException or UnauthorizedAccessException, "a rename over a folder fails: " + (refused?.GetType().Name ?? "it worked"));
        Equal(0, tries, "tries that were counted as \"in use\"");
        True(Directory.Exists(folder["folder.pdf"]) && File.Exists(temporary), "the folder and the temporary file are as they were");

        // No temporary file.
        File.Delete(temporary);
        Equal(typeof(FileNotFoundException), (await Thrown(() => PdfDocument.PlaceAsync(temporary, folder["report.pdf"], CancellationToken.None, Count)))?.GetType(), "a rename of a file that is not there");
        Equal(0, tries, "tries that were counted as \"in use\"");

        // A token that is cancelled already: nothing is renamed.
        File.WriteAllBytes(temporary, fresh);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => PdfDocument.PlaceAsync(temporary, folder["report.pdf"], Cancelled(), Count));
        True(!File.Exists(folder["report.pdf"]) && File.Exists(temporary), "nothing was renamed");

        // And where nothing is in the way, the first try does it.
        await PdfDocument.PlaceAsync(temporary, folder["report.pdf"], CancellationToken.None, Count);
        Equal(0, tries, "tries that failed");
        True(File.ReadAllBytes(folder["report.pdf"]).AsSpan().SequenceEqual(fresh) && !File.Exists(temporary), "the file is in place");
    }

    [Fact]
    public static void TheTriesTakeAboutOneSecondInAll()
    {
        // The documentation says "about one second". The waits are what it takes; a try itself takes no time worth counting.
        int[] waits = PdfDocument.PlacementWaits.ToArray();
        Equal(10, waits.Length, "waits: with the first try, eleven tries");
        True(waits.Sum() is >= 900 and <= 1100, $"the waits add up to about one second: {waits.Sum()} ms");
        True(waits.Length >= 3 && waits.All(wait => wait > 0), "a few tries, each after a wait");
        True(waits.Zip(waits.Skip(1)).All(pair => pair.First <= pair.Second), "the waits do not get shorter");
    }

    // ---- what a save does not see (NUXPDF-73) -------------------------------------------------------

    /// <summary>For a save with a hook: does what another program does to the target once the first chunk is written.</summary>
    private static Func<Stream, Stream> WhileWriting(Action change) => file => new AsyncCurrentDirectoryTests.MovingStream(file, change);

    [SupportedOSPlatform("windows")]
    private static bool Denies(string path, SecurityIdentifier who) =>
        new FileInfo(path).GetAccessControl().GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>()
            .Any(rule => rule.AccessControlType == AccessControlType.Deny && rule.IdentityReference.Equals(who));

    /// <summary>Marks a file Hidden and denies an account the reading of it, as another program could. Whether both took.</summary>
    [SupportedOSPlatform("windows")]
    private static bool HideAndTurnAway(string path, SecurityIdentifier who)
    {
        File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.Hidden);
        var rules = new FileInfo(path).GetAccessControl();
        rules.AddAccessRule(new FileSystemAccessRule(who, FileSystemRights.Read, AccessControlType.Deny));
        new FileInfo(path).SetAccessControl(rules);
        return File.GetAttributes(path).HasFlag(FileAttributes.Hidden) && Denies(path, who);
    }

    [Fact]
    public static async Task OnWindowsWhatAnotherProgramChangesDuringASaveIsNotCarriedOver()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Attributes and access rules are a matter of Windows; see OnLinuxAModeChangedDuringASaveIsNotCarriedOver.");
        if (!OperatingSystem.IsWindows()) return;
        using var folder = new Folder();
        string path = folder["report.pdf"];
        Existing(path);
        // While the save writes, another program marks the file Hidden and turns the guests away.
        var guests = new SecurityIdentifier(WellKnownSidType.BuiltinGuestsSid, null);
        bool changed = false;
        await Drawn().SaveToFileAsync(path, CancellationToken.None, WhileWriting(() => changed = OperatingSystem.IsWindows() && HideAndTurnAway(path, guests)));
        True(changed, "the file was changed while the save wrote");
        Equal("Drawn", TitleOf(path));
        True(!File.GetAttributes(path).HasFlag(FileAttributes.Hidden), "Hidden, set during the save, is gone: the attributes are those of the start");
        True(!Denies(path, guests), "the entry added during the save is gone: the rules are those of the start");

        // Read-only, set the same way: Windows refuses the rename, the file is as it was and no temporary file is left.
        byte[] old = Existing(path);
        var refused = await Thrown(() => Drawn().SaveToFileAsync(path, CancellationToken.None, WhileWriting(() => File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.ReadOnly))));
        Equal(typeof(UnauthorizedAccessException), refused?.GetType(), "a save over a file made read-only while it wrote");
        True(File.GetAttributes(path).HasFlag(FileAttributes.ReadOnly), "the file is still read-only");
        Unchanged(path, old, "the file made read-only during the save");
        Equal("report.pdf", folder.Files, "the files in the folder");
    }

    [Fact]
    public static async Task OnLinuxAModeChangedDuringASaveIsNotCarriedOver()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "On Windows see OnWindowsWhatAnotherProgramChangesDuringASaveIsNotCarriedOver. On macOS the mode after a save is the reduced one of AFileKeepsItsPermissions, read at the start all the same.");
        if (OperatingSystem.IsWindows()) return;
        using var folder = new Folder();
        string path = folder["report.pdf"];
        Existing(path);
        const UnixFileMode start = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead;
        File.SetUnixFileMode(path, start);
        // Read-only too: on Linux the folder alone decides whether a file may be renamed over, so the save replaces it.
        foreach (var (during, what) in new[] { (UnixFileMode.UserRead | UnixFileMode.UserWrite, "0600"), (UnixFileMode.UserRead, "0400") })
        {
            await Flow().SaveToFileAsync(path, CancellationToken.None, WhileWriting(() => { if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, during); }));
            Equal(start, File.GetUnixFileMode(path), $"a mode set to {what} during the save is undone: the file has the mode of the start");
            Equal("Flow", TitleOf(path));
            File.WriteAllBytes(path, new byte[10]);
        }
        Equal("report.pdf", folder.Files, "the files in the folder");
    }

    [Fact]
    public static async Task ATemporaryFileOfAnotherSaveIsLeftAlone()
    {
        using var folder = new Folder();
        string path = folder["report.pdf"];
        // One left by a save that was killed long ago, and one that a save elsewhere is writing now. NuxPdf cannot
        // tell the two apart, so it removes neither.
        string left = folder["nuxpdf-0000000000000000.tmp"], running = folder["nuxpdf-ffffffffffffffff.tmp"];
        byte[] leftBytes = Existing(left);
        using (var writing = new FileStream(running, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            writing.Write([1, 2, 3]);
            writing.Flush();
            await Drawn().SaveAsync(path);
            await Flow().SaveAsync(path);
            Equal("Flow", TitleOf(path));
        }
        Unchanged(left, leftBytes, "the temporary file left long ago");
        Equal("1, 2, 3", string.Join(", ", File.ReadAllBytes(running)), "the temporary file that was being written");
        Equal("nuxpdf-0000000000000000.tmp, nuxpdf-ffffffffffffffff.tmp, report.pdf", folder.Files, "the files in the folder");
    }

    // ---- a file that another program holds back ---------------------------------------------------------

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileOnWindows(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(SafeFileHandle handle, uint code, IntPtr input, uint inputSize, IntPtr output, uint outputSize, IntPtr returned, IntPtr overlapped);

    /// <summary>
    /// Holds a file back as a virus scanner or an indexer can: with an opportunistic lock that it does not give up
    /// when asked. Whoever opens the file then, to read its access rules for one, waits until this is disposed of.
    /// </summary>
    [SupportedOSPlatform("windows")]
    private sealed class HeldBack : IDisposable
    {
        private readonly SafeFileHandle _handle;
        private readonly IntPtr _overlapped;
        private int _disposed;
        /// <summary>Set when somebody else opens the file and Windows asks for the lock to be given up.</summary>
        public ManualResetEvent Asked { get; } = new(false);

        private HeldBack(SafeFileHandle handle, IntPtr overlapped) => (_handle, _overlapped) = (handle, overlapped);

        /// <summary>Null when Windows does not grant the lock, which it does not while another program has the file open.</summary>
        public static HeldBack? Of(string path)
        {
            const uint read = 0x80000000, shareAll = 7, openExisting = 3, overlappedFlag = 0x40000000, requestOplockLevel1 = 0x00090000;
            const int pending = 997;
            var handle = CreateFileOnWindows(path, read, shareAll, IntPtr.Zero, openExisting, overlappedFlag, IntPtr.Zero);
            if (handle.IsInvalid) return null;
            IntPtr overlapped = Marshal.AllocHGlobal(Marshal.SizeOf<NativeOverlapped>());
            Marshal.StructureToPtr(default(NativeOverlapped), overlapped, fDeleteOld: false);
            var held = new HeldBack(handle, overlapped);
            Marshal.WriteIntPtr(overlapped, (int)Marshal.OffsetOf<NativeOverlapped>(nameof(NativeOverlapped.EventHandle)), held.Asked.SafeWaitHandle.DangerousGetHandle());
            bool atOnce = DeviceIoControl(handle, requestOplockLevel1, IntPtr.Zero, 0, IntPtr.Zero, 0, IntPtr.Zero, overlapped);
            if (!atOnce && Marshal.GetLastPInvokeError() == pending) return held;
            held.Dispose();
            return null;
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            _handle.Dispose();
            // Closing the file ends the request, and Windows writes its result where it was told to: wait for that before the memory goes.
            if (Asked.WaitOne(TimeSpan.FromSeconds(10))) Marshal.FreeHGlobal(_overlapped);
            Asked.Dispose();
        }
    }

    [Fact]
    public static async Task OnWindowsAFileThatAnotherProgramHoldsBackDoesNotHoldUpTheCallOrACancellation()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Opportunistic locks are a matter of Windows.");
        if (!OperatingSystem.IsWindows()) return;
        using var folder = new Folder();
        string path = folder["held.pdf"];
        byte[] old = Existing(path);
        var wait = TimeSpan.FromSeconds(60);

        // Whether the file was let go by the time something happened, which would mean that it waited for that.
        bool letGo = false;
        using (var held = HeldBack.Of(path))
        {
            Assert.SkipWhen(held is null, "Windows did not grant an opportunistic lock on the file: another program has it open.");
            // If the save waits for the file in the call itself, this lets it go on after half a minute, and the test says so.
            using var safety = new Timer(_ => { letGo = true; if (OperatingSystem.IsWindows()) held!.Dispose(); }, null, TimeSpan.FromSeconds(30), Timeout.InfiniteTimeSpan);
            using var cancel = new CancellationTokenSource();
            var saving = Drawn().SaveAsync(path, cancel.Token);
            True(!letGo, "the call came back while the file was held back");
            True(held!.Asked.WaitOne(wait), "the save came to the file and has to wait for it");
            True(!saving.IsCompleted, "the save waits");
            cancel.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => saving);
            True(!letGo, "the cancelled save ended while the file was still held back");
            Equal("held.pdf", folder.Files, "the files in the folder after the cancelled save");
        }
        Unchanged(path, old, "a file that was held back, after a cancelled save");

        // Not cancelled, the save waits for the file and goes through when it is let go.
        var again = HeldBack.Of(path);
        Assert.SkipWhen(again is null, "Windows did not grant an opportunistic lock on the file a second time: another program has it open.");
        using (again)
        {
            var saving = Drawn().SaveAsync(path);
            True(again!.Asked.WaitOne(wait), "the save came to the file and has to wait for it");
            True(!saving.IsCompleted, "the save waits");
            again.Dispose();
            await saving;
        }
        Equal("Drawn", TitleOf(path));
        Equal("held.pdf", folder.Files, "the files in the folder");
    }

    // ---- cancellation and failure around the rename ----------------------------------------------------

    [Fact]
    public static async Task ASaveCancelledAfterTheLastByteWasWrittenLeavesTheFileAsItWas()
    {
        using var folder = new Folder();
        string path = folder["report.pdf"];
        byte[] old = Existing(path);
        var saves = new (string Name, Func<CancellationToken, Func<Stream, Stream>, Task> Save)[]
        {
            ("PdfDocument", (token, wrap) => Large().SaveToFileAsync(path, token, wrap)),
            ("Document", (token, wrap) => Flow().SaveToFileAsync(path, token, wrap)),
            ("Document, RTF", (token, wrap) => Flow().SaveRtfToFileAsync(path, token, wrap)),
        };
        foreach (var (name, save) in saves)
        {
            // Cancelled when the file has been written and flushed: only the check before the rename is left to see it.
            using var cancel = new CancellationTokenSource();
            int flushes = 0;
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => save(cancel.Token,
                file => new AsyncOnlyStream(file, canRead: false, canSeek: false) { IgnoresToken = true, AfterFlush = () => { flushes++; cancel.Cancel(); } }));
            Equal(1, flushes, name + ": the whole file was written and flushed");
            Unchanged(path, old, name + ": cancelled after the flush");
            Equal("report.pdf", folder.Files, name + ": the files in the folder");
        }
    }

    [Fact]
    public static async Task ACancelledSaveDoesNoWorkAtAll()
    {
        using var folder = new Folder();
        // The writing of the file itself, cancelled: it does not look at the target, which here is in a folder that does not exist.
        var chunks = new ReadOnlyMemory<byte>[] { new byte[10] };
        string nowhere = Path.Combine(folder["missing"], "a.pdf");
        Equal(typeof(DirectoryNotFoundException), (await Thrown(() => PdfDocument.WriteFileAsync(nowhere, chunks, CancellationToken.None)))?.GetType(), "not cancelled");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => PdfDocument.WriteFileAsync(nowhere, chunks, Cancelled()));

        // A document that cannot be saved says so when it is made into a file. A cancelled call does not get that far.
        var protectedDoc = Drawn();
        protectedDoc.Security.Encrypt("open-me", "change-me", PdfPermissions.Print);
        var user = PdfDocument.Open(protectedDoc.ToArray(), "open-me");
        await Assert.ThrowsAsync<PdfPasswordException>(() => user.SaveAsync(folder["a.pdf"]));
        await Assert.ThrowsAsync<PdfPasswordException>(() => user.SaveAsync(new MemoryStream()));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => user.SaveAsync(folder["a.pdf"], Cancelled()));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => user.SaveAsync(new MemoryStream(), Cancelled()));

        // A flow document that cannot be laid out, because a section is missing: the same.
        var broken = Flow();
        broken.Sections.Add(null!);
        await Assert.ThrowsAsync<InvalidOperationException>(() => broken.SaveAsync(folder["a.pdf"]));
        await Assert.ThrowsAsync<InvalidOperationException>(() => broken.SaveAsync(new MemoryStream()));
        await Assert.ThrowsAsync<InvalidOperationException>(() => broken.SaveRtfAsync(folder["a.rtf"]));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => broken.SaveAsync(folder["a.pdf"], Cancelled()));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => broken.SaveAsync(new MemoryStream(), Cancelled()));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => broken.SaveRtfAsync(folder["a.rtf"], Cancelled()));
        Equal("", folder.Files, "the files in the folder");
    }

    // ---- links, and the spelling of the name -----------------------------------------------------------

    [DllImport("kernel32.dll", EntryPoint = "CreateHardLinkW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLinkOnWindows(string link, string existing, IntPtr security);

    [DllImport("libc", EntryPoint = "link", SetLastError = true)]
    private static extern int CreateHardLinkOnUnix(string existing, string link);

    /// <summary>Gives a file a second name: both names are the same file afterwards.</summary>
    private static void HardLink(string link, string existing)
    {
        bool made = OperatingSystem.IsWindows() ? CreateHardLinkOnWindows(link, existing, IntPtr.Zero) : CreateHardLinkOnUnix(existing, link) == 0;
        if (!made) throw new IOException($"The hard link could not be made: error {Marshal.GetLastPInvokeError()}.");
    }

    [Fact]
    public static async Task OtherHardLinksToTheOldFileKeepTheOldContent()
    {
        using var folder = new Folder();
        string path = folder["report.pdf"], other = folder["second-name.pdf"];
        byte[] old = Existing(path);
        HardLink(other, path);
        File.WriteAllBytes(path, old);
        True(File.ReadAllBytes(other).AsSpan().SequenceEqual(old), "the two names are one file");

        // A new file is put under the one name; the other name still leads to the old file.
        foreach (var (name, save) in EverySave)
        {
            File.Delete(path);
            HardLink(path, other);
            await save(path);
            True(!File.ReadAllBytes(path).AsSpan().SequenceEqual(old), $"{name}: the name that was saved to has the new content");
            True(File.ReadAllBytes(other).AsSpan().SequenceEqual(old), $"{name}: the other name keeps the old content");
        }
        Equal("report.pdf, second-name.pdf", folder.Files, "the files in the folder");
    }

    [Fact]
    public static async Task OnWindowsTheFileKeepsTheSpellingOfItsName()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "On Linux names that differ in case are different files; see OnLinuxNamesThatDifferInCaseAreDifferentFiles.");
        using var folder = new Folder();
        Existing(folder["Report.PDF"]);
        await Drawn().SaveAsync(folder["report.pdf"]);
        Equal("Report.PDF", folder.Files, "the name of the file after a save to report.pdf");
        Equal("Drawn", TitleOf(folder["Report.PDF"]));
        await Flow().SaveAsync(folder["REPORT.pdf"]);
        await Flow().SaveRtfAsync(folder["rEPORT.pDF"]);
        Flow().SaveRtf(folder["repoRT.pdf"]);
        Flow().Save(folder["rePORT.pdf"]);
        Equal("Report.PDF", folder.Files, "the name of the file after a flow document and its RTF were saved to other spellings");
        // A file that is not there gets the name as it is given.
        await Drawn().SaveAsync(folder["New Name.Pdf"]);
        Equal("New Name.Pdf, Report.PDF", folder.Files, "the files in the folder");
    }

    [Fact]
    public static async Task OnLinuxNamesThatDifferInCaseAreDifferentFiles()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Windows and macOS take names that differ in case for one file; see OnWindowsTheFileKeepsTheSpellingOfItsName.");
        using var folder = new Folder();
        byte[] old = Existing(folder["Report.PDF"]);
        await Drawn().SaveAsync(folder["report.pdf"]);
        Equal("Report.PDF, report.pdf", folder.Files, "the files in the folder");
        Unchanged(folder["Report.PDF"], old, "the file under the other spelling");
    }

    [Fact]
    public static async Task ATargetThatIsASymbolicLinkIsFollowed()
    {
        using var folder = new Folder();
        string real = Path.Combine(folder["real"], "real.pdf"), link = folder["link.pdf"], relative = folder["relative.pdf"], chained = folder["chained.pdf"], dangling = folder["dangling.pdf"];
        Directory.CreateDirectory(folder["real"]);
        Existing(real);
        try { File.CreateSymbolicLink(link, real); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Assert.Skip("This account may not make symbolic links. On Windows that takes Developer Mode or an administrator; CI has it. " + e.Message);
        }
        File.CreateSymbolicLink(relative, Path.Combine("real", "real.pdf"));
        File.CreateSymbolicLink(chained, "relative.pdf");
        File.CreateSymbolicLink(dangling, Path.Combine("real", "not-there-yet.pdf"));

        var saves = new (string Link, string Title, Func<Task> Save)[]
        {
            (link, "Drawn", () => Drawn().SaveAsync(link)),
            (relative, "Flow", () => Flow().SaveAsync(relative)),
            (chained, "Drawn", () => Drawn().SaveAsync(chained)),
            (relative, "Flow", () => { Flow().Save(relative); return Task.CompletedTask; }),
            (chained, "Drawn", () => { Drawn().Save(chained); return Task.CompletedTask; }),
        };
        foreach (var (through, title, save) in saves)
        {
            await save();
            foreach (string each in new[] { link, relative, chained })
                True(new FileInfo(each).LinkTarget is not null, $"{Path.GetFileName(each)} is still a link after a save through {Path.GetFileName(through)}");
            Equal(title, TitleOf(real));
            Equal("real.pdf", string.Join(", ", Directory.GetFileSystemEntries(folder["real"]).Select(Path.GetFileName)), "the folder of the real file: the temporary file was beside it, and is gone");
        }
        // The same file is read through every link.
        Equal("Drawn", TitleOf(link));

        // A link to a file that is not there: the file is made where the link points.
        await Drawn().SaveAsync(dangling);
        True(new FileInfo(dangling).LinkTarget is not null, "the link is still a link");
        Equal("Drawn", TitleOf(Path.Combine(folder["real"], "not-there-yet.pdf")));
        Equal("chained.pdf, dangling.pdf, link.pdf, real, relative.pdf", folder.Files, "the files in the folder of the links");
    }

    [Theory]
    [InlineData("a junction")]
    [InlineData("a symbolic link")]
    public static async Task AFileInAFolderThatIsReachedThroughALinkIsSaved(string kind)
    {
        using var folder = new Folder();
        string real = folder["real"], link = folder["link"];
        Directory.CreateDirectory(Path.Combine(real, "below"));
        if (kind == "a junction")
        {
            Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows has junctions.");
            using var made = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{real}\"") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true })!;
            await made.WaitForExitAsync();
            True(Directory.Exists(link), "the junction was made: " + await made.StandardError.ReadToEndAsync());
        }
        else
        {
            try { Directory.CreateSymbolicLink(link, real); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Assert.Skip("This account may not make symbolic links. On Windows that takes Developer Mode or an administrator; CI has it. " + e.Message);
            }
        }
        try
        {
            // Over a file, to a name that is free, and in a folder below the link.
            Existing(Path.Combine(real, "old.pdf"));
            await Drawn().SaveAsync(Path.Combine(link, "old.pdf"));
            Equal("Drawn", TitleOf(Path.Combine(real, "old.pdf")));
            await Flow().SaveAsync(Path.Combine(link, "new.pdf"));
            Equal("Flow", TitleOf(Path.Combine(real, "new.pdf")));
            await Flow().SaveRtfAsync(Path.Combine(link, "below", "new.rtf"));
            Equal(Flow().ToRtf(), File.ReadAllText(Path.Combine(real, "below", "new.rtf")));
            await Drawn().SaveAsync(Path.Combine(link, "below", "new.rtf"));
            Equal("Drawn", TitleOf(Path.Combine(real, "below", "new.rtf")));
            Equal("below, new.pdf, old.pdf", string.Join(", ", Directory.GetFileSystemEntries(real).Select(Path.GetFileName).Order(StringComparer.Ordinal)), "the real folder: no temporary file is left");
            Equal("new.rtf", string.Join(", ", Directory.GetFileSystemEntries(Path.Combine(real, "below")).Select(Path.GetFileName)), "the folder below: no temporary file is left");
            True(new DirectoryInfo(link).LinkTarget is not null, "the link is still a link");

            // A save that does not finish leaves the file as it was and no temporary file, by either path.
            byte[] before = File.ReadAllBytes(Path.Combine(real, "old.pdf"));
            using var cancel = new CancellationTokenSource();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Large().SaveToFileAsync(Path.Combine(link, "old.pdf"), cancel.Token,
                file => new AsyncOnlyStream(file, canRead: false, canSeek: false) { AfterFlush = cancel.Cancel }));
            True(File.ReadAllBytes(Path.Combine(real, "old.pdf")).AsSpan().SequenceEqual(before), "the file is as it was after a cancelled save");
            Equal("below, new.pdf, old.pdf", string.Join(", ", Directory.GetFileSystemEntries(real).Select(Path.GetFileName).Order(StringComparer.Ordinal)), "the real folder after a cancelled save");
        }
        finally
        {
            // The link, not what it leads to.
            try { Directory.Delete(link); }
            catch (IOException) { File.Delete(link); }
        }
    }

    // ---- saves at the same time ------------------------------------------------------------------------

    [Fact]
    public static async Task TwentySavesAtOnceToTwentyFiles()
    {
        using var folder = new Folder();
        var names = Enumerable.Range(0, 20).Select(i => $"file-{i:00}.pdf").ToArray();
        await Task.WhenAll(names.Select((name, i) => Task.Run(() => { if (i % 2 == 0) return Drawn(name).SaveAsync(folder[name]); Drawn(name).Save(folder[name]); return Task.CompletedTask; })));
        Equal(string.Join(", ", names), folder.Files, "the files in the folder");
        foreach (string name in names)
            True(ContentOf(PdfDocument.Open(File.ReadAllBytes(folder[name])).Pages[0]).Contains($"({name})", StringComparison.Ordinal), name + " holds its own document");
    }

    [Fact]
    public static async Task SavesAtOnceToOneFileLeaveTheFileOfOneThatSucceeded()
    {
        using var folder = new Folder();
        string path = folder["shared.pdf"];
        string[] names = { "first", "second", "third" };
        for (int round = 0; round < 20; round++)
        {
            byte[]? old = round % 2 == 1 ? Existing(path) : null;   // over a file that is there, and into an empty place
            var saves = names.Select(name => Task.Run(() => { if (name != "second") return Large(name).SaveAsync(path); Large(name).Save(path); return Task.CompletedTask; })).ToArray();
            var succeeded = new List<string>();
            for (int i = 0; i < saves.Length; i++)
            {
                // No save waits for another. One that finds the file busy for a whole second says so, and that is all that may go wrong.
                var failed = await Thrown(() => saves[i]);
                if (failed is null) succeeded.Add(names[i]);
                else True(failed is IOException && failed.HResult == InUse, $"round {round}: a save failed with {failed.GetType().Name}: {failed.Message}");
            }
            True(succeeded.Count >= 1, $"round {round}: at least one save succeeded");
            byte[] left = File.ReadAllBytes(path);
            True(old is null || !left.AsSpan().SequenceEqual(old), $"round {round}: the file is not the one that was there");
            string text = ContentOf(PdfDocument.Open(left).Pages[0]);
            True(succeeded.Count(name => text.Contains($"({name})", StringComparison.Ordinal)) == 1, $"round {round}: the file is the document of one save that succeeded, whole");
            Equal("shared.pdf", folder.Files, $"round {round}: the files in the folder");
            File.Delete(path);
        }
    }

    [Fact]
    public static async Task AReaderFindsTheOldFileOrTheNewOneWholeAndNeverNone()
    {
        using var folder = new Folder();
        string path = folder["report.pdf"];
        // Two files of different lengths, saved in turn over one another. Every save of a document gives the same
        // bytes but for the identifier of the file, so a file that was read is whole when it is one of the two.
        var versions = new[] { Large("first").ToArray(), Drawn().ToArray() };
        var whole = versions.Select(WithoutIdentifier).ToHashSet();
        File.WriteAllBytes(path, versions[1]);

        using var done = new CancellationTokenSource();
        int reads = 0, missing = 0, parts = 0;
        var otherFailures = new List<string>();
        // The reader has a thread of its own and says when it has come round once. On a busy machine a task
        // that waits for a thread of the pool started only after all the saves had ended, and read nothing.
        var cameRound = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reader = Task.Factory.StartNew(() =>
        {
            for (; !done.IsCancellationRequested; cameRound.TrySetResult())
            {
                try
                {
                    byte[] read = File.ReadAllBytes(path);
                    reads++;
                    // A part of a file may have no identifier at all, which the comparison refuses.
                    bool isWhole;
                    try { isWhole = whole.Contains(WithoutIdentifier(read)); } catch (Exception) { isWhole = false; }
                    if (!isWhole) parts++;
                }
                catch (FileNotFoundException) { missing++; }
                // A reader that comes while the file is renamed is turned away for that moment on Windows; it is not
                // shown a part of a file. This reader opens the file as most programs do, without sharing its deletion.
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { lock (otherFailures) otherFailures.Add($"{e.GetType().Name} 0x{e.HResult:X8}"); }
            }
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

        int saved = 0, busy = 0;
        try
        {
            // Whatever the first read found, the file whole, none or a part of one, it is counted above.
            await Task.WhenAny(cameRound.Task, reader);
            for (int i = 0; i < 40; i++)
            {
                var doc = i % 2 == 0 ? Large("first") : Drawn();
                var failed = await Thrown(() => doc.SaveAsync(path));
                if (failed is null) saved++;
                // On Windows the reader has the file open much of the time, and a save that finds it open for a whole second says so.
                else if (OperatingSystem.IsWindows() && failed is IOException && failed.HResult == InUse) busy++;
                else throw new Exception($"save {i} failed with {failed.GetType().Name}: {failed.Message}", failed);
            }
        }
        finally
        {
            done.Cancel();
            await reader;
        }
        Equal(0, missing, $"times the reader found no file, in {reads} reads during {saved} saves");
        Equal(0, parts, $"times the reader read something that is neither file whole, in {reads} reads during {saved} saves");
        True(saved > 0 && reads > 0, $"saves that succeeded: {saved}, that found the file in use: {busy}; reads: {reads}");
        if (!OperatingSystem.IsWindows())
        {
            Equal(40, saved, "on Linux and macOS a reader does not stop a save");
            Equal("", string.Join(", ", otherFailures.Distinct()), "failures of the reader");
        }
        // On Windows the reader is turned away in one way only: with a sharing violation, as from a file in use.
        else Equal("", string.Join(", ", otherFailures.Where(failure => failure != $"IOException 0x{InUse:X8}").Distinct()), $"failures of the reader other than a sharing violation, of which there were {otherFailures.Count} in {reads + otherFailures.Count} opens");
        True(whole.Contains(WithoutIdentifier(File.ReadAllBytes(path))), "the file is one of the two at the end");
        Equal("report.pdf", folder.Files, "the files in the folder");
    }

    // ---- reading: how much memory -----------------------------------------------------------------------

    /// <summary>A stream that says it is as long as it is told to say, and holds what it holds. Its reads complete at once.</summary>
    private sealed class Claiming(byte[] data, long claimedLength) : Stream
    {
        private int _at;
        public int Reads { get; private set; }
        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => claimedLength;
        public override long Position { get => _at; set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => Take(buffer.AsSpan(offset, count));
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => new(Take(buffer.Span));
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => Task.FromResult(Take(buffer.AsSpan(offset, count)));
        private int Take(Span<byte> buffer)
        {
            Reads++;
            int n = Math.Min(buffer.Length, data.Length - _at);
            data.AsSpan(_at, n).CopyTo(buffer);
            _at += n;
            return n;
        }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    /// <summary>A memory stream of a class of its own: it could say any length.</summary>
    private sealed class DerivedMemoryStream(byte[] data, long claimedLength) : MemoryStream(data, writable: false)
    {
        public override long Length => claimedLength;
    }

    /// <summary>
    /// How many bytes the reading of a stream to its end allocates. The reads of the stream complete at once, so all
    /// of the reading runs on this thread, and what this thread allocated is what the reading allocated.
    /// </summary>
    private static (long Allocated, byte[] Read) AllocatedByReading(Stream stream)
    {
        long before = GC.GetAllocatedBytesForCurrentThread();
        var reading = PdfDocument.ReadToEndAsync(stream, CancellationToken.None);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        True(reading.IsCompleted, "the reading ran to its end on the calling thread");
        return (allocated, reading.GetAwaiter().GetResult());
    }

    [Fact]
    public static void TheLengthAStreamClaimsIsTrustedOnlyForAFileStreamAndAMemoryStream()
    {
        byte[] pdf = Drawn().ToArray();
        using var folder = new Folder();
        File.WriteAllBytes(folder["a.pdf"], pdf);
        using (var file = File.OpenRead(folder["a.pdf"]))
        {
            Equal((long)pdf.Length, PdfDocument.TrustedRemaining(file), "a FileStream: what it has left");
            file.Position = 100;
            Equal((long)pdf.Length - 100, PdfDocument.TrustedRemaining(file), "a FileStream that is not at its start");
            file.Position = pdf.Length + 50;
            Equal(0L, PdfDocument.TrustedRemaining(file), "a FileStream beyond its end");
        }
        var memory = new MemoryStream(pdf) { Position = 7 };
        Equal((long)pdf.Length - 7, PdfDocument.TrustedRemaining(memory), "a MemoryStream: what it has left");
        memory.Dispose();
        Equal(-1L, PdfDocument.TrustedRemaining(memory), "a closed MemoryStream");
        Equal(-1L, PdfDocument.TrustedRemaining(new DerivedMemoryStream(pdf, pdf.Length)), "a class derived from MemoryStream, though it tells the truth");
        Equal(-1L, PdfDocument.TrustedRemaining(new Claiming(pdf, pdf.Length)), "another stream that can seek, though it tells the truth");
        Equal(-1L, PdfDocument.TrustedRemaining(AsyncOnlyStream.Holding(pdf)), "the stream of these tests");
        Equal(-1L, PdfDocument.TrustedRemaining(AsyncOnlyStream.Holding(pdf, canSeek: false)), "a stream that cannot seek");
    }

    [Fact]
    public static async Task AStreamThatClaimsMoreThanItHoldsDoesNotGetThatMuchMemory()
    {
        byte[] pdf = Drawn().ToArray();
        const long claimed = 512L * 1024 * 1024;
        foreach (var (stream, what) in new (Stream, string)[] { (new Claiming(pdf, claimed), "a stream of the caller's"), (new DerivedMemoryStream(pdf, claimed), "a class derived from MemoryStream") })
        {
            var (allocated, read) = AllocatedByReading(stream);
            True(read.AsSpan().SequenceEqual(pdf), what + ": the bytes it holds are read");
            True(allocated < 4 * PdfDocument.ChunkSize, $"{what} of {pdf.Length} bytes that says it has 512 MB: {allocated} bytes were allocated to read it");
        }
        // And through the public method: the file opens. Lengths that make no sense change nothing.
        foreach (long length in new[] { claimed, long.MaxValue, 0, 10, -5, long.MinValue })
            Equal("Drawn", (await PdfDocument.OpenAsync(new Claiming(pdf, length))).Info.Title, $"a stream that says its length is {length}");
    }

    [Fact]
    public static void AMemoryStreamIsReadIntoOneArrayAndAnotherStreamInChunks()
    {
        // 8 MB that is no PDF: only the reading is measured.
        var data = new byte[8 * 1024 * 1024];
        new Random(8).NextBytes(data);

        var (once, read) = AllocatedByReading(new MemoryStream(data, writable: false));
        True(read.AsSpan().SequenceEqual(data), "a MemoryStream: every byte is read");
        True(once < data.Length * 1.1, $"a MemoryStream is held in memory once: {once} bytes allocated for {data.Length}");
        var (rest, tail) = AllocatedByReading(new MemoryStream(data, writable: false) { Position = data.Length - 1000 });
        True(tail.AsSpan().SequenceEqual(data.AsSpan(data.Length - 1000)), "a MemoryStream that is not at its start: what it has left is read");
        True(rest < 2 * PdfDocument.ChunkSize, $"and only that much is allocated: {rest} bytes for 1000");

        // Every other stream: in chunks, then one array. Twice the file, as the documentation says, and not more.
        foreach (var (stream, what) in new (Stream, string)[] { (new Claiming(data, data.Length), "a stream that can seek"), (new DerivedMemoryStream(data, data.Length), "a class derived from MemoryStream") })
        {
            var (twice, whole) = AllocatedByReading(stream);
            True(whole.AsSpan().SequenceEqual(data), what + ": every byte is read");
            True(twice > data.Length * 1.9 && twice < data.Length * 2.2, $"{what} is held in memory twice for a moment: {twice} bytes allocated for {data.Length}");
        }
    }

    [Fact]
    public static async Task AStreamWhoseLengthIsKnownIsReadToItsRealEnd()
    {
        byte[] file = Large().ToArray();
        // As long as it said: one read more than it takes makes sure of the end.
        var exact = AsyncOnlyStream.Holding(file, bytesPerRead: 1000);
        True((await PdfDocument.ReadAllAsync(exact, file.Length, CancellationToken.None)).AsSpan().SequenceEqual(file), "a stream as long as it said");
        Equal((file.Length + 999) / 1000 + 1, exact.Reads, "reads: the file in pieces of 1000 bytes, and one read that finds the end");

        // Shorter than it said: the array is cut to what came, not filled up with zeros.
        byte[] shorter = await PdfDocument.ReadAllAsync(AsyncOnlyStream.Holding(file), file.Length + 5000, CancellationToken.None);
        True(shorter.AsSpan().SequenceEqual(file), $"a stream shorter than it said: {shorter.Length} bytes read of {file.Length}");

        // Longer than it said: it is read on, in chunks.
        byte[] longer = await PdfDocument.ReadAllAsync(AsyncOnlyStream.Holding(file), file.Length - 5000, CancellationToken.None);
        True(longer.AsSpan().SequenceEqual(file), $"a stream longer than it said: {longer.Length} bytes read of {file.Length}");
        True((await PdfDocument.ReadAllAsync(AsyncOnlyStream.Holding(file), 0, CancellationToken.None)).AsSpan().SequenceEqual(file), "a stream that said it was empty");

        // A real file and a real memory stream, through the public method.
        using var folder = new Folder();
        File.WriteAllBytes(folder["large.pdf"], file);
        await using (var stream = new FileStream(folder["large.pdf"], FileMode.Open, FileAccess.Read, FileShare.Read, 0, FileOptions.Asynchronous))
            Equal(60, (await PdfDocument.OpenAsync(stream)).Pages.Count, "pages of the file read from a FileStream");
        Equal(60, (await PdfDocument.OpenAsync(new MemoryStream(file))).Pages.Count, "pages of the file read from a MemoryStream");
    }
}
