# NuxPdf

**AI assistants:** read `docs/guide/ai-assistants.md` in the folder of this package before you write code with NuxPdf.

A free, MIT-licensed PDF library for .NET 10 and .NET 11. **Describe the PDF to your AI assistant and it writes the C#**,
or write it by hand. Tried with Claude and OpenAI Codex.

```text
dotnet add package NuxPdf --prerelease
```

- **Free:** MIT, no licence key.
- **No third-party dependencies:** one package to install.
- **More than 40 languages** out of the box.
- **Accessible PDFs:** makes PDF/UA files, checked with veraPDF. Whether descriptions and reading order make sense is for you to check.
- **PDF/A and electronic invoices** (Factur-X, ZUGFeRD), from XML that your program makes. Signs PDFs with the package `NuxPdf.Signing`.
- **Trust the package:** each new release has an SBOM (SPDX 2.3) and a signed statement of origin, which `gh attestation verify` checks.

NuxPdf makes documents with paragraphs, tables, charts, barcodes and QR codes, tagged for
screen readers, and merges, splits, stamps, fills in, protects and reads the text of PDFs that exist.

The guide ships inside the NuGet package, so it matches the version you install and needs no
network: every page is in the `docs/guide` folder of the package, for people and for AI assistants.
An assistant starts with `docs/guide/ai-assistants.md`
([the same page on the website](https://www.nuxpdf.com/docs/ai-assistants)), which also says how to find that
folder on any machine. It leaves the program that makes the PDF in the project, unless the user wants otherwise.

**Status: release candidate.** What this page describes is implemented and covered by tests, and has not been used in
production yet. The names of classes and methods are meant to stay, and only faults are cured until 1.0.0. Names that the compiler
already calls obsolete go in 1.0.0. Read [Known limits](#known-limits) and [what can change after version 1](#what-can-change-after-version-1) first.

## Describe your PDF

1. Install the package. `--prerelease` takes the newest version, pre-releases included:

```text
dotnet add package NuxPdf --prerelease
```

2. Give your assistant this line, once for each project:

```text
PDFs in this project are made in C# with the NuGet package NuxPdf. Before you make or change one, read AGENTS.md and docs/guide/ai-assistants.md in the package folder: ~/.nuget/packages/nuxpdf/<version>/
```

Claude Code reads `CLAUDE.md` and Codex reads `AGENTS.md`, both in the folder of your project: put the line into the file of
your assistant, or into both. On Windows, `~` is your user folder, such as `C:\Users\Ada`. Leave `<version>` as
it is written. If your packages are in another folder, `dotnet nuget locals global-packages --list` prints which. You add the line
yourself: NuxPdf writes nothing into your project.

Or copy the skill that lies in the package, in place of the line: the folder `skills/nuxpdf` of the package folder, to
`.claude/skills/nuxpdf` in your project for Claude Code, or to `.agents/skills/nuxpdf` for Codex. You copy it yourself: having the
package does not load the skill.

3. Say what you need. A short request is enough to begin, such as "I need our price list as a PDF": the assistant decides the
paper and the look, and asks or marks what it does not know. Or describe the PDF:

> Use NuxPdf to write a method that makes an invoice from our class `Invoice`. A4, British English. At the top `Number`
> and `Customer`, then a table of `Lines` with the amounts at the right, then the total in bold. Money in pounds. At the
> foot of every page "Page 1 of 2".

[Describe your PDF](https://www.nuxpdf.com/docs/describe-your-pdf) says what a good description holds, and has three
with their programs: from classes, from JSON, and into a form.

**Tested with Claude and OpenAI Codex on real jobs:** reports, invoices, labels, forms, merges, letters. The installed package was
all they had to learn from, and it is all yours needs. Ask in one sentence or in detail, then look at the PDF and say what to
change. NuxPdf itself contains no AI: the program is ordinary C#, and yours.

## Write it yourself

The fonts come along in a second package, `NuxPdf.Fonts`. There is nothing to set up, and no native library to install.

```csharp sample=Hello
using NuxPdf;
using NuxPdf.Layout;

var doc = new Document { Title = "Hello", Language = "en-US" };
var section = doc.AddSection();

section.AddHeading("Hello, PDF");
section.AddParagraph().AddText("Made with ").AddBold("NuxPdf").AddText(".");

var visitors = new Dictionary<string, int>
{
    ["Mon"] = 120, ["Tue"] = 145, ["Wed"] = 160, ["Thu"] = 152,
    ["Fri"] = 210, ["Sat"] = 340, ["Sun"] = 305,
};
section.AddBarChart("Visitors this week", visitors, day => day.Key, day => day.Value);

var table = section.AddTable();
table.AddHeaderRow("Day", "Visitors");
foreach (var (day, count) in visitors) table.AddRow(day, $"{count}");

doc.Save("hello.pdf");
```

Text flows onto as many pages as it needs, header rows repeat, and headings become bookmarks. The font is
embedded, and the file is tagged for screen readers.

## Open, change and merge

> Use NuxPdf to write a C# program in this project that removes the first page of `a.pdf`, writes "DRAFT" in red on the
> next one, appends `b.pdf`, and saves it as `draft-and-b.pdf`.

Or by hand:

```csharp sample=OpenChangeAndMerge
using NuxPdf;
using NuxPdf.Layout;

var report = PdfDocument.Open("a.pdf");
// Pages are counted from 0. The page is not in the saved file.
report.RemovePage(0);

// Drawn over what is on the page, in points from its top-left corner.
using (var layer = report.Pages[0].CreateGraphics(PdfContentLayer.Over))
{
    layer.DrawString("DRAFT", new PdfFont(PdfFontFamily.Arimo.Bold, 48), PdfColor.Red, 72, 60);
}

var merged = PdfDocument.Merge(report, PdfDocument.Open("b.pdf"));
merged.Save("draft-and-b.pdf");
```

Pages can also be taken out, moved and turned, forms made, filled in and flattened, and files protected with a password.

## Works with more than 40 languages out of the box

The built-in fonts have the letters, quotation marks and money signs of these 49 languages: Afrikaans, Albanian, Azerbaijani,
Basque, Belarusian, Bosnian, Bulgarian, Catalan, Croatian, Czech, Danish, Dutch, English, Estonian, Filipino, Finnish, French,
Galician, German, Greek, Hausa, Hungarian, Icelandic, Indonesian, Irish, Italian, Kazakh, Latvian, Lithuanian, Macedonian, Malay,
Maltese, Mongolian, Norwegian, Polish, Portuguese, Romanian, Russian, Serbian, Slovak, Slovenian, Spanish, Swahili, Swedish,
Turkish, Ukrainian, Vietnamese, Welsh and Zulu.

Text in them can be searched and copied. There is nothing to set up. Cousine, the monospaced font, has six money signs
from Arimo: ₹, ₽, ₺, ₸, ₼ and ₾. [Fonts](https://www.nuxpdf.com/docs/fonts#languages) says more.

- **With a package for each:** Georgian (`NuxPdf.Fonts.Georgian`), Armenian (`NuxPdf.Fonts.Armenian`) and Amharic (`NuxPdf.Fonts.Amharic`). Say once
  `doc.Font = PdfFontFamily.Arimo.WithFallback(PdfFontFamily.Georgian)`.
- **With a font file of your own:** Chinese, Japanese and Korean. One `.ttf` file that holds all weights
  gives regular and bold.
- **Hebrew**, from right to left, with the built-in fonts: set `doc.Language = "he"`. No native reader has checked it yet.
- **Not yet:** The letters of Arabic, Persian and Urdu are not joined. Hindi, Bengali, Tamil and related scripts come out with letters in the
  wrong place. A warning names the script. Thai needs a font file of your own; its marks stand right, but lines can break inside words.

The guide [says for each language what to do](https://www.nuxpdf.com/docs/languages).

## Where to read on

Each page of the guide is about one task, with whole programs that the tests run:

| To do this | Read |
|---|---|
| Have an assistant write the program | [Describe your PDF](https://www.nuxpdf.com/docs/describe-your-pdf) |
| Install NuxPdf and make a first PDF | [Getting started](https://www.nuxpdf.com/docs/getting-started) |
| See what stands where on each page, as text or as frames on the page | [How NuxPdf works](https://www.nuxpdf.com/docs/how-nuxpdf-works#see-where-everything-stands) |
| Save to a stream, use NuxPdf in a web application, share objects between threads | [Saving](https://www.nuxpdf.com/docs/saving), [How NuxPdf works](https://www.nuxpdf.com/docs/how-nuxpdf-works) |
| Make a PDF in the browser with Blazor WebAssembly | [Blazor WebAssembly](https://www.nuxpdf.com/docs/blazor-webassembly) |
| Write text, lists, links and styles, text in columns, mark or shorten text | [Text and paragraphs](https://www.nuxpdf.com/docs/text-and-paragraphs) |
| Divide words at the end of a line: the package `NuxPdf.Hyphenation` | [Divide words](https://www.nuxpdf.com/docs/text-and-paragraphs#divide-words-at-the-end-of-a-line) |
| See whether NuxPdf can write your language, and with which font | [Documents in your language](https://www.nuxpdf.com/docs/languages) |
| Write Georgian, Armenian or Amharic: the package `NuxPdf.Fonts.Georgian`, `.Armenian` or `.Amharic` | [Fonts for more languages](https://www.nuxpdf.com/docs/fonts#fonts-for-more-languages) |
| Put a Markdown text into a document: the answer of an AI model, a customer's note | [Markdown](https://www.nuxpdf.com/docs/markdown) |
| Make a table from a list of objects, or over many pages, or put boxes side by side | [Tables](https://www.nuxpdf.com/docs/tables) |
| Set paper size, headers and footers, keep blocks on one page | [Page setup](https://www.nuxpdf.com/docs/page-setup) |
| Use pictures, make photos smaller in the file, use your own fonts | [Images](https://www.nuxpdf.com/docs/images), [Fonts](https://www.nuxpdf.com/docs/fonts) |
| Put a QR code or a barcode on an invoice, a ticket or a label | [Barcodes and QR codes](https://www.nuxpdf.com/docs/barcodes) |
| Let customers pay an invoice by scanning a code (SEPA) | [Payment codes](https://www.nuxpdf.com/docs/payment-codes) |
| Show numbers as bars, lines, areas, a pie, a ring, a waterfall, a Gantt chart, a heat map or progress | [Charts](https://www.nuxpdf.com/docs/charts) |
| Print labels, or place things exactly | [Labels](https://www.nuxpdf.com/docs/labels-and-fixed-positions), [Drawing](https://www.nuxpdf.com/docs/drawing) |
| Merge, split and stamp, or open a file you do not trust | [Existing PDFs](https://www.nuxpdf.com/docs/existing-pdfs) |
| Put comments on a PDF, such as notes, highlighted passages and stamps, and read or answer those it has | [Comments](https://www.nuxpdf.com/docs/comments) |
| Take comments, attached files and hidden data out of a file | [Before you pass a file on](https://www.nuxpdf.com/docs/existing-pdfs#before-you-pass-a-file-on) |
| Search PDF files, or test what your own PDF says | [Read the text of a PDF](https://www.nuxpdf.com/docs/read-text) |
| Make a form that people fill in on screen | [Make forms](https://www.nuxpdf.com/docs/make-forms) |
| Fill in a form, or protect a file | [Forms](https://www.nuxpdf.com/docs/forms), [Passwords](https://www.nuxpdf.com/docs/password-protection) |
| Save as PDF/A, attach a file, make an electronic invoice (Factur-X, ZUGFeRD, XRechnung) from its XML | [PDF/A and electronic invoices](https://www.nuxpdf.com/docs/pdf-a) |
| Sign a PDF with a certificate and a time stamp, or make empty signature fields: the package `NuxPdf.Signing` | [Sign PDFs](https://www.nuxpdf.com/docs/signing) |
| Check who signed a PDF, and whether it was changed since: the package `NuxPdf.Signing` | [Check signed PDFs](https://www.nuxpdf.com/docs/check-signatures) |
| Make a PDF that a screen reader can read | [Accessibility](https://www.nuxpdf.com/docs/accessibility) |

## Known limits

**Not in NuxPdf:** HTML to PDF, reading scanned pages (OCR), tables out of a PDF, turning a page into a picture,
charts other than bars, lines, areas, pies, rings, waterfalls, Gantt charts, heat maps and progress bars, and barcodes other than QR code, Data Matrix, Code 128, GS1-128, EAN-13 and UPC-A.

**Text**

- Scripts whose letters have to be put together, such as Arabic, Hindi and Tamil, come out wrong. `doc.Warnings` names each script and says what is wrong.
- Chinese, Japanese and Korean need a font file of yours that has the characters. Georgian, Armenian and Amharic need one too, or the package
  for the language, such as `NuxPdf.Fonts.Georgian`.
- Serbian and Macedonian in italic Cyrillic letters have the shapes that are usual in Russian.
- A character the font does not have is drawn as a box or `?`, and `doc.Warnings` names it. Another font is tried only where you
  [give one](https://www.nuxpdf.com/docs/fonts#characters-from-another-font).
- Of a [Markdown text](https://www.nuxpdf.com/docs/markdown), the tags of HTML are left out, and pictures come only from your program: `doc.Warnings` says what is
  missing. Footnotes and formulas are not read.
- Text shortened with `MaxLines` is not seen, but it is still in the file: this hides no secret.
- Words are divided at the end of a line only where you put a soft hyphen (U+00AD), or once you
  [give the patterns of the language](https://www.nuxpdf.com/docs/text-and-paragraphs#divide-words-at-the-end-of-a-line). The package `NuxPdf.Hyphenation` has
  those of some languages: Danish, English, French, German, Italian, Norwegian, Polish, Portuguese and Spanish.
- Some `.otf` fonts have one glyph for the space and the no-break space. In a document that uses both in a font with CFF
  outlines, as most of these have, text copied from the PDF has the one that was drawn first in place of the other.

**Pages and tables**

- [Columns of text](https://www.nuxpdf.com/docs/text-and-paragraphs#text-in-columns) are equally wide, and are in the text of a section only.
- Text does not flow around a text frame. Content too tall for the `Height` of a frame runs past its bottom edge, and
  `doc.Warnings` gives the height it needs.
- Rows joined by a cell that spans them are kept together on a page. When a picture makes them a few points taller than
  a page, each row can take a page of its own: make the picture a little smaller.

**Existing files**

- Merging keeps [bookmarks](https://www.nuxpdf.com/docs/existing-pdfs#bookmarks-of-a-file) , page labels and accessibility tags.
  When some of the documents have no tags, `pdf.Warnings` says so. Attached files stay behind with a warning, unless `PdfImportOptions.AttachedFiles` is true.
  A file made with `PdfDocument.Merge` has no title until you set it.
- Saving a signed PDF makes its signature invalid, and `pdf.Warnings` says so (`SignatureBroken`). Usage rights, a signature that lets Adobe Reader offer more for a
  form, are taken out when a file is saved, and `pdf.Warnings` says so (`UsageRightsRemoved`): the list is not empty for
  every file that is in order, and `IsRepair` tells a repair of a damaged file from a note.
- A file of another program that says it is PDF/A or PDF/UA does not say so any more when it was changed, and
  `pdf.Warnings` tells you (`ConformanceMarkRemoved`).
- A protected file that opens without a password can be changed, saved and merged as far as its own permissions allow, and keeps its protection.
  One that was opened with its user password can be read, and not saved or merged without its owner password. One exception: a file that
  permits filling in its form is saved with its fields filled in and nothing else changed. For many people, one
  open document can be set and saved for each: a value stays until it is set again.
- In a browser (Blazor WebAssembly) no file is opened or saved with a password, and none is signed: .NET lacks what that takes. The guide
  [says what to do](https://www.nuxpdf.com/docs/blazor-webassembly#passwords-and-signing).
- Files larger than 2 GB cannot be opened.
- Text that is on a page cannot be changed or taken out. A box drawn over it only hides it: it is still in the file.
- A form value that NuxPdf cannot draw, such as Arabic, or Japanese without a font for it (`pdf.Form.Font`), is stored and not drawn, and `pdf.Warnings` names the
  field. `Flatten()` refuses a form with such a value.
- A form value too long for its field at the size the form sets is cut off on the page. `pdf.Warnings` names the field:
  look there before you call `Flatten()`.
- Forms that exist only as XFA cannot be filled in.

**Pictures and fonts**

- A font installed on the computer is not found by its name. Register its file: the guide
  [says how](https://www.nuxpdf.com/docs/fonts#a-font-of-your-own).
- Pictures are JPEG, PNG or SVG. Save others as one of these first.
- Of an SVG picture, shadows, patterns, arrowheads and some other things are left out, and a warning names them: the guide
  [lists them](https://www.nuxpdf.com/docs/images#svg-images).
- Photos are in the file as large as they were given, unless you set `MaxImageResolution`: the guide
  [says how](https://www.nuxpdf.com/docs/images#make-photos-smaller). It leaves pictures in CMYK, PNG pictures with transparency and pictures of a PDF that you opened as they are.
- A photo in a PNG file with transparency or 16 bits a channel takes up to twice the room it needs when the file is
  interlaced or has a screenshot around the photo. Use JPEG, or PNG with 8 bits and no transparency.
- The outlines of OpenType fonts with CFF outlines (most `.otf` files) are embedded whole. A `.ttf` font is cut down to
  the characters used.

**Threads and streams**

- Use a document on one thread at a time, its pages included. When two threads draw on pages of one document at the
  same moment, one of them gets an `InvalidOperationException` that says so. Many documents at the same time are fine.
- `Save(stream)` does not shorten a file that is there already. Open it with `File.Create`, not `File.OpenWrite`, or
  call `Save(path)`.

**Accessibility:** A document made with NuxPdf can be saved as PDF/UA-1, checked with veraPDF: what is missing stops the save. Whether descriptions,
headings and order make sense, only a person can check. A file that was opened cannot be saved as PDF/UA. The guide says what
[you have to supply](https://www.nuxpdf.com/docs/accessibility).

Most pages of the guide end with the limits of their subject.

## RTF

**RTF export is experimental.** `doc.SaveRtf("report.rtf")` writes a flowing document as Rich Text Format. It has
been checked in LibreOffice Writer, and only briefly in Microsoft Word. The guide has the
[limits](https://www.nuxpdf.com/docs/text-and-paragraphs#rtf-output-is-experimental).

## What can change after version 1

This is a release candidate, so a name can still change if a fault makes that necessary. The plan from 1.0.0 on is
[semantic versioning](https://semver.org): a new third number cures faults, a new second number adds something, and only a new first
number, such as 2.0.0, takes away or changes a public name.

These can change in any version, also after 1.0.0:

- **The low-level objects** in `NuxPdf.Objects`, and the properties that give them. Using one is the compiler error `NUXPDF001` until you allow it.
- **RTF export,** which is experimental.
- **How a document comes out:** where a line or a page breaks, the bytes and the size of the file, and the text of `doc.GetLayout()`. A cured
  fault can move a line. If your program needs the same pages, stay on one version, and look at the PDF before you take a new one.
- **Warnings:** a new version can warn of something that an earlier one did not see, and say it in other words. Go by `Kind`, not by the text.

## How it is checked

Before a change is merged, the tests run on Linux and on Windows, and six tools that share no code with NuxPdf look at its
output: qpdf checks the structure of files, veraPDF checks the samples against the PDF/UA-1 rules (those not saved as PDF/UA do not pass all
of them, and a recorded baseline must not get worse) and those saved as PDF/A against the rules of PDF/A (they have to
pass all), Apache PDFBox reads text back, and ZXing, ZBar and dmtxread read the barcodes, QR codes and Data Matrix codes, each with two of them.

NuxPdf can be given damaged and hostile files. `tools/PdfFuzzer` damages PDF files, and opens, changes and saves each;
the tests do the same with a smaller number, and with fonts and pictures. That is evidence, not a guarantee: the guide
says how to [open a file you do not trust](https://www.nuxpdf.com/docs/existing-pdfs#open-a-file-you-do-not-trust).

`tools/Benchmark` measures speed and memory. On four cores of a cloud server, a tagged table of 10,000 rows
(295 pages) in a standard font took 0.7 seconds and allocated 300 MB, and in an embedded one 0.6 seconds and 340 MB.
Merging 200 files of three pages took 0.04 seconds. A document is held in memory as a whole, so memory grows with its
length.

## License

[MIT](https://github.com/nuxtroncode/NuxPdf/blob/main/LICENSE), for the library. The built-in fonts and other notices are in
[THIRD-PARTY-NOTICES.md](https://github.com/nuxtroncode/NuxPdf/blob/main/THIRD-PARTY-NOTICES.md). Both texts are also inside
`NuxPdf.dll`, and the licences of the fonts inside `NuxPdf.Fonts.dll`, so they go along with a program that is shipped with
the two files. The patterns in the package `NuxPdf.Hyphenation` keep the licences of their makers, which its file `LICENSE` holds.
The fonts in `NuxPdf.Fonts.Georgian`, `NuxPdf.Fonts.Armenian` and `NuxPdf.Fonts.Amharic` are under the SIL Open Font License, and each licence is inside the package's assembly. NuxPdf is written from scratch against the PDF, OpenType and RTF specifications and contains no code from
any other PDF library. QR Code is a registered trademark of DENSO WAVE INCORPORATED, and GS1 of GS1 AISBL.
GS1 DataMatrix is the name of a code of GS1.
[CONTRIBUTING.md](https://github.com/nuxtroncode/NuxPdf/blob/main/CONTRIBUTING.md) says why the license cannot be changed later,
how the repository is laid out, and how to build and test it.
