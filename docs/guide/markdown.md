---
title: Markdown
description: Put a text written in Markdown into a document, such as the answer of an AI assistant or what a customer typed, and what is left out of it.
order: 25
---

# Markdown

`section.AddMarkdown(text)` turns a text written in Markdown into headings, paragraphs, lists, tables and links of your document. Use it for text that
**already is** Markdown when your program gets it: the answer of an AI assistant, a clause from a database, a note that a customer typed. Do not write a
reader of Markdown of your own, and do not take the signs out of the text by hand.

For a page you design yourself, such as an invoice, use `AddParagraph`, `AddTable` and the others: Markdown has no words for a look.

## The answer of an AI assistant

```csharp sample=MarkdownAnswer
using NuxPdf;
using NuxPdf.Layout;

// What an AI assistant answered, or what is in your database.
string answer = """
    # Bicycle hire in June

    Hire grew in **both** shops. The *old town* did best, as the
    [figures](https://example.com/figures) show:

    | Shop     | Hires | Change |
    |----------|------:|-------:|
    | Old town |   412 |  +18 % |
    | Harbour  |   275 |   +4 % |

    ## What to do next

    1. Order ten more bicycles:
       - six for the old town
       - four for the harbour
    2. Open an hour earlier on Saturdays.
    """;

var doc = new Document { Title = "Monthly report", Language = "en-GB" };
var section = doc.AddSection();
section.AddHeading("Monthly report");

// The heading above has level 1, so the highest of the answer get level 2.
var added = section.AddMarkdown(answer, headingLevel: 2);

// The blocks come back, to give them the look of your document.
foreach (var table in added.OfType<Table>())
{
    table.Border = null;
    table.RowBorder = new PdfPen(PdfColor.LightGray, 0.5);
}

doc.Save("monthly-report.pdf");
foreach (var warning in doc.Warnings) Console.WriteLine(warning);
```

- **`headingLevel` is one more than the level of the heading above the text**, and 1 where there is none. The highest headings of the text get this level. The others follow
  beneath them, and no level is left out, whatever the text does: so the headings are in order for a screen reader, and for PDF/UA.
