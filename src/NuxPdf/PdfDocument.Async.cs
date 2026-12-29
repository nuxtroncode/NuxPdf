using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace NuxPdf;

// Asynchronous open and save. A document is built and parsed in memory, so these methods do the same CPU work as
// Open and Save and make only the reading and writing of the stream or file asynchronous. That is what ASP.NET
// Core needs: it refuses synchronous reads of a request body and synchronous writes to a response body.
public sealed partial class PdfDocument
{
    /// <summary>
    /// How many bytes are handed to the target stream in one write, and asked for in one read. The cancellation
    /// token is checked between chunks. 80 KiB, the buffer size of <see cref="Stream.CopyToAsync(Stream)"/>,
    /// which stays below the large object heap.
    /// </summary>
    internal const int ChunkSize = ChunkedBuffer.Size;

    /// <summary>
    /// The start and the end of the name of the temporary file that a save to a path writes first. Between them are
    /// 16 hexadecimal digits: <c>nuxpdf-3f9a0c1b2d4e5f60.tmp</c>. The name does not depend on the target's name, so
    /// a target with the longest name a folder allows can be saved.
    /// </summary>
    internal const string TemporaryFilePrefix = "nuxpdf-", TemporaryFileSuffix = ".tmp";

    /// <summary>
    /// How long to wait, in milliseconds, after each try to rename the file into place that failed because a file is
    /// in use. There is one try more than there are waits, and the waits add up to about one second. Read-only:
    /// every save in the process uses them.
    /// </summary>
    internal static ReadOnlySpan<int> PlacementWaits => [1, 2, 4, 8, 16, 32, 64, 128, 256, 512];

    internal const string InPlaceAdvice = $"To write into the existing file in place instead, open it as a stream yourself and save to the stream: {nameof(PdfDocument.Save)}(stream) or {nameof(PdfDocument.SaveAsync)}(stream), or for RTF write {nameof(Layout.Document.ToRtf)}() to it.";

    // ---- open -----------------------------------------------------------------------------------

    /// <summary>
    /// Opens a PDF from a stream that is read asynchronously, such as the body of a request in ASP.NET Core,
    /// where <see cref="Open(Stream, string)"/> is refused because it reads synchronously.
    /// </summary>
    /// <remarks>
    /// <para>The stream is read from its current position to its end with
    /// <see cref="Stream.ReadAsync(Memory{byte}, CancellationToken)"/> only, so it may be one that cannot seek or
    /// whose length is not known. The bytes are then opened as <see cref="Open(byte[], string)"/> opens them, and
    /// that parsing is not asynchronous: it runs on the thread that the last read resumes on, usually a thread-pool
    /// thread.</para>
    /// <para><b>Memory.</b> A <see cref="FileStream"/> or a <see cref="MemoryStream"/> is read into one array of
    /// exactly the length it has left: the file is held in memory once. Every other stream is read in chunks of
    /// 80 KiB that are then put into one array, so the file is held twice for a moment. That includes a stream of
    /// another class that can seek, and a class derived from one of those two. What such a stream says its length
    /// is, is not used: a stream that claims more than it holds cannot make this method allocate what it claims.</para>
    /// <para>The stream is left open and positioned at its end; the caller disposes of it.</para>
    /// </remarks>
    /// <param name="stream">The stream to read. It is not closed.</param>
    /// <param name="password">User or owner password of a protected file. Null or empty for a file that needs none.</param>
    /// <param name="cancellationToken">Checked before reading starts and between reads, and passed to each read.
    /// Cancelling it stops the reading; no document is returned.</param>
    /// <exception cref="ArgumentNullException"><paramref name="stream"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="stream"/> cannot be read.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    /// <exception cref="PdfFormatException">The data is damaged or is not a PDF.</exception>
    /// <exception cref="PdfPasswordException">The file is protected and the password is not one of its passwords.</exception>
    /// <exception cref="PdfNotSupportedException">The file uses protection or a feature that cannot be read.</exception>
    public static Task<PdfDocument> OpenAsync(Stream stream, string? password = null, CancellationToken cancellationToken = default)
    {
        RequireReadable(stream);
        return OpenCoreAsync(stream, password, cancellationToken);

        static async Task<PdfDocument> OpenCoreAsync(Stream stream, string? password, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            byte[] data = await ReadToEndAsync(stream, cancellationToken).ConfigureAwait(false);
            RefuseSpentStream(stream, data);
            return Open(data, password);
        }
    }

    /// <summary>Opens a PDF that has no password from a stream that is read asynchronously.</summary>
    /// <remarks>The same as <see cref="OpenAsync(Stream, string, CancellationToken)"/> without a password.</remarks>
    /// <param name="stream">The stream to read. It is not closed.</param>
    /// <param name="cancellationToken">Checked before reading starts and between reads, and passed to each read.</param>
    /// <exception cref="ArgumentNullException"><paramref name="stream"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="stream"/> cannot be read.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    /// <exception cref="PdfFormatException">The data is damaged or is not a PDF.</exception>
    /// <exception cref="PdfPasswordException">The file is protected.</exception>
    /// <exception cref="PdfNotSupportedException">The file uses protection or a feature that cannot be read.</exception>
    public static Task<PdfDocument> OpenAsync(Stream stream, CancellationToken cancellationToken) => OpenAsync(stream, password: null, cancellationToken);

    /// <summary>
    /// Opens a PDF file, reading it asynchronously into one array of the file's length. The parsing that follows
    /// is not asynchronous: it runs on the thread that the read resumes on, usually a thread-pool thread.
    /// </summary>
    /// <remarks>A relative path is resolved against the current directory once, when the method is called.</remarks>
    /// <param name="path">The file to read.</param>
    /// <param name="password">User or owner password of a protected file. Null or empty for a file that needs none.</param>
    /// <param name="cancellationToken">Checked before reading starts and passed to the read. Cancelling it stops
    /// the reading; no document is returned and the file is not changed.</param>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="path"/> is empty or not a valid path. Thrown by the call itself.</exception>
    /// <exception cref="IOException">The file cannot be read, for instance because it does not exist.</exception>
    /// <exception cref="UnauthorizedAccessException">The file may not be read.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    /// <exception cref="PdfFormatException">The data is damaged or is not a PDF.</exception>
    /// <exception cref="PdfPasswordException">The file is protected and the password is not one of its passwords.</exception>
    /// <exception cref="PdfNotSupportedException">The file uses protection or a feature that cannot be read.</exception>
    public static Task<PdfDocument> OpenAsync(string path, string? password = null, CancellationToken cancellationToken = default)
    {
        string fullPath = FullPath(path);
        return OpenCoreAsync(fullPath, password, cancellationToken);

        static async Task<PdfDocument> OpenCoreAsync(string fullPath, string? password, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            byte[] data = await File.ReadAllBytesAsync(fullPath, cancellationToken).ConfigureAwait(false);
            return Open(data, password);
        }
    }

    /// <summary>Opens a PDF file that has no password, reading it asynchronously.</summary>
    /// <remarks>The same as <see cref="OpenAsync(string, string, CancellationToken)"/> without a password.</remarks>
    /// <param name="path">The file to read.</param>
    /// <param name="cancellationToken">Checked before reading starts and passed to the read.</param>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="path"/> is empty or not a valid path.</exception>
    /// <exception cref="IOException">The file cannot be read, for instance because it does not exist.</exception>
    /// <exception cref="UnauthorizedAccessException">The file may not be read.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    /// <exception cref="PdfFormatException">The data is damaged or is not a PDF.</exception>
    /// <exception cref="PdfPasswordException">The file is protected.</exception>
    /// <exception cref="PdfNotSupportedException">The file uses protection or a feature that cannot be read.</exception>
    public static Task<PdfDocument> OpenAsync(string path, CancellationToken cancellationToken) => OpenAsync(path, password: null, cancellationToken);

    /// <summary>
    /// Opens a PDF from a stream that is read asynchronously, with options: the password, whether a file that
    /// needs repair is refused (<see cref="PdfOpenOptions.Strict"/>), and how much its compressed data may unpack
    /// to (<see cref="PdfOpenOptions.MaxDecodedSize"/>).
    /// </summary>
    /// <remarks>
    /// The stream is read as <see cref="OpenAsync(Stream, string, CancellationToken)"/> reads it, and the bytes
    /// are then opened as <see cref="Open(byte[], PdfOpenOptions)"/> opens them. Write the type of the options
    /// out, <c>new PdfOpenOptions()</c>: a bare <c>new()</c> or <c>default</c> as the second argument is a
    /// cancellation token here, not options, because the overload that takes only a token fits it best.
    /// </remarks>
    /// <param name="stream">The stream to read. It is not closed.</param>
    /// <param name="options">How to open it.</param>
    /// <param name="cancellationToken">Checked before reading starts and between reads, and passed to each read.
    /// Cancelling it stops the reading; no document is returned.</param>
    /// <exception cref="ArgumentNullException"><paramref name="stream"/> or <paramref name="options"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="stream"/> cannot be read.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    /// <exception cref="PdfFormatException">The data is not a PDF or is damaged beyond repair, or it needs repair and the options are strict.</exception>
    /// <exception cref="PdfPasswordException">The file is protected and the password is not one of its passwords.</exception>
    /// <exception cref="PdfNotSupportedException">The file uses protection or a feature that cannot be read.</exception>
    public static Task<PdfDocument> OpenAsync(Stream stream, PdfOpenOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(options);
        RequireReadable(stream);
        return OpenCoreAsync(stream, options, cancellationToken);

        static async Task<PdfDocument> OpenCoreAsync(Stream stream, PdfOpenOptions options, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            byte[] data = await ReadToEndAsync(stream, cancellationToken).ConfigureAwait(false);
            RefuseSpentStream(stream, data);
            return Open(data, options);
        }
    }

