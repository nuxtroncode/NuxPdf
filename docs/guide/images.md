---
title: Images
description: Put PNG, JPEG and SVG images in a document, from a file, a stream or bytes, with the description a screen reader needs.
order: 50
---

# Images

## Images in a document

```csharp sample=ImagesInADocument
using NuxPdf;
using NuxPdf.Layout;

var doc = new Document { Title = "Images" };
var section = doc.AddSection();

// PNG, JPEG or SVG. The height follows from the width.
var logo = PdfImage.FromFile("logo.png");
section.AddImage(logo, width: 150, altText: "Tillerby Traders logo");

var harbour = PdfImage.FromFile("photo.jpg");
var photo = section.AddImage(harbour, width: 300, altText: "The harbour at sunrise");
photo.Alignment = TextAlignment.Center;
photo.SpaceBefore = 12;

doc.Save("images.pdf");
```

- PNG, JPEG and [SVG](#svg-images) are read. PNG transparency is kept, and a photo is turned upright when the camera
  recorded that it was held sideways.
- `width` is in points and the height follows from it. A `width` wider than the space there is is made
  to fit, and the height follows.
- Without a width the image has the size its file asks for: 600 pixels at 300 to the inch are 2 inches.
  Where the file states no resolution, it is shown at 96 pixels to the inch. It is never wider than the
  space there is.
- The resolution is read from the `pHYs` chunk of a PNG file, and from the JFIF or else the Exif data of
  a JPEG file. A file that gives only the shape of its pixels states no resolution, and neither does Exif
  data with 72 to the inch, which is what cameras write when they do not know. A resolution below 10 or
  above 10,000 to the inch is not used, nor one that is more than four times as much one way as the
  other. Many programs write 72 or 96 to the inch without thinking, so give a `width` where the size
  matters.
- Where a file states another resolution across than down, as a fax does, the image gets the shape it is
  meant to have, with a width or without one. When a photo is turned upright, its resolution is turned
  with it: what the file states across then counts down.
- In the text and in a table cell, an image that would end below the bottom margin even on a page
  of its own, between the header and the footer, is made smaller, in proportion, so that the image
  itself is above that margin. In a cell, the cell padding above the image counts; the padding
  beneath it may run over. Where a page leaves less than 36 points for the image, it keeps its size.
  Header rows that a table repeats are not counted for an image with a `width`; one without a width
  leaves room for them, as the next point says. This is in the PDF; an RTF file keeps the height
  that follows from the width. In a text frame, a header or a footer the image keeps its size, also
  where it runs off the paper: give it a smaller `width` there.
- An image added without a `width` also leaves room for what has to be on its page with it, where it
  could otherwise never be on one page with that: the headings above it, a paragraph with
  `KeepWithNext` above it such as a caption, the space or rule between them, and in a table the header
  rows that are repeated above its row, with the cell padding beneath it. So a heading is not left
  alone on the page before a picture that fills a page. The image gives up a quarter of its height at
  most; where more would have to go, it keeps its size and the heading stays on the page before. An
  image with a `width` is never made smaller for this, nor is one that fits on a page with its heading:
  that moves to the next page with the heading. This too is in the PDF only, and the tag of the image
  has the size that is drawn.
- An image has no `KeepWithNext`. To keep a caption beneath a picture on its page, add both to `section.AddKeepTogether()`
  and give the picture a `width` that leaves the room: see [Keep blocks on one page](page-setup.md#start-a-new-page-and-keep-blocks-on-one-page).
- Not kept with a picture: a heading above a table whose first row holds it. Give such a picture a `width` that leaves the room.
- `altText` is what a screen reader says in place of the picture. Leave it out only for decoration, and give `""` for that in a document saved as [PDF/UA](accessibility.md#save-as-pdf-ua).
- `AddImage` returns the image block, which has `Alignment`, `SpaceBefore` and `SpaceAfter`.

## From bytes or a stream

```csharp sample=ImagesFromBytes
using NuxPdf;
using NuxPdf.Layout;

// From a database, an upload or a web request.
// For a stream there is PdfImage.FromStream.
byte[] data = File.ReadAllBytes("logo.png");
var image = PdfImage.FromBytes(data);

var doc = new Document { Title = "Letter" };
doc.PageSetup.Size = new PageSize(612, 396);    // half a Letter sheet
var section = doc.AddSection();
section.Header.AddImage(image, width: 90, altText: "Tillerby Traders logo");
section.AddParagraph("Dear Rosa Winter,");
section.AddParagraph("The new brochure is ready. Its cover shows our mark, as this letter does: one image can be used many times, and it is stored once.");
section.AddParagraph("Kind regards");
section.AddImage(image, width: 80, altText: "Tillerby Traders logo");

doc.Save("letter.pdf");
```

Load an image once and keep the `PdfImage`. It can be used on any number of pages and in any number
of documents, and by several requests at the same time. Documents that you make with it and then
[merge](existing-pdfs.md#merge-documents-you-just-made) store it once.

## SVG images

A logo, an icon or a diagram in an SVG file goes wherever a photo goes, with the same calls. It is drawn as shapes, so it is
sharp at every size and on paper, and its text can be searched and copied.

```csharp sample=AnSvgImage
using NuxPdf;
using NuxPdf.Layout;

// The fonts for the text in the drawing, by the names that the drawing gives.
var fonts = new PdfFontCollection().AddFolder("fonts");
var plan = PdfImage.FromFile("plan.svg", new PdfImageOptions { Fonts = fonts });
var logo = PdfImage.FromFile("logo.svg");

var doc = new Document { Title = "Our new office" };
var section = doc.AddSection();
section.Header.AddImage(logo, width: 80, altText: "Tillerby Traders logo");
section.AddImage(plan, width: 400, altText: "Plan: the archive on the left, the office with three desks on the right");

doc.Save("office.pdf");
// Says it when a drawing has something in it that NuxPdf leaves out.
foreach (var warning in doc.Warnings) Console.WriteLine(warning.Message);
```

- **What is drawn:** shapes and paths, colors, a color behind the image, opacity, outlines with dashes, measured with `pathLength` too, as in ring charts, linear and radial gradients, groups, symbols and
  parts that are used again, areas that are cut out (`clipPath`), masks, text with `tspan`, JPEG and PNG images that are inside the file,
  transformations in an attribute or a style, around a `transform-origin` too, and style sheets inside the file whose rules ask for an element, a class or an id, in `@layer` and in
  `@media` for a screen with light colors as well: the image looks as in a browser, and not as it says for `print`.
- **What is left out:** shadows, blur and other effects (`filter`), patterns, arrowheads and other markers, blend modes, gradients that repeat, animation, parts of a web page (`foreignObject`),
  such as the labels of some diagram programs, for which the plain text that the file has for other programs is drawn, often cut off with "...",
  anything but a color behind the image (`background`), outlines that do not grow with the image (`vector-effect`), transformations in space, dashes too small to be seen, colors mixed in `linearRGB`,
  values that are variables or have to be worked out (`var`, `calc`), colors given in another way than by a name, `#`, `rgb` or `hsl`, other rules of a style sheet, and everything in another file.
- **Left out in text:** a line under or through it, small capitals, shadows of letters, letters that are narrowed or stretched, moved up or down, or turned one by one, and text along a line, from top to bottom, or
  with `direction`. A gradient in letters becomes one color. An outline of letters is left out too; letters that have only an outline are filled with its color.
- **One language:** where parts are for different languages (`systemLanguage`), the one for all languages is drawn, or else the English one.
- The rest of the image is drawn, and one warning for it names all that is left out, a setting that NuxPdf does not know included: `ImageIncomplete` in `doc.Warnings`, or in
  `pdf.Warnings` for `page.Graphics.DrawImage`. Look at the page then. Where something is missing, save the image without it, or as PNG at the size
  you need.
- **Without a `width` it has the size of its file**: `width` and `height`, or else the `viewBox`, at 96 pixels to the inch. A file with neither is refused.
- **Text needs its font.** Give the fonts as above; they are found by the name that the file gives. Without it, Arimo, Tinos or Cousine is used, which are as wide as
  Arial, Times New Roman and Courier New, and the warning names a font that was replaced by another. Text that names no font is in Tinos, which has serifs, as in browsers. A drawing program can turn text into paths: then no font is needed, and the text cannot be searched.
- `MaxImageResolution`, which makes [photos smaller](#make-photos-smaller), leaves the photos inside an SVG file as they are. Make them smaller before they are put into it.
- **Load an image once** and use it as often as you like: it is in the PDF once, and each loading takes time and memory anew. [Merging](existing-pdfs.md#merge-documents-you-just-made) keeps an image with text in it once for each document.
- PDF/A and PDF/UA take it, with an `altText`. A title inside the file is not used for that.
- An RTF file has the `altText` in place of the image.
- Programs differ in small ways: how much a colored mask lets through, how thin lines are smoothed, and what they make of rare files, such as an `svg` in the image that has a `clip-path` of its own.

An SVG file from a stranger can be made to do harm. Nothing outside the file is opened, neither a file nor an address on the network, and
no script runs. Entities (`&name;`) are not read, and a file that uses them is refused: some older drawing programs write such files, so save it as plain SVG. Fixed limits
bound the work: a file of 16 MB, 200,000 elements, 100 of them inside one another, 16 groups inside one another that are cut out, faded or masked,
50 images inside the file, and 200,000 shapes and 500,000 lines and curves on the page, where a part that is used ten times counts ten times. A fade, a mask or a gradient counts for several shapes.
Beyond a limit, `PdfNotSupportedException` says which; only of images inside the file, the first 50 are drawn and the warning names the others. The answer for a file is the same on every thread: where the stack of yours is too small for it, NuxPdf reads it on a thread of its own. Only in a browser, which has no other threads, the same exception tells of that. The slowest file found so far, made for the purpose, took about 2 seconds of processor time on a server
to load, draw and save. That is a measurement, not a promise. On a server, reckon with memory too: files of 15 MB, made for the purpose, took a program up to 800 MB while they
were loaded, and a small file can take more than a hundred times its size, so a service that takes files from strangers should limit their size and how many it loads at once. `MaxPixels` and `MaxDecodedSize`, which [the section about images you do not trust](#an-image-you-do-not-trust)
explains, are for the images inside the file, all of them together.

## Make photos smaller

A photo of a phone has 12 to 48 million pixels and takes several megabytes. Shown a few inches wide, most of that cannot be seen, on a screen or on
paper. Say how fine the pictures have to be, in dots per inch, and NuxPdf makes the finer ones smaller when it saves:

```csharp sample=SmallerPhotos
using NuxPdf;
using NuxPdf.Layout;

// Photos of a phone are far finer than paper or a screen can show.
var doc = new Document { Title = "Site visit", MaxImageResolution = 200 };
doc.PageSetup.Size = new PageSize(612, 396);    // half a Letter sheet
var section = doc.AddSection();
section.AddHeading("Site visit");
section.AddParagraph("The harbour on 12 March 2027, at half past six in the morning, before the first boats left.");
section.AddImage(PdfImage.FromFile("site.jpg"), width: 220, altText: "The harbour at sunrise");

doc.Save("site-visit.pdf");

// A damaged photo is in the file as it was given, and a warning says so.
foreach (var warning in doc.Warnings) Console.WriteLine(warning.Message);
```

- **150 to 200 suits photos in reports and letters, on a screen and an office printer, 300 a printing press.**
- **Leave it unset, or set it much higher, where the reader has to zoom in:** the photos of an inspection, a claim or a piece of evidence, drawings and screenshots. What is taken out cannot be
  brought back from the PDF. It holds for the whole document. Tell whoever gets the document that its photos were made smaller.
- Below 36 it throws `ArgumentOutOfRangeException`. Without the setting, which
  is the default, every picture is in the file as it was given.
- What counts is the size a picture is shown in, also where the drawing is scaled or a page is drawn on another. A picture that is shown several times is in the
  file once, fine enough for the largest.
- For pages that you draw yourself there is the same setting: `pdf.MaxImageResolution = 200`. A document made with `PdfDocument.Merge` has it where all its parts have the same.
- The `PdfImage` does not change. The document can be saved again with another value.

| Picture | What happens |
|---|---|
| A JPEG photo, in color or grey | Made smaller, and compressed again with a quality of 85 of 100. Its [colors](#colors-of-a-photo) are as before, and a photo that the camera turned is shown upright as before |
| A PNG picture of 8 bits a channel, without transparency | Made smaller. It stays a picture without loss and is not made a JPEG, which would blur a screenshot |
| CMYK, the inks of a printing press | Stays as it is |
| A PNG picture with transparency, a palette, 16 bits a channel or fewer than 8 | Stays as it is |
| A picture of fewer than 100,000 bytes, or with less than a quarter too many dots each way | Stays as it is: there is little to gain, and compressing a photo again costs it a little each time |
| A picture that would not take fewer bytes | Stays as it is |
| A damaged photo | Stays as it is, with a warning of the kind `ImageIncomplete` |
| An SVG image | Stays as it is: shapes have no dots, and photos that are inside the file are not made smaller |
| A picture of a PDF that you opened | Stays as it is |
| A picture in an RTF file (`SaveRtf`) | Stays as it is, whatever is set |

The warning of a damaged photo is in `doc.Warnings` after `doc.Save` and `doc.ToArray`, with the picture's block as its `Source`. After `doc.Render()`, and for a document that you draw, it is in `pdf.Warnings`
once that is saved.

It takes time when the document is saved, for each picture. On a server that is moments for a large photo, and a few seconds for the first one after the program starts or for a very large one
in several scans (progressive). In a browser, or where the processor has no vector instructions, it takes many times as long: try it there with photos as large as yours.

A photo in one scan, as cameras write it, is read piece by piece, with little memory. One in several scans takes about 3 bytes for each of its pixels while it is read, which is 150 MB for 48 million pixels.
The photos of a document are read one after the other and share that memory, so ten of them take about as much as one, besides their files. Documents that are saved at the same time each take their own,
and after a save .NET frees the memory when it next cleans up.
A photo that would take more than 160 MB, or has more than 50 scans, stays as it is, and the same warning says why.

## Colors of a photo

The colors of a picture are taken as sRGB, the colors of most screens. A color profile that a photo brings is not used by a viewer: its bytes stay in the JPEG picture, and the PDF does not
refer to them. For most photos that makes no difference. A photo in a wider color space, such as Display P3 of many phones, can look a little less strong than on the phone. Where that matters, save
the photo as sRGB with an image program first. It is the same with `MaxImageResolution` and without.

## What a picture's file holds beside the picture

A photo's file can say where and when it was taken, with which camera, and by whom. None of that goes into the
document: only the picture does, in a PDF and in an RTF file.

- Left out of a JPEG file: Exif data (the place, the time, the camera, a description), XMP and IPTC data,
  comments, what other programs keep in it, previews, further pictures, and everything after the end of the picture.
- Left out of a PNG file: texts, the time, Exif and XMP data, the further pictures of an animation, and
  everything after the end of the picture.
- **That includes a copyright note and the name of the photographer.** Where they have to be in the document,
  write them in the text, or beneath the picture.
- The visible picture is unchanged. A JPEG picture is not decoded and not compressed again, unless you ask for [smaller photos](#make-photos-smaller). The direction
  and the resolution are read from the file first, so a photo is still turned upright. In an RTF file, a
  JPEG picture still says which way up it is.
- The bytes of a colour profile stay in a JPEG picture, and in the PNG file of an RTF document. A PDF does not use
  them: see [Colors of a photo](#colors-of-a-photo). A profile can name the device or the program it was made for.
- A damaged JPEG file is the exception. What cameras and programs do beyond the rules is no damage here: bytes of 0
  behind a part, a length that is two too short, a picture without its end. But where a part gives a wrong
  length and covers what is needed to show the picture, or where the file goes on with something unknown,
  that part and everything behind it can go in as they are, with what is hidden in them, so that no
  picture is lost. A part that stands behind the data of the picture, or within it, stays too where other bytes than 0
  follow it, and so do bytes that belong to no part, behind a table or within the data. Where that
  matters, open such a photo in an image program and save it again.
- In a damaged JPEG file, bytes of the picture that stand behind something that looks like the start of a part can be
  left out, and an end can be written where there was none. An undamaged picture is never cut.
- In an RTF file, bytes that a program put behind the picture's data within a data chunk of a PNG file stay.
- What is seen in the picture is not looked at, such as a name on a sign.
- This is about pictures you add. A PDF that exists keeps its pictures as they are: see
  [Before you pass a file on](existing-pdfs.md#before-you-pass-a-file-on).

To place an image at an exact position on a page, see [Drawing on a page](drawing.md). To put an image
beside text, use [`AddSideBySide`](tables.md#side-by-side-without-a-table).

## An image you do not trust

An image file says in its header how large the picture is, and a small file can claim, or hold, a very
large one. `FromFile`, `FromStream` and `FromBytes` take limits for that:

```csharp sample=AnImageYouDoNotTrust
using NuxPdf;
using NuxPdf.Layout;

// What this application takes from people it does not know: pictures of up to 8 million
// pixels, and 32 MB when decoded, which is that many pixels in colour with transparency.
// Without limits of your own, NuxPdf allows 100 million pixels and 128 MB.
var limits = new PdfImageOptions { MaxPixels = 8_000_000, MaxDecodedSize = 32 * 1024 * 1024 };
try
{
    var image = PdfImage.FromFile("upload.png", limits);
    Console.WriteLine($"The image is {image.PixelWidth} by {image.PixelHeight} pixels.");
}
catch (PdfNotSupportedException e)
{
    // Not a PNG, JPEG or SVG image, damaged, or beyond a limit. The message says which.
    Console.WriteLine(e.Message);
}
```

For a file of a hundred bytes whose header claims 30,000 by 30,000 pixels, it prints:

```text output=AnImageYouDoNotTrust
The image claims to be 30,000 by 30,000 pixels, 900,000,000 in all. Images of more than 8,000,000 pixels are not loaded. Raise PdfImageOptions.MaxPixels if this image is one you trust.
```

- A file that is not a PNG, JPEG or SVG image, that is damaged, or that is beyond a limit throws a
  `PdfNotSupportedException` when it is loaded. The message says what was found and, for a limit, which
  property to raise. An image that loads does not fail later, when it is drawn or the document is saved.
- The limits, and what they are when you give none (`PdfImageOptions.Default`):

  | Property | Default | What it counts |
  |---|---|---|
  | `MaxPixels` | 100,000,000 pixels | Width times height. |
  | `MaxDecodedSize` | 134,217,728 bytes (128 MB) | A PNG image when it is decoded: its rows as the file stores them, or its samples as they go into the PDF, whichever is more. |

  Both are checked against the header of the file, before anything is decoded. A megabyte is
  1,048,576 bytes, here and in the messages. `FromStream` stops reading as soon as the header is beyond a limit, or the
  first bytes are not those of an image that NuxPdf reads.

  No limit is on the length of the file itself: behind a sound header, `FromStream` reads up to 2 GB, and holds them.
  A service that takes files from strangers should bound the size of an upload, as web servers do.

  100 million pixels are more than a sheet of A3 paper scanned at 600 dots per inch (70 million) and
  than most photos (12 to 100 million). 128 MB are the colour scan of an A4 sheet at 600 dots per inch
  (100 MB), the grey scan of an A3 sheet (66 MB), or a colour picture of 44 million pixels. Larger
  pictures need a limit raised: the colour scan of an A3 sheet at 600 dots per inch is 199 MB when
  decoded, and a colour PNG photo of 48 million pixels is 137 MB.
- **Only photos and scans:** `new PdfImageOptions { AllowSvg = false }` takes JPEG and PNG images and refuses an SVG image. What a file is shows in its first bytes and not in
  its name, so without it an SVG image that is called `photo.jpg` is loaded and drawn too.
- To allow more, or less, pass limits of your own:
  `PdfImage.FromFile(path, new PdfImageOptions { MaxPixels = 250_000_000, MaxDecodedSize = 1024 * 1024 * 1024 })`.
  A property you leave out keeps the value above. Limits cannot be changed once they are made, so one
  object can be kept and shared.
- Three limits are fixed. No side of an image is longer than 1,000,000 pixels. A PNG image of more than
  2,000,000,000 bytes when decoded cannot be put into a PDF. And a file cannot claim more than its
  data can hold: compressed PNG data expands to 1,032 times its length at most, and a JPEG file holds
  1,024 pixels at most for each of its bytes. A file that claims more is refused as cut short, before
  anything is read for the picture.
- Which PNG images are cheap to load: a grey picture of 1 to 8 bits or an RGB picture of 8 bits a channel
  that has no transparency channel and is not interlaced. Its compressed data goes into the PDF as the file
  has it, after one pass that checks it: the checksum of every data chunk, the filter of every row, that the
  data holds exactly the picture, and that nothing follows it. The cost goes with the file and not with the
  picture: files of 140 KB to 1 MB that hold pictures as large as the default limits allow each loaded in
  0.02 to 0.05 seconds of processor time on one laptop PC. The limits count such a picture as they count
  every other.
- Such a picture, when it is small (its rows are 256 KB or less in all), and one of up to 16 MB whose file is
  poorly compressed or at most an eighth of its rows, is compressed again, and the shorter data is kept. So
  such a picture takes no more room in the PDF than in its file. The file of a megabyte that was made to cost
  the most that way, and does not say that it was compressed quickly, took 0.77 seconds and 40 MB; for one
  that says so, see the next point.
- A PNG file says how hard its compressor tried. One that says "quickly", which a file that is not compressed
  says too, is looked at more closely: rows from four places, where the file is longest for its rows, are
  compressed to see, and where that gains more than a tenth the picture is compressed again. That is done for
  rows of up to 256 KB each, which is colour up to about 87,000 pixels wide, in a picture of up to 16 MB or
  of up to 128 times its file. So a page of text or a wide plot that a program saved quickly comes out much
  smaller, though not always as small as when it is saved well, and takes as long to load as a picture that is
  compressed again: a colour page of text of A4 at 300 dots per inch, in a file of 280 KB, came to 131 KB and took 0.04
  seconds in place of 0.001 on one server. A file
  of a megabyte that says "quickly" can so have a picture as large as the default limits allow compressed
  again, at the cost the table below gives for the slowest picture.
- Such a picture with one transparent colour also gets its opacity made and compressed, a byte for each pixel.
- Such a picture whose data is not in order in one of those ways is read as every other PNG image is, at the
  cost the table below gives. So a file from a stranger can always cost that much.
- A PNG image with a palette that gives no colour an opacity, and that is not interlaced, is read as every other
  PNG image is, at the cost of the table below. Its own data goes into the PDF where that is shorter than what
  was made. A colour that the file's palette does not have is black.
- What every other PNG image costs: one with a transparency channel, with a palette that has opacity, of 16
  bits, or interlaced. It is decoded a few rows at a time and compressed again for the PDF, and compressed data
  is never expanded beyond what the header says the picture has. A small file can hold a large picture. The
  limits bound how many pixels and how much memory one picture may take, and with them the time. Every sample
  of the picture is compressed once at a quick setting, and a second time, more thoroughly, only when the
  first pass has shown that the picture compresses to three eighths of its size or less. The colours of a
  picture with a transparency channel or 16 bits a channel that did not compress so far, and that is not
  interlaced, are compressed a second time another way: each row with the filter its file gave it, when a
  trial on a 16th of the rows, 256 KB at most, says that this gains a tenth. The shorter of the two is
  kept, and no sample is compressed more than twice. The first result is held meanwhile, and the second
  beside it in what is left of one and a quarter times the decoded picture, or in 8 MB where that is more:
  so loading such a picture can hold up to 8 MB more than one and a quarter times its decoded size. These are
  measurements of PNG files of 65 KB to 500 KB, made as large as the limits allow, on one laptop PC of 2022,
  which used one of its cores. They are measurements, not a promise:

  | | With the default limits | With `MaxPixels = 8_000_000` and `MaxDecodedSize` of 32 MB, as in the example |
  |---|---|---|
  | Time to load a picture of noise: with transparency, interlaced | about 2.5 to 3.5 seconds | about 0.5 to 1 second |
  | Time to load the slowest picture found so far | about 7 to 8.5 seconds | about 1.5 seconds |
  | Memory allocated while a picture of noise loads | 159 MB | 37 MB |
  | Memory the image of noise holds afterwards, which is its size in the PDF | 128 MB | 30 MB |

  The slowest picture found so far was made for the purpose, and is not known to be the slowest there can
  be. It allocates up to twice as much as the noise over the whole load, 333 MB at the default limits.
  Loading cannot be cancelled once it has started. An ordinary picture takes far less: a blank page of 45
  million pixels, in a file of 130 KB, loads in about a tenth of a second and 1 MB.
- Some pictures take more room in the PDF than they need, as the next two points say.
- A photo in a PNG file with a transparency channel or 16 bits a channel takes about the room its file
  takes, or would take at 8 bits: a photo of 1000 by 700 pixels with a transparency channel, a file of 1.23 MB,
  took 1.01 MB for its colours, and 1.76 MB before. It loads in about one and a half times the time it took
  before, and in about twice with 16 bits or an opacity that compresses poorly. Such a picture still takes
  up to twice the room it could when its file is interlaced or was saved without row filters, when it is a
  screenshot or a page with a photo in it, which compresses to three eighths as it is, when its colours
  are 64 KB or less, or when it has more than about 4 million pixels and an opacity that compresses
  poorly, which leaves no room for the second result. Save a photo
  as JPEG, or as a PNG file of 8 bits a channel without transparency.
- A picture whose file was compressed at a quick setting and does not say so can be kept at that size: a
  page of text of more than 16 MB whose file is under a 32nd of its rows, a picture whose rows are longer than
  about 85 KB, which is colour wider than about 29,000 pixels, and one that is not alike all over. So is
  any picture whose rows are longer than 256 KB, unless its file is at most an eighth of its rows, and one
  that would be a tenth smaller at most. Save the file at your program's usual or best compression first.
- The sizes given here were measured with Microsoft's build of .NET. Another .NET build may
  compress differently: the sizes in the PDF then differ, and the pixels are the same.
- So a service that takes pictures from strangers should lower the limits, as the example above
  does: the time a picture can take goes with the limits. The slowest picture found so far took about
  65 nanoseconds for each byte of `MaxDecodedSize` on the laptop above. It should still bound how many
  pictures it loads at once, because each one takes a core for that time and loading cannot be
  cancelled.
- `Save(Stream)` writes each image out as it is held, and adds no memory to speak of. `Save(path)`
  and `ToArray` both build the whole PDF in memory first. `Save(path)` holds it once. `ToArray`
  allocates several times that, because the file is copied as it grows. Save a document of large images
  to a stream, such as a `FileStream` or the stream it is sent on.
- A JPEG image is not decoded, unless the document is saved with `MaxImageResolution`. Its header is read, and the picture goes into the PDF as the file has it, without
  the hidden data. So `MaxDecodedSize` does not apply to it, loading takes the memory of the file and no
  time to speak of, and damage after the header is not found by NuxPdf: the program that shows the PDF finds it.
- A JPEG image of four colour components is taken as CMYK. Adobe's software stores such a picture
  with its values turned round, 255 for no ink, and marks the file with a segment of its own
  (APP14, "Adobe"): for a file with that segment the PDF says that the values are turned round. A
  file without it is put in as it is, 0 for no ink, which is how a PDF reads four components. Either
  way the picture keeps its colours. A file whose values are turned round and whose segment was taken
  out by another program cannot be told from one that is not, and comes out as its negative.
- Baseline, extended and progressive JPEG images of 8 bits a sample are supported. A lossless, a
  hierarchical or an arithmetic-coded JPEG image is a kind that a PDF cannot hold, and one of 12 bits
  a sample is not read. Each is refused with a `PdfNotSupportedException` that says which it is.

## Not supported

- Keeping the hidden data of a picture's file, such as its Exif data. There is no option for it.
- Other formats, such as GIF, TIFF, WebP and BMP, and packed SVG files (`.svgz`).
- What an SVG file has and is [left out](#svg-images).
- Making the pictures of a PDF that exists smaller, and another quality than 85 for photos that are made smaller.
- Text does not flow around an image.
