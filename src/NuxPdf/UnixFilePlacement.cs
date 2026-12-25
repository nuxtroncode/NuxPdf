using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace NuxPdf;

/// <summary>What a path leads to, links followed.</summary>
internal enum TargetKind
{
    /// <summary>The system did not say.</summary>
    Unknown,
    /// <summary>Nothing is there.</summary>
    Nothing,
    /// <summary>An ordinary file.</summary>
    File,
    /// <summary>A folder.</summary>
    Folder,
    /// <summary>A pipe, a device or a socket.</summary>
    Other,
}

/// <summary>
/// Linux and macOS: the group and the permission bits that a save to a path gives the new file, after its content
/// is written and before the file is closed and renamed over the old file. Until then the new file is open to its
/// owner only. Both are set through the open file, never by its name: in a folder that others may write, the name
/// could by then lead to another file.
/// </summary>
/// <remarks>
/// The new file is made by the account that saves, so it has that account's group (or the folder's), not
/// necessarily the old file's. Giving it the old file's mode with another group would open it to people the old
/// file was closed to. So on Linux the old file's group is given to the new file first; a member of that group may
/// do that to a file of its own, anyone else is refused. When the group is the old one, the new file gets the old
/// file's mode. When it is not, or cannot be known (and always on macOS), the group and everyone else get only
/// what both of them had.
/// </remarks>
internal static class UnixFilePlacement
{
    internal const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    private const UnixFileMode GroupBits = UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute;
    private const UnixFileMode OtherBits = UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute;
    private const UnixFileMode Permissions = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | GroupBits | OtherBits;

    /// <summary>
    /// Makes sure that the temporary file, still empty, is open to its owner only. Some file systems do not let the
    /// mode be changed, such as a network share or a disk whose files all have one mode. There it is enough that the
    /// file is open to nobody who could not open the old one.
    /// </summary>
    /// <param name="file">The open temporary file.</param>
    /// <param name="target">The old file, links already followed.</param>
    /// <param name="oldMode">The mode of the old file, as it was found when the save started.</param>
    /// <param name="setMode">For the tests: stands in for setting the mode.</param>
    /// <exception cref="UnauthorizedAccessException">It is open to more accounts than the old file.</exception>
    [UnsupportedOSPlatform("windows")]
    internal static void CloseToOthers(SafeFileHandle file, string target, UnixFileMode oldMode, Action<SafeFileHandle, UnixFileMode>? setMode = null)
    {
        Exception? refused = Set(file, OwnerOnly, setMode);
        if (OpenBeyond(file, OwnerOnly)) RequireNoWider(file, ModeFor(oldMode, OperatingSystem.IsLinux() && KeepGroup(file, target)), target, refused);
    }

    /// <summary>
    /// Gives the finished temporary file, still open, the old file's group if it can (Linux), then the mode that
    /// <see cref="ModeFor"/> gives for the outcome. Group first, then mode, and nothing wider after that. When the
    /// old mode cannot be set, the narrower one is tried. When that fails too, the file goes on with the mode it
    /// has, if that is no wider than the one it was to have.
    /// </summary>
    /// <param name="file">The open temporary file, open to its owner only.</param>
    /// <param name="target">The old file, links already followed. Only its group is read, by its name.</param>
    /// <param name="oldMode">The mode of the old file, as it was found when the save started.</param>
    /// <param name="keepGroup">For the tests: stands in for giving the group, and says whether it was given.</param>
    /// <param name="setMode">For the tests: stands in for setting the mode.</param>
    /// <exception cref="UnauthorizedAccessException">It is open to more accounts than the old file. The caller removes it.</exception>
    [UnsupportedOSPlatform("windows")]
    internal static void MatchGroupThenMode(SafeFileHandle file, string target, UnixFileMode oldMode, Func<SafeFileHandle, string, bool>? keepGroup = null, Action<SafeFileHandle, UnixFileMode>? setMode = null)
    {
        bool groupKept = keepGroup is not null ? keepGroup(file, target) : OperatingSystem.IsLinux() && KeepGroup(file, target);
        UnixFileMode mode = ModeFor(oldMode, groupKept);
        Exception? refused = Set(file, mode, setMode);
        if (refused is not null && groupKept) refused = Set(file, ModeFor(oldMode, groupKept: false), setMode);
        RequireNoWider(file, mode, target, refused);
    }

