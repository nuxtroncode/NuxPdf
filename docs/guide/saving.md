---
title: Saving
description: Save a PDF to a file, a stream or bytes, send it from a web application, and what happens to a file that is there already.
order: 130
---

# Saving

`doc.Save("invoice.pdf")` is all that most programs need. This page has the rest.

## Save to a file, a stream or bytes

```csharp sample=SaveToAStreamOrBytes
using NuxPdf;
using NuxPdf.Layout;

var doc = new Document { Title = "Receipt" };
doc.AddSection().AddParagraph("Thank you for your order.");

// To a stream, such as a file or a memory stream.
using (var stream = File.Create("receipt.pdf"))
{
    doc.Save(stream);
}

// Or as bytes, to keep in a database or to return from a web request.
byte[] bytes = doc.ToArray();
File.WriteAllBytes("receipt-copy.pdf", bytes);
```

### The same bytes every time

Every save writes the time of saving into the file, with the offset of the computer's time zone, and a new random file identifier, so two saves of
the same document differ. Set `Reproducible` on the `PdfDocument` for the same bytes every time, to
compare a new file with an old one, cache it, or check it into a repository:

```csharp sample=SameBytesEveryTime
using NuxPdf;
using NuxPdf.Layout;

var doc = new Document { Title = "Price list" };
doc.AddSection().AddParagraph("Prices from 1 March.");

PdfDocument pdf = doc.Render();
pdf.Reproducible = true;
pdf.Save("price-list.pdf");

// Made and saved again, in this run or another with the same .NET build, it is the same to the byte.
PdfDocument again = doc.Render();
again.Reproducible = true;
bool same = File.ReadAllBytes("price-list.pdf").AsSpan().SequenceEqual(again.ToArray());
Console.WriteLine(same ? "The same bytes." : "Other bytes.");
```

It prints:

```text output=SameBytesEveryTime
The same bytes.
```

With it on, a date that was not set is not written: a new document has no creation date and no
modification date, in its document information or in its XMP. Dates you set with `pdf.Info`, and the
dates of a file that was opened, are written as they are. The file identifier is made from the
content.

The same document gives the same bytes with the same NuxPdf version and the same .NET build. Another
.NET build may compress differently, and the content is then the same. Another build is another
version of .NET, or the same version from another maker: the .NET that a Linux distribution packages
is not Microsoft's build. A build that uses the zlib of the system may also change when that zlib is
updated. So to compare files byte for byte, make both with the same build. Another version of NuxPdf
may also write the same document differently.

A document that would be saved with a password is refused with `InvalidOperationException`, because
encryption needs values that nobody can predict. Call `pdf.Security.RemoveEncryption()`, or leave
`Reproducible` off to save it protected.

Whether it is on or not, a file that was opened keeps its first file identifier when it is saved, and
gets a new second one. A file that keeps RC4 or AES-128 protection is the exception: its key is made
anew on every save from a new first identifier.

## Save asynchronously, as in a web application

```csharp sample=SaveAsynchronously
using NuxPdf;
using NuxPdf.Layout;

var doc = new Document { Title = "Invoice" };
doc.AddSection().AddParagraph("Thank you for your order.");

// To a file.
await doc.SaveAsync("invoice.pdf");

// To a stream that must be written asynchronously, such as the response body in ASP.NET Core.
await using (var stream = File.Create("invoice-copy.pdf", 4096, FileOptions.Asynchronous))
{
    await doc.SaveAsync(stream);
}
```

ASP.NET Core does not allow synchronous writes to a response by default, so `Save(Response.Body)`
throws `InvalidOperationException` there. Write to the response with `SaveAsync` instead:
`await doc.SaveAsync(Response.Body, HttpContext.RequestAborted)`, after setting
`Response.ContentType = "application/pdf"`. Returning the bytes works too:
`File(doc.ToArray(), "application/pdf", "receipt.pdf")` in a controller, or
`Results.File(...)` in a minimal API.

`SaveAsync` is on `Document` and on `PdfDocument`, for a stream and for a file name. The document is
still made on the calling thread before anything is written; only the writing is asynchronous. The file
is held in memory once, in chunks of 80 KB, and the cancellation token is checked between them. The
stream is not closed.

### What a save to a file name does

