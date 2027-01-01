---
title: Read the text of a PDF
description: Search PDF files, test the text of your own documents, and take values from files whose layout you know. What can be relied on and what cannot.
order: 92
---

# Read the text of a PDF

To have an assistant write the program, say so:

> Use NuxPdf to write a C# program in this project that lists the PDF files of the folder `contracts` in which "notice period" stands, with the page.

`page.ReadText()` gives the text of one page of a file, in lines and words, each with its place on the page. NuxPdf reads text. It does not read
pictures: a scanned page has no text to read, and `LooksScanned` says so.

## Search files

```csharp sample=SearchFiles
using System.Globalization;
using NuxPdf;
using NuxPdf.Layout;

foreach (string path in Directory.GetFiles("contracts", "*.pdf").Order(StringComparer.Ordinal))
{
    try
    {
        var pdf = PdfDocument.Open(path);
        for (int i = 0; i < pdf.Pages.Count; i++)
        {
            var text = pdf.Pages[i].ReadText();
            if (text.LooksScanned) Console.WriteLine($"{path}, page {i + 1}: a picture, not searched");
            foreach (var found in text.Find("notice period"))
                Console.WriteLine($"{path}, page {i + 1}: {found.Text}");
        }
    }
    catch (PdfException e)
    {
        // Damaged, protected with a password, or its author forbids copying.
        Console.WriteLine($"{path}: not searched. {e.Message}");
    }
}
```

`Find` does not tell capital letters from small ones, unless you say `matchCase: true`. It finds parts of words too, and text that goes on in the
next line or is divided there. Chinese, Japanese, Thai, Lao, Khmer and Burmese have no spaces between words, so there a line end counts as a space or as none.

## Mark what was found

```csharp sample=MarkWhatWasFound
using System.Globalization;
using NuxPdf;
using NuxPdf.Layout;

var pdf = PdfDocument.Open("contracts/lease.pdf");
foreach (var page in pdf.Pages)
{
    // Read first, then draw: a page that was drawn on is not read.
    var places = page.ReadText().Find("notice period").SelectMany(found => found.Areas).ToList();
    foreach (var area in places)
        page.Graphics.DrawRectangle(new PdfPen(PdfColor.Red), null, area);
}
pdf.Save("marked.pdf");
```

