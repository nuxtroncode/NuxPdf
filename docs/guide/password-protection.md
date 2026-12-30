---
title: Password protection
description: Protect a PDF with a password and permissions, open a protected PDF, and handle a wrong password.
order: 110
---

# Password protection

## Protect a PDF with a password

```csharp sample=ProtectWithAPassword
using NuxPdf;
using NuxPdf.Layout;

var doc = new Document { Title = "Confidential" };
doc.PageSetup.Size = new PageSize(612, 396);    // half a Letter sheet
var section = doc.AddSection();
section.AddHeading("The old mill");
section.AddParagraph("For your eyes only.");
section.AddParagraph("The board has agreed to buy it. We offer 240,000, and go up to 265,000.");

var pdf = doc.Render();
// The user password opens the file. "" lets anyone open it.
// The owner password is needed to change the file or to lift the limits.
// Print alone may give a print of low quality.
pdf.Security.Encrypt(
    userPassword: "open-me",
    ownerPassword: "change-me",
    PdfPermissions.Print | PdfPermissions.PrintHighQuality | PdfPermissions.ExtractForAccessibility);
pdf.Save("protected.pdf");
```

- The file is encrypted with AES-256.
- The user password opens the file. With an empty user password anyone can open it, and the
  permissions still apply.
- The owner password gives full access. It is required. Choose one that differs from the user
  password.
- Some characters can be typed in more than one way: an é is one character on one keyboard, and an e and an accent on
  another. The PDF standard has one spelling for them (SASLprep, RFC 4013), and `Encrypt` protects the file with that one: é
  as one character, `IV` for the sign `Ⅳ`, an ordinary space for one that does not break. NuxPdf and other programs that
  follow the standard then open the file with either way of typing. Some programs take a password only as it is typed:
  there, type it in the spelling of the standard. English letters, digits and signs are never changed.
- A password that the standard has no spelling for is used as it was typed, and opens the file as it was typed: one with a
  tab or another control character, one with a character for private use, one that mixes Hebrew or Arabic with
  letters that run from left to right. Some programs cannot open such a file at all, so choose another password if you can.
- A file that a program protected with a password as it was typed, as NuxPdf did up to Preview 8, still opens with it: `Open` tries
  the spelling of the standard and then what you passed. All of this is about AES-256.
- A password can be 127 bytes long in UTF-8, in the spelling of the standard: 127 English letters, fewer where it has other
  characters. `Encrypt` throws `ArgumentException` for a longer one. A file that another program protected with a longer password and its
  first 127 bytes opens with the whole password and with those bytes alone.
- Permissions, joined with `|`, are a request to the viewer: a program that follows the PDF standard honours
  them, as NuxPdf does, but they do not stop one that does not. `All` is all of these, and `None` leaves reading on screen:

| Permission | Lets a person |
| --- | --- |
| `Print` | Print, perhaps only at a low quality |
| `PrintHighQuality` | Print at full quality, together with `Print` |
| `CopyContent` | Copy text and pictures |
| `ExtractForAccessibility` | Have the text read aloud |
| `FillForms` | Fill in the form fields that are there, and sign |
| `Annotate` | Add and change comments, and fill in form fields |
| `Assemble` | Insert, turn and remove pages, and change bookmarks |
| `Modify` | Change the document in other ways, such as the text of a page |

- `ExtractForAccessibility` without `CopyContent` lets a screen reader have the text and does not permit
  a person to copy it. It is no lock: the program `pdftotext`, for one, gives the text of such a file, and of
  a file that permits neither.

## Open a protected PDF

```csharp sample=OpenAProtectedFile
using NuxPdf;
using NuxPdf.Layout;

// Open with the owner password to be able to save the file or copy its pages.
var pdf = PdfDocument.Open("protected.pdf", password: "change-me");
Console.WriteLine($"{pdf.Pages.Count} page(s), {pdf.Security.Algorithm}, {pdf.Security.KeyLength} bit.");

// Saved as it is, the copy keeps the passwords, the permissions
// and the encryption of the file.
pdf.Save("still-protected.pdf");

// Encrypt replaces the protection; RemoveEncryption takes it off.
pdf.Security.Encrypt(
    userPassword: "",
    ownerPassword: "a-new-owner-password",
    PdfPermissions.Print);
pdf.Save("protected-again.pdf");
```