`Save("invoice.pdf")` and `SaveAsync("invoice.pdf")` follow one rule, and so do `SaveRtf` and
`SaveRtfAsync` of the [experimental RTF output](text-and-paragraphs.md#rtf-output-is-experimental).
They write a temporary file in the same folder first. Its name is `nuxpdf-`, 16 hexadecimal digits
and `.tmp`, such as `nuxpdf-3f9a0c1b2d4e5f60.tmp`; it does not depend on the name of the target.
When all of it is written, it is renamed over the target with one call, the same on Windows, Linux
and macOS. A program that opens `invoice.pdf` finds the old file or the new one, whole. A save that
is cancelled or fails removes the temporary file and leaves an existing file exactly as it was; if
the temporary file cannot be removed, the error names it. Each save stands alone: of two saves of
one file that both succeed, the one that was renamed last is the file.

Two things can stop a save over a file that is there already:

- **The folder must allow new files**, because the temporary file is made in it. The right to write the
  file itself is not enough.
- **On Windows a file that another program has open is not replaced.** Close it in the viewer first.

The new file takes over this from the old one. On Windows the temporary file has it before any content
is written to it; on Linux and macOS the temporary file can be read and written by its owner only until
its content is written, and then gets its group and permission bits:

- On Linux the file keeps its group when the account saving it is a member of that group, and then
  keeps its permission bits. On macOS, and on Linux when the group cannot be kept, the access of the
  group and of everyone else is reduced to what both had, and never widened. Some network shares and USB
  disks do not let permission bits be changed. There the new file has those it is made with, and the
  save fails if they open it to more accounts than the old file.
- On Windows, the Hidden and System attributes, the creation time, and the spelling of the name: a save
  to `invoice.pdf` where `Invoice.PDF` is leaves a file named `Invoice.PDF`.
- On Windows, the permissions (access rules). After a save the same accounts can read and change the
  file as before. A file whose permissions are not the ones its folder gives a new file, because it was
  moved there or another account made it, keeps them as permissions of its own, and from then on it
  does not follow the permissions of its folder.
- A target that is a symbolic link is followed: the file it points to is replaced, and the link stays.

On Windows the permissions of the temporary file are settled and read back before any content is
written to it. When the old file's permissions cannot be read, the save fails with an `IOException`.
When the new file cannot be given them, which takes the right to change the permissions of a new file
in that folder, the save fails with an `UnauthorizedAccessException`. Either way nothing is written and
the file is as it was.

This is not kept:

- The file after a save is a new file under the old name. Other hard links to the old file keep the
  old content.
- Alternate data streams of the old file are gone. Attributes other than Hidden and System are as the
  folder gives them to a new file.
- The owner becomes the account that saves: the owner of the old file is not carried over.
  Neither are its audit rules and its integrity label on Windows, or its access control
  list (a POSIX ACL) and its extended attributes on Linux and macOS.
- What another program changes on the file while it is being saved. Its attributes and permissions
  are read once, when the save starts, and the new file gets those: a permission that is taken away
  during the save is back afterwards, and an attribute set then is gone. For a 64 MB file that time
  was between 50 ms and 2 s.
- If the process is killed during a save, the temporary file stays in the folder: in a test that
  killed saving processes at random, about one kill in three left one. NuxPdf never removes a
  temporary file it did not make in the same call. It cannot tell an old one from one that a save in
  another process is writing: a rule that deleted those that nobody else had open made 135 of 1,600
  running saves fail. A file named `nuxpdf-`, 16 hexadecimal digits, `.tmp` that no running program
  is writing can be deleted.

A save over a file that is there waits until the new content is on the disk before it replaces the old
file, so a write error found that late does not cost you the old file. That takes some
milliseconds, and can take longer for a large file or on a network share. `SaveAsync` does not hold up
its caller with it. A new file is not waited for, so a power cut straight after the save can lose it.

A file that is in use is a matter of Windows. There a file cannot be renamed over while any program has
it open, whatever sharing that program allows, and another program can hold the temporary file for a
moment. The rename is tried again, up to eleven times in about one second, and a cancellation ends the
wait between two tries at once. Then the save throws an `IOException` that names the file, and the file
is as it was, never a part of a file, with no temporary file left. On Linux and macOS an open file does
not stop a save: a program that has the old file open goes on reading the old content.

Two things follow for programs that read the file on Windows. A program that keeps the file open, a
viewer for one, makes every save fail with that "in use" error after about a second, until it closes
the file. Measured with 500 saves on Windows 11: none succeeded while a reader kept the file open,
whatever it shared, and 152 to 170 while a reader opened it, read it, waited 20 ms and closed it, again
and again. A program that opens the file at the moment a save replaces it, without sharing its deletion
(`FileShare.Delete`), can get a sharing violation, an `IOException`: 59 of 3,717 opens in a tight loop
did. It finds the new file when it tries again. A reader that shared deletion got none in 3,244 opens,
so a program of your own that reads the file while another saves it should open it with
`FileShare.ReadWrite | FileShare.Delete` and close it as soon as it has read it.

Where the folder allows no new files, the save throws `UnauthorizedAccessException` and says so. A
save also needs the right to replace the old file, which is the right to delete it; without it
Windows answers as it does for a file that is in use, and the save throws that `IOException` after
its tries. A read-only file and a folder are refused.

A single file that is mounted into a container, as `docker run -v ./out.pdf:/app/out.pdf` does it, cannot
be replaced either: the save throws an `IOException` that names the file, and the file is as it was. Mount
its folder instead, or write into it with `Save(stream)`.

The disk needs room for the old and the new file at once. The path of the temporary file must not be longer
than the system allows, so a file whose path comes within about 27 characters of that limit cannot be
saved to.

A pipe or a device is not replaced. `/dev/stdout` when it leads to a pipe or a terminal, a named pipe,
`/dev/null`, and on Windows `NUL` and a named stream of a file (`name:stream`) are written straight into, without a temporary
file. Such a save that fails part-way cannot be undone: a part of the document has been written. Opening a
named pipe waits until a program reads from it. Cancelling `SaveAsync` ends that wait, but not a write that
already waits for the reader to take what was written.

To write into an existing file in place, open it as a stream yourself, as the end of
[this sample](#save-asynchronously-as-in-a-web-application) does, and call `Save(stream)` or `SaveAsync(stream)`. That keeps the file's other hard links and its
access rules, needs no right to create a file in the folder, and on Windows can write a file that another
program has open and shares for writing. But a failure part-way leaves a part of a file.

Open the stream with `File.Create`, which empties the file first. `File.OpenWrite` does not: when the old
file was longer, its end stays behind the new content. The result is a damaged file, in which a reader can
find the old pages.

Make a new `Document` or `PdfDocument` for each request. Fonts and images can be loaded once and shared
by all requests.