    /// <summary>
    /// Opens a PDF file with options, reading it asynchronously into one array of the file's length. See
    /// <see cref="OpenAsync(Stream, PdfOpenOptions, CancellationToken)"/> for the options.
    /// </summary>
    /// <remarks>A relative path is resolved against the current directory once, when the method is called.</remarks>
    /// <param name="path">The file to read.</param>
    /// <param name="options">How to open it.</param>
    /// <param name="cancellationToken">Checked before reading starts and passed to the read. Cancelling it stops
    /// the reading; no document is returned and the file is not changed.</param>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> or <paramref name="options"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="path"/> is empty or not a valid path. Thrown by the call itself.</exception>
    /// <exception cref="IOException">The file cannot be read, for instance because it does not exist.</exception>
    /// <exception cref="UnauthorizedAccessException">The file may not be read.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    /// <exception cref="PdfFormatException">The data is not a PDF or is damaged beyond repair, or it needs repair and the options are strict.</exception>
    /// <exception cref="PdfPasswordException">The file is protected and the password is not one of its passwords.</exception>
    /// <exception cref="PdfNotSupportedException">The file uses protection or a feature that cannot be read.</exception>
    public static Task<PdfDocument> OpenAsync(string path, PdfOpenOptions options, CancellationToken cancellationToken = default)
    {
        string fullPath = FullPath(path);
        ArgumentNullException.ThrowIfNull(options);
        return OpenCoreAsync(fullPath, options, cancellationToken);

        static async Task<PdfDocument> OpenCoreAsync(string fullPath, PdfOpenOptions options, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            byte[] data = await File.ReadAllBytesAsync(fullPath, cancellationToken).ConfigureAwait(false);
            return Open(data, options);
        }
    }

    // ---- save -----------------------------------------------------------------------------------

    /// <summary>
    /// Saves the document to a stream that is written asynchronously, such as the body of a response in
    /// ASP.NET Core, where <see cref="Save(Stream)"/> is refused because it writes synchronously.
    /// </summary>
    /// <remarks>
    /// The whole file is made in memory first, with the same code as <see cref="Save(Stream)"/> and on the
    /// calling thread: only the writing is asynchronous. It is held once, in chunks of 80 KiB, which are written
    /// from the stream's current position with <see cref="Stream.WriteAsync(ReadOnlyMemory{byte}, CancellationToken)"/>,
    /// one write each. Then the stream is flushed with <see cref="Stream.FlushAsync(CancellationToken)"/>, so that
    /// disposing of it afterwards has nothing left to write. No synchronous read, write or flush is done on the
    /// stream. It is left open, positioned at the end of what was written; the caller disposes of it.
    /// </remarks>
    /// <param name="stream">The stream to write to. It is not closed.</param>
    /// <param name="cancellationToken">Checked before the document is made, between chunks and before the flush,
    /// and passed to each write and to the flush. Cancelled before the call, nothing is written. Cancelled while
    /// writing, the writing stops, and the stream holds the chunks written so far: a part of a file, not a whole
    /// one.</param>
    /// <exception cref="ArgumentNullException"><paramref name="stream"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="stream"/> cannot be written to.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    /// <exception cref="PdfPasswordException">The document was opened without its owner password, and its file does not permit filling in its form, or something other than the values of fields was changed. Nothing is written.</exception>
    /// <exception cref="InvalidOperationException">Pages of a protected file were imported into it, and nothing says how it is to be protected; or the document has no pages: see <see cref="Save(Stream)"/>. Nothing is written.</exception>
    /// <exception cref="PdfFormatException">A PDF this document was opened or imported from is damaged.</exception>
    /// <exception cref="PdfNotSupportedException">A stream is protected in a way NuxPdf cannot read, or the protection of the file the document was opened from cannot be written back: see <see cref="Save(Stream)"/>.</exception>
    public Task SaveAsync(Stream stream, CancellationToken cancellationToken = default)
    {
        RequireWritable(stream);
        return SaveCoreAsync(stream, cancellationToken);

        async Task SaveCoreAsync(Stream stream, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var file = Serialize();
            await WriteAllAsync(stream, file.Chunks, cancellationToken).ConfigureAwait(false);
            Delivered();
        }
    }