- A file opened with only its user password opens, and its form fields can be read. The text of its pages can be read
  where the file permits copying. Copying its pages throws, and so does
  saving it, with one exception: a file that permits filling in its form is saved with fields filled
  in and nothing else changed, under the protection it has. See
  [A form that its publisher has locked](forms.md#a-form-that-its-publisher-has-locked). Open the file
  with the owner password to change it.
- A file that anyone can open, with an empty user password, goes by its permissions when it is opened
  without a password. See [A file that opens without a password](#a-file-that-opens-without-a-password).
- A file opened with its owner password is saved with its protection: the same user and owner
  passwords, the same permissions, the same kind of encryption, and its metadata left readable where
  the file had it so; [What can be opened](#what-can-be-opened) says where it is not. What you
  change or add, a filled field, a stamp, a page imported from a file that was not protected, is
  protected with it.
- `pdf.Security.Encrypt(...)` replaces the protection with AES-256 and passwords of your choice.
  `pdf.Security.RemoveEncryption()` saves the file without protection. No call changes only the
  permissions or only one password.
- `pdf.Security.WasEncrypted` says whether the file was protected, `HasOwnerAccess` whether the
  password you gave was the owner's, and `WillEncrypt` whether it will be protected when it is saved.
- `pdf.Security.Algorithm` (`Rc4`, `Aes128` or `Aes256`) and `KeyLength` (in bits) say how the file
  is encrypted. An older kind is kept as it is when the file is saved, never changed without a word.
  RC4 no longer keeps a file secret: call `Encrypt` to move such a file to AES-256.
- For other programs the permissions are a request. NuxPdf keeps to those about changing and copying in
  a file that it was not given the owner password for: [reading its text](read-text.md#when-it-cannot-be-read) takes `CopyContent`
  (`ExtractForAccessibility` alone is not enough), and setting
  the values of its fields `FillForms` or `Annotate`, whichever way it was opened. Copying its pages and
  other changes take the owner password, or, in a file that opens without a password, the permissions in
  the next section. Printing is left to the program that prints.

## A file that opens without a password

Many protected files open for anyone: their user password is empty, and only the owner password is
kept. Opened without a password, such a file goes by its own permissions, `pdf.Security.Permissions`.
What they allow works as in any file, and the copy you save keeps the protection: the same passwords,
the same permissions, the same kind of encryption. The owner password still opens it.

| What you do | The permission it takes |
| --- | --- |
| Copy pages out: `ImportPages`, `PdfDocument.Merge`, splitting, drawing a page on another with `DrawPage` | `CopyContent` |
| Read text with `ReadText` | `CopyContent` |
| Set the values of fields with `SetValue` and `SetChecked` | `FillForms` or `Annotate` |
| Add, answer or remove comments | `Annotate` |
| Add, import, remove, move or turn pages; change bookmarks | `Assemble` |
| Draw on a page, such as a stamp; change `Info`, attachments, page labels, tags and everything else | `Modify` |
| Add or remove fields, or change more of them than their values, `Flatten()` too; add or change links | `Modify` and `Annotate` |
| Change a signed file or one that had to be repaired | `Modify`, besides what the change itself takes |
| Take the protection off, replace it, or allow more | None: this always takes the owner password |

- `Save` finds out what was changed by comparing the document with the file, whatever way the change was made. Where a
  permission is missing it throws `PdfPasswordException`, which names the permission, and nothing is written. A file
  that permits none of `Modify`, `Assemble`, `Annotate` and `FillForms` is not saved at all.
- The comparison reads the file a second time, so such a save takes longer and needs more memory. A file that permits
  `Modify`, `Assemble` and `Annotate` is saved without it.
- Pages copied out into a document of their own do not take the permissions along: with `CopyContent` alone, the new document has no protection
  and can be changed. Permissions are a request to programs. What nobody may see or change needs a password for opening, or a signature.
- One permission does not stand for another: `Modify` alone allows neither comments nor other pages. The PDF standard can be read
  in more than one way there, and NuxPdf takes the stricter.
- Pages that bring more than themselves, such as form fields, tags or layers, change the rest of the document too, and take `Modify` as well.
- Where the file permits `CopyContent`, its pages can go into a document without protection, and are not protected there.
  You decide that with `Security.RemoveEncryption()` on the document that received them, or protect it with
  `Security.Encrypt(...)`: see [Pages of a protected file in another document](#pages-of-a-protected-file-in-another-document).
- An AES-256 file that has lost the encrypted copy of its permissions (`/Perms`) is not believed: anyone can edit the
  others. Its pages are not copied and it is not saved without the owner password.

## What Permissions reports

`pdf.Security.Permissions` says what a viewer lets a person do who opens the file with the user
password. It is the same whichever password you gave, and `All` for a file that was not protected.

| Kind of file | What `Permissions` reports |
| --- | --- |
| RC4 with a 40-bit key of the oldest kind (security handler revision 2) | The four permissions such a file has: `Print`, `Modify`, `CopyContent`, `Annotate`. What the other four name goes with them in such a file, so each is reported with its partner: `PrintHighQuality` with `Print`, `Assemble` with `Modify`, `ExtractForAccessibility` with `CopyContent`, `FillForms` with `Annotate`. |
| RC4 of the later kind (40 to 128 bit) and AES-128 | The eight permissions as the file stores them. |
| AES-256 | The eight permissions as the file stores them. The file holds them twice: in the clear, where anyone can edit them, and encrypted with the key of the file. Where the two differ, `Permissions` reports the encrypted ones and `pdf.Warnings` says so. |

## Pages of a protected file in another document

```csharp sample=MergeAProtectedFile
using NuxPdf;
using NuxPdf.Layout;

var merged = PdfDocument.Merge(
    PdfDocument.Open("protected.pdf", password: "change-me"),
    PdfDocument.Open("a.pdf"));

// The pages of protected.pdf do not take its protection with them,
// and the merged file is not saved until you say how to protect it.
try
{
    merged.Save("joined.pdf");
}
catch (InvalidOperationException)
{
    Console.WriteLine("Nothing was saved: call Encrypt or RemoveEncryption first.");
}

merged.Security.Encrypt(
    userPassword: "open-joined",
    ownerPassword: "change-joined",
    PdfPermissions.Print);
merged.Save("joined-protected.pdf");
```

```text output=MergeAProtectedFile
Nothing was saved: call Encrypt or RemoveEncryption first.
```

- Protection belongs to the document that is saved, never to pages.
- Pages imported into a file you opened with its owner password come under that file's protection
  when they come from a file that was not protected, or from the same file opened again. Nothing
  needs to be called.
- Pages of a protected file in a new document, in `PdfDocument.Merge`, in a file that was not
  protected, or in a file protected in another way are not saved until you call
  `Security.Encrypt(...)` or `Security.RemoveEncryption()` on the document that received them.
  Another way means other passwords, other permissions, another kind of encryption, or another
  choice of what is left readable (the streams, the metadata). Until then `Save`, `ToArray` and
  `SaveAsync` throw `InvalidOperationException` and write nothing.
- A copy that NuxPdf saved of a protected file counts as the same file only under AES-256, which
  keeps its key and its password entries. A copy of an RC4 or AES-128 file gets a new identifier
  and new entries on each save, so its pages count as protected in another way, and you are asked.
- Careful: a call made before an import decides for every later import into that document, also
  of pages from a file protected in another way. After `RemoveEncryption()`, the pages of every
  later import are saved without protection and nothing asks again. Make the call after the last
  import instead, or call `Encrypt`.
- To put such pages under the passwords of the file they go into, call `Encrypt` with those
  passwords. It protects the file with AES-256 and the permissions you pass: no call keeps the
  file's own protection for pages of a file protected in another way.
- Pages that were imported and then removed still count, and so do pages that come from a document
  that received such pages itself. A document on which `RemoveEncryption()` was called counts as
  not protected when its pages are imported; one on which `Encrypt` was called counts as protected
  with passwords of its own.

## A wrong password

```csharp sample=AWrongPassword
using NuxPdf;
using NuxPdf.Layout;

try
{
    PdfDocument.Open("protected.pdf", password: "a guess");
}
catch (PdfPasswordException)
{
    Console.WriteLine("That is not the password.");
}
```

## When something goes wrong

| What you did | What you get | What to do |
| --- | --- | --- |
| `Encrypt` with an empty or `null` owner password | `ArgumentException` | Give an owner password, one that differs from the user password. |
| `PdfDocument.Open("protected.pdf")` without a password, or with one that is empty or `null` | `PdfPasswordException`, saying the PDF is password protected | Pass the user password or the owner password. |
| `PdfDocument.Open` with a wrong password | `PdfPasswordException`, saying the password is not correct | Ask for the password again. |
| `PdfDocument.Open` with a password that does not fit, for a file whose description of its encryption was damaged | `PdfPasswordException`, saying the password is not correct and that it may be right all the same | Try the file's other password. If neither fits, get another copy of the file. |
| `PdfDocument.Open` for a file whose description of its encryption is missing | `PdfFormatException`, saying the encryption dictionary is missing or damaged | The file cannot be decrypted with any password. Get another copy of it. |
| Opened a protected file, or saved one after `Encrypt`, in a browser (Blazor WebAssembly) | `PdfNotSupportedException`, saying that it does not work in a browser. Nothing is written. | Do it on a server: .NET has no AES in a browser. See [Blazor WebAssembly](blazor-webassembly.md#passwords-and-signing). |
| Opened a file protected in a way NuxPdf cannot open, such as with a certificate | `PdfNotSupportedException` | NuxPdf cannot read this file. See [What can be opened](#what-can-be-opened). |
| `Save`, `ToArray`, `ImportPages` or `PdfDocument.Merge` for a file in which one stream is protected in a way NuxPdf cannot read | `PdfNotSupportedException`, naming the object | NuxPdf cannot read that stream. See [What can be opened](#what-can-be-opened). |
| `PdfDocument.Open` with `Strict` for a protected file whose description of its encryption leaves out an entry or contradicts itself | `PdfFormatException`, saying which entry | Open it without `Strict`: the file is read, `Warnings` says what was assumed, and the copy you save has the entry put right. See [A protected file with a fault](#a-protected-file-with-a-fault). |
| `Save` or `ToArray` for a file whose protection NuxPdf reads and cannot write back, such as one that encrypts its attachments in another way than its other streams, or an AES-256 file with a damaged entry | `PdfNotSupportedException`, saying what cannot be written back. Nothing is written. | Call `Security.Encrypt(...)` to protect the file with AES-256 and new passwords, or `Security.RemoveEncryption()` to save it without protection. Both need the owner password: for a file opened without it, open it with its owner password first. See [What is saved](#what-is-saved). |
| `Save` or `ToArray` for a file that opens without a password, with a change that its permissions do not allow, and always after calling `Encrypt` or `RemoveEncryption` | `PdfPasswordException`, naming the permission that is missing | Leave the change out, or open the file with the owner password. See [A file that opens without a password](#a-file-that-opens-without-a-password). |
| `ImportPages`, `PdfDocument.Merge` or `ReadText` for a file that opens without a password and does not permit `CopyContent` | `PdfPasswordException`, naming the permission | Open it with the owner password. |
| `Save` or `ToArray` for a file opened with only its user password, when the file does not permit filling in its form or anything but the values of fields was changed, and always after calling `Encrypt` | `PdfPasswordException`, saying which of these it is | Open it with the owner password. Without it, only a form that the file permits to fill in is saved, with nothing but values changed: see [A form that its publisher has locked](forms.md#a-form-that-its-publisher-has-locked). |
| `ImportPages` or `PdfDocument.Merge` with a file opened with only its user password | `PdfPasswordException` | Open it with the owner password. |
| `Save`, `ToArray` or `SaveAsync` for a document that received pages of a protected file: a new document, a merge, a file that was not protected or one protected in another way | `InvalidOperationException`, naming both calls. Nothing is written. | Call `Security.Encrypt(...)` or `Security.RemoveEncryption()` on that document. See [Pages of a protected file in another document](#pages-of-a-protected-file-in-another-document). |
| `PdfDocument.Open` when there is no such file | `FileNotFoundException`, or `DirectoryNotFoundException` when its folder is not there either | Check the path. |
| Opened a file that is damaged, or is not a PDF | `PdfFormatException` | See [Open a file you do not trust](existing-pdfs.md#open-a-file-you-do-not-trust). |

## What can be opened

Files protected with a password using RC4 (40 to 128 bit), AES-128 or AES-256. That includes a file
that protects only its attachments, or everything but them, and a file in which a stream says for
itself how it is encrypted. Any other protection, such as a certificate or another product's own
scheme, throws `PdfNotSupportedException` when the file is opened. Where a single stream is protected
in a way NuxPdf cannot apply, the file opens, and the exception comes when that stream is read,
which can be when the document is saved. A file that says it is protected is never read as if it
were not.

- A crypt filter that names RC4 (`V2`) in an AES-256 file (encryption version 5) throws
  `PdfNotSupportedException` too: that version encrypts with AES by a key RC4 does not take. AES
  under the name of the other version (`AESV3` in a version 4 file, `AESV2` in a version 5 file)
  is read as AES with the key the version gives, and is saved under the name the file had.
- The value of a signature (`/Contents` of a signature dictionary) is the one string of a protected
  file that is never encrypted. It is read as it stands and saved as it stands, also after
  `Encrypt`. The other strings of the signature are encrypted like any string. A dictionary that
  does not say what it is counts as a signature when it has a `/ByteRange` of pairs of numbers
  and names its handler in `/Filter`; the dictionary of a stream never does.
- A file that leaves its metadata readable (`/EncryptMetadata false`) has the metadata of the
  document in the clear, and programs differ about a metadata stream of a page or another object.
  NuxPdf accepts both: such a stream is read as it stands if its start, unpacked, is text that
  begins as XML does or is empty, and is decrypted if it is so only then. Where it is so neither
  way and the stream is packed with Flate or LZW, it is read the way in which its start unpacks.
  LZW data has no checksum, so fewer than 24 bytes of it tell nothing by unpacking, and bytes that
  follow the code that ends the data count as a fault.
- A metadata stream of that kind that nothing tells about is kept as the file has it, with a
  warning of the kind `StreamNotDecoded`.
- In the copy of such a file a stream is left readable only where it is certain that it is
  metadata. It says it is metadata (`/Type /Metadata`). An object names it as its `/Metadata`: a
  dictionary whose names the file chooses does not count (the kinds of resources, the glyphs of a
  font, the appearances of an annotation, named destinations), nor does anything below
  `/PieceInfo`, which programs keep for themselves. Nothing names it in any other way, as the
  content of a page, an attachment or an item of a list would be. And its start, unpacked, is text
  that begins as XML does, or it is empty; rows prepared for compression (`/Predictor`) are not
  text. The metadata of the document is then written as it is, and the metadata of a page or
  another object is marked as not encrypted with a crypt filter of its own (`Identity`), which
  every reader goes by.
- Every other stream is saved encrypted, and where it says it is metadata, without the words
  `/Type /Metadata`, which would make a program take it for readable. No stream is left out, and
  the catalog names what it named. Where NuxPdf had read such a stream as the file has it, without
  decrypting it, saving adds a warning of the kind `ObjectRepaired` for it, the first time. With
  `Strict`, every `Save` throws `PdfFormatException` instead and writes nothing, until you call
  `Encrypt` or `RemoveEncryption`.
- A stream that the catalog names as the metadata of the document and that does not say it is
  metadata is encrypted in the file and in the copy. Where saving brings it up to date, what it
  writes in its place does not say it is metadata either, and is encrypted.
- RC4 files of encryption version 1 or 2 are older than `/EncryptMetadata`: their metadata is
  encrypted like any stream. Where one has `/EncryptMetadata false` all the same, NuxPdf reads
  each metadata stream, the document's too, by what it holds, as above: as it stands, decrypted,
  or kept as the file has it with a warning of the kind `StreamNotDecoded` where nothing tells.
  The copy has every stream encrypted and no `/EncryptMetadata`. Saving adds a warning of the kind
  `ObjectRepaired` for each metadata stream that was read without decrypting it and holds
  anything; with `Strict` it throws, as above.

## A protected file with a fault

Some faults in the description of a file's encryption (its encryption dictionary) do not keep the
file from being read. NuxPdf reads such a file, adds a warning of the kind `ObjectRepaired` to
`pdf.Warnings`, and writes the entry right when you save. With `Strict` the file is refused. An
entry that is there and is not the kind of thing it has to be (a list, a dictionary, a reference
to an object the file does not have, a number where a name belongs) counts as missing.

| Fault | How the file is read | What the copy you save has |
| --- | --- | --- |
| No `/Filter` | As protected with a password | `/Filter /Standard` |
| RC4 or AES-128: no `/P` | The file opens only if it was protected with everything allowed; any other file is refused as with a wrong password. `Permissions` is `All` | `/P -1` |
| AES-256: `/P` says other permissions than `/Perms`, or is missing | `Permissions` is what `/Perms` says | `/P` as `/Perms` says |
| AES-256: `/Perms` is missing or too short | `Permissions` is what `/P` says, or `All` without `/P` | A new `/Perms`, made from `/P`, and `/P` where it was missing |
| `/EncryptMetadata` is neither `true` nor `false` | As if it were not there: the metadata is encrypted | No `/EncryptMetadata` |
| `/StmF`, `/StrF` or `/EFF` is not a name | As if it were not there: without `/StmF` the streams are taken for not encrypted, without `/StrF` the strings, and without `/EFF` the attachments go by `/StmF` | No such entry |
| AES-256: `/EncryptMetadata` says the opposite of what `/Perms` says about the metadata | Each metadata stream, the document's too, by what it holds; where that tells nothing, by what `/Perms` says | All metadata encrypted, no `/EncryptMetadata`, and a `/Perms` that says the metadata is encrypted |
| AES-256: `/Perms` does not fit the key that the password gave | With a warning. `/Perms` is damaged, or the entry the key comes from (`/OE` for the owner password, `/UE` for the user password) is, and then the content reads as noise. | Nothing: `Save` throws `PdfNotSupportedException` until you call `Encrypt` or `RemoveEncryption`. |

A copy written back from the last of these could be one that the other password does not open,
which is why it is refused. A damaged `/UE` cannot be seen with the owner password: the copy then
has it as the file had it.

`/P` stands in the file unencrypted, and anyone can change it. `/Perms` is what shows whether it
was changed. Without `/Perms` the permissions of an AES-256 file cannot be verified: NuxPdf does
not refuse the file, `Permissions` is what `/P` says, and the warning says that nothing shows
whether `/P` is as the file was protected. The copy you save has a `/Perms` made from that `/P`,
so nothing in the copy shows that the original had none.

## What is saved

A file opened with its owner password is saved with the protection it had, whichever of RC4 (40 to
128 bit), AES-128 and AES-256 that is. For AES-256 the saved file keeps the key and the password
entries of the original. For RC4 and AES-128 each save gives the file a new identifier and a new
key, made from the same passwords. Keeping an AES-256 file's key means that every copy you save
shares the file key of the original, and saving again never changes it; `Encrypt` with new
passwords makes a new key.

A document opened from a protected file is built whole in memory before anything is written, also
after `Encrypt` or `RemoveEncryption`, so `Save` to a stream or a path needs about the size of the
file in memory on top of the document. A document that was never protected is written straight
through.

- A stream that the file marks as not encrypted, with a crypt filter of its own named `Identity`, is
  encrypted like the other streams in the saved file.
- Some protection is read and cannot be written back as it was: attachments that are encrypted in
  another way than the other streams, or not at all while the others are, a stream that names a crypt
  filter of its own, an encryption dictionary that holds more than single values and its crypt
  filters, and an AES-256 file with a damaged entry (see
  [A protected file with a fault](#a-protected-file-with-a-fault)). Saving such a file throws `PdfNotSupportedException` before anything is written, and it is
  never saved unprotected or half protected without a word. Call `Encrypt` or `RemoveEncryption`
  first.
- Pages of a protected file imported into another document do not take its protection with them.
  See [Pages of a protected file in another document](#pages-of-a-protected-file-in-another-document).
