---
title: Merge, split and stamp existing PDFs
description: Open PDF files, merge them, take pages out, remove and move pages, stamp every page, and handle files that are damaged.
order: 90
---

# Merge, split and stamp existing PDFs

To have an assistant write the program, say so:

> Use NuxPdf to write a C# program in this project that merges the PDF files of the folder `in` by name into `all.pdf`.

## Merge files

```csharp sample=MergeFiles
using NuxPdf;
using NuxPdf.Layout;

var first = PdfDocument.Open("a.pdf");
var second = PdfDocument.Open("b.pdf");

var merged = PdfDocument.Merge(first, second);
merged.Save("merged.pdf");
```

`PdfDocument.Open` takes a path, a stream or bytes. `Merge` takes any number of documents.

**An array that you give to `Open` is not copied**, so that a large file is not in memory twice. The
document reads its pages from the array when it needs them. Do not change or clear the array, or give it
back to an `ArrayPool`, before you have saved for the last time: the document itself, and any other that
took pages from it. What was changed would be missing from the saved file, and nothing would say so. If
you need the array for something else, open a copy: `PdfDocument.Open(bytes.ToArray())`. This holds for
`Open` alone: pictures, fonts, attached files and the XML of an invoice are copied when you give them.

A document does not have to be closed: `Open` reads the whole file into memory and leaves no file open.
`using var pdf = PdfDocument.Open("a.pdf");` is allowed where your code style asks for it. The `using`
does not end the document, so pages imported from it can still be saved afterwards. It does not
save: call `Save` yourself. It does not close a stream the document was opened from or saved to
either. In a project that turns on the analyzer rule CA2000, which asks for a `Dispose`, `using var`
answers it.

## Merge documents you just made

```csharp sample=MergeDocumentsYouJustMade
using NuxPdf;
using NuxPdf.Layout;

// One document for each student, and one file that holds them all.
var all = new PdfDocument();
foreach (string student in new[] { "Ada", "Grace", "Linus" })
{
    var doc = new Document { Title = "Advising form" };
    var section = doc.AddSection();
    section.AddHeading($"Advising form for {student}");
    section.AddParagraph("Choose three courses for the autumn, and bring this form to your adviser by 3 May.");
    foreach (string choice in new[] { "First", "Second", "Third" }) section.AddParagraph($"{choice} choice: ______________________________");

    // Nothing has to be saved first.
    all.ImportPages(doc.Render());
}

all.Info.Title = "Advising forms";
all.Save("advising-forms.pdf");
```

With no students `all` has no pages, and `Save` throws `InvalidOperationException`. Decide what happens then: no file
and a message, or a page that says so.