    /// <summary>
    /// Saves the document to a file, writing it asynchronously. The file is written under a temporary name in the
    /// same folder first and is then renamed over the target, so the target is never a part of a file.
    /// </summary>
    /// <remarks>
    /// <para>The whole file is made in memory first, with the same code as <see cref="Save(string)"/> and on the
    /// calling thread: only the writing is asynchronous. A relative path is resolved against the current
    /// directory once, when the method is called.</para>
    /// <para><b>How the file is put in place.</b> The bytes are written to a new file beside the target, named
    /// <c>nuxpdf-</c>, 16 hexadecimal digits and <c>.tmp</c>, such as <c>nuxpdf-3f9a0c1b2d4e5f60.tmp</c>. When all
    /// of it is written, it is renamed to the target's name with one call, <see cref="File.Move(string, string, bool)"/>
    /// with overwrite, on every system: whoever opens the target finds the old file or the new one, whole. A save
    /// that is cancelled or fails leaves the target exactly as it was, or absent if it was absent, and removes the
    /// temporary file; if that cannot be removed, the message of the exception names it. Each save stands alone: of
    /// two saves of one file that both succeed, the one that was renamed last is the file.</para>
    /// <para><b>What the new file takes over from the old one.</b> On Windows, before any content is written, the
    /// temporary file is given the Hidden and System attributes of the old file, its creation time and its access
    /// rules. On Linux the file keeps its group when the account saving it is a member of that group, and then keeps
    /// its permission bits. On macOS, and on Linux when the group cannot be kept, the access of the group and of
    /// everyone else is reduced to what both had, and never widened. Where the file system does not let permission bits
    /// be changed, the new file has those it is made with; if they open it to more accounts than the old file, the
    /// save fails with an <see cref="UnauthorizedAccessException"/>. Set-user-ID and set-group-ID are not kept; the sticky bit is. Until
    /// its content is written, the temporary file can be read and written by its owner only. On Windows the file keeps the spelling of its name:
    /// saving to <c>report.pdf</c> where <c>Report.PDF</c> is leaves a file named <c>Report.PDF</c>. A target that
    /// is a symbolic link is followed: the file it points to is replaced, and the link stays.</para>
    /// <para><b>Access rules on Windows.</b> After a save the same accounts have the same access to the file as
    /// before, and the temporary file lets nobody in whom the old file did not let in: its rules are settled, and
    /// read back from it, before any content is written. A file that has what its folder gives a new file, which
    /// is the usual case, is replaced by a file that inherits in the same way. A file with rules of its own
    /// (entries of its own, or inheritance switched off) is replaced by a file that is made with exactly those
    /// rules. A file whose inherited entries are not what its folder gives a new file, because it was moved there
    /// from a folder with other rules or because another account made it in a folder that gives rights to the
    /// creator of a file, is replaced by a file that has every entry of the old one as an entry of its own, with
    /// inheritance switched off: from then on it does not follow the rules of its folder. When the rules of the old
    /// file cannot be read, the save fails with an <see cref="IOException"/>. When the new file cannot be given
    /// them, which takes the right to change the permissions of a new file in that folder, or does not have them
    /// when they are read back, the save fails with an <see cref="UnauthorizedAccessException"/>. Either way
    /// nothing is written, and the target is as it was.</para>
    /// <para><b>What is not kept.</b> The file after a save is a new file under the old name. Other hard links to
    /// the old file keep the old content. Alternate data streams of the old file are gone. Attributes other than
    /// Hidden and System, such as "not content indexed", are as the folder gives them to a new file. The owner
    /// becomes the account that saves: the owner of the old file is not carried over. Neither are, on Windows, its
    /// audit rules and its integrity label, and on Linux and macOS its access control list (a POSIX ACL) and its
    /// extended attributes. What another program changes on the file while it is being saved is not kept
    /// either: its attributes and access rules are read once, when the save starts, and the new file gets those,
    /// so a permission taken away during the save is back afterwards. If the process is killed during a save, the
    /// temporary file stays behind; in a test that killed saving processes at random, about one kill in three left
    /// one. NuxPdf never removes a temporary file it did not make in the same call, because it cannot tell an old
    /// one from one that a save in another process is writing: a file named <c>nuxpdf-</c>, 16 hexadecimal
    /// digits, <c>.tmp</c> that no running program is writing can be deleted.</para>
    /// <para><b>Waiting for the disk.</b> When a file is replaced, the new content is flushed to the disk before the
    /// old file goes, so that a write error that shows only then leaves the old file as it was. That takes some
    /// milliseconds, and can take longer for a large file or on a network share; the calling thread is not held up with it, and a
    /// cancellation takes effect when it is done. A file that was not there is not flushed, so a power cut straight
    /// after the save can lose it.</para>
    /// <para><b>A file that is in use.</b> On Windows a file cannot be renamed over while any program has it open,
    /// whatever sharing that program allows, and another program, such as a virus scanner, can hold the temporary
    /// file for a moment. The rename is therefore tried again, up to eleven times in about one second, and a
    /// cancellation ends the wait between two tries at once. After that the save fails with an
    /// <see cref="IOException"/> that names the file, and the file is as it was: a program that keeps the file
    /// open, a viewer for one, stops every save in this way until it closes the file. A program that opens the
    /// file at the moment it is replaced, without sharing its deletion (<see cref="FileShare.Delete"/>), can be
    /// turned away with a sharing violation, and finds the new file when it tries again: measured on Windows 11, 59
    /// of 3,717 opens in a tight loop, and none of 3,244 for a reader that shared deletion. On Linux and macOS an open
    /// file does not stop the rename: a program that has the old file open goes on reading the old content.</para>
    /// <para><b>One rule.</b> <see cref="Save(string)"/> puts its file in place in the same way, and so do the
    /// methods of <see cref="Layout.Document"/>. To write into an existing file in place, open it as a stream and use
    /// <see cref="SaveAsync(Stream, CancellationToken)"/> or <see cref="Save(Stream)"/>. That keeps the file itself,
    /// with its other hard links and its access rules, needs no right to create a file in the folder, and on Windows
    /// can write a file that another program has open and shares for writing; but a failure while it writes leaves a
    /// part of a file.</para>
    /// <para><b>What a save to a path needs.</b> The right to create a file in the folder, also when the file is
    /// there already, and the right to replace the old file, which is the right to delete it. Without the first, the
    /// save fails with an <see cref="UnauthorizedAccessException"/> that says so. Without the second, Windows
    /// answers as it does for a file that is in use, and the save fails with that <see cref="IOException"/> after
    /// its tries. The disk needs room for the old and the new file at once. The path of the temporary file must not be
    /// longer than the system allows, so a file whose path comes within about 27 characters of that limit cannot be
    /// saved to. A single file that is mounted into a container cannot be replaced: the save fails with an
    /// <see cref="IOException"/> that names it, and the file is as it was. Mount its folder instead.</para>
    /// <para><b>Pipes and devices.</b> A target that is there and is no ordinary file is never replaced. It is
    /// written straight into, without a temporary file: a named pipe, a device such as <c>/dev/null</c> or
    /// <c>NUL</c>, <c>/dev/stdout</c> when it leads to a pipe or a terminal, and on Windows a named stream of a file
    /// (<c>name:stream</c>). A save that is cancelled or fails part-way has then written a part. Opening a named
    /// pipe waits until a program reads from it; a cancellation ends that wait. It does not end a write that already
    /// waits for the reader of a pipe to take what was written. When it cannot be found out what a
    /// target is, the save fails with an <see cref="IOException"/> and writes nothing.</para>
    /// </remarks>
    /// <param name="path">The file to write.</param>
    /// <param name="cancellationToken">Checked before the document is made, between chunks, before the temporary
    /// file is renamed over the target and between the tries of that rename, and passed to each write. Cancelling
    /// it also ends the wait for the old file's access rules, whose reading another program can hold up on Windows. Cancelled
    /// at any of those points, the target is left as it was. A rename that the file system has begun is not
    /// interrupted: it is one call, and the save ends with what that call did.</param>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="path"/> is empty or not a valid path. Thrown by the call itself.</exception>
    /// <exception cref="DirectoryNotFoundException">The folder of the file does not exist. The message names
    /// <paramref name="path"/> in full. Found when the temporary file is made, after the document is made.</exception>
    /// <exception cref="IOException">The file cannot be written; or, on Windows, the file is in use or may not be
    /// replaced by this account, or its access rules cannot be read; or it is a single file that is mounted into a
    /// container.</exception>
    /// <exception cref="UnauthorizedAccessException">The target is read-only or is a folder; or no file may be
    /// created in its folder: this method needs to create a file beside the target; or the new file cannot be given
    /// the access rules or permission bits of the old one and would be open to more accounts.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    /// <exception cref="PdfPasswordException">The document was opened without its owner password, and its file does not permit filling in its form, or something other than the values of fields was changed. Nothing is written.</exception>
    /// <exception cref="InvalidOperationException">Pages of a protected file were imported into it, and nothing says how it is to be protected; or the document has no pages: see <see cref="Save(Stream)"/>. Nothing is written.</exception>
    /// <exception cref="PdfFormatException">A PDF this document was opened or imported from is damaged.</exception>
    /// <exception cref="PdfNotSupportedException">A stream is protected in a way NuxPdf cannot read, or the protection of the file the document was opened from cannot be written back: see <see cref="Save(Stream)"/>.</exception>
    public Task SaveAsync(string path, CancellationToken cancellationToken = default) => SaveToFileAsync(path, cancellationToken, wrap: null);

    /// <summary><see cref="SaveAsync(string, CancellationToken)"/>, with a way for the tests to wrap the file.</summary>
    internal Task SaveToFileAsync(string path, CancellationToken cancellationToken, Func<Stream, Stream>? wrap)
    {
        string fullPath = FullPath(path);
        return SaveCoreAsync(fullPath, cancellationToken);

        async Task SaveCoreAsync(string fullPath, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var file = Serialize();
            await WriteFileAsync(fullPath, file.Chunks, cancellationToken, wrap).ConfigureAwait(false);
            Delivered();
        }
    }

    // ---- shared with the flow document ---------------------------------------------------------

    /// <summary>The file as <see cref="Save(Stream)"/> writes it, in memory once.</summary>
    /// <param name="first">The size of the first chunk; where the chunks are written one at a time, they are all of the full size.</param>
    internal ChunkedBuffer Serialize(int first = ChunkedBuffer.Size)
    {
        var file = new ChunkedBuffer(first);
        Save(file);
        return file;
    }