    /// <summary>Sets the mode. Returns why that was refused, or null.</summary>
    [UnsupportedOSPlatform("windows")]
    private static Exception? Set(SafeFileHandle file, UnixFileMode mode, Action<SafeFileHandle, UnixFileMode>? setMode)
    {
        try
        {
            if (setMode is null) File.SetUnixFileMode(file, mode);
            else setMode(file, mode);
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return e; }
    }

    /// <summary>
    /// Whether the open file gives the group or everyone else something that a mode does not give them. Read from
    /// the file: there are file systems that take a mode without an error and do not keep it.
    /// </summary>
    [UnsupportedOSPlatform("windows")]
    private static bool OpenBeyond(SafeFileHandle file, UnixFileMode mode) => (File.GetUnixFileMode(file) & (GroupBits | OtherBits) & ~mode) != 0;

    [UnsupportedOSPlatform("windows")]
    private static void RequireNoWider(SafeFileHandle file, UnixFileMode mode, string target, Exception? refused)
    {
        if (OpenBeyond(file, mode))
            throw new UnauthorizedAccessException($"The permissions of '{target}' could not be kept, and nothing was saved: the new file would be open to more accounts than the old one, and the file system does not let that be changed{(refused is null ? "." : ": " + refused.Message)} {PdfDocument.InPlaceAdvice}", refused);
    }

    /// <summary>
    /// The mode of the new file. Set-user-ID and set-group-ID are never given; the sticky bit is kept. With the old
    /// group, the old permission bits. Otherwise the group and everyone else each get only what the old file gave
    /// both of them: someone who is now in neither group, or in the new group, gets no access the old file did not
    /// give to all of them.
    /// </summary>
    internal static UnixFileMode ModeFor(UnixFileMode oldMode, bool groupKept)
    {
        UnixFileMode mode = oldMode & (Permissions | UnixFileMode.StickyBit);
        if (groupKept) return mode;
        int both = ((int)(oldMode & GroupBits) >> 3) & (int)(oldMode & OtherBits);
        return (mode & ~(GroupBits | OtherBits)) | (UnixFileMode)(both << 3) | (UnixFileMode)both;
    }

    /// <summary>Whether the open temporary file has the target's group, after giving it that group if it had another.</summary>
    [SupportedOSPlatform("linux")]
    private static bool KeepGroup(SafeFileHandle file, string target)
    {
        if (GroupOf(target) is not { } old) return false;
        bool added = false;
        try
        {
            file.DangerousAddRef(ref added);
            int fd = (int)file.DangerousGetHandle();
            if (GroupOf(fd, "", AtEmptyPath) is not { } now) return false;
            return old == now || fchown(fd, KeepOwner, old) == 0;
        }
        catch (Exception e) when (e is EntryPointNotFoundException or DllNotFoundException) { return false; }   // fchown: a C library without it
        finally { if (added) file.DangerousRelease(); }
    }

    /// <summary>The group id of a file, without following a link; null when it cannot be read.</summary>
    [SupportedOSPlatform("linux")]
    internal static uint? GroupOf(string path) => GroupOf(AtCurrentFolder, path, AtSymlinkNoFollow);

    [SupportedOSPlatform("linux")]
    private static uint? GroupOf(int folder, string path, int flags)
    {
        try
        {
            if (statx(folder, path, flags, StatxUid | StatxGid, out StatxBuffer status) != 0) return null;
            return (status.Mask & StatxGid) != 0 ? status.Gid : null;
        }
        catch (Exception e) when (e is EntryPointNotFoundException or DllNotFoundException) { return null; }   // statx: a C library older than it
    }