For one kind of document with "Page 1 of 2" on each, no merge is needed: one `Document` with
[page numbers that start again](page-setup.md#page-numbers-that-start-again) keeps its tags, bookmarks and links.

`ImportPages` copies the pages when it is called. The document they come from does not have to be
saved first, and what happens to it afterwards does not change the copy.

Documents that you just made share what they have in common in the merged file, so a file of many letters
stays small:

- **Fonts.** Text in the same `PdfFontFace`, such as a built-in font, shares one font in the file. There
  can be more where the same glyph stands for two characters, such as a space and a no-break space, and for
  form fields that people type in. The standard fonts, such as `PdfFontFace.Helvetica`, are not embedded and
  take next to nothing, so each letter keeps its own entry for them. Load a font of your own once and use it for all the letters: a file
  that is loaded for each letter is a font for each.
- **Pictures.** The same `PdfImage` is stored once. So load the logo once, before the loop.
- Files that you open and merge keep their own fonts and pictures, also when they are alike.
- To split the letters again, import the pages one by one, from the merged `PdfDocument` or from its file once
  it is opened: each part then has only the glyphs of its own letter. The same holds when you remove pages.
  From a file that was opened, a font keeps all its glyphs when it has CFF outlines, as most `.otf` files do (such
  a font is always embedded whole), when form fields are typed in with it, and when another program wrote it.
  All fonts keep theirs when any content that is saved has an inline image or is not well formed beyond
  question, because another viewer could read it differently.

Imported pages keep their [bookmarks](#bookmarks-of-a-file) and their page labels, the numbers such as "iv" that a viewer shows
in its page box. A page of a file without labels then has its place in that file as its label, so two pages can have the same one. When no file has labels, none are made.

Imported pages keep their tags for screen readers, with those of their links and form fields. A file made of tagged documents is
tagged, and so is a tagged file that you import tagged pages into. When some of the pages have no tags, `Warnings` has one of the kind `TagsIncomplete`: somebody who has the
file read aloud may not hear what is on those pages. See [Accessible PDFs](accessibility.md#merge-accessible-documents).

Files that are attached to a document are not carried over either, with a warning, unless you ask for them: see
[What is attached to a file](#what-is-attached-to-a-file).

The scripts and the output intents (`/OutputIntents`) of a document stay behind
too, and no warning says so. A document that you opened, or rendered from a `Document`, and import into keeps its own, and its title and language.
A file made with `Merge` has no title: set `Info.Title` before you save it. It has a language when all its documents have the same one. Set `Language` otherwise.
Pages that you import into a `new PdfDocument()` bring their language in the same way, unless you have set one.

So do the parts of a print job (`/DPart`): a file for a printer can divide its pages into parts, one for each
recipient, with a record of whom each is for (`/DPM`). A page that names its part would bring the records of all,
so the record of its own part stays behind as well, and so does a link that leads to a part.

What a page itself holds comes along, whatever it does. A link or a button on it can run a script, start a program,
send a form to an address or open another file, and so can opening the page (`/AA`). NuxPdf runs none of it, takes none
of it out and gives no warning. Most viewers ask before they do any of it. Look at pages from someone you do not
trust before you pass them on.

## Add a new page to an existing file

Open the file and import the new page into it. The pages the file has stay as they are, with their links,
bookmarks and form fields:

```csharp sample=AddANewPage
using NuxPdf;
using NuxPdf.Layout;

var pdf = PdfDocument.Open("chapters.pdf");

var doc = new Document();
var section = doc.AddSection();
section.AddHeading("Changes");
section.AddParagraph("Chapter 2 was written anew in March 2027.");

// The new pages come last, and the heading becomes the last bookmark.
pdf.ImportPages(doc.Render());

pdf.Save("chapters-and-changes.pdf");
```

## Layers of merged files

A PDF can have layers, which viewers list and let people switch on and off, and some may be hidden: a
drawing with its measurements switched off, or a form with notes for the office. Pages keep their
layers when they are imported or merged:

- A layer that is hidden when the file is opened is hidden in the merged file, and one that is shown is
  shown. A layer that is shown on screen and not in print, or the reverse, stays so. The list of layers
  keeps its order and headings, and layers that exclude each other still do.
- Only the layers that the imported pages name come along: in their resources, form objects, pictures,
  annotations or actions. The others stay behind with their names, also where pages of a file
  [share one list of resources](#pages-that-share-one-list-of-pictures-and-fonts).
- Layers of different files stay separate, also when they have the same name: the merged file then lists
  the name twice.
- Some files have further sets of layer settings beside the one they open with (`/Configs`). They are not
  copied, and a warning in `Warnings` of the merged document says so.
- Layers can be made for different purposes, viewing or design (`/Intent`). When the settings of two files
  are for different ones, the merged file is for both, and a layer that is switched off is hidden. That is
  a warning too.
- When you change which layers a source hides between two imports from it, a layer that was hidden at either
  time is hidden in all its pages, with a warning.
- An entry of the layer settings that is damaged is read as if it were not there, as viewers do, and the
  `Warnings` of both documents say so when a layer comes along. A source opened with `Strict` refuses it.
- When you remove a page and save, the layers that no other page names leave the list with their names and
  headings, also in a file you opened.
- `Flatten` keeps what a form field in a layer shows in that layer, so a hidden field stays hidden. A value
  set with `SetValue` is shown, unless the field itself is in a hidden layer.

A hidden layer is only not shown. Its content is in the file, and anybody can switch it on. NuxPdf has no
method that lists, makes, switches or removes layers.

## Build in parallel, then merge

```csharp sample=BuildInParallelAndMerge
using NuxPdf;
using NuxPdf.Layout;

string[] members = { "Ada", "Grace", "Linus", "Mary" };

// Each letter is a document of its own, so each can be made on another thread.
var letters = new PdfDocument[members.Length];
Parallel.For(0, members.Length, i =>
{
    var doc = new Document { Title = "Membership letter" };
    doc.AddSection().AddHeading($"Letter to {members[i]}");
    // A place for each: which letter is ready first makes no difference.
    letters[i] = doc.Render();
});

// One thread merges them, after all of them are done.
var all = PdfDocument.Merge(letters);
all.Info.Title = "Membership letters";
all.Save("letters.pdf");
```

- A document is for one thread at a time. Make each one on whatever thread you like, and merge them on
  one thread when all are done.
- The pages are in the order in which the documents are given to `Merge`, so give each document its
  place in an array, as above. A list that each thread adds to has them in the order they were ready.
- To fill in one form for many people, read its bytes once and call `PdfDocument.Open(bytes)` for each
  person: the threads can share the bytes, which `Open` does not change, and not the open document. In the merged file the fields of
  the first person keep their names, and those of the others become `name_2`, `name_3` and so on, each
  with its own value.
- An exception on one of the threads comes out of `Parallel.For` in an `AggregateException`.

## Take pages out

```csharp sample=TakePagesOut
using NuxPdf;
using NuxPdf.Layout;

var source = PdfDocument.Open("a.pdf");

// The second and third pages, as a file of their own.
// Pages are counted from 0.
var part = new PdfDocument();
part.ImportPages(source, start: 1, count: 2);
part.Save("pages-2-and-3.pdf");

// One file for each page.
for (int i = 0; i < source.Pages.Count; i++)
{
    var single = new PdfDocument();
    single.ImportPages(source, start: i, count: 1);
    single.Save($"page-{i + 1}.pdf");
}
```

While the file is as it was opened, its pages and its form are read once, and a call for each page
costs by the pages it imports, with two kinds of form left out. A field that the form does not list
and that has a widget on every page is read whole for every document: 2,000 such pages take about
2.5 seconds and 2 GB of memory in passing, and 4,000 take 8 seconds and 6 GB. A group of radio
buttons with a button on every page and a list of values beside the buttons is gone through for
every button: 0.4 GB for 2,000 pages, and 1.4 GB for 4,000. Once the file may have changed, every call reads all its pages and
its form again, and splitting a file of many thousand pages takes the square of them. That is after
you asked for its `Catalog`, `Trailer`, `Form`, `Outline` or `Structure`, or set its `Language` or
`PrintScaling`; after you asked for the `Dictionary` of one of its pages, drew on a page, gave it a
link or made it the target of one, or set its size or rotation; after you added, removed or moved a
page or imported pages into it; and after you saved it. Reading its `Info`, its `Language` or the
size of a page changes nothing. So split a file first, or open it once more for the split.

When pages with form fields are collected into one document a page a call, a call adds its fields to
the lists of fields that the call before left, and costs by its pages, if three things hold: nothing
was ever done to that document but importing into it, the call before that brought fields was for
the same file and the same copy of its pages, and the call does not bring the last page of the file.
Otherwise the call makes the lists anew from every field that has come. That is so after any of the
things above was done to the document, when pages of two files come in turn, and when each page is
imported twice in turn: 2,000 such calls take 0.6 GB of memory in passing, and 4,000 take 2.3 GB and
16 seconds.

A call that is refused brings no page and leaves no field in the form of the document, so no field is filled
and exported that no page shows. The settings of that form are as they were before the call too: its default
look for fields, its fonts and other resources, and whether viewers are asked to draw the fields again. Only an
XFA form that the call took out stays out, as its warning says. When what stood in the way is put right, the page comes with its field. A font
or another resource of the form the pages came from that cannot be copied, and that no field which came names,
is left out, with a warning of the kind `ObjectUnreadable`.

### Pages that share one list of pictures and fonts

In some files every page names the same list of pictures, form objects, layers and fonts, so that list
holds what all pages show. A page that is imported or drawn on another page then takes along what it
shows itself, and removing a page takes out what only that page showed. NuxPdf reads the content of
the pages that share a list for this and looks for the names in it:

- Pictures, form objects, patterns, layers and property lists, fonts and graphics states whose name
  does not appear in the content are left out. A name counts wherever it stands, also inside a text, so an
  entry can stay that is not shown. None is left out that the page shows.
- Colour spaces and shadings are never left out. They hold no pictures and no text.
- What the file names for the document as a whole stays when a page is removed, such as the appearances that
  a file lists by name (`/Names`).
- Where it cannot be told what a page shows, everything in the list is kept, with a warning of the kind
  `StreamNotDecoded` in `Warnings`: content that is damaged, that unpacks to more than NuxPdf reads (far more than content of its size does), or that
  is nested more than 100 deep, and a list that the settings of the form fields have too. So look
  at the warnings when pages are taken out to withhold them.
- The same holds where the pages and their form objects name more than NuxPdf looks up: one call, or one
  save, looks up 4,000,000 names and 4 more for each byte of the content it reads, and then keeps everything
  in the lists it has not finished, with that warning. Ordinary files stay far below. A file that is not
  damaged can reach it when its form objects lie many deep in one another and each has a list of its own,
  as each is then looked at from every one that leads to it: 1,000 form objects, 100 deep and 10 side by
  side, each with a copy of one list that names them all, came to more than 8,000,000 when we tried it.
  The bound keeps a file made to do harm from costing minutes, so it is not raised for such a file.
- A document that was opened with `Strict` is refused instead: when such a page is imported, and when the
  document is saved after another page that shares the list was removed. Not for the settings of the form
  fields: they do not make a page doubtful, so with `Strict` that is a warning too.
- A document opened with `Strict` can also refuse `ImportPages` or `DrawPage` for damage in a page that the
  call does not bring: NuxPdf reads the lists of resources and of annotations of the other pages too, to tell
  what belongs to which page. The message of the exception then ends by saying that what was refused is not in
  the pages that were to be imported or drawn, and which page of the document leads to it. It says so only
  where NuxPdf can tell: when everything that the pages of the call lead to can be read, and another page
  leads to an object that is refused in the same words. It does not look into content for this, and in a
  very large file it may say nothing.
- When no page is left out, as in `Merge`, the list is copied as it is, and content is not read.

Some programs give each page a list of its own that names the pictures of all pages, and some give each form
object a full copy of that list. NuxPdf sees that too:

- From such a list, a picture, form object or pattern is left out when the content does not name it and a page
  that is left out names it as well. After `RemovePage`, what only removed pages showed leaves the lists of the
  pages and form objects that stay. Everything else in the list stays as it is.
- Fonts stay in such a list, and so do layers and property lists. Of graphics states, only one that is an
  object of its own in the file can be left out; most are written into the list, and those stay.
- Where the content of such a page cannot be read, everything in its list is kept, with the same warning, and
  a document opened with `Strict` is refused. So with `Strict`, a part of a file whose pages all name one logo
  is refused when the content of one of its pages is damaged. The list of a page that names nothing of other
  pages is copied as it is, whether its content can be read or not.
- A file can pack very long lists into few bytes. The lists of its pages are gone through until they have
  named 100,000 things and one for every two bytes of the file, and no further. A list whose entries are not
  all told by then is kept whole, with the warning, and a document opened with `Strict` is refused. A list
  whose entries the first lists tell is not: in a file whose pages all name the same, that is every list.
- A form object can draw under a name that its own list lacks; a viewer then takes the name from the page
  that draws it. NuxPdf follows such a name through the lists of all pages. Once your program has taken a page
  or another object from the source, it does so anew in every call, as the program can have put something else
  under the name. In a file of thousands of pages that each draw such a form object, importing page by page
  from such a source took about seven times as long when we measured it as it would without following the
  names, and four times the memory. And where a later call from such a source into the same document
  brings a page whose list has such a name, a form object that an earlier call brought gets back everything
  its list names. Content of pages that were not imported can come along with that: a picture that only such
  a page shows, for one. A warning of the kind `StreamNotDecoded` tells of it, once in a document, and a
  source opened with `Strict` refuses the call and leaves what the earlier calls brought as it was. To keep
  it out, import all the pages in one call, or import before your program takes a page or another object
  from the source, or open the source again for the later import.

The settings of form fields can name pictures, form objects and patterns in a list of their own. Those stay, as
a field may need them. Where one of them was shown only by a page that is left out, a warning of the kind
`StreamNotDecoded` says so, with `Strict` too.

Still kept, without a warning: what form objects of different pages share only among themselves, when no
page's own list names it; and a form object that a list names and no page shows, with what it shows.

To pass on one page without any of that, draw it on a page of a new document with `DrawPage`, which takes
along only what the page shows. Links and form fields are not drawn.

## Remove and move pages

```csharp sample=RemoveAndMovePages
using NuxPdf;
using NuxPdf.Layout;

var pdf = PdfDocument.Open("a.pdf");

// The first page. It is not written to the saved file.
pdf.RemovePage(0);

// What is now the second page becomes the first.
pdf.MovePage(from: 1, to: 0);

pdf.Save("rearranged.pdf");
```

A PDF needs at least one page. Saving a document that has none throws `InvalidOperationException` and
writes nothing, so a file of that name stays as it was. That holds when every page was removed, when
`PdfDocument.Merge` was given nothing to merge, and for a damaged file that opens without pages: it can
be read, and saved once it has a page.

A removed page is not in the saved file at all. What else goes with it, and what stays:

- links on other pages that lead to it, whether they give the page or the name of a destination on
  it;
- bookmarks that lead to it, with their titles. Bookmarks beneath one of those that lead to pages
  that stay move up into its place. A damaged or contrived file can hold a bookmark where no list of
  bookmarks leads and no viewer shows it. It goes as well when it can be nothing but a bookmark: it is not a
  stream, has no entry that a bookmark does not have (`Title`, `Parent`, `Prev`, `Next`, `First`, `Last`, `Count`,
  `Dest`, `A`, `SE`, `C`, `F`, `Type`) and is reached only through entries the format does not define. What was beneath
  it goes too, unless something else in the file holds it. Anything else is left whole, with its title, and only its
  target on the removed page is cut;
- named destinations on it, and an open action that leads to it;
- form fields shown only on it, with their values. A field that is also shown on a page that stays
  is kept, and a radio group keeps the values of the buttons that stay. A field that was only on removed pages is
  left out of `Form.Fields` at once, and `SetValue` on one that you kept in a variable throws `InvalidOperationException`;
- its tags, with the text they hold, such as the description of a picture. A tag that also holds
  content of a page that stays is kept, with its text;
- pictures, form objects, layers and fonts that only it showed, also where all pages
  [share one list of them](#pages-that-share-one-list-of-pictures-and-fonts). In such a file the first save
  after a page was removed reads the content of the pages that stay;
- the parts of a print job (`/DPartRoot`) that only had removed pages, with what they say of whom they were for. A
  part that keeps some of its pages begins and ends with those. A link to a part that goes is removed too.

Saving always writes the whole file anew, so no earlier copy of the page is left in it. Parts of a
document that are not tied to a page are not edited: the document's metadata, attached files, scripts,
the titles of article threads and the names a file gives to named pages can still say something about a
page that was removed, and so can the XFA form of a file that has
[no fields beside it](forms.md#a-form-that-is-also-an-xfa-form). Page labels, the page numbers a viewer shows in
place of 1, 2, 3, are not renumbered when a page is removed, moved or inserted, and keep their text. Once labels came along with
imported pages, each page keeps its own when pages are removed or moved.

## Before you pass a file on

A PDF holds more than its pages show: who wrote it, comments, attached files, scripts. NuxPdf has no single call that
cleans a file. This program takes out what has a place of its own, some of it with [low-level objects](#good-to-know):

```csharp sample=BeforeYouPassAFileOn
using NuxPdf;
using NuxPdf.Objects;

#pragma warning disable NUXPDF001
var pdf = PdfDocument.Open("received.pdf");

// A page that the reader is not to have, and the fields of the form. Their values stay as text on the page.
pdf.RemovePage(0);
pdf.Form.Flatten();

// The title, the author and the rest of the document information, with all metadata beside it.
pdf.Trailer.GetDict("Info")?.Entries.Clear();
// What opens or runs with the file, attached files, and what programs keep for themselves.
foreach (string entry in new[] { "Metadata", "OpenAction", "AA", "AF", "PieceInfo" }) pdf.Catalog.Entries.Remove(entry);
foreach (string entry in new[] { "EmbeddedFiles", "JavaScript" }) pdf.Catalog.GetDict("Names")?.Entries.Remove(entry);

foreach (var page in pdf.Pages)
{
    foreach (string entry in new[] { "Metadata", "AA", "AF", "PieceInfo", "Thumb" }) page.Dictionary.Entries.Remove(entry);
    // Who made a placed graphic, and with what, as InDesign writes it beside the content of the page.
    foreach (var note in page.Dictionary.GetDict("Resources")?.GetDict("Properties")?.Entries.Values.ToList() ?? [])
        (note.Resolve() as PdfDictionary)?.Remove("Metadata");
    // Comments, stamps, highlighting and files on the page: all but the links and the fields. What is seen of them goes too.
    foreach (var comment in page.Comments) comment.Remove();
}

// The title is what a viewer and a screen reader show for the file.
pdf.Info.Title = "Application";
pdf.Save("to-pass-on.pdf");

if (pdf.Catalog.GetDict("OCProperties") is not null) Console.WriteLine("The file has layers. Look at those that are hidden.");
```

| To take out | Call | What stays |
|---|---|---|
| A page | `RemovePage` | What other parts of the file say about it: see [Remove and move pages](#remove-and-move-pages) |
| The fields of a form | `Form.Flatten()` | The values that the page shows, as text, and a value that was cut off, whole: see [Flatten a form](forms.md#flatten-a-form) |
| The title, the author and the like | `pdf.Info.Author = null`, for each | What `Info` has no property for: see [Good to know](#good-to-know). The program above takes out all of it, and the statement that a file is PDF/A or PDF/UA |
| Where and when a photo was taken | Nothing to call for a picture you add: see [Images](images.md#what-a-picture-s-file-holds-beside-the-picture) | All of it, in the pictures of a PDF that exists |
| Earlier versions of the file | Any `Save` | Nothing |

Still in the file after this program:

- **All text of the pages that stay,** also what cannot be seen: beneath a black box or a picture, outside a page made
  smaller, white on white, or in a [hidden layer](#layers-of-merged-files). NuxPdf cannot take text out of a page. Make the
  document anew without it, or remove the page.
- The pictures of the pages, with the hidden data of a photo.
- Links with their addresses, the titles of bookmarks, the names of layers, and in a tagged file the descriptions for screen readers.
- What is rare: scripts behind a link or a bookmark, files attached to a tag, the names and notes of links, the titles and
  authors of article threads, the names of destinations and page labels, metadata of a drawing that a page uses, and the
  identifier of the original file.
- What a program put where the PDF format has no place for it.

A form that is locked against changes is refused by `Save`, and nothing is written. Look at `pdf.Warnings` as well: a
damaged file can hold more than NuxPdf could read.

A password does not take anything out: whoever may open the file can read all of it.

## Bookmarks of a file

The bookmarks of a file you open are in `Outline`, nested as a viewer shows them. Each has its `Title`,
the `Page` it leads to, how far down that page as `Top`, and the bookmarks beneath it as `Children`.
`Outline.Add(title, page)` puts one more after those the file has: see the sample below. Saving keeps the
others as they were: a colour, a style, an action or anything else the file wrote in a bookmark is in its `Dictionary`, and is saved as
it is. Five entries are the exception: `/Type`, `/Subtype`, `/S`, `/FT` and `/Kids`. A bookmark does not
have them, so a bookmark that does says it is another kind of object, such as a form field. It is saved
as a copy without those entries, the object the file had is not changed, and a warning in
`Warnings` says so. A `/Type` of `/OutlineItem` or `/Outlines` in a bookmark says nothing else than that it is one: such
a bookmark is read and saved as it is, without a warning.

A bookmark has its page and not the number of that page:

```csharp sample=ListTheBookmarks
using NuxPdf;
using NuxPdf.Layout;

var pdf = PdfDocument.Open("chapters.pdf");

// The number of each page, counted from 1.
var numberOf = new Dictionary<PdfPage, int>();
foreach (var page in pdf.Pages) numberOf[page] = numberOf.Count + 1;

List(pdf.Outline.Items, "");

void List(IEnumerable<PdfOutlineItem> items, string indent)
{
    foreach (var item in items)
    {
        string where = item.Page is null ? "no page" : $"page {numberOf[item.Page]}";
        Console.WriteLine($"{indent}{item.Title}: {where}");
        List(item.Children, indent + "    ");
    }
}
```

```text output=ListTheBookmarks
Chapter 1: page 1
    Section 1.1: page 1
Chapter 2: page 2
```

To add a bookmark, give its title and its page. A third value says how far down the page it leads, in
points from the top, where NaN, an infinite number and one beyond 6.81E+38 either way throw `ArgumentOutOfRangeException`. `Add` of a bookmark puts the new one beneath it:

```csharp sample=AddBookmarks
using NuxPdf;
using NuxPdf.Layout;

var pdf = PdfDocument.Open("chapters.pdf");
var last = pdf.Pages[^1];

pdf.Outline.Add("Notes", last);
pdf.Outline.Items[1].Add("Section 2.1", last, 200);

pdf.Save("more-bookmarks.pdf");
```

`ImportPages` and `Merge` bring the bookmarks of the pages along, after those that are there. With
`PdfImportOptions` those of a file go beneath one with a name you give, and `Outline = false` leaves them out:

```csharp sample=ABookmarkForEachFile
using NuxPdf;
using NuxPdf.Layout;

var merged = new PdfDocument();
foreach (string name in new[] { "chapters.pdf", "a.pdf" })
{
    // One bookmark with the name of the file, and those of the file beneath it.
    merged.ImportPages(PdfDocument.Open(name), new PdfImportOptions { OutlineTitle = Path.GetFileNameWithoutExtension(name) });
}
merged.Save("merged-with-bookmarks.pdf");
```

- Do not add the bookmarks of an imported file yourself: they would be there twice.
- Of pages taken out of a file, the bookmarks that lead to them come. Those beneath one that stays behind move up. A bookmark that
  is only a heading comes with one beneath it. One that opens a web address or another file comes when the whole file does. Scripts never come.
- A bookmark leads to a page of its own document. `Add` with a page of another document throws
  `ArgumentException`: give it the copy that `ImportPages` returned.
- `Page` is null where a bookmark leads to no page that NuxPdf can name: its target is given by name,
  it leads to a web address or to another file, or it is only a heading for the bookmarks beneath it.
  In its own file such a bookmark is kept as it is. When its page is imported, a target given by name becomes the page itself.
- The bookmarks are read when `Outline` is first used or when the document is saved, and not by
  `Open`, so that is when their warnings appear. With `Strict` they are read by `Open`, which refuses
  a file whose bookmarks need repair.
- Bookmarks that are not linked to each other as the format requires are repaired, and so is a wrong
  `/Count`, the number in the file that says how many bookmarks show: the warning is
  `OutlineRepaired`, and saving writes them right. What a file lists among its bookmarks and cannot be
  one, a page for one, is left out, with the warning `OutlineItemSkipped`.
- A file made to do harm can nest its bookmarks thousands deep, or have millions. Bookmarks deeper
  than 100 levels are shown at level 100, and those after the first 1,000,000 are left out, each with a
  warning. A method that goes through `Children` by calling itself is therefore safe.
- A document takes 1,000,000 bookmarks, at all levels together. Adding one that would make more, with
  `Add` or through `Items` or `Children`, throws `InvalidOperationException` and changes nothing: the
  bookmarks beyond that number would be left out when the saved file is opened.

## What is attached to a file

A PDF can have files attached to it, such as the spreadsheet behind a report. `ImportPages` and `Merge` leave them behind. The
document that receives the pages then has a warning of the kind `AttachmentsNotImported` in its `Warnings`, once for each document
that has such files, with their number. This keeps them:

```csharp sample=MergeWithAttachedFiles
using NuxPdf;
using NuxPdf.Layout;

// Both have a file named sales.csv attached.
var merged = PdfDocument.Merge(new PdfImportOptions { AttachedFiles = true },
    PdfDocument.Open("north.pdf"), PdfDocument.Open("south.pdf"));

merged.Save("both-regions.pdf");
```

- They come only when all pages of a document are imported in one call. One page that you take out of a file does not take them along.
- A file whose name is taken is renamed: the second `sales.csv` is `sales_2.csv`.
- **Leave this out for files from people you do not know,** such as uploads. No page shows an attached file, and NuxPdf does not look into it: it can be a
  program, or data that nobody meant to pass on.
- A file that belongs to a page, as in a note with a paper clip, comes along with the page in any case.
- Merged electronic invoices are no electronic invoice: see [PDF/A](pdf-a.md#what-it-does-not-do).

## What comes along with imported pages

`ImportPages` and `Merge` copy the pages when they are called. What is done to the source afterwards
does not change the copy, and the source need not have been saved first. Links to pages that were not
brought along are removed. When a page has been imported more than once, a link to it leads to the
copy made in the same call as the link's own page, or else to the copy made last, or, when there is
none yet, to the copy that is made next. That holds whatever copy the link is on: when the first page
is imported twice and then the second page twice, in a call each, the link to the first page on the
first copy of the second page leads to the second copy of the first page, which was made last. A link
that gives its target by name leads to the page itself in the copy, also when two files use the same name. The names
are not copied, so a link from another file, such as `all.pdf#chapter-2`, leads nowhere. An annotation of a page that was not brought along is not copied either, even when a button
on an imported page names it. Form fields come along with the pages they are shown on:

- a field shown on several pages comes with its widgets on the imported pages. A field shown on none
  of them stays behind, with its value;
- a field that is not shown on any page comes along once every page of its document has been
  imported;
- the pages of a document can be imported in several calls. Each call reads the document as it is
  then, so a field added to it in between comes with its page;
- a field that left the target with a removed page comes back only with a page that shows it;
- a page imported twice gives two pages, each with annotations and form fields of its own, so a
  field on one copy is filled in without changing the other. The copies share their content, fonts
  and images, so a copy adds to the file what its annotations and their pictures weigh, and no
  more;
- the form fields of the second copies of a document's pages belong together as those of the first
  copies do. A field shown on several pages is one field on the second copies of those pages. When
  only one of its pages is imported a second time, that copy has a second field with the one widget,
  and the widgets of the other pages join it when those pages are imported a second time. This is
  about fields: links go by the rule above, whatever copy they are on;
- a copy that was removed still counts. Importing its page again makes a further copy, whose fields
  are new ones: they do not join a field that the removed copy shared with copies of other pages, and
  each gets the first name that is free, so `name_2` can stand beside `other_3`;
- when two documents bring a field of the same name, the one that comes later is renamed `name_2`,
  `name_3` and so on, so that each can be filled in by itself. The fields of a second copy of a page
  are renamed in the same way. Scripts that look a field up by its name are not rewritten;
- when two forms have different fonts under one name, both fonts are in the merged form, and the
  fields of the one that comes later name theirs `F1_2`, for example. A field also keeps its
  alignment. A text field without a default appearance (`/DA`), which the format does not allow, takes that
  of the merged form;
- the calculation order of a form and an XFA form description are not copied.

## Stamp every page

```csharp sample=StampEveryPage
using NuxPdf;
using NuxPdf.Layout;

var pdf = PdfDocument.Open("a.pdf");
var font = new PdfFont(PdfFontFamily.Arimo.Bold, 72);

foreach (var page in pdf.Pages)
{
    // Over what is on the page. PdfContentLayer.Under draws behind it.
    using var layer = page.CreateGraphics(PdfContentLayer.Over);
    layer.SetOpacity(0.2);

    // Turned around the middle of the page.
    double centerX = page.Width / 2, centerY = page.Height / 2;
    layer.Rotate(-30, centerX, centerY);

    double width = layer.MeasureString("DRAFT", font).Width;
    layer.DrawString("DRAFT", font, PdfColor.Red, centerX - width / 2, centerY);
}

pdf.Save("stamped.pdf");
```

Drawing on an existing page works as it does on a new one: see [Drawing on a page](drawing.md). The
page is measured as it is shown: `page.Width`, `page.Height` and the top-left corner are those you see, also on a
page that is stored sideways or that shows only a part of its paper (`/CropBox`).

A stamp or a letterhead that is itself a PDF is drawn with `DrawPage`: see
[A page of another PDF on a page](drawing.md#a-page-of-another-pdf-on-a-page).

A line of text in the top right corner of every page:

```csharp sample=StampACorner
using NuxPdf;
using NuxPdf.Layout;

var pdf = PdfDocument.Open("a.pdf");
var font = new PdfFont(PdfFontFamily.Arimo.Bold, 12);
double edge = PdfUnit.Mm(10);

foreach (var page in pdf.Pages)
{
    using var layer = page.CreateGraphics(PdfContentLayer.Over);
    // A box as wide as the page less the edges, with the text at its top and right.
    var box = new PdfRect(edge, edge, page.Width - 2 * edge, font.LineHeight);
    layer.DrawText("Copy for the archive", font, PdfColor.Red, box, TextAlignment.Right);
}

pdf.Save("stamped-corner.pdf");
```

## Open a file you do not trust

```csharp sample=OpenAFileYouDoNotTrust
using NuxPdf;

try
{
    var pdf = PdfDocument.Open("upload.pdf");
    Console.WriteLine($"The file has {pdf.Pages.Count} pages.");
}
catch (PdfPasswordException)
{
    Console.WriteLine("The file needs a password.");
}
catch (PdfFormatException)
{
    Console.WriteLine("The file is damaged, or it is not a PDF.");
}
catch (PdfNotSupportedException)
{
    Console.WriteLine("The file uses protection or a feature NuxPdf cannot read.");
}
```

For a text file that somebody named `upload.pdf`, it prints:

```text output=OpenAFileYouDoNotTrust
The file is damaged, or it is not a PDF.
```

A file is read as it is needed, so a damaged file can also throw `PdfFormatException` later, when it
is saved or when its pages are imported. A stream that is protected in a way NuxPdf cannot read is
refused with `PdfNotSupportedException` when it is read, saved or imported, and so is saving a file
whose protection NuxPdf reads and cannot write back (see
[What is saved](password-protection.md#what-is-saved)).

`PdfNotSupportedException` is thrown for protection NuxPdf cannot open, and for a file whose data is
packed in a way NuxPdf cannot read.

These three are the exceptions that opening, reading and saving a file can cause. When your program does the
same for each of them, one `catch (PdfException e)` covers all three, and `e.Message` says what is wrong.
It covers a font or an image that cannot be used too, and a font that is not registered. `PdfPasswordException` can come after opening
too: `ImportPages`, `Merge` and `Save` throw it for a file you opened without its owner's rights.
`Security.HasOwnerAccess` is `false` then, so you can ask right after opening. A file that opens without any password
is refused only what [its permissions](password-protection.md#a-file-that-opens-without-a-password) do not allow. (`Save` does not throw where such a file permits filling in its form and nothing but the values of fields was
changed: see [A form that its publisher has locked](forms.md#a-form-that-its-publisher-has-locked).)

One thing is left for your program to decide: when pages of a protected file were imported, `Save` throws
`InvalidOperationException` until you call `Security.Encrypt(...)` or `Security.RemoveEncryption()`: see
[Pages of a protected file](password-protection.md#pages-of-a-protected-file-in-another-document). An exception of another type, thrown while a file is
opened, read or saved, is a defect in NuxPdf and not something wrong with your file: please report it.
A mistake in the call is answered as .NET answers it, with `ArgumentNullException` for a null
argument for one.

## Damaged files

A file that lost its end in an upload, or that another program wrote carelessly, can often still be
read. NuxPdf repairs what it can and lists every repair in `Warnings`. Open the file with `Strict` and
a file that needs repair is refused instead.

```csharp sample=DamagedFiles
using NuxPdf;

// A file that lost its end on the way here.
byte[] upload = File.ReadAllBytes("cut-off.pdf");

// Strict: a file that needs repair is refused.
try
{
    var accepted = PdfDocument.Open(upload, new PdfOpenOptions { Strict = true });
    accepted.Save("accepted.pdf");
    Console.WriteLine("The file is in order.");
}
catch (PdfFormatException e)
{
    Console.WriteLine("Refused: " + e.Message);
}

// The default: NuxPdf repairs what it can, and says what it did.
var pdf = PdfDocument.Open(upload);
pdf.Save("repaired.pdf");

// Saving has read every object, so the list is complete now.
// A repair is damage of the file. A sound file can have notes too.
Console.WriteLine($"{pdf.Pages.Count} pages, {pdf.Warnings.Count(warning => warning.IsRepair)} repairs.");
foreach (PdfWarning warning in pdf.Warnings)
    Console.WriteLine($"{(warning.IsRepair ? "Repair" : "Note")}, {warning.Kind}: {warning.Message}");
```

For a file whose end is missing, it prints:

```text output=DamagedFiles
Refused: The cross-reference table of the file, which says where each object is, could not be used: The file has no 'startxref' line, which says where the table is: the end of the file is missing or damaged. The objects were found by reading through the whole file instead. The file was opened with PdfOpenOptions.Strict, which refuses a file that needs repair. Open it without Strict to let NuxPdf repair it, and read PdfDocument.Warnings to see what was repaired.
2 pages, 2 repairs.
Repair, CrossReferenceRebuilt: The cross-reference table of the file, which says where each object is, could not be used: The file has no 'startxref' line, which says where the table is: the end of the file is missing or damaged. The objects were found by reading through the whole file instead.
Repair, TrailerRepaired: The file has no trailer that could be read, which is where a PDF names its document catalog. Object 1, which says it is a catalog, is used. What only the trailer names is not available: the document information (title, author and so on) and the file identifier.
```

- Not every warning is a repair, and `warning.IsRepair` tells them apart: log a repair as damage of the file, and the
  others as notes. A file that is in order can have a note when it
  has [usage rights](forms.md#a-form-with-usage-rights), which a save takes out, or
  [an XFA form](forms.md#a-form-that-is-also-an-xfa-form); when you filled in its form and a value
  [has no room in its field](forms.md#a-value-that-has-no-room-in-its-field) or
  [cannot be drawn](forms.md#a-value-the-font-cannot-write); when a text you drew has
  [a character its font cannot show](fonts.md#a-character-the-font-does-not-have) or is in
  [a script that NuxPdf cannot write yet](fonts.md#languages); and when something of the pages you imported could not come along. Otherwise a file with
  nothing wrong has no warnings, and neither has a document you made yourself.
- When the table of a file is lost, its objects are found by reading through the whole file, those that are
  packed together in object streams too, as NuxPdf writes them by default. Where the file has an object
  several times, from earlier saves, the one that was saved last is used. The document catalog is looked for
  in the same way when the trailer that names it is lost with the table. Where the catalog that was saved last
  cannot be read or is none, an earlier one is used, and where the file is cut off in its last object, the version of that
  object from the save before it is used: the warning `ObjectUnreadable` says so, and what the last save
  changed there is missing. Any other object whose last version cannot be read is missing, with the same
  warning, and so is one that a save left empty: an earlier version of those is not used, because it would
  bring back what a save took out, a page for one. The objects of a PDF that is attached without being packed do not take the place
  of the objects of the file, as long as the attachment itself is whole. Where its length is wrong or missing,
  or the file is cut off in it, nothing tells its objects from a later save of the file, and its pages can be
  the ones you get.
- A file that was changed and saved again has a second save behind its first: the objects that changed and a
  table for them. Where the end of the file is lost and that table is whole, the file is read as it was saved
  last, and `CrossReferenceRebuilt` says that the table was found without the line that leads to it. Where the
  table is lost too, nothing says whether all the objects of that save are there. They are not used then: you
  get the document as it was before that save, and the warning `LastSaveNotRead` says so. Ask for the file
  again if you need its last state. Where the last line of the file names the table of an earlier save
  although a later save with its table follows, the file is read from the later table, and
  `CrossReferenceRebuilt` says so. That is done where the later table is whole, stands last before that
  line, with no more than comments and other such lines between the two, and leads back to the table the line
  names by the table before it that each table names. Where such a table names a table before it and does not
  lead back so, because that table or one between the two cannot be read for one, or does not name the
  document catalog, the file is read from the table the line names: you get the earlier state, and `LastSaveNotRead` says so.
  That takes two faults. With the right number in the last line, a later table whose trailer does not name the
  document catalog is set aside and the objects are looked for through the whole file: you get the later
  state then, and `CrossReferenceRebuilt` says so. A later table that is cut
  off, or that names no table before it, is not seen: you get the earlier state, and no warning says so. Where the objects have to be looked for, as above, in a file whose last save
  is cut off, the objects of that save that are still there are used with those of the save before it: the
  document can be a mix of two states, and a warning of the kind `CrossReferenceRebuilt` says that.
- A file that is written for old and new readers keeps objects in object streams, has them as free in its
  table, and names the cross-reference stream that lists them in a last table of its own. Where the file is
  cut off in that last table, the stream is read all the same, so the document keeps its pages, and
  `LastSaveNotRead` says so. Where it is cut off exactly before that table, the file ends as a whole one does.
  Where the page tree is among the objects in object streams, the document would have no pages: the stream
  is then looked for and read, and `CrossReferenceRebuilt` says so; a stream that does not list the page tree
  either is not used. Otherwise nothing in the file shows that
  something is missing: the objects in object streams are missing from the document, and no warning says so.
- One entry of a dictionary that cannot be read, a value that is no value or a name that lost its `/`, no
  longer loses the whole object, a page for one. The dictionary is read without that entry, and
  `ObjectRepaired` shows what was left out, as the file has it. This is done for a dictionary that stands by
  itself as an object, for one fault, and only where it can be told which entry is lost. The object is still
  lost, with `ObjectUnreadable`, where that cannot be told: where a second thing cannot be read, where a value
  stands in the place of a name after an entry whose value is a name, where the dictionary, a string or an
  array ends in the place of a value, where a string does not end, and where more than 80 bytes would have to
  be passed over. Damage to a byte that opens or closes an array or a dictionary is of both kinds: it depends
  on what follows. The object is also lost where it is a stream or is in an object stream, and where it says
  how the file is encrypted. A document catalog is not read without what leads to its pages, nor a group of
  pages without its list: the file is read as one whose catalog or page tree cannot be read.
- Some entries change what the document shows or holds, and where one of those is left out the warning is
  of the kind `EntryLost` in place of `ObjectRepaired`. Of a page: `/MediaBox`, `/CropBox` and `/UserUnit`
  (its size), `/Rotate`, `/Contents`, `/Resources` (its fonts and pictures) and `/Annots` (its form fields,
  links and comments). Of a group of pages: the size, the rotation and the resources, which it says for the
  pages in it; that is one warning for the group, not one for each page. Of the document catalog: `/AcroForm`
  (the form), `/Outlines` (the bookmarks), `/Names` (what the document has by name, attached files among it)
  and `/StructTreeRoot` (the tags). Of the form: `/Fields` (the list of its fields). Of a form field: `/V` (its
  value), `/Kids`, `/FT` (its kind) and `/T` (its name). The message names the entry, shows what stood there,
  and says which page it is: the number of the page as the file was opened. Removing, inserting or moving
  pages afterwards does not change the message, so look at the warnings before you change the pages, or go by
  `ObjectNumber`, which is the object of the page. A program that only reads or files the document can go on.
  One that stamps a page or fills in the form can look for
  `pdf.Warnings.Any(warning => warning.Kind == PdfWarningKind.EntryLost)`, and then ask for the file again, or
  leave the page that the warning names alone, since what you draw on a page whose size or rotation is lost
  can land in the wrong place. The list is not all that can change a document: an entry of a dictionary inside
  a page, of its resources for one, of a font, or of the place where a field is shown stays `ObjectRepaired`,
  so does an entry of a field that only a page names and the form does not list, and other kinds tell of whole
  objects and pages that could not be read. A program that must not pass on any damaged file opens with
  `Strict`, as above, or stops at any warning whose `IsRepair` is true. The warning for the catalog and for
  the pages is there when the file is open. The one for the form or a field is there once that object has
  been read, as for everything that is wrong with one object: ask for `pdf.Form` before you look at
  `pdf.Warnings` if you fill in the form. Its kind does not change: a field that was read for another reason,
  as what lies on its page, is told of as `EntryLost` too, never as `ObjectRepaired` first.
- An object stream starts with a list that says where each of its objects starts. Where the list gives a
  place and the objects of the stream, which stand one after the other, show that the object does not start
  there, that object is not used: it is missing, and `ObjectUnreadable` says so. A list need not be in the
  order of the objects. In one that is not, a place where no object starts shows a fault, and so does a place
  that two entries of the list name: nothing in the list tells which of the two starts there, so neither is
  used. Two kinds of object are used all the same, because the file says elsewhere which of the two they are.
  One is the document catalog, without which the file could not be opened: where one of the two is the object
  that the trailer names as the catalog, and the object at that place says it is a catalog, or else the
  object at the one place that the list gives for no object does, that object is used as the catalog, and
  `TrailerRepaired` says so. The other is a group of pages, without which the document has no pages: where the
  object at that place says it is one, and the pages it lists name one of the two as the group they are in,
  it is used as that one, and `ObjectRepaired` says so. Two pages that are named at one place cannot be told
  apart, and both are missing. A place
  that is the start of another object and is named once is used as it stands. A stream in which something
  else is damaged too, so that its objects no longer show where each starts, is read by its list as it is.
- What the trailer names as the document information is used only where it can be that. A stream or a number
  is not, and neither is a bookmark, which a wrong digit in the trailer can lead to: the document then opens
  without a title, an author and dates, `TrailerRepaired` says so, and the bookmark stays a bookmark.
- A file that has no document catalog of its own left, but has a PDF attached that is not packed, is read as
  that PDF, and the warning `TrailerRepaired` says so. If the attached PDF is protected, its password is needed.
  The same is done for a file that has a catalog but no page left, when the last trailer in it is that of a
  protected PDF. Otherwise nothing is taken from a protected PDF that is attached: what only that one has
  stays missing, and `ObjectUnreadable` says why. In a file that is made to use up time NuxPdf may stop before
  it knows whether the attached PDF is protected. `ObjectUnreadable` then says that what was taken from it can
  be noise. The catalog of an attached PDF that is not protected is used with the pages of the file itself when
  it leads to them and they were saved later than the attached ones.
- A protected file whose end is missing can be opened, with its password, only if what says how it is
  encrypted is still there. NuxPdf and some other programs write that into the trailer, at the end of the
  file. For an encryption older than AES-256 it is not enough by itself: the key is made with the file
  identifier, which only the trailer has, and without it the file is refused. A file whose document catalog
  is in an object stream is refused as well, because the catalog is encrypted with the rest. Previews of
  NuxPdf up to 1.0.0-rc.1 wrote protected files that way.
- When the trailer is gone and the catalog stands by itself, nothing in the file says any more that it is
  protected. NuxPdf then goes by its strings and streams: encryption turns every one of them into noise, and
  cutting a plain file short changes none of them. It looks at those that can be judged by their first bytes.
  Of the strings these are `/Title`, `/Author`, `/Subject`, `/Keywords`, `/Creator`, `/Producer`,
  `/CreationDate` and `/ModDate`, wherever they stand, so the titles of bookmarks count as well as the
  document information. Of the streams these are the ones packed with Flate, JPEG pictures (DCT), data
  packed as text (ASCII85 and ASCIIHex), and streams that are not packed and are text. A stream that the
  file is cut off in is judged too, by its strings and the start of its data; packed data that merely stops
  there is no noise. Where nearly all the strings are noise, or nearly all the streams (sixteen to every one that is
  not), and the other kind has nothing that reads well, or more noise than that, the file is refused with
  `PdfFormatException`: the message says that the file is protected and cannot be opened without its
  trailer, with its password or without. Where none is noise, the file is read as the plain file it is, and
  so is a file in which no more of them are noise than are not, which is damage.
- Where that is not certain, the file opens, and a `TrailerRepaired` warning says that it may be protected
  with a password. That is so when most of its strings or streams are noise and some are not, when the
  strings are noise beside streams that read well or the other way round, and when one object is all the
  noise there is in the file, because damage does that to one object too. A date is noise with any byte that is not
  printable. A text counts as noise only when it has both control characters and bytes above the printable
  ones: a writer's own line break in a heading is none, and neither is a text that ends with a zero byte.
  Text that begins with the mark of Unicode is never noise, whatever follows the mark.
  Unicode text without its mark is none where every other byte is zero, as with Latin letters; Greek,
  Cyrillic or Asian text without the mark can get the warning. If the file is
  protected, its text and the data of its streams are noise. Refusing a good file is worse than a warning,
  so read the warnings of a file that was rebuilt before you use its text.
- In a small protected file chance can decide: about one in a hundred thousand of them gets the warning
  in place of the refusal, because a piece of its noise happens to read as text or as packed data.
- A protected file in which nothing can be judged opens without the warning: one that is cut off after a few
  objects, one whose only strings are a few characters long, or one whose streams are not packed and that
  has no date, document information or bookmark.
- Each warning has `IsRepair` and a `Kind` for your code to decide by, a `Message` for the log, and the
  `ObjectNumber` and the `Offset` in the file where they are known.
- A file is read as it is needed, so a warning can come after `Open`: when a page is drawn on, a form
  field is read or the pages are imported. Saving reads every object, so after `Save` the list is
  complete for what was saved. Saving copies the compressed data of a stream, the content of a page
  for one, without unpacking it: damage inside that data is found when something unpacks it, as
  drawing on the page does.
- With `Strict`, whatever would be a warning is thrown as `PdfFormatException`, with the same message,
  at the moment it is found. That can be in `Open`, or later: in `Save`, `ImportPages`,
  `CreateGraphics`, the first use of a page's `Graphics`, or `Flatten` of a form. So keep every call
  that reads from the file inside the `try`, not `Open` alone.
- What is saved after a repair is written anew and needs no repair. What could not be read is not in
  it.
- The content of a page (`/Contents`) has to be a stream or an array of streams. A page that names
  something else there, a number or a dictionary for one, is left without content, and an array loses
  its entries that are no streams. That is a warning of the kind `ObjectRepaired`, and `Strict` refuses
  the file. It is looked at when the page is drawn on (`CreateGraphics`, or its `Graphics`), imported,
  flattened as part of a form, or saved, not by `Open`: opening would have to read an object more for
  every page. Saving looks at it last of what it prepares, before anything is written. A page without
  `/Contents`, or with `null` there, is in order. So is `null` in an array, or a reference there to an
  object the file does not have, which is `null` by the rules of the format: such an entry is taken
  out of the array without a warning, in `Strict` too, because other programs complain about it in a
  file.
- A whole number is read as it is from -9,223,372,036,854,775,808 to 9,223,372,036,854,775,807, what 64
  bits hold. A real number, one with a decimal point, is read as it is up to 3403 followed by 35
  noughts either way, the largest that the format allows (ISO 32000-1, annex C): a box that is to hold
  everything is often written with the largest number that 32 bits hold,
  340282346638528859811704183484516925440.0. From 9,223,372,036,854,775,808 on, a real number is saved
  with a decimal point and all its digits, so that it stays a real number and is read back as the same
  one. Three things are not numbers of a PDF, and each is a warning of the kind `ObjectRepaired`, which
  `Strict` refuses: a whole number beyond 64 bits, which is read and saved as a real number; a number
  with an exponent, such as `1e30`, which is read as the number it stands for and saved without the
  exponent; and a real number beyond the limit, which is read as
  340282346638528859811704183484516925440, as is a number of the other two kinds that comes to more
  than the limit. So such a number is not read as nothing, and what was shown through a box or placed
  by a matrix is still shown. Only what is written as more than about 1.8 times 10 to the power of
  308, as `1e400` is, is read as 0, with the same kind of warning. Numbers in the content of a page are not read: the content is copied as it
  is.
- An object can be nothing but a reference to another object. NuxPdf follows 64 references one after
  the other: the one it was given and 63 such objects. An object that is the first of 64 such objects or
  more, or of some that lead round in a circle, is treated as null, with a warning of the kind
  `ObjectUnreadable`. It is found when something reads the object, and when the file is saved or its
  pages are imported. An object of this kind that leads somewhere stays what it is when the file is saved
  and when its pages are imported or merged, without a warning: viewers do not all follow it, so a page
  would show more, or less, than it did if the object it leads to were written in its place.
- A page's resources, the fonts and pictures its content names, have to be a dictionary. Where a page
  has a number, an array, `null` or a missing object there instead, it has none of its own: it takes
  those of the group of pages above it, or is saved with empty ones when there are none. This is not
  a warning.
- A warning is listed for the document that was being read when the damage was found. What
  `ImportPages` and `Merge` find while they read the pages of a damaged file is in the `Warnings` of
  that file, so read them there after the import: the list is not copied.
- A page keeps the mode of the file it came from, wherever the page is now. If that file was opened
  with `Strict`, damage that is found on the page later, when you draw on it in the new document for
  example, is thrown as `PdfFormatException`. If it was opened without `Strict`, the warning goes to
  the document the page is in when the damage is found, and its message names the page and the object.
- The list keeps the first 1,000 warnings, and then says how many more there were.
- `Decode()` on a stream gives its data unpacked. The codings that are unpacked are Flate
  (`FlateDecode`), LZW (`LZWDecode`, with `EarlyChange` 0 or 1), run-length, ASCII85 and hexadecimal,
  alone or one after another, and the row predictors of Flate and LZW are undone. A stream in another
  coding, such as a JPEG picture (`DCTDecode`) or a fax-coded scan, throws `PdfNotSupportedException`
  from `Decode()`; opening, saving, importing and merging never unpack such a stream and copy it as
  it is.
- LZW data that is damaged is treated as damaged Flate data is: what could be unpacked is used and
  a warning says so, or `Strict` refuses it. LZW data has no checksum, so data that stops without the
  code that ends it is reported as possibly cut short, even where all of it is there.
- A small file can hold compressed data that unpacks to gigabytes. `MaxDecodedSize` is the most that
  one stream of a file unpacks to, and the most that its object streams unpack to taken together:
  256 MB unless you set it, as in `new PdfOpenOptions { MaxDecodedSize = 16 * 1024 * 1024 }`. A file
  that goes over it is refused with `PdfFormatException`, with `Strict` or without, and unpacking
  stops at the limit. The message gives the limit and the object.
- The value of a form field can be such a stream. Those of one form that are read, by `Value` or `Flatten()`,
  may unpack to `MaxDecodedSize` taken together, or the call throws `PdfFormatException`.
- A file is also refused with `PdfFormatException` when its object streams are made so that reading them
  takes far more than their size: thousands of streams that share the same data, thousands of entries for
  one large object, a hundred thousand broken objects, or a kilobyte that holds 200 MB of objects. The same
  goes for a file without a table in which hundreds of strings have no end, so that each reaches to the end of
  the file. No real file comes near that.
- Its object streams may also hold no more than 4,194,304 values and four more for each byte of the file,
  taken together. A value is a number, a name, a string, a reference or an array, and a dictionary counts as
  three. Some hundred kilobytes can hold a hundred million of them, which would take gigabytes of memory. A
  file that goes over it is refused with `PdfFormatException`. With a `MaxDecodedSize` above 256 MB the first
  number grows in step with it.
  Where a protected file treats attachments in another way than its other streams, the values are read once more to
  find the attachments, when the first stream is read, and those count beside the ones that are kept.
- The table of a file may list 1,048,576 objects, or as many as the file has bytes if that is more. One that
  lists more is set aside, and the objects are found without it, as for any table that cannot be used.
- The pages of a file can share one list of annotations. Where they list more than 1,000,000 annotations and
  one more for each byte of the file, taken together, the file opens and can be saved, but what goes through
  the annotations of all pages is refused with `PdfFormatException`: importing its pages, drawing many of them
  on other pages, flattening its form, and saving it after a page was removed.
- Pages can share their content too, such as the background of a letter. What two pages have in common is read for
  them and is not unpacked again for the others, whatever stands beside it. That cannot be done for content that leaves
  something open, a text object for example. It is unpacked again for each page, up to 160 MB for a
  document and 64 KB more for each page that is read, and what unpacks to more than 20 times its size counts for up to
  eight times as much. After that `DrawPage` refuses such a page with `PdfNotSupportedException`, and drawing over one
  works with a warning that what you draw may be out of place. No page that was read before is refused.
- A page that `DrawPage` draws becomes a form with a copy of its content. The copies of what pages share may take
  4 GB, packed, for the pages of one document. Save a result that large to a file: `ToArray` holds no more than 2 GB, and NuxPdf
  opens no larger file. Beyond the 4 GB `DrawPage` throws `PdfNotSupportedException`. `ImportPages` copies the pages
  with one copy of what they share. Or draw them in parts, each from the document opened anew and into a document of its
  own, which you save before the next.
- Pages can also share one array of content streams. Going through such an array again for another page counts its
  entries, and more than 1,000,000 of them, and ten more for each page of the document, are refused with
  `PdfFormatException` when a page is drawn on or drawn on another.
- The settings for layers can say what layers are used for (`/AS`). The first 1,000,000 layers and characters of
  categories in them are read when pages are imported, and a warning says so when there is more.
- Messages do not quote what a protected file holds in packed form, what a node of its page tree says it is, or a date
  that cannot be read, so a program can log them. They do give the names of form fields, and the text of a default appearance (`/DA`) that cannot be read.
- `pdf.Form` is refused with `PdfFormatException` when the full names of the fields, each with the names of its
  parents, have more than 50 million characters together and 100 for each field: a file can give one long name
  to thousands of fields. So it is when the fields name the same places on the pages (`/Kids`) again and again,
  more than 100,000 times and 10 times for each field: each field would be drawn at each of them. The document
  can still be read, saved and imported.
- The limit is for the streams of a file that was opened, and stays with them when their pages are
  imported into another document. A stream your program makes itself, with `PdfStream.Create` or
  `new PdfStream(dictionary, data)`, belongs to no file and has no such limit: `Decode()` unpacks it
  whatever it unpacks to, up to the 2,147,483,591 bytes that one array holds. So do not put compressed
  bytes from someone you do not know into a stream of your own and unpack them. `PdfStream` is one of the
  low-level objects: see [Good to know](#good-to-know).
- Bytes before the header `%PDF-`, as when a web response was saved with its headers, are passed over
  when there are no more than 1,024 of them. That is a warning of the kind `HeaderMisplaced`. The
  places the file gives for its objects are then counted from the header, so the file is read by its
  own table as if those bytes were not there. A file that was written with those bytes counts from
  its first byte instead. NuxPdf reads the table both ways and takes the way that leads to more of
  the objects the table lists. When both lead to as many, as in a file that holds one table for each
  way, counting from the header wins. The warning says which of the two it was.
- A page has to say how large its sheet is, with a `/MediaBox`. A page that only says which part of
  the sheet is shown, with a `/CropBox`, gets that box as its `/MediaBox` too: the page looks as
  before, and the file that is saved has both. A page with neither gets the size of US Letter, 612 by
  792 points. Both are warnings of the kind `PageSizeAssumed`.
- A `/CropBox` can be larger than the sheet, or lie beside it in part. The page is then the part that
  both boxes have in common, as viewers show it: `Width`, `Height` and `Size` give that part, and what
  you draw is placed on it. Where the two have nothing in common, viewers show nothing or a line.
  NuxPdf then takes the whole sheet as the page, and the first `CreateGraphics` takes the `/CropBox`
  off it, so that what is drawn can be seen. That is a warning of the kind `PageSizeAssumed`, and with
  `Strict` the call throws `PdfFormatException`. Until then the page is saved with the boxes it had.
  A `/CropBox` without width or height comes off then too, without a warning.
- The content of a page can end in the middle of something: a changed coordinate system, a hidden
  layer, a text object, a path, a string or an inline image. It can also restore the graphics state
  more often than it saved it. NuxPdf ends what is open, so that what you draw over such a page comes out
  where you put it and the page keeps its look. Where content is damaged in the middle, for example by an
  array that has no end and operators after it, viewers read it differently or give the page up: what you
  draw can then be missing in one of them. For content that NuxPdf cannot read, a warning says that what
  you draw may be out of place.
- A page whose `/MediaBox` or `/CropBox` has a corner beyond 2,147,483,647 either way, or is wider or
  higher than that, cannot be drawn on as it is: what is drawn on a page cannot hold such a number.
  The format allows such a box, so the file opens without a warning, in `Strict` too, and a page that
  is only saved or imported keeps its boxes and is shown as it was. The first `CreateGraphics` for
  such a page, or the first use of its `Graphics`, gives it boxes that can be drawn on. Of the
  `/MediaBox`, the part within 1,073,741,823 of the origin either way is kept, so that the sheet is no
  wider or higher than the limit and what the page showed near the origin is still on it. Of one that
  lies beyond that altogether, the part within 2,147,483,647 either way is kept, where that can be
  drawn on, so a page out there shows what it showed. Any other is replaced by the `/CropBox`, where
  that can be drawn on, and else by the size of US Letter: what the page showed out there is then no
  longer on it. Until that first call `Width`, `Height` and `Size` are what the file gives, and
  afterwards the corrected ones: read the size after `CreateGraphics` to draw by it. A size that a
  program gives a page has to be at most 2,147,483,647 each way. So where the size of the file is
  wider or higher than that, `page.Size = page.Size` and `other.AddPage(page.Size)` throw
  `ArgumentOutOfRangeException` until that first call. Of such a `/CropBox`,
  the part that lies on the sheet is kept, as a viewer shows it; where no part does, the box is taken
  off the page. Each is a warning of the kind `PageSizeAssumed`, and with `Strict` the call throws
  `PdfFormatException` and changes nothing, also for such a page after it was imported into another
  document. So `CreateGraphics` does not throw
  `ArgumentOutOfRangeException` for what a file says.
- `PdfOpenOptions` also takes the password: `new PdfOpenOptions { Password = "secret", Strict = true }`.
  One options object can be used for any number of files. In a call to `Open` a bare `new()` is the
  options, as in `PdfDocument.Open(upload, new() { Strict = true })`, and a string is the password.
  That holds from C# 13 on, the default with .NET 9 and later. A project that sets an earlier
  language version gets the error CS0121 for the bare `new()`: write `new PdfOpenOptions { ... }`.
- `OpenAsync` takes the same options, for a stream or a path:
  `await PdfDocument.OpenAsync(upload, options, cancellationToken)`. Write the type out there,
  `new PdfOpenOptions { ... }`: a bare `new()` in that place is a cancellation token.

## Merge files that people upload

NuxPdf gets the bytes of an upload and not the name its sender gave it. An error or a warning about what
is in a file, a missing password or damage, does not say which file it was, also when you opened it by
its path. Open each file in a `try` of its own and put the name into your own message:

```csharp sample=MergeUploads
using NuxPdf;
using NuxPdf.Objects;

// The names and the bytes of the uploads, as your application received them.
string[] names = { "a.pdf", "cut-off.pdf", "protected.pdf" };
var uploads = names.Select(name => (Name: name, Content: File.ReadAllBytes(name)));

var package = new PdfDocument();
var problems = new List<string>();
foreach (var (name, content) in uploads)
{
    try
    {
        // Strict: a file that needs repair is refused. No stream may unpack to more than 128 MB.
        var file = PdfDocument.Open(content, new PdfOpenOptions { Strict = true, MaxDecodedSize = 128 << 20 });
        if (!file.Security.HasOwnerAccess)
        {
            problems.Add($"{name} is protected against changes.");
            continue;
        }
        // In all, 256 MB and a hundred times the size of the file.
        UnpackEverything(file, room: (256 << 20) + 100L * content.Length);
        package.ImportPages(file);
    }
    catch (PdfPasswordException)
    {
        problems.Add($"{name} needs a password.");
    }
    catch (PdfFormatException)
    {
        problems.Add($"{name} is damaged, is not a PDF, or unpacks to too much data.");
    }
    catch (PdfNotSupportedException)
    {
        problems.Add($"{name} uses protection or a feature NuxPdf cannot read.");
    }
}

// All or nothing: no file is written when an upload cannot be used.
if (problems.Count == 0)
{
    // Pages of a protected file are saved only after this, or after Security.Encrypt(...).
    package.Security.RemoveEncryption();
    package.Save("package.pdf");
}
foreach (string problem in problems) Console.WriteLine(problem);

// Importing copies compressed data as it is. Unpacking it first finds damage inside it.
// This looks at the low-level objects of the file, which can change in any version of NuxPdf.
#pragma warning disable NUXPDF001
static void UnpackEverything(PdfDocument file, long room)
{
    var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
    var waiting = new Stack<PdfObject>();
    waiting.Push(file.Trailer);
    while (waiting.TryPop(out var next))
    {
        var value = next.Resolve();
        if (!seen.Add(value)) continue;
        if (value is PdfStream stream)
        {
            waiting.Push(stream.Dictionary);
            // One filter, or several that are applied from first to last.
            var filter = stream.Dictionary.Get("Filter");
            var filters = (filter is PdfArray list ? list.Items.Select(item => item.Resolve()) : [filter!])
                .OfType<PdfName>().Select(name => name.Value).ToList();
            // NuxPdf does not unpack these: pictures, such as JPEG.
            if (filters.LastOrDefault() is "DCTDecode" or "DCT" or "JPXDecode" or "CCITTFaxDecode" or "CCF" or "JBIG2Decode") continue;
            // Compressed twice: it could unpack to much more than is counted here.
            if (filters.SkipLast(1).Any(name => name is "FlateDecode" or "Fl" or "LZWDecode" or "LZW" or "RunLengthDecode" or "RL"))
                throw new PdfFormatException("Data is compressed more than once.");
            room -= stream.Decode().Length;
            if (room < 0) throw new PdfFormatException("The file unpacks to too much data.");
        }
        if (value is PdfArray array)
            foreach (var item in array.Items) waiting.Push(item);
        if (value is PdfDictionary dictionary)
            foreach (var entry in dictionary.Entries) waiting.Push(entry.Value);
    }
}
```

For a sound file, one that lost its end and one with a password, it prints:

```text output=MergeUploads
cut-off.pdf is damaged, is not a PDF, or unpacks to too much data.
protected.pdf needs a password.
```

- Use `Strict` here. Without it a damaged file is repaired as far as that can be done, and what could
  not be read is missing from the merged file: a page can come out empty. The price is that some files
  are refused that a viewer opens without a word. To accept them, open such a file again without
  `Strict` and show its sender the `Warnings`.
- `Strict` finds damage when something reads it. `ImportPages` and `Save` copy the compressed data of
  a page without unpacking it, so damage in there would go into the merged file unseen.
  `UnpackEverything` finds data that does not unpack, at the price of the time that takes. It uses the
  low-level objects of the file, which the line with `NUXPDF001` allows: see [Good to know](#good-to-know).
- What is attached to an upload stays behind, as `PdfImportOptions.AttachedFiles` is false. Leave it so: nobody sees such a file on the pages. One in a note with
  a paper clip does come along with its page.
- `ImportPages` is inside the `try` as well. It reads what each page names as its content, and refuses
  a page that names something other than a stream or an array of streams.
- That is not a proof that a file is sound. Damage inside a JPEG picture, and inside the other
  kinds of picture that NuxPdf does not unpack, is not found. Neither is a mistake in what the content of a page says, such as
  an operator that cannot be drawn, a bracket that is never closed or a number out of all bounds:
  NuxPdf copies the content of a page and does not read it, so the mistake is then in the merged file
  too. A wrong word or number elsewhere can also be a mistake that no reading finds.
- A file of a few kilobytes can be made to unpack to many gigabytes, to keep your server busy. The sample
  stops at 128 MB for one stream, and for all of them at 256 MB and a hundred times the size of the
  file. A page scanned in color at 600 dots per inch is about 104 MB unpacked, and a file with many
  such pages is large itself. Many nearly empty pages that a program has turned into pictures are not,
  and can be refused: raise the numbers if you expect such files, and lower them if yours are small.
  Data that is compressed twice, which few programs write, is refused: it can grow on the way to a
  small result.
- Make the whole package before you save it. `Save(path)` makes the file in memory before it touches the
  path, so when an upload is refused no file is there, and one from before is as it was.
- To accept a protected file, pass its owner password. With the user password the file opens, and
  `ImportPages` throws `PdfPasswordException`.
- Some protected files open without any password, most of them without the owner's rights. The sample asks for
  `HasOwnerAccess` and refuses those. NuxPdf itself imports their pages where the file permits it: to accept them,
  ask whether `file.Security.Permissions` has `PdfPermissions.CopyContent` too.
- Pages of a protected file are saved only after you say how the merged file is to be protected. The
  sample saves it without protection. Call `Security.Encrypt(...)` there to protect it: see
  [Pages of a protected file](password-protection.md#pages-of-a-protected-file-in-another-document).
- Files of all versions of PDF can be merged, 2.0 among them. The merged file says it is PDF 1.7.

## Open asynchronously, as in a web application

```csharp sample=OpenAsynchronously
using NuxPdf;

// A stream that must be read asynchronously, such as an uploaded file in ASP.NET Core.
await using var upload = File.OpenRead("a.pdf");
try
{
    var pdf = await PdfDocument.OpenAsync(upload);
    Console.WriteLine($"The file has {pdf.Pages.Count} pages.");
}
catch (PdfFormatException)
{
    Console.WriteLine("The file is damaged, or it is not a PDF.");
}
```

It prints:

```text output=OpenAsynchronously
The file has 3 pages.
```

ASP.NET Core does not allow synchronous reads of a request body by default, so `Open(Request.Body)`
throws `InvalidOperationException` there. An uploaded `IFormFile` is different: ASP.NET Core has
buffered it before the action runs, so `Open(file.OpenReadStream())` works, and so does `OpenAsync`.

`PdfDocument.OpenAsync` reads the stream asynchronously to its end, then opens the bytes as `Open` does,
and throws the same exceptions. It takes a password or a `PdfOpenOptions`, a cancellation token, or
both, works on a stream
that cannot seek, and does not close the stream. `PdfDocument.OpenAsync("file.pdf")` reads a file in
the same way. Only the reading is asynchronous: the file is parsed after the read, on the thread the
read resumes on, usually a thread-pool thread. A file opened by its name, a `FileStream` and a
`MemoryStream` are read into one array of their length, so the file is in memory once. Every other
stream is read in chunks of 80 KB and then copied into one array, so for a moment it is in memory
twice. What such a stream says its length is, is not used, so a stream that claims more than it holds
cannot make `OpenAsync` allocate what it claims.

## Good to know

- A new form field is put on a page of a file with `page.AddField`: see [Make PDF forms](make-forms.md#a-field-at-a-fixed-place).
- Form fields come along with the pages they are shown on, and are renamed where two have one name: see
  [What comes along with imported pages](#what-comes-along-with-imported-pages).
- `Info` holds the title, the author and the other document information of a file. Many files say the
  same once more in their XMP metadata. When you change any of it in a file you opened, saving changes
  it in both places. The rest of the XMP is kept as it is. The statement that
  a file is PDF/A or PDF/UA goes when you change anything else, with a warning: see
  [A PDF/A file of somebody else](pdf-a.md#a-pdf-a-file-of-somebody-else).
  `Info` gives what the document information says, not what the XMP says. A document that you make with NuxPdf gets
  its XMP from `Info` on every save, unless you put XMP of your own in its `Catalog`: that is written as it is, and
  what you change in `Info` is not brought into it. Where its stream does not say what it is, saving adds
  `/Type /Metadata` and `/Subtype /XML`, without which other programs do not see it.
- To take a value out, set it to `null`: `pdf.Info.Author = null`. An empty text does the same to the
  old value. A value that you change or clear goes from every property of the XMP that repeats it: a title
  in other languages, the keywords among the subjects (`dc:subject`), the names that old files use. It goes
  too when only the XMP had it. Some files have their keywords in `dc:subject` alone:
  `pdf.Info.Keywords = null` then takes out all of `dc:subject`, and new
  keywords leave it as it is. What stays: entries of
  the document information that `Info` has no property for, properties that a producer made up, the history in
  the XMP, and the XMP of pictures and pages. Two things can keep an old value, and `pdf.Warnings` then has one
  of the kind `MetadataNotUpdated` that names what was changed: XMP that cannot be read, and
  [an XFA form](forms.md#a-form-that-is-also-an-xfa-form), which describes itself with the title and the author.
- Making a page smaller with `page.Size` hides what is outside the new size and does not remove it.
- Every save writes the modification date in both places: the date you set with
  `Info.ModificationDate`, or else the time of saving. With `Reproducible` on there is no time of
  saving: the file keeps the dates it has, in both places, and gets none it did not have, unless you set
  or clear one yourself. See [the same bytes every time](saving.md#the-same-bytes-every-time).
- XMP that cannot be read is never replaced and never dropped, and text is read in the encoding the file has
  it in: see [Text and metadata of a file](#text-and-metadata-of-a-file).
- Saving writes the whole file anew. Saving a PDF that was signed makes its signature invalid, whether anything was
  changed or not, and `pdf.Warnings` then has a warning of the kind `SignatureBroken`. The signature stays in the
  saved file, and a viewer says that it is not valid. To keep it valid, pass on the file as you received it, or add only [another signature](signing.md). The same
  warning tells of a signature that came with imported pages. A signature field that nobody has signed gives none. Usage rights,
  a signature that lets Adobe Reader offer more for a form, are taken out with a warning: see
  [A form with usage rights](forms.md#a-form-with-usage-rights).
- The low-level objects of a file are in the namespace `NuxPdf.Objects`, and `Trailer` and `Catalog` of a
  document, `Dictionary` of a page, a form field and a bookmark, and `Attributes` of a structure element
  give them. They can change in any version of NuxPdf. So naming one of these types, or using one of these
  properties, is the compiler error `NUXPDF001` until you write `#pragma warning disable NUXPDF001` above the
  code that does. Nothing else in NuxPdf
  needs them.
- To change a text through these objects, put a new string in its place. NuxPdf keeps the text of a string of a form
  that has 1,000 bytes or more, so one whose bytes are changed in place after it was read may be drawn as it was.
- `PdfPage.Dictionary` is the page's own dictionary, for what NuxPdf has no method for. NuxPdf names what
  it draws in the resources of the page (`/Resources`). Do not take a name out of them, or give it to another
  object, while content of the page uses it: that content then shows nothing, or the other object. What you
  draw afterwards is named anew, so it shows what you drew.
- Do not put an object of one document, such as the `Dictionary` of a page or a `PdfRef` out of it, into a
  dictionary or an array of another. Everything it leads to would be saved in the other file, pages and
  their text included, where no viewer shows it. `Save` notices an object of another PDF that was opened
  and throws `InvalidOperationException`. It does not notice an object that was made in memory, also in a
  document that was opened, and `ImportPages` does not notice either kind in the pages it copies. Copy
  pages with `ImportPages`.
- A dictionary or an array that holds itself, or a value that is inside 200 or more dictionaries and arrays,
  makes `Save` and `ImportPages` throw `InvalidOperationException`, which says where it is. To lead back to
  an object, make one `PdfRef` of it and put that in each place.
- `Get` of a dictionary gives the object itself and the indexer what is stored, which can be a `PdfRef`.
  `b["X"] = a["X"]` shares the object when what is stored there is a `PdfRef`. After
  `b["X"] = a.Get("X")` a stream is still saved once and shared; a dictionary or an array is written in
  both places, and is two objects in the saved file.
- Make a new `PdfDocument` for each request. To use one PDF as a template many times, keep its bytes
  and open them each time.

### Is a file tagged?

A question that NuxPdf has no property for can be answered by the low-level objects:

```csharp sample=IsItTagged
using NuxPdf;

#pragma warning disable NUXPDF001
var pdf = PdfDocument.Open("chapters.pdf");

// The catalog of a tagged file leads to the tree of its tags.
bool tagged = pdf.Catalog.GetDict("StructTreeRoot") is not null;
Console.WriteLine(tagged ? "The file is tagged." : "The file is not tagged.");
```

A `PdfDictionary` has `Get`, `GetDict`, `GetArray`, `GetName`, `GetNumber` and `GetText`, each with the name of an
entry without its slash. They give `null` when the entry is not there or is of another kind. `Entries` has them all.

## Text and metadata of a file

Names in a file, such as those of its fonts, images and form states, keep the bytes they had through
open and save, whatever encoding the producer used. A byte that is not a plain printable character may
be written in its escaped form, `#E9` for the byte E9, which is the same name. A name that is UTF-8
reads as that text. In a name that is not, each byte that is not UTF-8 shows in the object model as one
character from U+DC80 to U+DCFF: good for comparing and for writing back, not for showing to a person.

Text in a file, such as its title, the names and values of its form fields, the titles of its
bookmarks and the text of its annotations, is read in the encoding it is stored in: UTF-16 or UTF-8
where the text starts with the mark of one, and PDFDocEncoding otherwise, with the characters that
encoding has where it differs from Latin-1: dashes, the bullet, curly quotes, the euro sign and some
letters and accents. A byte that PDFDocEncoding has no character for reads as the character with the
same number. A language tag inside UTF-16 text is not part of what is read. Text that is not changed is
written back with the bytes it had. Text that you set is written one byte for each character where
that reads the same in PDFDocEncoding and in Latin-1, and as UTF-16 otherwise.

XMP that cannot be read is never replaced and never dropped. It is written back exactly as it was:
the document information gets the new values and the XMP does not, so the two may then disagree, and
nothing in the packet is lost. That holds for XMP that is not well-formed XML, that has a document type
declaration or no RDF, whose elements are nested more than 100 deep, or that says it is in another
encoding than it is in. Zero bytes or white space after the end of the packet do not make it
unreadable: they are kept, and the XMP is changed like any other. A byte that is not UTF-8, in XMP that
is UTF-8 otherwise, does not make it unreadable where it stands in the text of an element, in the value
of an attribute or in a comment: the XMP is changed and that byte stays as it is. Where such a byte
stands in the name of an element or an attribute, or outside the outermost element, in the padding or
at the very end, the XMP is not well-formed and is written back as it was. XMP that is marked as
read-only (`end="r"`) is changed like any other and keeps the marker, which is meant for programs that
change a packet in place.

A control character other than tab and the line ends cannot be written in XML, so a value that has one
is in the XMP without it. Half of a surrogate pair in a value that you set is written as U+FFFD, in the
document information and in the XMP.

## Not supported

- Turning a page into a picture. To read its text, see [Read the text of a PDF](read-text.md).
- Changing text that is on a page already. Make the document again from its data. In simple files a program can change it
  with the [low-level objects](#good-to-know), which can change in any version.
- Replacing a picture. One drawn over it hides the old one, which is still in the file. `g.DrawImage(image, x, y, width)`,
  without a height, keeps the proportions of the new one.
- Files larger than 2 GB.