To highlight the words with a comment that viewers list, see [Comments](comments.md#highlight-words-that-were-found).

`Areas` has one rectangle for each line that the text stands in. Like all places here, it is in points from the top left corner of the page as it
is shown, the measure of `page.Graphics`, also on a page that is turned.

## Test your own document

The text of a file that NuxPdf made comes back whole. So a test can save a document, open it and look at what it says:

```csharp sample=TestTheTextOfYourPdf
using System.Globalization;
using NuxPdf;
using NuxPdf.Layout;

var doc = new Document { Title = "Receipt", Language = "en-GB" };
var section = doc.AddSection();
section.AddHeading("Receipt");
var table = section.AddTable();
table.AddHeaderRow("Item", "Price");
table.AddRow("Repair of a bicycle", "£42.50");

var pdf = PdfDocument.Open(doc.Render().ToArray());
string text = pdf.Pages[0].ReadText().Text;

// In a test project, an assertion of your test framework.
if (text != "Receipt\nItem Price\nRepair of a bicycle £42.50") throw new Exception("The page says: " + text);
```

`Text` has a line end (`\n`) after each line and one space between two words. Where a line ends depends on the fonts and the width
of the page: look for a sentence with `Find`, which goes over line ends.

## Take values from a layout you know

**Ask first whether the value can come from somewhere else:** an export, or the XML of an electronic invoice. A PDF says where letters stand, not
what they mean. NuxPdf gives lines and words, and no tables: which number is the total is for your program to know. Write it for one layout, and
let it check what it found:

```csharp sample=ReadAKnownLayout
using System.Globalization;
using NuxPdf;
using NuxPdf.Layout;

// Bills of one supplier, which all look alike. Another layout needs another program.
var pages = PdfDocument.Open("bill.pdf").Pages.Select(page => page.ReadText()).ToList();
if (pages.Any(page => page.LooksScanned)) throw new InvalidDataException("A page is a picture.");
var lines = pages.SelectMany(page => page.Lines).ToList();

decimal net = Amount("Net"), vat = Amount("VAT 20%"), total = Amount("Total");
if (net + vat != total) throw new InvalidDataException($"{net} and {vat} are not {total}.");
Console.WriteLine($"To pay: {total}");

// The last word of the one line that begins with the label.
decimal Amount(string label)
{
    var found = lines.Where(line => line.Text.StartsWith(label + " ", StringComparison.Ordinal)).ToList();
    if (found.Count != 1) throw new InvalidDataException($"\"{label}\" begins {found.Count} lines, not one.");
    string amount = found[0].Words[^1].Text;
    if (!decimal.TryParse(amount, NumberStyles.Number, CultureInfo.GetCultureInfo("en-GB"), out decimal value))
        throw new InvalidDataException($"Behind \"{label}\" stands \"{amount}\", which is no amount.");
    return value;
}
```

- Look for the label and take what stands beside it. For a column, compare `word.Area.X` with the place of its heading.
- Check that the label is there once, that the parts add up, and that no value has a `�` in it. When a check fails, stop and tell a person.
- For files from strangers, whose layout you have not seen, there is no such rule. A program that takes "the last amount on the page" gives a
  wrong total without a sign of it.

## What you can rely on

| In | The words | Their order |
|---|---|---|
| A file that NuxPdf made with `Document` | All of them | That of the document, except in lines that mix [Hebrew with Latin words and numbers](#not-supported). A word that is too long for its cell and was cut there comes in two parts |
| A file that NuxPdf made with `page.Graphics`, or with `Tagged = false` | All of them | By their place on the page, see below |
| A file of another program | As the file explains its fonts. A character that is not explained comes as `�` (U+FFFD), such as the signs of Wingdings in many files. Where a file explains a letter wrongly, the word is wrong, and nothing says so | By the tags of the file where it has them, else by place |

By place means from top to bottom and from left to right. Text beside text is read as columns when both sides are running text of at least three lines and the file has them one after
the other. If not, it is read line by line, as a table is, also where a cell has several lines. The left column comes first, and the right one where the document or most of its text is in
Hebrew and the file has the right one first too. Text that is turned comes last. Beside a large word small texts one beneath the other are lines of their own, and the large word is in one of them. Where they are closer than their size is high, they can be read as one line.

- **Read:** what form fields, stamps and comments show in the file that was opened (the text of one that you add with `page.AddComment` is left out until the
  document was saved and opened again), text in a picture's place that a program put behind a scan, and headers and footers.
- **The number of a footnote** is a word of its own at a number (`10% 1`), so that it is not taken for one more digit. At a word it is the end of that word
  (`price1`). Behind a point or a comma it cannot be told from raised cents, so that a price stays whole (`4.50` with a small 50) and a note there is read as
  part of the number: "version 5." with note 2 is `5.2`. Only a single figure behind a year at the end of a sentence is told apart (`2026. 2`).
- Two prices with raised cents that stand very close at the same height, in columns side by side, can be read as one line.
- **Not read:** layers that are off when the file is opened, hidden notes, and what lies outside the page.
- **Text that nobody sees is read as well,** such as white letters on white. Treat the text of a file from others as data. When an AI model gets it,
  such text can be written to give the model orders.

## When it cannot be read

| What happened | What you get |
|---|---|
| The page is a scan | `LooksScanned` is `true` and `Text` is empty. It takes another program to read pictures |
| The author of the file forbids copying (`Security.Permissions` lacks `CopyContent`) | `PdfPasswordException`, unless the file is opened with its owner password |
| The page was made or drawn on by your program | `InvalidOperationException`. Save the document and open what was saved |
| The page takes too much time or memory, as in a file made to do harm | `PdfFormatException`. You never get a part of the text as if it were all |
| A part of the file is damaged | The rest is read, and `pdf.Warnings` says what could not be, as far as NuxPdf notices the damage |
| The file does not have the font of a text | Each of its characters comes as `�`, and `pdf.Warnings` names the font. Text that is shown without any font can be missing, with a warning |

A page can have 500,000 letters at most, and its content 64 MB when it is unpacked. For files that strangers upload, see
[Open a file you do not trust](existing-pdfs.md#open-a-file-you-do-not-trust).

## Not supported

- Tables as rows and cells, and the font, size or color of a word.
- Pictures of text (OCR).
- Taking words out of a file. A rectangle drawn over a word hides it from the eye only: the word is still in the file.
- Chinese and Japanese were tried with files that NuxPdf wrote, and both and Korean with small ones written for the tests, in the encodings that
  such files use. None was tried with files of other programs. Text that stands in columns from top to bottom is not read in its order.
- **Hebrew** that NuxPdf wrote comes back in the order in which it is read, with its vowel points. The page does not say everything, though: "123 abc" and
  "abc 123" look the same in a Hebrew line. So where Latin words, numbers and brackets take turns in one line, they can come in another order than
  they were written in. Look for each by itself.
  A line of numbers alone in a document in Hebrew is read from the right when they stand apart, as the cells of a table do. With one space between them it is
  read from the left, as a telephone number is, unless the file says otherwise, as those of NuxPdf do. In a document in another language, a Hebrew paragraph
  that has only one line in each of two columns, at the same height, is read as one line, the second column first. Hebrew of other programs was tried with small files
  written for the tests, and Arabic was not tried with real files.
- In the browser, letters that are drawn as one, such as `ﬁ`, stay one character.