    /// <summary>What a path leads to, links followed. Only Linux is asked; elsewhere, and where it does not answer, it is not known.</summary>
    internal static TargetKind KindOf(string path)
    {
        if (!OperatingSystem.IsLinux()) return TargetKind.Unknown;
        try
        {
            if (statx(AtCurrentFolder, path, 0, StatxType, out StatxBuffer status) != 0)
                return Marshal.GetLastPInvokeError() is NoSuchFile or NotAFolder ? TargetKind.Nothing : TargetKind.Unknown;
            if ((status.Mask & StatxType) == 0) return TargetKind.Unknown;
            return (status.Mode & TypeBits) switch { RegularFile => TargetKind.File, FolderType => TargetKind.Folder, _ => TargetKind.Other };
        }
        catch (Exception e) when (e is EntryPointNotFoundException or DllNotFoundException) { return TargetKind.Unknown; }   // statx: a C library older than it
    }

    /// <summary>
    /// Whether two paths surely lead to two files, links followed. Another save may replace the file while this
    /// looks, so the second path is asked twice, before and after. Only Linux is asked; elsewhere the answer is no.
    /// </summary>
    internal static bool AreTwoFiles(string one, string other) =>
        OperatingSystem.IsLinux() && IdOf(other) is { } before && IdOf(one) is { } id && id != before && IdOf(other) == before;

    [SupportedOSPlatform("linux")]
    private static (ulong Inode, uint Major, uint Minor)? IdOf(string path)
    {
        try { return statx(AtCurrentFolder, path, 0, StatxInode, out StatxBuffer status) == 0 && (status.Mask & StatxInode) != 0 ? (status.Inode, status.DeviceMajor, status.DeviceMinor) : null; }
        catch (Exception e) when (e is EntryPointNotFoundException or DllNotFoundException) { return null; }   // statx: a C library older than it
    }

    /// <summary>For the tests: gives a file another group by its name and keeps its owner: 0, or the error number.</summary>
    [SupportedOSPlatform("linux")]
    internal static int ChangeGroup(string path, uint group) => chown(path, KeepOwner, group) == 0 ? 0 : Marshal.GetLastPInvokeError();

    private const int AtCurrentFolder = -100;        // AT_FDCWD
    private const int AtSymlinkNoFollow = 0x100;     // AT_SYMLINK_NOFOLLOW
    private const int AtEmptyPath = 0x1000;          // AT_EMPTY_PATH: the file of the descriptor itself
    private const uint StatxType = 0x1;              // STATX_TYPE
    private const uint StatxUid = 0x8;               // STATX_UID
    private const uint StatxGid = 0x10;              // STATX_GID
    private const uint StatxInode = 0x100;           // STATX_INO
    private const uint KeepOwner = uint.MaxValue;    // (uid_t)-1: the owner stays
    private const int TypeBits = 0xF000, RegularFile = 0x8000, FolderType = 0x4000;   // S_IFMT, S_IFREG, S_IFDIR
    private const int NoSuchFile = 2, NotAFolder = 20;                                // ENOENT, ENOTDIR

    /// <summary><c>struct statx</c>: 256 bytes, the same on every Linux architecture; only these fields are read.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 256)]
    private struct StatxBuffer
    {
        [FieldOffset(0)] public uint Mask;
        [FieldOffset(20)] public uint Uid;
        [FieldOffset(24)] public uint Gid;
        [FieldOffset(28)] public ushort Mode;
        [FieldOffset(32)] public ulong Inode;
        [FieldOffset(136)] public uint DeviceMajor;
        [FieldOffset(140)] public uint DeviceMinor;
    }

    [DllImport("libc", SetLastError = true)]
    private static extern int statx(int dirfd, [MarshalAs(UnmanagedType.LPUTF8Str)] string pathname, int flags, uint mask, out StatxBuffer statxbuf);

    [DllImport("libc", SetLastError = true)]
    private static extern int fchown(int fd, uint owner, uint group);

    [DllImport("libc", SetLastError = true)]
    private static extern int chown([MarshalAs(UnmanagedType.LPUTF8Str)] string pathname, uint owner, uint group);
}