    /// <summary>The full path of a file, resolved now, so that a later change of the current directory does not move it.</summary>
    /// <exception cref="ArgumentNullException">The path is null.</exception>
    /// <exception cref="ArgumentException">The path is empty or not a valid path.</exception>
    internal static string FullPath(string path, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(path))] string? name = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(path, name);
        try { return Path.GetFullPath(path); }
        catch (ArgumentException refused) when (refused.ParamName != name) { throw new ArgumentException("This cannot be a path: it is blank, or has a character that no path can have.", name, refused); }
    }

    /// <exception cref="ArgumentNullException">The stream is null.</exception>
    /// <exception cref="ArgumentException">The stream cannot be written to.</exception>
    internal static void RequireWritable(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (!stream.CanWrite) throw new ArgumentException("The stream cannot be written to: a PDF can only be saved to a stream that can.", nameof(stream));
    }

    /// <summary>
    /// Reads a stream to its end with asynchronous reads only. A stream whose length can be trusted is read into one
    /// array of that length; any other is read in chunks that are put together at the end, so that only bytes that
    /// have arrived take up memory.
    /// </summary>
    internal static Task<byte[]> ReadToEndAsync(Stream stream, CancellationToken cancellationToken) =>
        ReadAllAsync(stream, TrustedRemaining(stream), cancellationToken);

    /// <summary>Reads a stream to its end, given how many bytes it has left when that is known and can be trusted, or -1.</summary>
    /// <remarks>It reads no more than an array can hold, 2,147,483,591 bytes, which is <c>most</c>. Only a test gives another number.</remarks>
    /// <exception cref="IOException">There are more. A stream need not have an end.</exception>
    internal static async Task<byte[]> ReadAllAsync(Stream stream, long remaining, CancellationToken cancellationToken, int most = 0x7FFFFFC7)
    {
        ChunkedBuffer? chunks = null;
        if (remaining >= 0 && remaining <= Array.MaxLength)
        {
            var data = new byte[remaining];
            int filled = 0;
            while (filled < data.Length)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int read = await stream.ReadAsync(data.AsMemory(filled, Math.Min(ChunkSize, data.Length - filled)), cancellationToken).ConfigureAwait(false);
                if (read == 0) return data.AsSpan(0, filled).ToArray();   // shorter than it said
                filled += read;
            }
            // The stream said where it ends: one more read makes sure.
            cancellationToken.ThrowIfCancellationRequested();
            var more = new byte[1];
            if (await stream.ReadAsync(more.AsMemory(), cancellationToken).ConfigureAwait(false) == 0) return data;
            // Longer than it said: go on in chunks.
            chunks = new ChunkedBuffer();
            chunks.Write(data);
            chunks.Write(more);
        }
        chunks ??= new ChunkedBuffer();
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int read = await stream.ReadAsync(chunks.Free(), cancellationToken).ConfigureAwait(false);
            if (read == 0) return chunks.ToArray();
            chunks.Advance(read);
            if (chunks.Length > most) throw new IOException("The data is larger than 2 GB, which is more than NuxPdf can hold.");
        }
    }

    /// <summary>
    /// How many bytes a stream has left when what it says can be trusted, which is so for a <see cref="FileStream"/>
    /// and a <see cref="MemoryStream"/> themselves; -1 for every other stream. A class of the caller's, or one
    /// derived from those two, can say any length, and an array of that length would be allocated on its word.
    /// </summary>
    internal static long TrustedRemaining(Stream stream)
    {
        Type type = stream.GetType();
        if (type != typeof(FileStream) && type != typeof(MemoryStream)) return -1;
        // One that cannot seek, a pipe that was opened as a FileStream for one, has no length.
        return stream.CanSeek ? Math.Max(0, stream.Length - stream.Position) : -1;
    }

    /// <summary>Writes chunks with one asynchronous write each, then flushes asynchronously.</summary>
    internal static async Task WriteAllAsync(Stream stream, IEnumerable<ReadOnlyMemory<byte>> chunks, CancellationToken cancellationToken)
    {
        foreach (var chunk in chunks)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await stream.WriteAsync(chunk, cancellationToken).ConfigureAwait(false);
        }
        cancellationToken.ThrowIfCancellationRequested();
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    // ---- a file put in place with one rename ---------------------------------------------------

    /// <summary>
    /// Writes a file under a temporary name in its folder and, once all of it is written, renames it over the
    /// target. A write that does not finish removes the temporary file and leaves the target as it was. A target
    /// that is no ordinary file, such as a pipe or a device, is written straight into and never replaced.
    /// </summary>
    /// <param name="fullPath">The target, already resolved with <see cref="FullPath"/>.</param>
    /// <param name="chunks">The bytes of the file.</param>
    /// <param name="cancellationToken">Checked between chunks, before the rename and between its tries.</param>
    /// <param name="wrap">For the tests: wraps the file that is written, to cancel or fail a save part-way.</param>
    /// <param name="afterFailedTry">For the tests: passed on to <see cref="PlaceAsync"/>.</param>
    /// <param name="kindOf">For the tests: stands in for <see cref="UnixFilePlacement.KindOf"/>.</param>
    /// <param name="move">For the tests: passed on to <see cref="PlaceAsync"/>.</param>
    /// <param name="setMode">For the tests: stands in for setting the mode of the temporary file on Linux and macOS.</param>
    /// <param name="flushToDisk">For the tests: stands in for flushing the temporary file to the disk.</param>
    internal static Task WriteFileAsync(string fullPath, IEnumerable<ReadOnlyMemory<byte>> chunks, CancellationToken cancellationToken, Func<Stream, Stream>? wrap = null, Action<int, Exception>? afterFailedTry = null, Func<string, TargetKind>? kindOf = null, Action<string, string>? move = null, Action<SafeFileHandle, UnixFileMode>? setMode = null, Action<FileStream>? flushToDisk = null) =>
        WriteFileCore(asynchronous: true, fullPath, chunks, cancellationToken, wrap, afterFailedTry, kindOf, move, setMode, flushToDisk);

    /// <summary>
    /// <see cref="WriteFileAsync"/> without anything asynchronous: all of it runs on the calling thread, and it has
    /// ended when this returns.
    /// </summary>
    internal static void WriteFile(string fullPath, IEnumerable<ReadOnlyMemory<byte>> chunks, Func<Stream, Stream>? wrap = null, Action<int, Exception>? afterFailedTry = null, Func<string, TargetKind>? kindOf = null, Action<string, string>? move = null, Action<SafeFileHandle, UnixFileMode>? setMode = null, Action<FileStream>? flushToDisk = null)
    {
        Task ended = WriteFileCore(asynchronous: false, fullPath, chunks, CancellationToken.None, wrap, afterFailedTry, kindOf, move, setMode, flushToDisk);
        // Never a wait: without "asynchronous" nothing in it is awaited that has not ended. This only throws what it threw.
        System.Diagnostics.Debug.Assert(ended.IsCompleted, "A synchronous save has to end before it returns.");
        ended.GetAwaiter().GetResult();
    }

    /// <summary>
    /// The one implementation of a save to a path. Every step that can wait asks <paramref name="asynchronous"/>:
    /// when it is false the step is done on the calling thread, and the task that is returned has ended.
    /// </summary>
    private static async Task WriteFileCore(bool asynchronous, string fullPath, IEnumerable<ReadOnlyMemory<byte>> chunks, CancellationToken cancellationToken, Func<Stream, Stream>? wrap, Action<int, Exception>? afterFailedTry, Func<string, TargetKind>? kindOf, Action<string, string>? move, Action<SafeFileHandle, UnixFileMode>? setMode, Action<FileStream>? flushToDisk)
    {
        cancellationToken.ThrowIfCancellationRequested();
        kindOf ??= UnixFilePlacement.KindOf;
        Way way = WayTo(fullPath, kindOf, out Target target);
        if (way != Way.Replace)
        {
            // Opening a pipe waits until a program reads from it.
            FileStream open = asynchronous
                ? await OnAnotherThread(() => OpenTarget(fullPath, way), cancellationToken).ConfigureAwait(false)
                : OpenTarget(fullPath, way);
            try
            {
                if (way == Way.WriteInto || !open.CanSeek || IsUnderDev(target.Path))
                {
                    Stream into = wrap?.Invoke(open) ?? open;
                    cancellationToken.ThrowIfCancellationRequested();   // the last moment at which the target is as it was
                    // What can seek may hold something longer than what is written now: an open file that was deleted, one in /dev/shm.
                    if (!OperatingSystem.IsWindows() && open.CanSeek && open.Length > 0) open.SetLength(0);
                    await WriteAll(asynchronous, into, chunks, cancellationToken).ConfigureAwait(false);
                    return;
                }
            }
            finally { await Close(asynchronous, open).ConfigureAwait(false); }
        }
        if (OperatingSystem.IsWindows() && target.Exists)
        {
            var (rules, madeWith) = asynchronous ? await RulesOfAsync(target.Path, cancellationToken).ConfigureAwait(false) : RulesOf(target.Path);
            target = target with { Rules = rules, MadeWith = madeWith };
        }
        string folder = Path.GetDirectoryName(target.Path) ?? throw new UnauthorizedAccessException($"Access to the path '{target.Path}' is denied: it is not a file.");
        FileStream file = CreateTemporary(folder, target, asynchronous, out string temporary);
        try
        {
            try
            {
                // Before any content: the content is never in a file that others can read than can read the target.
                GiveWhatTheTargetHas(file, target, setMode);
                await WriteAll(asynchronous, wrap?.Invoke(file) ?? file, chunks, cancellationToken).ConfigureAwait(false);
                // Linux and macOS: the old file's group where it can be given, then a mode that opens the file to
                // nobody new. Through the open file, not its name, which could lead elsewhere by now.
                if (!OperatingSystem.IsWindows() && target.Mode is { } mode)
                {
                    if (asynchronous) await file.FlushAsync(cancellationToken).ConfigureAwait(false);
                    else file.Flush();
                    UnixFilePlacement.MatchGroupThenMode(file.SafeFileHandle, target.Path, mode, setMode: setMode);
                }
                // A write error can come this late, on a network share for one. It has to come before the old file is
                // gone. Where there was none when the save started, none is lost, and the disk is not waited for.
                if (target.Exists)
                {
                    flushToDisk ??= static written => written.Flush(flushToDisk: true);
                    // .NET has no asynchronous call for it. It is waited for to its end, also when the save is cancelled:
                    // Windows does not delete a file that is still being flushed. The cancellation is seen in Place.
                    if (asynchronous) await Task.Run(() => flushToDisk(file), CancellationToken.None).ConfigureAwait(false);
                    else flushToDisk(file);
                }
            }
            finally { await Close(asynchronous, file).ConfigureAwait(false); }
            await Place(asynchronous, temporary, target.Path, cancellationToken, afterFailedTry, kindOf, move).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            // Nothing was renamed: the target is as it was, and the temporary file goes.
            if (Remove(temporary) is not { } why) throw;
            string message = $"{e.Message} The temporary file '{temporary}' could not be removed ({why.Message}); it can be deleted.";
            Exception? naming = e switch
            {
                OperationCanceledException cancelled => new OperationCanceledException(message, e, cancelled.CancellationToken),
                UnauthorizedAccessException => new UnauthorizedAccessException(message, e),
                IOException => new IOException(message, e) { HResult = e.HResult },
                _ => null,
            };
            if (naming is null) throw;
            throw naming;
        }
    }

    /// <summary>
    /// Reads the access rules of the target on another thread. Reading them opens the file, and another program
    /// can hold that up for seconds: a virus scanner or an indexer that has an opportunistic lock on the file and
    /// gives it up late.
    /// </summary>
    [SupportedOSPlatform("windows")]
    private static Task<(object? Rules, object? MadeWith)> RulesOfAsync(string path, CancellationToken cancellationToken) =>
        OnAnotherThread(() => RulesOf(path), cancellationToken);

    /// <summary>Writes the chunks and flushes: <see cref="WriteAllAsync"/>, or the same on the calling thread.</summary>
    private static async ValueTask WriteAll(bool asynchronous, Stream stream, IEnumerable<ReadOnlyMemory<byte>> chunks, CancellationToken cancellationToken)
    {
        if (asynchronous)
        {
            await WriteAllAsync(stream, chunks, cancellationToken).ConfigureAwait(false);
            return;
        }
        foreach (var chunk in chunks) stream.Write(chunk.Span);
        stream.Flush();
    }

    private static ValueTask Close(bool asynchronous, FileStream file)
    {
        if (asynchronous) return file.DisposeAsync();
        file.Dispose();
        return ValueTask.CompletedTask;
    }

    /// <summary>
    /// Does something on another thread that another program can hold up, such as opening a file. The caller is not
    /// held up with it, and a cancellation ends the wait at once: what has not come back by then is left behind,
    /// and what it opens after that is closed.
    /// </summary>
    private static async Task<T> OnAnotherThread<T>(Func<T> work, CancellationToken cancellationToken)
    {
        var working = Task.Run(work);
        try { return await working.WaitAsync(cancellationToken).ConfigureAwait(false); }
        catch (OperationCanceledException)
        {
            _ = LetGo(working);
            throw;
        }

        // Nobody waits for what it still finds. If it fails, the failure is taken note of here and goes no further.
        static async Task LetGo(Task<T> left)
        {
            await ((Task)left).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            if (left.IsCompletedSuccessfully && left.Result is IDisposable opened) opened.Dispose();
        }
    }

    // ---- a target that is no ordinary file ------------------------------------------------------

    /// <summary>What is done with a target.</summary>
    private enum Way
    {
        /// <summary>The rule: a new file is renamed to its name.</summary>
        Replace,
        /// <summary>It is no ordinary file, or has no name that a file could be renamed to. It is written straight into.</summary>
        WriteInto,
        /// <summary>The system did not say what it is. It is opened: one that can seek and is not under /dev is an ordinary file.</summary>
        OpenToSee,
    }

    /// <summary>Finds out what is done with a target, and looks at it unless it is to be written into.</summary>
    private static Way WayTo(string fullPath, Func<string, TargetKind> kindOf, out Target target)
    {
        target = default;
        if (OperatingSystem.IsWindows())
        {
            if (IsDeviceOrStream(fullPath)) return Way.WriteInto;
            string file = FollowLinks(fullPath);
            if (IsDeviceOrStream(file)) return Way.WriteInto;
            target = Look(file);
            return Way.Replace;
        }
        // Asked of the path as it was given: the system follows /dev/stdout to an open pipe, which has no path of its own.
        TargetKind kind = kindOf(fullPath);
        if (kind == TargetKind.Other) return Way.WriteInto;
        target = Look(FollowLinks(fullPath));
        // A link under /proc leads to an open file or pipe itself, and its text need not be a path: "pipe:[123]", or
        // "report.pdf (deleted)". Then nothing is under the path that was followed, or another file is.
        if (target.Path != fullPath && (target.Exists ? UnixFilePlacement.AreTwoFiles(fullPath, target.Path) : kind == TargetKind.File || kind == TargetKind.Unknown && File.Exists(fullPath))) return Way.WriteInto;
        return kind == TargetKind.Unknown && target.Exists ? Way.OpenToSee : Way.Replace;
    }

    /// <summary>
    /// Windows: whether a full path leads to a device, such as <c>\\.\NUL</c>, or to a named stream of a file
    /// (<c>name:stream</c>), or is a pipe of another machine, such as <c>\\server\pipe\name</c>. No file can be renamed to either. A path of a file can be written with the start of a
    /// device path too: <c>\\?\C:\report.pdf</c>.
    /// </summary>
    internal static bool IsDeviceOrStream(string fullPath)
    {
        string? share = fullPath.StartsWith(@"\\", StringComparison.Ordinal) ? fullPath[2..] : null;
        if (fullPath.StartsWith(@"\\.\", StringComparison.Ordinal) || fullPath.StartsWith(@"\\?\", StringComparison.Ordinal))
        {
            string rest = fullPath[4..];
            bool onADrive = rest.Length > 2 && char.IsAsciiLetter(rest[0]) && rest[1] == ':' && rest[2] == '\\';
            share = rest.StartsWith(@"UNC\", StringComparison.OrdinalIgnoreCase) ? rest[4..] : null;
            if (!onADrive && share is null && !rest.StartsWith("Volume{", StringComparison.OrdinalIgnoreCase)) return true;
        }
        // Windows keeps the share names "pipe" and "mailslot" for these; no folder can be shared under them.
        if (share?.Split('\\') is { Length: > 2 } parts && (parts[1].Equals("pipe", StringComparison.OrdinalIgnoreCase) || parts[1].Equals("mailslot", StringComparison.OrdinalIgnoreCase))) return true;
        return fullPath.LastIndexOf(':') > fullPath.LastIndexOf('\\');
    }

    private static bool IsUnderDev(string path) => path.StartsWith("/dev/", StringComparison.Ordinal);

    /// <summary>
    /// Opens a target that is there, to write into it. On Linux and macOS nothing is made or cut off by opening it.
    /// </summary>
    /// <exception cref="IOException">It could not be found out what the target is.</exception>
    private static FileStream OpenTarget(string fullPath, Way way)
    {
        // Not opened for asynchronous writing, which a device need not support: WriteAsync then writes on another thread.
        // On Windows a named stream may have to be made, and one that is there is written anew.
        var options = new FileStreamOptions { Mode = OperatingSystem.IsWindows() ? FileMode.Create : FileMode.Open, Access = FileAccess.Write, Share = FileShare.Read, BufferSize = 0 };
        try { return new FileStream(fullPath, options); }
        catch (Exception e) when (way == Way.OpenToSee && e is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            throw new IOException($"It could not be found out whether '{fullPath}' is an ordinary file, which a save replaces, or a pipe or a device, which it must not replace. Nothing was saved: {e.Message} {InPlaceAdvice}", e);
        }
    }

    /// <summary>What a save needs to know about its target before it writes: found once, at the start.</summary>
    /// <param name="Path">The target. On Windows, when a file is there, spelled as its folder spells it.</param>
    /// <param name="Exists">Whether a file is there.</param>
    /// <param name="Kept">Windows: the Hidden and System attributes of the file that is there.</param>
    /// <param name="CreatedUtc">Windows: when the file that is there was created.</param>
    /// <param name="Mode">Linux and macOS: the permission bits of the file that is there.</param>
    /// <param name="Rules">Windows: the access rules of the file that is there, a <c>FileSecurity</c> with all its
    /// entries, inherited ones included. Read after the look, by <see cref="RulesOf"/>; null until then, and
    /// when the file is gone by then. Typed as an object so that no other system has to load that class.</param>
    /// <param name="MadeWith">Windows: the rules to make the temporary file with, a <c>FileSecurity</c>, when it is
    /// known beforehand that the folder would give it other rules than the target has; null when it is to be made
    /// as the folder makes a file.</param>
    private readonly record struct Target(string Path, bool Exists, FileAttributes Kept, DateTime CreatedUtc, UnixFileMode? Mode, object? Rules, object? MadeWith = null);

    private const UnixFileMode AnyWrite = UnixFileMode.UserWrite | UnixFileMode.GroupWrite | UnixFileMode.OtherWrite;

    /// <summary>
    /// Looks at the target without opening it. A folder and a read-only file are refused here.
    /// </summary>
    /// <exception cref="UnauthorizedAccessException">The target is a folder or a read-only file.</exception>
    private static Target Look(string path)
    {
        var info = new FileInfo(path);
        FileAttributes attributes = info.Attributes;   // one look at the file; -1 when nothing is there
        if (attributes == (FileAttributes)(-1)) return new Target(path, Exists: false, 0, default, null, null);
        if (attributes.HasFlag(FileAttributes.Directory)) throw new UnauthorizedAccessException($"Access to the path '{path}' is denied: it is a folder.");
        // On Linux and macOS a rename replaces a read-only file, because only the folder has to allow it: so it is refused here.
        bool readOnly = attributes.HasFlag(FileAttributes.ReadOnly);
        UnixFileMode? mode = null;
        if (!OperatingSystem.IsWindows())
        {
            mode = info.UnixFileMode;
            // .NET calls a file read-only when the caller may read it and not write it. A file that nobody may
            // write is refused as well. The administrator may write any file.
            readOnly = !Environment.IsPrivilegedProcess && (readOnly || (mode & AnyWrite) == 0);
        }
        if (readOnly) throw new UnauthorizedAccessException($"Access to the path '{path}' is denied: the file is read-only.");
        if (!OperatingSystem.IsWindows()) return new Target(path, Exists: true, 0, default, mode, null);
        return new Target(AsSpelledInItsFolder(path), Exists: true, attributes & (FileAttributes.Hidden | FileAttributes.System), info.CreationTimeUtc, null, Rules: null);
    }

    /// <summary>
    /// The path of a file that is there, with its name as the folder spells it. A rename over <c>Report.PDF</c> to
    /// the name <c>report.pdf</c> would leave a file named <c>report.pdf</c>.
    /// </summary>
    [SupportedOSPlatform("windows")]
    private static string AsSpelledInItsFolder(string path)
    {
        string? folder = Path.GetDirectoryName(path);
        string name = Path.GetFileName(path);
        if (folder is null || name.Length == 0) return path;
        try
        {
            // The name is a pattern that matches only itself: no file name on Windows holds a wildcard. Windows
            // looks the name up; the folder is not listed, however many files it holds.
            foreach (string found in Directory.EnumerateFiles(folder, name))
                if (string.Equals(Path.GetFileName(found), name, StringComparison.OrdinalIgnoreCase)) return found;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { }
        return path;   // not found under that name (it was given by its short name, say): renamed to the name as given
    }

    /// <summary>
    /// The access rules of a file, every entry with those it inherits, and the rules to make the new file with when
    /// that is known beforehand (see <see cref="Target"/>). Both null when the file is gone since the look at it.
    /// </summary>
    /// <exception cref="IOException">The rules cannot be read.</exception>
    [SupportedOSPlatform("windows")]
    internal static (object? Rules, object? MadeWith) RulesOf(string path)
    {
        FileSecurity rules;
        try { rules = new FileInfo(path).GetAccessControl(AccessControlSections.Access); }
        catch (FileNotFoundException) { return (null, null); }   // deleted since the look at it
        catch (Exception e) when (e is UnauthorizedAccessException or IOException or InvalidOperationException or NotSupportedException)
        {
            throw new IOException($"The access rules of '{path}' could not be read, so a new file cannot be given the same rules, and nothing was saved: {e.Message} {InPlaceAdvice}", e);
        }
        // Rules of the file's own, which are entries that are not inherited, or inheritance switched off: a file
        // that is made with them has exactly them, because Windows adds nothing from the folder to a file that is
        // made with rules.
        if (rules.AreAccessRulesProtected || rules.GetAccessRules(includeExplicit: true, includeInherited: false, typeof(SecurityIdentifier)).Count > 0) return (rules, rules);
        // A file that only inherits. Mostly it has what its folder gives a new file, and the new file is made like
        // any file. Where the folder surely gives something else, the new file is made with the old file's entries
        // as its own, so that it has the folder's rules at no time.
        try
        {
            if (Path.GetDirectoryName(path) is { } folder && FolderGivesOtherRules(rules, new DirectoryInfo(folder).GetAccessControl(AccessControlSections.Access)))
                return (rules, AsRulesOfItsOwn(rules));
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException or InvalidOperationException or NotSupportedException) { }   // not known: KeepRules will see
        return (rules, null);
    }

    /// <summary>
    /// Whether a folder surely gives a new file other access rules than a file in it has that only inherits. Each
    /// entry of the file is held against the entries of the folder that pass to files, and each of those against
    /// the file's: by kind, account and rights, where an entry for "the creator" passes for any account. Where that
    /// leaves a doubt, such as the same entries in another order or an entry of a kind that is not known here, the
    /// answer is no, and <see cref="KeepRules"/> decides by the new file itself.
    /// </summary>
    [SupportedOSPlatform("windows")]
    internal static bool FolderGivesOtherRules(FileSecurity file, DirectorySecurity folder)
    {
        RawAcl? has = new RawSecurityDescriptor(file.GetSecurityDescriptorBinaryForm(), 0).DiscretionaryAcl;
        RawAcl? gives = new RawSecurityDescriptor(folder.GetSecurityDescriptorBinaryForm(), 0).DiscretionaryAcl;
        if (has is null || gives is null) return false;
        var entries = new List<CommonAce>();
        foreach (GenericAce entry in has)
        {
            if (entry is not CommonAce { IsCallback: false } known) return false;
            entries.Add(known);
        }
        var passedOn = new List<CommonAce>();
        foreach (GenericAce entry in gives)
        {
            if (entry is not CommonAce { IsCallback: false } known) return false;
            if ((known.AceFlags & AceFlags.ObjectInherit) != 0) passedOn.Add(known);
        }
        return entries.Exists(entry => !passedOn.Exists(given => Passes(given, entry))) || passedOn.Exists(given => !entries.Exists(entry => Passes(given, entry)));

        static bool Passes(CommonAce given, CommonAce entry) =>
            given.AceType == entry.AceType && ForAFile(given.AccessMask) == entry.AccessMask
            && (given.SecurityIdentifier == entry.SecurityIdentifier
                || given.SecurityIdentifier.IsWellKnown(WellKnownSidType.CreatorOwnerSid) || given.SecurityIdentifier.IsWellKnown(WellKnownSidType.CreatorGroupSid));
    }

    /// <summary>
    /// Rights as a file has them. An entry of a folder can name rights in general ("all", "read", "write",
    /// "execute"), and Windows writes them out when the entry passes to a file.
    /// </summary>
    private static int ForAFile(int rights)
    {
        const int all = 0x10000000, execute = 0x20000000, write = 0x40000000, read = unchecked((int)0x80000000);
        int written = rights & ~(all | execute | write | read);
        if ((rights & all) != 0) written |= 0x1F01FF;
        if ((rights & execute) != 0) written |= 0x1200A0;
        if ((rights & write) != 0) written |= 0x120116;
        if ((rights & read) != 0) written |= 0x120089;
        return written;
    }

    /// <summary>
    /// Makes sure that the temporary file, still empty, lets the same accounts in as the file it will replace.
    /// </summary>
    /// <remarks>
    /// <para>The two are compared entry by entry: the same entries in the same order, each inherited or not as
    /// the other's, and inheritance on or off alike. They are alike when the folder gives a new file what the old
    /// file has, which is the usual case, and when the new file was made with the rules of the old one. Then
    /// nothing is done, and a file that inherits goes on inheriting.</para>
    /// <para>Otherwise the old file has inherited entries that a new file in this folder does not get: it was
    /// moved in from a folder with other rules, the rules of the folder were changed and not passed on, or
    /// another account made it in a folder that gives rights to "the creator". Nothing but entries of the file's
    /// own can hold those. So the new file is to have every entry of the old one as an entry of its own, with
    /// inheritance switched off. Where that was known beforehand it was made so (<see cref="RulesOf"/>). Where it
    /// was not, or Windows did not make the file so, it is given them here and is then read again to see that it
    /// took them. In that case it had the rules of its folder since it was made: it is empty for that time, and
    /// open so that no other program can open it.</para>
    /// </remarks>
    /// <param name="file">The temporary file, with nothing written to it.</param>
    /// <param name="target">The access rules of the file it will replace.</param>
    /// <param name="targetPath">That file, for the message.</param>
    /// <exception cref="UnauthorizedAccessException">The new file could not be given the rules, or did not take them.</exception>
    [SupportedOSPlatform("windows")]
    internal static void KeepRules(FileStream file, FileSecurity target, string targetPath)
    {
        string why;
        try
        {
            FileSecurity has = file.GetAccessControl();
            if (SameRules(target, has)) return;
            FileSecurity own = AsRulesOfItsOwn(target);
            if (SameRules(own, has)) return;   // made with them
            // By its path. The handle that the file is written through has no right to change permissions, and to
            // ask for that right when the file is made would fail every save where the right is not given, as on
            // a network share that allows changes and not full control. Only this step needs it.
            new FileInfo(file.Name).SetAccessControl(own);
            if (SameRules(own, file.GetAccessControl())) return;
            why = "the new file did not take them as they were given.";
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException or InvalidOperationException or NotSupportedException or ArgumentException)
        {
            throw new UnauthorizedAccessException(RulesNotKept(targetPath, $"the new file could not be given them: {e.Message}"), e);
        }
        throw new UnauthorizedAccessException(RulesNotKept(targetPath, why));
    }

    private static string RulesNotKept(string path, string why) =>
        $"The permissions (access rules) of '{path}' could not be kept, and nothing was saved: {why} A save to a path writes a new file, and the same accounts are to have access to it as to the old one. Here that takes the right to change the permissions of a new file in that folder. {InPlaceAdvice}";

    /// <summary>
    /// Whether two sets of access rules are alike: the same entries in the same order, each inherited or not as
    /// the other's, and inheritance on or off alike.
    /// </summary>
    [SupportedOSPlatform("windows")]
    internal static bool SameRules(FileSecurity one, FileSecurity other) => Entries(one).AsSpan().SequenceEqual(Entries(other));

    /// <summary>
    /// What a comparison of access rules looks at, as bytes: whether there is a list of entries at all (none lets
    /// everyone in, an empty one nobody), whether inheritance is off, and every entry as Windows stores it, in
    /// order: its kind, its flags with "inherited" among them, the rights and the account.
    /// </summary>
    [SupportedOSPlatform("windows")]
    private static byte[] Entries(FileSecurity rules)
    {
        var descriptor = new RawSecurityDescriptor(rules.GetSecurityDescriptorBinaryForm(), 0);
        RawAcl? list = descriptor.DiscretionaryAcl;
        int length = 2;
        if (list is not null) foreach (GenericAce entry in list) length += entry.BinaryLength;
        var bytes = new byte[length];
        bytes[0] = list is null ? (byte)0 : (byte)1;
        bytes[1] = (descriptor.ControlFlags & ControlFlags.DiscretionaryAclProtected) != 0 ? (byte)1 : (byte)0;
        if (list is null) return bytes;
        int at = 2;
        foreach (GenericAce entry in list)
        {
            entry.GetBinaryForm(bytes, at);
            at += entry.BinaryLength;
        }
        return bytes;
    }

    /// <summary>
    /// The same entries as rules of a file's own: no entry is marked as inherited, and inheritance is off, so that
    /// Windows neither adds to them nor replaces them with what the folder gives.
    /// </summary>
    [SupportedOSPlatform("windows")]
    internal static FileSecurity AsRulesOfItsOwn(FileSecurity rules)
    {
        RawAcl? list = new RawSecurityDescriptor(rules.GetSecurityDescriptorBinaryForm(), 0).DiscretionaryAcl;
        RawAcl? own = null;
        if (list is not null)
        {
            own = new RawAcl(list.Revision, list.Count);
            foreach (GenericAce entry in list)
            {
                GenericAce copy = entry.Copy();
                copy.AceFlags &= ~AceFlags.Inherited;
                own.InsertAce(own.Count, copy);
            }
        }
        var descriptor = new RawSecurityDescriptor(ControlFlags.DiscretionaryAclPresent | ControlFlags.DiscretionaryAclProtected, owner: null, group: null, systemAcl: null, own);
        var bytes = new byte[descriptor.BinaryLength];
        descriptor.GetBinaryForm(bytes, 0);
        var security = new FileSecurity();
        security.SetSecurityDescriptorBinaryForm(bytes, AccessControlSections.Access);
        return security;
    }

    /// <summary>
    /// Makes the temporary file in the folder of the target, open for writing and shared with nobody.
    /// </summary>
    /// <param name="folder">The folder of the target.</param>
    /// <param name="target">What the look at the target found.</param>
    /// <param name="asynchronous">Whether it is opened for asynchronous writing.</param>
    /// <param name="temporary">The path of the file that was made.</param>
    /// <exception cref="UnauthorizedAccessException">No file may be created in the folder.</exception>
    /// <exception cref="IOException">Windows: no file can be made with the target's own access rules.</exception>
    private static FileStream CreateTemporary(string folder, in Target target, bool asynchronous, out string temporary)
    {
        string name = TemporaryFilePrefix + RandomNumberGenerator.GetHexString(16, lowercase: true) + TemporaryFileSuffix;
        temporary = Path.Combine(folder, name);
        try
        {
            try { return Create(temporary, target, asynchronous); }
            catch (IOException e) when (OperatingSystem.IsWindows() && e.HResult == AlreadyExists && WithoutLinks(folder) is { } real)
            {
                // Windows can refuse to make a new file on a path that passes through a junction, and says "the file
                // exists" for a name that no file has. The same folder by its own path takes the file.
                temporary = Path.Combine(real, name);
                return Create(temporary, target, asynchronous);
            }
        }
        catch (DirectoryNotFoundException e)
        {
            // The system names the file it was asked to make, which is the temporary one.
            throw new DirectoryNotFoundException($"Could not find a part of the path '{target.Path}'.", e);
        }
        catch (UnauthorizedAccessException e)
        {
            throw new UnauthorizedAccessException($"No file can be created in the folder '{folder}'. A save to a path writes a new file beside the target and then renames it over the target, so it needs to create a file in that folder. {InPlaceAdvice}", e);
        }
    }

    private static FileStream Create(string temporary, in Target target, bool asynchronous)
    {
        if (OperatingSystem.IsWindows() && target.MadeWith is not null)
        {
            try { return CreateWithRules(temporary, target, asynchronous); }
            catch (UnauthorizedAccessException)
            {
                // Windows refuses rules that are given to a file as it is made wherever it would refuse them given
                // to that file afterwards, and it refuses in the same words where no file may be made at all. Which
                // of the two it is shows now: the file is made as the folder makes a file, and KeepRules then gives
                // it the rules or says that they cannot be kept. It lets no content into a file with other rules.
            }
        }
        return new FileStream(temporary, NewFile(asynchronous, ownerOnly: target.Mode is not null));
    }

    /// <summary>How the temporary file is made.</summary>
    /// <param name="asynchronous">Whether it is opened for asynchronous writing.</param>
    /// <param name="ownerOnly">Linux and macOS: whether it is open to its owner only from its first moment.</param>
    internal static FileStreamOptions NewFile(bool asynchronous, bool ownerOnly)
    {
        var options = new FileStreamOptions
        {
            // Never an existing file: a name that is taken, by a file or by a link to one, fails.
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            Share = FileShare.None,
            // No buffer of its own: each chunk goes to the file as it is written, and disposing has nothing to write.
            BufferSize = 0,
            Options = asynchronous ? FileOptions.Asynchronous : FileOptions.None,
        };
        // Linux and macOS: open to its owner only until UnixFilePlacement gives it its group and mode, after the content.
        if (ownerOnly && !OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFilePlacement.OwnerOnly;
        return options;
    }

    /// <summary>
    /// The folder by a path on which no folder is a link (a junction or a symbolic link), or null when its path has
    /// no link on it or a link cannot be followed.
    /// </summary>
    private static string? WithoutLinks(string folder)
    {
        string real = folder;
        try
        {
            for (int followed = 0; followed < 40; followed++)   // a link can lead to a path with a link on it
            {
                string? link = real;
                FileSystemInfo? to = null;
                for (; link is not null; link = Path.GetDirectoryName(link))
                {
                    var info = new DirectoryInfo(link);
                    if (info.LinkTarget is not null && (to = info.ResolveLinkTarget(returnFinalTarget: true)) is not null) break;
                }
                if (link is null || to is null) break;
                real = Path.GetFullPath(Path.Combine(to.FullName, Path.GetRelativePath(link, real)));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
        return string.Equals(real, folder, StringComparison.OrdinalIgnoreCase) ? null : real;
    }

    /// <summary>
    /// Makes the temporary file with access rules from its first moment. The rules are passed to the call that
    /// creates the file, so there is no time at which the file has the rules of the folder;
    /// <see cref="KeepRules"/> then finds them alike.
    /// </summary>
    [SupportedOSPlatform("windows")]
    private static FileStream CreateWithRules(string temporary, in Target target, bool asynchronous)
    {
        try
        {
            // A buffer of one byte is no buffer. The right to read the rules is for the comparison afterwards.
            return new FileInfo(temporary).Create(FileMode.CreateNew, FileSystemRights.Write | FileSystemRights.ReadPermissions, FileShare.None, bufferSize: 1, asynchronous ? FileOptions.Asynchronous : FileOptions.None, (FileSecurity)target.MadeWith!);
        }
        catch (IOException e) when (e is not DirectoryNotFoundException and not PathTooLongException && e.HResult != AlreadyExists)
        {
            throw new IOException($"A new file could not be made with the access rules of '{target.Path}', and nothing was saved: {e.Message} {InPlaceAdvice}", e);
        }
    }

    /// <summary>
    /// Gives the temporary file, still empty, what the file it will replace has. On Linux and macOS that is the mode
    /// 0600 for now: its group may not be the old file's, so <see cref="UnixFilePlacement.MatchGroupThenMode"/>
    /// gives it its group and mode after the content is written.
    /// </summary>
    /// <exception cref="UnauthorizedAccessException">The access rules of the target could not be kept on Windows; or
    /// the temporary file is open to more accounts than the target, and that cannot be changed.</exception>
    private static void GiveWhatTheTargetHas(FileStream file, in Target target, Action<SafeFileHandle, UnixFileMode>? setMode)
    {
        if (!target.Exists) return;
        if (OperatingSystem.IsWindows()) GiveOnWindows(file, target);
        // The mask of the process can take bits off the mode a file is made with: set it exactly.
        else if (target.Mode is { } mode) UnixFilePlacement.CloseToOthers(file.SafeFileHandle, target.Path, mode, setMode);
    }

    /// <summary>
    /// The part of <see cref="GiveWhatTheTargetHas"/> for Windows. A method of its own, so that no other system
    /// has to load the classes for access rules to run a save.
    /// </summary>
    [SupportedOSPlatform("windows")]
    private static void GiveOnWindows(FileStream file, in Target target)
    {
        // Who may open the file comes first: if that cannot be kept, nothing else is done.
        if (target.Rules is not null) KeepRules(file, (FileSecurity)target.Rules, target.Path);
        // Setting attributes sets all of them, and a file that was just written has the Archive attribute.
        if (target.Kept != 0) File.SetAttributes(file.SafeFileHandle, target.Kept | FileAttributes.Archive);
        File.SetCreationTimeUtc(file.SafeFileHandle, target.CreatedUtc);
    }

    /// <summary>
    /// Renames the finished temporary file over the target: one call that replaces the target, the same on every
    /// system. On Windows that call fails while any program has the target open, and while one has the temporary
    /// file open without sharing its deletion; then it is tried again after each of <see cref="PlacementWaits"/>.
    /// </summary>
    /// <param name="temporary">The finished file.</param>
    /// <param name="target">The name it is to have.</param>
    /// <param name="cancellationToken">Checked before each try; cancelling it also ends a wait.</param>
    /// <param name="afterFailedTry">For the tests: called after each try that failed because a file is in use,
    /// with the number of the try, from 1.</param>
    /// <exception cref="IOException">A file is still in use after the last try.</exception>
    internal static Task PlaceAsync(string temporary, string target, CancellationToken cancellationToken, Action<int, Exception>? afterFailedTry = null) =>
        Place(asynchronous: true, temporary, target, cancellationToken, afterFailedTry, UnixFilePlacement.KindOf, move: null);

    /// <summary><see cref="PlaceAsync"/>, or the same on the calling thread.</summary>
    /// <param name="asynchronous">Whether to wait between two tries without holding the thread.</param>
    /// <param name="temporary">The finished file.</param>
    /// <param name="target">The name it is to have.</param>
    /// <param name="cancellationToken">Checked before each try; cancelling it also ends a wait.</param>
    /// <param name="afterFailedTry">For the tests: called after each try that failed because a file is in use.</param>
    /// <param name="kindOf">Says what is at the target now.</param>
    /// <param name="move">For the tests: stands in for the rename.</param>
    private static async Task Place(bool asynchronous, string temporary, string target, CancellationToken cancellationToken, Action<int, Exception>? afterFailedTry, Func<string, TargetKind> kindOf, Action<string, string>? move)
    {
        for (int tried = 1; ; tried++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                // Looked at when the save started, and again now: a rename replaces a pipe or a device as it does a file.
                if (!OperatingSystem.IsWindows() && kindOf(target) == TargetKind.Other)
                    throw new IOException($"The file '{target}' was not replaced: a pipe or a device has taken its place during the save. {InPlaceAdvice}");
                if (move is null) File.Move(temporary, target, overwrite: true);
                else move(temporary, target);
                return;
            }
            catch (Exception e) when (IsInUse(e, target))
            {
                afterFailedTry?.Invoke(tried, e);
                if (tried > PlacementWaits.Length)
                {
                    bool there = File.Exists(target);
                    string what = e is not UnauthorizedAccessException
                        ? $"The file '{target}' could not be replaced, because the temporary file '{temporary}' is in use: another program has it open."
                        : there
                            ? $"The file '{target}' is in use and could not be replaced. Another program has it open, and Windows does not rename a file over one that is open, whatever sharing that program allows; if no program has it open, this account may not replace it."
                            : $"No file could be put at '{target}': Windows denied the rename of the temporary file '{temporary}' to that name. This account may not rename files in that folder, or a file of that name is in use while it is being deleted.";
                    // With the number that means "in use by another process", for a caller that looks for it.
                    throw new IOException($"{what} Tried {tried} times in about one second. {(there ? "The file is as it was." : "No file was made.")} {InPlaceAdvice}", e) { HResult = SharingViolation };
                }
                if (asynchronous) await Task.Delay(PlacementWaits[tried - 1], cancellationToken).ConfigureAwait(false);
                else Thread.Sleep(PlacementWaits[tried - 1]);
            }
            catch (IOException e) when (!OperatingSystem.IsWindows() && e.HResult == Busy)
            {
                throw new IOException($"The file '{target}' could not be replaced, because the system says it is busy. A single file that is mounted into a container is one that cannot be replaced; mount its folder instead. The file is as it was. {InPlaceAdvice}", e) { HResult = e.HResult };
            }
            catch (UnauthorizedAccessException e) when (!e.Message.Contains(target, StringComparison.Ordinal))
            {
                // Windows says "access denied" without saying to what.
                throw new UnauthorizedAccessException($"Access to the path '{target}' is denied: the file could not be replaced. It is read-only or a folder, or this account may not rename a file over it. The file is as it was.", e);
            }
            catch (IOException e) when (e is not FileNotFoundException and not DirectoryNotFoundException and not PathTooLongException && !e.Message.Contains(target, StringComparison.Ordinal))
            {
                // The same for what else stops a rename: a target that is no name for a file, such as a named stream of one.
                throw new IOException($"No file could be renamed to '{target}': {e.Message}", e) { HResult = e.HResult };
            }
        }
    }

    private const int SharingViolation = unchecked((int)0x80070020), LockViolation = unchecked((int)0x80070021), AlreadyExists = unchecked((int)0x80070050);
    private const int Busy = 16;   // EBUSY, the same number on Linux and macOS

    /// <summary>
    /// Whether a rename that failed may work a moment later. Only on Windows: there an open file stops a rename. On
    /// Linux and macOS it does not, and what stops a rename there does not pass by itself.
    /// </summary>
    private static bool IsInUse(Exception e, string target)
    {
        if (!OperatingSystem.IsWindows()) return false;
        if (e is UnauthorizedAccessException)
        {
            // "Access denied" is what Windows says while a program has the target open. It says the same for a
            // read-only file and for a folder, and those do not pass.
            try { return (File.GetAttributes(target) & (FileAttributes.ReadOnly | FileAttributes.Directory)) == 0; }
            catch (Exception x) when (x is IOException or UnauthorizedAccessException) { return true; }
        }
        return e is IOException && e.HResult is SharingViolation or LockViolation;
    }

    /// <summary>Deletes the temporary file. Returns why it could not be deleted, or null when it is gone.</summary>
    private static Exception? Remove(string temporary)
    {
        try
        {
            File.Delete(temporary);
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return File.Exists(temporary) ? e : null; }
    }

    /// <summary>The file a path leads to when it is a symbolic link; otherwise the path itself.</summary>
    private static string FollowLinks(string fullPath)
    {
        var info = new FileInfo(fullPath);
        if (info.LinkTarget is null) return fullPath;
        if (!OperatingSystem.IsWindows()) return AsTheSystemFollows(fullPath);
        return info.ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? fullPath;
    }

    /// <summary>
    /// Linux and macOS: the path that a path with links leads to, followed as the system follows it, part by part
    /// from the root. The text of a relative link counts from the folder the link really is in. That is not the
    /// folder in the path it was reached by when a folder on that path is a link, so ".." may only be taken from a
    /// path on which every link has been followed.
    /// </summary>
    /// <exception cref="IOException">The links lead in a circle, or are too many.</exception>
    /// <exception cref="DirectoryNotFoundException">A link leads through a folder that is not there.</exception>
    private static string AsTheSystemFollows(string fullPath)
    {
        string real = "/";
        var left = new Stack<string>();
        Add(fullPath);
        for (int followed = 0; left.TryPop(out string? part);)
        {
            if (part is "." or "..")
            {
                // "missing/../report.pdf" leads nowhere for the system, and may not lead to a file here. Neither does
                // "report.pdf/." or "report.pdf/": what comes before has to be a folder.
                if (!Directory.Exists(real)) throw new DirectoryNotFoundException($"Could not find a part of the path '{fullPath}': it is a link that leads through '{real}', which is not a folder.");
                if (part == "..") real = Path.GetDirectoryName(real) ?? "/";
                continue;
            }
            string next = Path.Combine(real, part);
            // Asks for this one name: no folder on the way is listed. Null for what is no link, and for what is not there.
            if (new FileInfo(next).LinkTarget is not { } text) { real = next; continue; }
            if (++followed > 40) throw new IOException($"The path '{fullPath}' could not be followed: there are more than 40 symbolic links on it, or they lead in a circle.");
            if (text.StartsWith('/')) real = "/";
            Add(text);
        }
        return real;

        void Add(string path)
        {
            string[] parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (path.EndsWith('/')) left.Push(".");   // "report.pdf/" asks for a folder, as "report.pdf/." does
            for (int i = parts.Length - 1; i >= 0; i--) left.Push(parts[i]);
        }
    }
}