- **The blocks that were added come back,** in their order. Change them as if you had added them yourself: `OfType<Table>()` gives the tables.
- The text has the font, the size and the colors of the document. Its headings are in the styles `Heading1` to `Heading6`: see
  [Headings and their styles](text-and-paragraphs.md#headings-and-their-styles).
- It works wherever a paragraph can be added: in a section, [text in columns](text-and-paragraphs.md#text-in-columns), a cell, a box, a header or footer, the `Content` of a text frame, and in what `AddKeepTogether()` returns.
- A program that waits for the pieces of an answer has to have all of them first. Half a table is a paragraph.

## A text of somebody you do not know

```csharp sample=MarkdownFromACustomer
using NuxPdf;
using NuxPdf.Layout;

// What a customer typed into a form of your website.
string typed = """
    Please deliver to the **back door**, and ring twice.
    <script>alert('hello')</script>

    - Our plan of the site: [plan](file:///C:/plan.pdf)
    - Questions: <orders@example.com>
    """;

// NuxPdf sets no limit: 5,000 characters are enough for a note.
const int most = 5000;
if (typed.Length > most)
{
    Console.WriteLine($"The note has {typed.Length} characters, and {most} are allowed.");
    return;
}

var doc = new Document { Title = "Delivery note 118", Language = "en-GB" };
doc.PageSetup.Size = new PageSize(595, 281);    // a third of an A4 sheet
var section = doc.AddSection();
section.AddHeading("Delivery note 118");
section.AddParagraph("Note of the customer:");

// In a box with a line around it, so that nobody takes it for your own text.
var box = section.AddSideBySide().AddBox();
box.Border = new PdfPen(PdfColor.Gray, 0.5);
box.Padding = 8;
box.AddMarkdown(typed, headingLevel: 2);

doc.Save("delivery-note.pdf");
foreach (var warning in doc.Warnings) Console.WriteLine($"{warning.Kind}: {warning}");
```

It prints:

```text output=MarkdownFromACustomer
MarkdownLeftOut: A comment, a script or a style in a Markdown text was left out with all that is in it: "<script>alert('hello')</script>".
MarkdownLeftOut: A link in a Markdown text leads to "file:///C:/plan.pdf". Its words are there without the link: only addresses with http, https and mailto are linked, of 2,000 characters at most and of a million together.
```

- **Look at the length first.** NuxPdf sets no limit, and a short text can be many pages: 100,000 characters of `# a`, one in each line, are more than 1,500 pages. The time grows with
  the length and not faster. Refuse a text that is too long, and say so.
- Nothing in the text can load a file or an address, or run anything. The tags of HTML never get into the document, and there is no setting that lets them in.
- A link to a mailbox keeps the address, `subject`, `body`, `cc` and `bcc`. Anything else, such as a file to attach, is taken out of it.
- A link can still say one thing and lead to another: `[www.mybank.example](https://elsewhere.example)`. NuxPdf cannot know. Show the reader which text is not yours, as this
  program does with a box.
- In a table cell, a box or a narrow column of text, a long word is cut and a table can be too narrow. `doc.Warnings` says so, as for any other table.

## What becomes what

| In the text | In the document |
|---|---|
| `# Title` to `###### Title` | A heading |
| `- a`, `* a`, `1. a`, also in one another | Points with a bullet or a number. The numbers go on from the first one, whatever the others are. For a screen reader a list in a point is in that point |
| `- [ ] to do`, `- [x] done` | A point with an empty box or a ticked one in place of the bullet. The box is drawn, so the font need not have it. Screen readers and programs that take out the text get `☐` or `☑` |
| Tables with a line of dashes, `---`, `--:` or `:-:`, beneath the first row | A table with a header row, and columns at the left, the right or in the middle |
| `**bold**`, `*italic*`, `` `code` ``, `~~struck out~~` | Bold, italic, the font Cousine, and a line through the words. One `~` is a sign like any other, as in `~5 kg` |
| `[words](https://example.com)`, `<https://example.com>`, `<a@example.com>` | A link, to an address with `http`, `https` or `mailto` |
| Any other link, such as `file:`, `javascript:`, `tel:`, `page.html` or `#part` | Its words, and a warning |
| `> text` | A quotation: indented, with a line at the left |
| Lines between two lines of three backticks or `~~~`, or indented by four spaces | Code, on a light background. Spaces are kept, and a line that is too long goes on in the next one |
| `---` alone in a line | A line across the page |
| Two spaces or a backslash at the end of a line, or `<br>` | A new line |
| `<span lang="de">Treu und Glauben</span>` | [Words in another language](text-and-paragraphs.md#words-in-another-language), which a screen reader says in it |
| Any other tag of HTML, such as `<b>`, `<p>` or `</div>` | Left out, with a warning. **The words between the tags stay**: see [below](#html-in-a-text) |
| `Dear <name>`, `List<T>` | What it is: only names that HTML has are tags |
| `![words](address)` | The picture, when your program gives it; else the words, in italic, and a warning |

A single line end is a space, as Markdown has it. A line in a poem or an address needs two spaces, a backslash or `<br>` at its end.

### HTML in a text

The rules of Markdown (CommonMark) leave out a paragraph that begins with a tag such as `<p>`. NuxPdf departs from them there, so that no words of a contract are lost:

- `<span lang="de">` and its `</span>` say in which language the words between them are, up to the end of the paragraph at most. `lang` on another tag is not read, and nothing else of the `<span>` is.
- Only the tags are left out. `<p>Clause 1 is **valid**.</p>` is the paragraph "Clause 1 is **valid**.", and signs of Markdown between tags are read as anywhere.
- A tag such as `<p>`, `<div>`, `<h1>` or `<li>` begins a new line. Between two cells, `<td>a</td><td>b</td>`, there is a space. It makes no table, no heading and no list.
- A comment `<!-- ... -->`, a `<script>` and a `<style>` are left out with all that is in them, and have a warning of their own. A comment that has no end is text.
- **Words that a browser would hide are seen**, such as those in `<span style="display:none">`. NuxPdf does not read styles, and shows too much rather than too little.
- A name that HTML has too, as in `Dear <title>` or `List<Object>`, is left out as a tag, with a warning. Put code between backticks: `` `List<Object>` ``.

## Emoji and signs that the font lacks

Assistants like to write ✅, ⚠ and 🚀. The built-in fonts have letters, → and ≤, but no emoji, no ✓ and no ★. Such a character is drawn as a box, and `doc.Warnings` names it
(`MissingCharacter`). **A document with `PdfUA` or `PdfA` set is not saved then**: `Save` throws an `InvalidOperationException`. Give the document a second font that has
the signs, and write another sign for those that it lacks too:

```csharp sample=MarkdownWithSigns
using NuxPdf;
using NuxPdf.Layout;

string answer = """
    ## Order 1042

    - ✅ The invoice is paid
    - ⚠ The address is new → ask the customer
    - ✅ The parts are in the shop
    - ✅ The van is free on Friday
    """;

// Text in Arimo, and what Arimo lacks from DejaVu Sans. That has ⚠ and ✓, but not ✅.
var fonts = new PdfFontCollection().AddFolder("fonts");
var text = PdfFontFamily.Arimo.WithFallback(fonts.GetFamily("DejaVu Sans"));

var doc = new Document { Title = "Checked", Language = "en-GB", Font = text, PdfUA = PdfUALevel.UA1 };
doc.PageSetup.Size = new PageSize(595, 281);    // a third of an A4 sheet
doc.AddSection().AddMarkdown(answer.Replace("✅", "✓"));
doc.Save("checked.pdf");
```

- NuxPdf brings no font of emoji. The font has to have them as outlines in one color: see [Characters from another font](fonts.md#characters-from-another-font).
- `PdfFontFace.CanDisplay(text)` tells beforehand whether a font has every character of a text.
- For a text of somebody else that has to be saved as PDF/A or PDF/UA, call `doc.Render()` first, look for `MissingCharacter` in `doc.Warnings`, and say which character it is.

## Pictures, quotations and code

```csharp sample=MarkdownWithALook
using NuxPdf;
using NuxPdf.Layout;

string text = """
    ![Our logo](logo)

    > Call us before you open the housing.

    Set `timeout` in the file of settings:

        timeout = 30
        retries = 2
    """;

var doc = new Document { Title = "Manual", Language = "en-GB" };

// Before the text is added: the styles that quotations and code take when they are there.
var quote = doc.Styles.Add("Quote");
quote.Italic = true;
quote.LeftIndent = 24;
var code = doc.Styles.Add("Code");
code.Font = PdfFontFamily.Cousine;
code.FontSize = 8;

// The pictures you allow, by the names that the text uses for them.
var pictures = new Dictionary<string, PdfImage> { ["logo"] = PdfImage.FromFile("logo.png") };

var section = doc.AddSection();
section.AddMarkdown(text, images: name => pictures.GetValueOrDefault(name));
doc.Save("manual.pdf");
```

- **Pictures come only from `images`.** It is given the address as the text has it, once for each, and returns a picture, or `null` for none. Look the address up in a list of your own.
  Never pass it to `PdfImage.FromFile` or to a download: then a stranger's text says which file is read.
- A picture has to be in a paragraph of its own. Its words are the description for screen readers. It has the size that its file asks for, and is made smaller where
  there is less room: `OfType<ImageBlock>()` gives the pictures, to set a `Width`.
- A style named `Quote` or `Code` gives quotations and code its look, when it is there **before** `AddMarkdown` is called. Of `Code`, code within a line takes the font alone.
- Where the document has [patterns to divide words](text-and-paragraphs.md#divide-words-at-the-end-of-a-line), they divide the words of the text too, but never its code.
- Cousine lacks some characters, such as Chinese ones. A style `Code` with a [font that has them](fonts.md#characters-from-another-font) helps there.

## What is left out, and how you learn of it

After the document is rendered or saved, `doc.Warnings` has a warning of the kind `MarkdownLeftOut` for each kind of thing that is not in it: tags of HTML,
comments and scripts, links, addresses that no link uses, pictures, lists too deep in one another, and tables of too many columns. It has the first of them and how many there are, on the page where that would be. `Source` is what the text was added to.

**A document without such a warning has every word**, but for the two things that Markdown never shows: the title of a link and the language of a block of code. That goes further
than the rules of Markdown:

- `[Note]: important` is by the rules the address of a link named "Note". Where no link uses it and it is no address, it stays as text. `[1]: https://example.com` that no
  link uses is left out, with a warning, and so is `[//]: # (a comment)`.
- A row with more cells than its table has columns keeps them: the last cell has the rest, with `|` between.

## What it does not do

- Footnotes, formulas, and addresses without `<` and `>` are in no part of Markdown that is read. They stay as the text they are, with their signs, and no warning tells of it. So does the box in `1. [ ] to do`, where the point has a number.
- The title of a link (`[words](address "title")`) and the language of a block of code are not used. Code has no colors.
- Rare names of characters stay as they are: `&copy;` and about 250 others are read, `&ngE;` is not.
- Lists and quotations are read 20 deep in one another, and tables with 40 columns. What is beyond that is there as text, with a warning.
- An address of more than 2,000 characters is not linked, and nor are more than a million characters of addresses in one text.
- Tables, pictures and lines in a list or a quotation start at the left edge, not at the indent.
- It makes no Markdown from a document or a PDF.
