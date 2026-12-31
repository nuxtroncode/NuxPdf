---
title: Text and paragraphs
description: Headings, bold and marked text, alignment, indents, borders, lists, links, footnotes, tab stops, text in columns and named styles in a NuxPdf document.
order: 20
---

# Text and paragraphs

## Headings and formatted text

```csharp sample=HeadingsAndParagraphs
using NuxPdf;
using NuxPdf.Layout;

var doc = new Document { Title = "Field guide" };
doc.PageSetup.Size = new PageSize(612, 396);    // half a Letter sheet
var section = doc.AddSection();

// Level 1 is the largest. Levels go down to 6.
section.AddHeading("Field guide");
section.AddHeading("Before you leave", level: 2);
section.AddParagraph("Check the weather and tell someone where you are going.");
section.AddHeading("On the way", level: 2);
section.AddParagraph("Keep to the marked path. The birds on the cliff breed until July.");

var paragraph = section.AddParagraph();
paragraph.AddText("Mix ").AddBold("bold").AddText(", ").AddItalic("italic");
paragraph.AddText(" and ");
var styled = new TextStyle { Color = PdfColor.Red, Underline = true, FontSize = 14 };
paragraph.AddText("styled", styled);
paragraph.AddText(" text in one paragraph. Water is H");
paragraph.AddText("2", new TextStyle { Subscript = true }).AddText("O.");

doc.Save("text.pdf");
```

- `AddHeading(text, level)` takes a level from 1 to 6; another number throws `ArgumentOutOfRangeException`. A heading is bold, stays on the same page as the
  paragraph after it, shows as a bookmark in the viewer and is a real heading for a screen reader.
  Level 1 is 20 points, level 2 is 15, level 3 is 12, and levels 4 to 6 are 11. That look is the style
  of its level, `doc.Styles.Heading1` to `Heading6`, which you can change: see
  [Headings and their styles](#headings-and-their-styles).
- `AddText`, `AddBold` and `AddItalic` return the paragraph, so they can be chained.
- A `TextStyle` can set `Font`, `FontSize`, `Color`, `Bold`, `Italic`, `Underline`, `Superscript`,
  `Subscript`, and the three of [Text that is struck through, marked or spaced out](#text-that-is-struck-through-marked-or-spaced-out). What it leaves unset comes from the paragraph's `TextStyle`, then from the named style of
  the paragraph if it has one, then from the `TextStyle` of the table cell, the row and the table or of
  the text frame that the paragraph is in, and in the end from the document's `Font`, `FontSize` and
  `TextColor`.
- `FontSize` of a `TextStyle` and of a named style was called `Size` up to the eighth preview. The old name still sets the same value, with a
  warning of the compiler. Version 1.0.0 no longer has it.
- `Superscript` and `Subscript` do not change the height of a line, unless a whole line is raised or lowered and has
  both, or sizes that differ: then it is as high as its letters need. Such a line has no other text to be above or
  beneath, so it is placed as a line of small letters.
- A line end in the text (`"\n"`, `"\r\n"` or `"\r"`) or `AddLineBreak()` starts a new line in the same paragraph.
  In a heading, its bookmark and its entry in a table of contents stay on one line, with a space there.
- Every space in the text is kept: the spaces that a paragraph starts with, those after a line end, and
  several spaces in a row. In a font whose characters all have one width, `"  7 points"` beneath
  `"100 points"` has its 7 under the last 0. Spaces are left out in two places only. Where a word does
  not fit after the spaces before it, it starts a line and those spaces are in neither line. And spaces
  at the end of a paragraph or before a line end are not drawn, so right-aligned text ends at the right
  edge. This suits a listing, and it shows every stray space in your data: trim text that should not
  start with spaces.
- Formatting that many paragraphs share goes into a named style: see [Styles](#styles).

## Text that is struck through, marked or spaced out

```csharp sample=MarkedText
using NuxPdf;
using NuxPdf.Layout;

var doc = new Document { Title = "Offer" };
var kicker = doc.Styles.Add("Kicker");
kicker.FontSize = 9;
kicker.LetterSpacing = 2;           // points added after each letter
doc.PageSetup.Size = new PageSize(612, 264);    // a third of a Letter sheet
var section = doc.AddSection();

section.AddParagraph("DRAFT 3", kicker);
section.AddHeading("Offer 1042");

// An old price. Say it in words too: a screen reader does not say that text is struck through.
section.AddParagraph("Oak table, was ")
    .AddText("£1,290.00", new TextStyle { Strikethrough = true })
    .AddText(", now ").AddBold("£990.00");

// As with a marker pen: the color is behind these words alone.
var changed = new TextStyle { Highlight = PdfColor.FromHex("#FFF1A6") };
section.AddParagraph("The pieces are stored until they are collected, ")
    .AddText("on 30 June 2027 at the latest", changed).AddText(".");

doc.Save("offer.pdf");
```

- `Strikethrough` draws a line through the middle of the letters, in their color. `Highlight` is a color behind the words, as high
  as a line of the largest letters in it. Both go on over spaces, bold words and links. Between lines set far apart, white shows,
  and with an exact `LineHeight` lower than the letters the band of a line covers the feet of the letters above it.
- `LetterSpacing` is a number of points added after each letter; below 0 the letters are closer. It is not counted after the last
  letter of a line, so right-aligned text ends where all other text ends. A number that is not finite throws
  `ArgumentOutOfRangeException`. Where letters stand far apart, the file also has their words as text, so that programs that read
  that text copy words and not single letters.
- All three can be set wherever bold can: on some words, a paragraph, a cell, a row, a table and a named style. `false` and 0 take
  them away again. `Highlight = null` means "as around it", so inside marked text use the color of the paper: `PdfColor.White`.
- A line through text and a color behind it are drawn, and a screen reader does not say them. Where they mean something, say it in
  words too: "was £1,290.00, now £990.00".

## Text with no more than so many lines

```csharp sample=ShortenedText
using NuxPdf;
using NuxPdf.Layout;

var products = new[]
{
    (Name: "Solid oak table with rounded corners and turned legs", Text: "Oiled twice by hand. Seats eight people, or ten with the leaf that is stored beneath the top. The legs come apart, so that it goes through every door. Made in our own workshop in ten weeks, and delivered to the room you want it in."),
    (Name: "Bench", Text: "Oak, as long as the table."),
};

var doc = new Document { Title = "Autumn list" };
doc.PageSetup.Size = new PageSize(612, 396);    // half a Letter sheet
var section = doc.AddSection();
foreach (var product in products)
{
    section.AddHeading(product.Name, 2).MaxLines = 1;
    // Two lines at most: a longer text ends with "…".
    section.AddParagraph(product.Text).MaxLines = 2;
}

// In a table, for every cell of a column.
var table = section.AddTable();
table.AddColumn(150).MaxLines = 1;
table.AddColumn();
table.AddHeaderRow("Name", "Price");
foreach (var product in products) table.AddRow(product.Name, "on request");

doc.Save("shortened.pdf");
// A warning for each text that was shortened. The whole text is still in the file.
foreach (var warning in doc.Warnings.Where(one => one.Kind == LayoutWarningKind.TextShortened)) Console.WriteLine(warning.Message);
```

- `MaxLines` is the most lines of a text, 1 or more. Longer text ends with "…" in the last of them. Set it on a paragraph, on a named style,
  or on a table column for each paragraph in its cells. The paragraph comes before its style, and the style before the column;
  `int.MaxValue` on a paragraph shows all of it again.
- The "…" follows the last whole word that has room with it, and looks as that word does. Where a line has one long word alone, the word is
  cut. A number is never cut: "1,250…" for 1,250,000 would be another number. Nor is a date or a telephone number of digits with
  `-`, `.`, `/`, `:` or a space between them, such as 2027-06-30. A font without "…" gets three dots.
- **This hides no secret.** What is left out is not seen, but all of it stays in the file: a screen reader reads it, and anybody can copy
  it. Leave out of the text yourself what the reader may not know, such as the rest of an account number.
- `doc.Warnings` has a warning of the kind `TextShortened` for every text that was shortened, with the paragraph as its `Source`. It
  tells you that readers do not see all of it: where that is what you want, leave this kind out when you print the warnings.
- The numbers of footnotes in the part that is left out follow the "…", so no note is lost. Page numbers, links and form fields there are
  not on the page. A shortened heading is whole in the bookmarks and in the table of contents.
- It counts lines, not height. In a table row with an exact `Height`, what is too tall is cut off as before: see
  [Rows of an exact height](tables.md#rows-of-an-exact-height).

## Where a line breaks

A line breaks at the last place where the text still fits. These are the places, and the rules that
keep text together:

1. After a run of spaces (U+0020 only). The spaces at the break are not drawn. Every other space
   character holds its neighbours together.
2. After `-`, U+2010, `/` or `\` that has two letters directly before it and two letters directly
   after it. A letter with its combining marks is one letter.
3. After an en dash or em dash that a letter follows.
4. At a soft hyphen (U+00AD). If the break is taken, a hyphen is drawn and must fit on the line; a
   font without `-` draws nothing there. Otherwise nothing is drawn and it has no width.
5. At a zero-width space (U+200B). Nothing is drawn, taken or not.
6. Never beside U+00A0, U+202F, U+2011 or U+2060. The word joiner is never drawn. Other
   characters that show nothing, such as the zero-width joiner and the marks of direction, are not drawn
   either, and lines break as if they were not there.
7. The rules hold across runs of different formatting and across fields. A page number counts as
   digits.
8. A part with no break place that is wider than a whole line starts a line and is cut after the
   last of `/ \ - . , : ; @ _ ? & = #` in the second half of what fits, else after the last
   character that fits. At least one character to a line, never inside a surrogate pair, never
   before a combining mark. No hyphen is drawn. In a table, a warning tells of a word or a number cut so: see
   [Tables](tables.md).
9. A font without U+2010 or U+2011 draws `-`. One without U+202F draws its no-break space, and one
   without U+00A0 a space. The line and paragraph separators (U+2028, U+2029) break the line as a
   line end does; `DrawString`, one line, draws a space for each.
10. Beside a Chinese or Japanese character, in the text of any language: after any character, but never before a closing mark
   such as `。`, `、` or `）`, a small kana, `ー` or `々`, never after an opening mark such as `（`, and not inside `……` or
   `——`. A number stays with its sign, as in `￥3,500` and `15％`. The rules are those of Unicode (Standard Annex 14).
   A space before such a closing mark or after such an opening one is no place either, unless the two have no room on one line.
   Korean text breaks at its spaces.
11. Not at the spaces before `?`, `!`, `:`, `;`, `»` or `›` that stands alone, as in the French "Où est-il ?", nor after a
   `«` or `‹` that stands alone. Where the word and its mark are wider than the line, it breaks there after all.
12. With `doc.KeepOneLetterWordsWithNext = true`, not after a word of one letter in Polish, Czech or Slovak text (`Language` of the document, the paragraph or the words), as
   in "w domu", unless a row of such words is wider than the line. It is off until you set it.
13. Everything else stays together: digits beside a hyphen or slash, a hyphen that starts a word, two
   slashes, a dash before a closing mark.

What that means in practice:

- There is no break before a digit: "555-0100", "2026-12-13", "COVID-19" and "12/13/2026" stay whole.
  So do short words such as "e-mail", "T-shirt", "km/h" and "I/O", which have fewer than two letters
  on one side. "state-of-the-art" and "and/or" may break after the hyphen or the slash.
- A word wider than its cell or its column, such as a long address, is cut and never runs over the
  edge: `https://example.org/` on one line and `reports/2026/` on the next. The first of two slashes is
  no place to cut, so the slashes of an address stay together: where both fit, `ab//cd` is cut after
  `ab//` and not after `ab/`.
- Use U+2011, the non-breaking hyphen, where a hyphen must not break, and U+00A0 where a space must
  not. Put a soft hyphen (U+00AD) where a long word may be hyphenated: `"co\u00ADoperation"` is
  drawn as "cooperation", or as "co-" at the end of one line and "operation" on the next. A reader of
  the file is told that the hyphen stands for the soft hyphen, so it can tell it from a real hyphen.
- A character that holds its neighbours together forbids a break beside itself only. A space next to
  it is still a place to break: `"ab\u2011 cd"` breaks at the space.
- A soft hyphen, a zero-width space and a word joiner are left out of bookmark titles and of the
  labels of links. The lines of a form field of several lines break by the same rules.

## Divide words at the end of a line

Give the document the patterns of its language, and words are divided with a hyphen where a line would otherwise stay visibly empty.
Justified text loses its wide gaps, and a long word in a narrow table cell is divided and not cut.

The patterns are in a package of their own, `NuxPdf.Hyphenation`, always in the same version as `NuxPdf`:

```text
dotnet add package NuxPdf.Hyphenation --prerelease
```

```csharp sample=Hyphenation
using NuxPdf;
using NuxPdf.Layout;

var doc = new Document { Title = "Maintenance agreement", Language = "en-GB" };
doc.PageSetup = new PageSetup { Size = new PageSize(315, 298), Margins = new Margins(36, 60, 36, 60) };
// From the package NuxPdf.Hyphenation, for each language of the document.
doc.Hyphenation.Add(LanguagePatterns.For("en-GB"));
doc.Hyphenation.Add(LanguagePatterns.For("de"));
doc.Styles.Normal.Alignment = TextAlignment.Justify;

var section = doc.AddSection();
section.AddHeading("Maintenance");
section.AddParagraph("The workshop is responsible for the maintenance of the bicycles named in this agreement, and for the documentation of every replacement.");
// A name that is to stay whole.
section.AddParagraph("Sample Maintenance Limited").Hyphenate = false;
// A paragraph in another language: a screen reader says it in that one, and it is divided by the patterns for German.
section.AddParagraph("Verbindlich ist die englische Fassung.").Language = "de";
// Some words in another language: only they are said and divided in German.
section.AddParagraph("The contract calls this ").AddText("Treu und Glauben", new TextStyle { Language = "de" }).AddText(", which is good faith.");

doc.Save("hyphenation.pdf");
foreach (var warning in doc.Warnings) Console.WriteLine(warning.Message);
```

**NuxPdf itself has no patterns:** without them words are divided only at a soft hyphen (U+00AD). `LanguagePatterns.For(...)` of the package has these:

| Language | Name | | Language | Name |
|---|---|---|---|---|
| Danish | `da` | | Norwegian | `nb`, `nn` or `no` |
| English | `en-GB` or `en-US` | | Polish | `pl` |
| French | `fr` | | Portuguese | `pt` |
| German | `de` | | Spanish | `es` |
| Italian | `it` | | | |

- A region may follow, as in "de-AT" or "pt-BR", and the patterns are those of the language. "en" alone is refused, as the two are divided differently, and so is
  a language that is not in the table: the message names those that are. Take the name that the text has: patterns for "no" are not used for text in "nb".
- Text in another English, such as "en-AU", "en-CA" or "en-IE", is not divided by the patterns for "en-GB" or "en-US", and `LanguagePatterns.For("en-AU")` is refused. Do not call the document British for
  that: a screen reader goes by its language. Read a pattern file that suits it, such as `hyph-en-gb.tex`, under its own name: `new HyphenationPatterns("en-AU", text)`.
- Give both packages the same version. With another one, `LanguagePatterns.For` throws an `InvalidOperationException` that names the two.
- The patterns were made by others, and their licences ask that their notices stay with them. When you ship a program with the package, ship its file `LICENSE` too.
- Patterns do not know every word: those for Danish divide "medarbejder" after "me". A soft hyphen in a word says where it is divided instead.
- **For another language,** read a pattern file yourself. Files exist for many languages. They are made for TeX, and are often named like `hyph-sv.tex`. Read the licence at the top of
  a file before you put it into your project, and do not write patterns yourself: tell the user which file is missing.
  `new HyphenationPatterns("sv", text)` takes the **text** of a file, not its path: one for TeX, or the patterns alone with spaces or line ends between
  them. Reading a large one takes some hundredths of a second, so keep the object: it can be used for many documents, on several threads too.
- **The language decides.** Patterns for "de" are used for text in "de", "de-DE" and "de-AT"; those for "en-GB" are not used for "en-US". Where two fit, the longer
  name wins. The language of the text is `doc.Language`, the `Language` of a paragraph or a style, or that of [some words](#words-in-another-language). `doc.Language` is "en-US" until you set it: a
  warning of the kind `NoHyphenation` says that no text was in a language with patterns.
- With patterns, all text is divided, but not headings and their titles in a table of contents. `Hyphenate = false` on a paragraph or a style keeps its words whole there too, and
  `doc.Styles.Heading1.Hyphenate = true` divides headings. To keep one word whole, such as a name, put a word joiner (U+2060) in it.
- A word that is wider than its line would be cut after any letter. The patterns divide it instead, in headings, tables of contents, links and paragraphs with
  `Hyphenate = false` too.
- **Never divided:** a text between two spaces that has a digit, `@`, `_`, `\`, `#` or `=` in it, or a dot between two letters, such as an address or the name of a file; words in
  capitals or with a capital inside, such as NASA and GmbH; and links that have room on a line. Text in a font whose letters are all equally wide, such as Cousine,
  is taken for code and stays whole too, unless you set `Hyphenate = true` on its paragraph or style. Code in a [Markdown text](markdown.md) is never divided, whatever its font: what is wider than its line is cut without a hyphen. A word with a soft hyphen is divided only there.
- Two letters at least stay before the hyphen, and two or three go to the next line: `LanguagePatterns` takes what the makers of the patterns say, and `new HyphenationPatterns(...)` three.
  `LettersBefore` and `LettersAfter` of the patterns change that.
- At most two lines in a row end with a hyphen, and the last word of a paragraph stays whole, unless a line would be torn apart.
  In a narrow column of a language with long words, such as German, that happens, and more than two lines in a row end with a hyphen.
- No page and no [column of text](#text-in-columns) ends inside a word, with three exceptions: in a table cell, where more than three lines in a row end with a hyphen, and on a page so low that it has no
  room for the lines that would have to stay together and for their footnotes.
- A text of more than 2,000,000 characters or 2,000 different letters, or with a pattern of more than 64 letters, is refused with an `ArgumentException`.
- The file says that the hyphen at the end of the line stands for a soft hyphen (U+00AD), as the PDF standard asks for. A program that copies, searches or reads the text aloud can tell by it
  that both parts are one word.

## Words in another language

`new TextStyle { Language = "de" }` says that some words of a paragraph are in another language than the rest, as in
`AddText("Treu und Glauben", new TextStyle { Language = "de" })`. `AddLink` takes such a style too.

- **A screen reader says these words in their language.** They have a tag of their own (`Span`) with it in the PDF.
- They are divided by the patterns for their language, where the document has some, and stay whole where it has none. A word that is in two languages is divided by the patterns
  for the one that most of its letters are in.
- `KeepOneLetterWordsWithNext` goes by their language too.
- Nothing of their look changes. A name, a word that readers of the text know anyway, or one that is in the dictionary of the language of the text needs no language of its own.
- On the `TextStyle` of a paragraph, a table, a row, a cell or a text frame it is the language of the paragraphs in it. One that has a `Language` itself, or in its named style, keeps that.
- A heading is in one language where it stands in a table of contents and in the bookmarks. So is what a screen reader is told of words that `MaxLines` leaves out.
- In a [Markdown text](markdown.md#html-in-a-text), write `<span lang="de">Treu und Glauben</span>`.

## Alignment, indents and spacing

```csharp sample=ParagraphFormatting
using NuxPdf;
using NuxPdf.Layout;

var doc = new Document { Title = "Paragraph formatting" };
doc.PageSetup.Size = new PageSize(612, 396);    // half a Letter sheet
var section = doc.AddSection();

// Sizes are in points: 72 to the inch.
var centered = section.AddParagraph("Centered, with space above and below.");
centered.Alignment = TextAlignment.Center;
centered.SpaceBefore = 12;
centered.SpaceAfter = 12;

var justified = section.AddParagraph(
    "Justified text is stretched so that both of its edges are straight. " +
    "It takes a few lines to show, so this paragraph goes on for a little " +
    "longer than the others on the page do.");
justified.Alignment = TextAlignment.Justify;
justified.LeftIndent = 36;
justified.RightIndent = 36;
justified.FirstLineIndent = 18;
// One and a half times the font's own line height.
justified.LineSpacing = 1.5;

var small = section.AddParagraph("Small grey text for a whole paragraph.");
small.TextStyle = new TextStyle { FontSize = 9, Color = PdfColor.Gray };

section.AddPageBreak();
section.AddParagraph("This paragraph starts the second page.");

doc.Save("paragraphs.pdf");
```

| Property of a paragraph | What it does | Default |
|---|---|---|
| `Alignment` | `Left`, `Center`, `Right` or `Justify` | not set (`null`): as the style, the table cell or column, or `Normal` says, and else at the left |
| `SpaceBefore`, `SpaceAfter` | Space above and below, in points. The space above is left out at the top of a page, and for the first block in a table cell or a text frame: `CellPadding`, or the `Padding` of the frame, sets the space there | 0 and 6 |
| `LeftIndent`, `RightIndent`, `FirstLineIndent` | Indents, in points | 0 |
| `LineSpacing` | A multiple of the font's own line height | 1 |
| `LineHeight` | An exact distance from line to line, in points. Replaces `LineSpacing` | not set |
| `KeepWithNext` | Keeps the paragraph on the page of the block after it | off |
| `PageBreakBefore` | Starts the paragraph on a new page | off |
| `WidowControl` | Never leaves one line of the paragraph alone on a page | on |
| `MaxLines` | The most lines; longer text ends with "…": see [Text with no more than so many lines](#text-with-no-more-than-so-many-lines) | not set |
| `Language` | The language of the text, such as "de", where it is not that of the document. A screen reader says it in that language | the document's |
| `Hyphenate` | Lets words be divided, where the document has [patterns](#divide-words-at-the-end-of-a-line) | on, but off in headings |
| `TextStyle` | A `TextStyle` for the whole paragraph | the document's |
| `ParagraphStyle`, `Style` | A named style for the paragraph, as an object or by its name: see [Styles](#styles) | none |

Between paragraphs, a section also takes `AddPageBreak()`, `AddSpacer(height)` and `AddHorizontalLine()`, which
draws a horizontal line. Each returns what it added, as `AddParagraph` does. A spacer before something that does
not fit beneath it, such as a tall table row, stays on its page, which can then be blank. A page break only where little
room is left (`AddPageBreak(unlessRoomFor: 200)`) and several blocks that stay on one page (`AddKeepTogether()`) are in
[Page size, margins, headers and footers](page-setup.md#start-a-new-page-and-keep-blocks-on-one-page).

A measure that can never be meant throws `ArgumentOutOfRangeException` where it is set, and the message names what is allowed: NaN for any of them, a
font size that is not above 0 or a `LineHeight` below 0, or one of them above 14,400 points, the longest page that every viewer shows (a `LineHeight` of 0 says that there is none), a margin or a `LineSpacing` below 0, a spacer, an image, a code or a text frame of a size below 0, a padding below 0 in a table or a
text frame, and an indent or the place of a text frame that is infinite. So does one that no page can hold:
a margin, `LineSpacing`, padding or finite row height above 2,147,483,647, and a `LeftIndent`, a
`FirstLineIndent` or the place of a text frame beyond that either way. An alignment that is not one of the values of `TextAlignment` throws the same.
The space around a paragraph can be negative: `SpaceBefore = -6` moves it up.
An indent is taken as it is, without a warning: text with a `LeftIndent` wider than its table column starts outside the
column, and one wider than the page puts it off the paper.

`Justify` makes the spaces of a full line wider, so that the line ends at the right edge. The spaces a
line starts with keep their width, and so do no-break spaces. The last line of a paragraph is not justified, and nor is a line that
ends with a line end or has a tab in it.

Where pages break around a paragraph:

- `WidowControl` keeps two lines together at each end of a paragraph that is divided between pages, in
  the text of a section and in a table cell alike. One line can stay alone where the paragraph follows an
  `AddSpacer` in a table cell.
- `KeepWithNext` puts the paragraph on the page where the next block starts. The start of a paragraph
  is its first two lines (one, if its `WidowControl` is off), the start of a table its header rows and
  its first row. When the next block is kept with the one after it, all of it counts, and so does the
  start of the block after it, as far as they fit on one page together.
- Paragraphs that are each kept with the next and do not fit on one page together with the start of
  what follows them, such as a long run of headings, fill their pages as they do without `KeepWithNext`.
  Only the last of them is kept: it is on the page where the text after them starts. A run that fits
  on a page stays together where what follows needs a page for itself. In a table cell this holds
  where each of the paragraphs fits on a page.
- A heading in such a run still has at least the start of its text on its page, where a page has room for
  both. The text is divided beneath the heading. A text too short to be divided stays with the heading, and
  the block it is kept with goes on without it. Headings beneath one another stay together above the start
  of their text where a page has room for that, and in a table cell that starts with them where half a page has.
- Blank space (`AddSpacer`), a rule (`AddHorizontalLine`), a text frame and a paragraph without text between
  the paragraph and the next block do not end that: a heading stays on the page of its text though one of
  them stands between the two, in a table cell too. Where the heading cannot be kept, because what
  follows needs a page of its own, they stay beneath the heading. Space or a rule taller than a quarter
  of the room a page has for text does end it: so much space parts the two on purpose. Where nothing
  follows them that the heading could be kept with (the section ends, a page break follows, or something
  that needs the page for itself), they move no heading: it stays where it fits.
- A kept paragraph that fits on one page with that start moves to the next page whole when it does
  not fit beneath what is on the page. One that has no room on a page together with that start and the
  heading above it starts beneath the heading instead.
- A longer one fills each page. When the next block cannot start beneath its end, its last two lines go
  to the next page with that block (its last line, if `WidowControl` is off).
- Kept paragraphs that are taller than a page together are kept two at a time: a paragraph that does
  not fit on a page with the whole of the next sends its last two lines over with it. A page of such a
  chain can end with room to spare. In the text of a section one paragraph above a kept one of almost a page
  stays with its start: the long one is divided where the next block has no room with both. In a table cell it is not, and
  the paragraph above can be parted from it.

## Borders and padding

A paragraph can have a line on any of its four sides: a box around a notice, or a rule to sign on.

```csharp sample=ParagraphBorders
using NuxPdf;
using NuxPdf.Layout;

var doc = new Document { Title = "Consent form" };
doc.PageSetup.Size = new PageSize(612, 264);    // a third of a Letter sheet
var section = doc.AddSection();

// A box: the same pen on all four sides, and 6 points between the lines and the text.
var notice = section.AddParagraph(
    "Read this form before you sign it. Ask us about anything that is not clear.");
notice.Borders = Borders.All(new PdfPen(PdfColor.Gray, 0.75));
notice.Padding = 6;
// The space after the paragraph is outside the box.
notice.SpaceAfter = 48;

// A rule to sign on: a line above the text only. The text area of this page is
// 6.5 inches wide, so a right indent of 3.5 inches leaves a rule of 3 inches.
var signature = section.AddParagraph("Signature");
signature.Borders = new Borders { Top = new PdfPen(PdfColor.Black, 1) };
signature.Padding = 2;
signature.RightIndent = PdfUnit.Inch(3.5);

doc.Save("borders.pdf");
```

| Property of a paragraph | What it does | Default |
|---|---|---|
| `Borders` | A `Borders` with a pen for each side: `Left`, `Top`, `Right`, `Bottom` | no lines |
| `Padding` | Space between each line and the text, in points | 0 |

- `Borders` is the class a table cell uses for its own lines. `Borders.All(pen)` puts one pen on
  all four sides and `Borders.Horizontal(pen)` on the top and the bottom. A side without a pen has no
  line.
- The lines form a box from the paragraph's left indent to its right indent, and they are drawn inside
  it. A side with a line moves the text in by the width of its pen plus `Padding`, so the text area gets
  narrower and the paragraph taller.
- Four sides with the same pen, or with pens that are equal, are drawn as one rectangle with joined
  corners. Otherwise each side is a line of its own.
- Where the padding at the left and the right would leave the text no room, as in a narrow table column,
  it is made smaller there, so that the box is not wider than its column.
- A link, a bookmark or a contents entry that leads to a paragraph with a line above it leads to the top
  of the box.
- A first line that hangs left of the left indent (a negative `FirstLineIndent`) is inside the box: the
  box starts where that line does.
- Only a side that has a line gets padding. That is why "Signature" starts where its rule does.
- `SpaceBefore` and `SpaceAfter` stay outside the box.
- A paragraph that continues on the next page has its left and right lines on both pages. The top line
  is only above its first line of text, and the bottom line only beneath its last.
- With `KeepWithNext`, a paragraph that fits on a page stays whole and on the page of the next block. In the
  text of a section, one that has no room for that on a page together with the heading above it starts
  beneath the heading instead. A longer one fills each page. When the next block cannot start beneath its
  end, its last two lines go to the next page with that block (its last line, if `WidowControl` is off).
- The lines are marked as decoration, so a screen reader skips them.

## Lists and links

```csharp sample=ListsAndLinks
using NuxPdf;
using NuxPdf.Layout;

var doc = new Document { Title = "Lists and links" };
doc.PageSetup.Size = new PageSize(612, 396);    // half a Letter sheet
var section = doc.AddSection();
section.AddHeading("Rowing day");

section.AddBullet("Bring clothes that may get wet");
section.AddBullet("and dry ones for the way home", level: 1);
section.AddNumbered(1, "Sign in at the boathouse");
section.AddNumbered(2, "Choose a life jacket");

section.AddParagraph()
    .AddText("Read more at ")
    .AddLink("nuxpdf.com", "https://www.nuxpdf.com")
    .AddText(".");

// A link inside the document leads to the paragraph that has the anchor.
section.AddParagraph()
    .AddInternalLink("Jump to the appendix", "appendix")
    .AddText(", which is on page ")
    .AddPageReference("appendix")
    .AddText(".");

section.AddPageBreak();
section.AddHeading("Appendix", level: 2).Anchor = "appendix";
foreach (string rule in new[] { "Keep to the right.", "Keep clear of the ferry.", "Nobody rows alone." }) section.AddBullet(rule);

doc.Save("lists-and-links.pdf");
```

- `AddBullet(text, level)` and `AddNumbered(number, text, level)` each add one item. You give the number
  yourself. Level 0 is the outer list and 19 the deepest; another number throws `ArgumentOutOfRangeException`. For a text that has its lists in Markdown already, use [`AddMarkdown`](markdown.md).
- The text of an item is indented by 18 points, and by 18 more for each level. The bullet or the number stands
  in that indent. At the usual size of 11 points, level 0 has room for numbers up to 99. A wider number
  pushes the first line of its text to the right; the lines beneath it stay at the indent. Larger
  text needs more room: above 12 points, "10." is already too wide for the indent.
- For a long list, set `LeftIndent` of every item to a width that its widest number fits in, as below. The
  numbers then end in one column and all the text starts in another. A number with its dot and the gap
  after it takes about 0.68 of the text size, plus 0.56 for each digit: 26 points for three digits at 11 points,
  32 for four.
- `ListMarker` of any paragraph is the text of its bullet or number, for markers such as `"a)"` or `"Article 12"`.
  Set `LeftIndent` with it. The same rule holds: text that would touch the marker starts after it, and on
  the next line where no word has room there. A marker is one line and is not broken. The number of a heading that is
  set so, as in `AddHeading("Scope", 2).ListMarker = "2.1"`, is in its bookmark and in the table of contents too: "2.1 Scope".
  For a screen reader it is a heading with its number, not an item of a list. Every other paragraph with a marker is an item of
  a list. One with a `StructureType` of its own, such as `"BlockQuote"`, is that within the item.
- A paragraph with a border line at its left has the marker left of that line. A marker wider than the
  indent runs over the line, so give such a list a `LeftIndent` that is wide enough.
- `AddLink(text, url)` is blue and underlined unless you pass a `TextStyle`. The address may be relative.
  A character a web address cannot hold, such as `ü`, a space or a double quote, is written as
  percent-encoded UTF-8 (`%C3%BC`). In the PDF an absolute address is also written in its standard
  form (lower-case scheme and host, `.` and `..` parts removed, a backslash in the path of an `http`, `https` or `file` address as a slash); RTF keeps the
  address as given, with only those characters encoded. Every scheme is written as it is given,
  `javascript:` and `file:` too, so a program that takes an address from a user checks the scheme itself
  first, and lets through `http`, `https` and `mailto`, for example.
- Any paragraph can have an `Anchor`, a name for its place. `AddInternalLink("Jump to it", "appendix")` jumps to the paragraph with the anchor `appendix`, and
  `AddPageReference("appendix")` writes the number of the page it is on. An anchor does not show in the viewer's list of bookmarks: what does is a heading, or
  a paragraph with an `OutlineLevel`. That number is a link as well.
  A number in a heading is in its bookmark and in the table of contents too.
  An anchor in a header or a footer is on the first page that shows it, unless a paragraph of the text has
  the same one.
  Where no paragraph has the anchor, the link leads nowhere and the number is 0, and `doc.Warnings` has a
  warning of the kind `MissingAnchor` that names it.
  Give each paragraph an anchor of its own. Where two have the same one, links and numbers lead to the last of
  them in the text, and `doc.Warnings` has a warning of the kind `DuplicateAnchor` with the name and both pages.
- A link on spaces alone, or on characters that show nothing, is no link in the file.
- `section.AddTableOfContents()` lists the headings of the document, down to level 3, with their page
  numbers. Set `MaxLevel` on what it returns to list more levels or fewer. Headings in table cells and
  text frames are in it too, unless the list itself is in a column that leaves an entry less than half
  an inch. Those in headers and footers are not. To leave one out, such as
  the title on a cover, set its `OutlineLevel` to 0: it has no bookmark then either. An entry is indented by its level, so in a very narrow
  column the list can name such headings of one level and leave out those of a deeper one, and no
  warning says so.

A long numbered list with an indent of its own:

```csharp sample=LongNumberedList
using NuxPdf;
using NuxPdf.Layout;

var doc = new Document { Title = "References" };
var section = doc.AddSection();

for (int i = 1; i <= 120; i++)
{
    var entry = section.AddNumbered(i, $"Harbour log, volume {i}, {140 + i * 37 % 90} pages.");
    // Room for a number of three digits and the gap after it, for every entry of the list.
    entry.LeftIndent = 26;
}

doc.Save("references.pdf");
```

## Footnotes

`AddFootnote` puts a small raised number where the paragraph has got to, and the text of the note at the foot of the
same page, beneath a short line and above the footer:

```csharp sample=Footnotes
using NuxPdf;
using NuxPdf.Layout;

var doc = new Document { Title = "Annual report" };
doc.PageSetup.Size = new PageSize(612, 396);    // half a Letter sheet
var section = doc.AddSection();
section.AddHeading("Annual report");

section.AddParagraph("Net revenue rose to 59.8 million")
    .AddFootnote("Without the boats taken back under the guarantee.")
    .AddText(", and repairs grew for the third year.");

// A note with formatting and a link: a paragraph of its own.
var note = new Paragraph("See ").AddItalic("Leases")
    .AddText(" at ").AddLink("example.com", "https://example.com/leases");
section.AddParagraph("The lease ends in 2034").AddFootnote(note).AddText(".");

var table = section.AddTable();
table.AddColumn();
table.AddColumn();
table.AddHeaderRow("Yard", "Boats");
// A note in a cell belongs to the paragraph in the cell.
var row = table.AddRow("", "26");
row[0].AddParagraph("Kiel").AddFootnote("Work began in March.");

doc.Save("footnotes.pdf");
```

- The notes are numbered 1, 2, 3 through the document, in the order of the text. NuxPdf writes the number, in the font, the size and
  the color of the text before it, but is not underlined with it, and beside a link it has the color of the paragraph. It is a link to
  the note, and it is not in the bookmark or the contents entry of a heading.
- A note is set in 0.8 of `doc.FontSize`. For other formatting, or a link in the note, give a `Paragraph` in place of the text. It
  keeps the text style, the named style, the alignment, the indents and the spacing you set. Its borders, `KeepWithNext`,
  `PageBreakBefore` and `OutlineLevel` have no effect. `AddFootnote` returns the paragraph with the number, not the note.
- A line goes to the next page when its note has no room beneath it, and so does a table row or the part of a
  [row that is divided](tables.md#tables-that-run-over-many-pages). A heading goes with the text beneath it. A row, or a
  paragraph with `KeepWithNext`, that has no room on a page together with its notes is divided as one that is taller than a page.
- A long note goes on at the foot of the next page. Where what would start that page leaves it no room, as a row as high as the page
  does, the note has the page to itself and the text goes on after it: such a page can hold only the last lines of the note.
- Where a page has no room at all for a note, as beneath a row with an exact height that fills it, the note starts on a later page,
  and `doc.Warnings` has a warning of the kind `FootnoteOnLaterPage` with the number of the note and both pages.
- One `Paragraph` object that is added twice has the same number at both places and its note once on a page: once at the foot where both are on one page.
- The note of a header row is on every page that repeats the row. Where it would leave no room for the rows, only the first has it.
- Notes can be in the text of a section and in table cells. One in a header, a footer, a text frame or another
  note makes `Render`, `Save` and `ToRtf` throw `InvalidOperationException`, which says where it is.
- Notes stay clear of a [text frame](labels-and-fixed-positions.md#boxes-at-fixed-positions) near the foot of the page: they are above it.

### Numbers in a column, some with a note

In a column that is aligned to the right, the number of a note stands at the right edge and pushes the figure before it to the left. Give
the other cells of the column a blank of the same width, and the figures stand beneath each other:

```csharp sample=AStraightColumnWithFootnotes
using NuxPdf;
using NuxPdf.Layout;

var doc = new Document { Title = "Boats by yard" };
doc.PageSetup.Size = new PageSize(612, 396);    // half a Letter sheet
var section = doc.AddSection();
section.AddHeading("Boats by yard");
var table = section.AddTable();
table.AddColumn(200);
table.AddColumn(100, TextAlignment.Right);

// As wide as the number of a note, and nothing to see: a blank of the width of a digit, raised as the number is.
const string blank = "\u2007";
var raised = new TextStyle { Superscript = true };

(string Yard, string Boats, string? Note)[] yards =
    [("Kiel", "1,204", null), ("Oslo", "986", "Without the boats on loan."), ("Riga", "2,310", null), ("Cork", "745", null), ("Porto", "1,068", null)];
var header = table.AddHeaderRow("Yard");
header.AddCell().AddParagraph("Boats").AddText(blank, raised);
foreach (var (yard, boats, note) in yards)
{
    var paragraph = table.AddRow(yard).AddCell().AddParagraph(boats);
    if (note is null) paragraph.AddText(blank, raised);
    else paragraph.AddFootnote(note);
}

doc.Save("straight-column.pdf");
```

One blank is for notes 1 to 9. From note 10 on a number has two digits: give two blanks to the cells without a note, and one after the number
of a note below 10, `paragraph.AddFootnote(note).AddText(blank, raised)`. The figure beside note 11 is half a point off, as its two
digits stand closer together, and so are others in fonts whose digits differ in width.

## Tab stops

```csharp sample=TabStops
using NuxPdf;
using NuxPdf.Layout;

var doc = new Document { Title = "Price list" };
doc.PageSetup.Size = new PageSize(612, 396);    // half a Letter sheet
var section = doc.AddSection();
section.AddHeading("Price list");

foreach (var (item, price) in new[] { ("Coffee", "3.50"), ("Tea with lemon", "3.20"), ("Hot chocolate", "4.10"), ("Sandwich", "8.25"), ("Soup of the day", "6.75"), ("Apple cake", "4.80") })
{
    var line = section.AddParagraph();
    // A stop at the right margin: the price ends there, led up to by dots.
    line.TabStops.Add(TabStop.RightEdge(TabLeader.Dots));
    line.AddText(item).AddTab().AddText(price);
}

var columns = section.AddParagraph();
// 150 points from the left margin.
columns.TabStops.Add(new TabStop(150));
columns.TabStops.Add(new TabStop(300, TabAlignment.Center));
columns.AddText("Left").AddTab().AddText("At 150").AddTab();
columns.AddText("Centered on 300");

doc.Save("tab-stops.pdf");
```

A tab stop is measured from the left edge of the text area. `TabStop.RightEdge()` is a right-aligned
stop at its right edge, whatever the width of the page. After the last stop you set, a tab moves to the
next half inch. A tab stops at the right edge of its paragraph at the furthest, and a tab that starts at
or past that edge has no width. Spaces are kept, so spaces that follow a tab at the edge on the same line
are drawn past it, each as wide as a space, and so is an underline under them. Text that has no room
after a tab starts a new line.

- A tab ends where the text after it starts. At a left stop that is the stop itself. At a centered or a
  right-aligned stop it is the place from which that text has the stop in its middle or at its end. Text at
  a centered stop that would pass the right edge ends there instead. Text that is too wide for the room
  before its stop starts where the tab starts.
- A line with a tab in it is left-aligned and is not justified, whatever the `Alignment` of its
  paragraph: its tabs say where its text goes. The other lines of the paragraph keep their alignment.
- A stop is left-aligned, centered or right-aligned. There is no decimal tab stop, which would line
  numbers up at their decimal point: use a right-aligned stop and give the numbers the same number of
  decimal places.
- The dots of a leader are periods of the font of the tab. Where a period is narrower than 0.05 points,
  in Helvetica text smaller than 0.18 points, the leader has no dots. The dots are 1.6 times the width
  of a period apart, and a leader has 2,000 dots at most. In Helvetica that is a leader of about 890
  times the font size in points, 8,900 points at 10 points. A longer leader keeps the 2,000 dots
  nearest the text after the tab and leaves a gap after the text before it.
- Each dot is a whole number of these distances from the left margin, or from the left edge of the
  content of the table cell or text frame the paragraph is in, whatever the paragraph's indent. So the
  dots of lines one under another line up, as in a table of contents.
- A leader is one run of text in the file, whatever its number of dots: a reader that takes the text
  out of the file gets the periods, and the page holds one character of the font for each dot, before
  compression 1 byte in a standard font and 4 in one that is embedded. A thousand lines in Helvetica
  with a leader of 2,000 dots each make a file of under 200 KB.

## A line to write on

For a form to fill in on screen, see [Make PDF forms](make-forms.md). This is for one that is printed.

A line to write on, as a form has it, is an underlined tab. The underline of a tab runs from where the
tab starts to where it ends.

```csharp sample=LinesToWriteOn
using NuxPdf;
using NuxPdf.Layout;

var doc = new Document { Title = "Sign-up sheet" };
doc.PageSetup.Size = new PageSize(612, 264);    // a third of a Letter sheet
var section = doc.AddSection();
section.AddHeading("Sign-up sheet");
section.AddParagraph("I would like to come along on 19 June.");
var underlined = new TextStyle { Underline = true };

// The underline of a tab runs as far as the tab does: here from
// the end of "Name: " to the stop, 300 points from the left margin.
var name = section.AddParagraph();
name.TabStops.Add(new TabStop(300));
name.AddText("Name: ").AddText("\t", underlined);

// Two lines side by side. The tab between them is not underlined,
// so it leaves a gap, and the second line ends at the right margin.
var signed = section.AddParagraph();
signed.SpaceBefore = 24;
signed.TabStops.Add(new TabStop(200));
signed.TabStops.Add(new TabStop(240));
signed.TabStops.Add(TabStop.RightEdge());
signed.AddText("\t", underlined).AddTab().AddText("\t", underlined);

doc.Save("lines.pdf");
```

- An underlined tab is text that is one tab, `"\t"`, in a `TextStyle` with `Underline`. `AddTab()`
  adds a tab in the style of its paragraph, so it is underlined where the whole paragraph is.
- The line has the place, the width and the color that the underline of text of that size has. Next to
  underlined text of the same size and color it is one line with the underline of that text.
- The space above the paragraph is the room to write in: set `SpaceBefore`.
- A tab stop with `TabLeader.Dots` whose tab is underlined has both the dots and the line.
- A line under tabs alone is marked as decoration, so a screen reader skips it.

## Text in columns

Text that runs down one column and on at the top of the next, as in a newsletter:

```csharp sample=TextInColumns
using NuxPdf;
using NuxPdf.Layout;

var doc = new Document { Title = "The Garden Letter" };
var section = doc.AddSection();
section.AddHeading("The Garden Letter");

// What is added to it runs down the first column, and on in the next.
var columns = section.AddColumns(2);
columns.Gap = 24;
columns.Line = new PdfPen(PdfColor.LightGray, 0.75);
columns.AddHeading("A greenhouse for the winter", 2);
columns.AddParagraph("The new greenhouse opens on 12 June. It has room for 40 trays, and a bench for those who only want to look.");
columns.AddHeading("Water", 2);
columns.AddParagraph("The pump by the gate is repaired. Please turn it off when you leave.");
// What follows starts the next column.
columns.AddColumnBreak();
columns.AddHeading("Tools", 2);
columns.AddBullet("Bring borrowed tools back by Friday.");
columns.AddBullet("The large ladder stays in the shed.");

// Over the full width again, beneath the columns.
section.AddHeading("Dates for the summer", 2);
var dates = section.AddColumns(3);
foreach (string date in new[] { "12 June: the greenhouse opens", "3 July: summer party", "21 August: seed swap" })
{
    dates.AddParagraph(date);
}

doc.Save("garden-letter.pdf");
```

- `section.AddColumns(2)` returns a place to add to, as a section is one: text, headings, lists, tables, pictures and charts. It has 1 to 20 columns
  of the same width. What you add to the section after it has the full width again, beneath the columns. For a heading over all columns in the middle of the
  text, add it to the section, and call `AddColumns` again.
- **Take two columns for letters and articles, and three only for small print.** In a narrow column long words are cut in two, or divided with a hyphen where the document has
  [patterns](#divide-words-at-the-end-of-a-line), and justified text has wide spaces. Where words are cut, `doc.Warnings` has one warning of the kind `ColumnTooNarrow` for the columns, with the first of them and the width that is enough.
- The columns are filled to the foot of the page and go on on the next. Where the text ends they are made about equally high. A heading stays with
  its text, and pictures, charts and what is in `AddKeepTogether()` are not divided, so with many of these the columns end less evenly.
  Blocks in `AddKeepTogether()` that are higher than a column are divided, and `doc.Warnings` says so (`KeepTogetherDivided`).
- `Gap` is the space between two columns, 18 points unless you set it. `Line` draws a line in the middle of it. Columns that the gaps leave less than 1 point
  of width are refused: `Render`, `Save` and `ToRtf` throw `InvalidOperationException`, which says to use fewer columns or a smaller `Gap`.
- `AddColumnBreak()` starts the next column, and in the last column the next page. `AddPageBreak()` starts a page.
  `AddPageBreak(unlessRoomFor: 200)` does nothing in columns.
- A table goes on in the next column beneath its header rows. A picture or a chart that is wider than its column is made as narrow as the column; none goes over two.
- Footnotes stand at the foot of the page over its full width, not beneath their column. A line goes to the next page with its note where the
  note has no room, so a column can stay empty at the end of a page. The note of a header row is at the foot of the first page
  of its table only.
- A heading for the text beneath the columns belongs in the section, not at the end of the columns: there it can be left alone at the foot of a page.
- A page number in columns is that of the page its line is on, and so are page references and a table of contents that lead there.
- For things that belong beside each other, such as an address and a date, use [`AddSideBySide`](tables.md#side-by-side-without-a-table): in columns the text
  decides what comes to stand where.
- Text in columns can be in the text of a section only, not in a table cell, a box, a text frame, a header, a footer, `AddKeepTogether()` or other columns. A table in
  columns can have no rows for sums [carried forward](tables.md#carried-forward-brought-forward).
- In [RTF](#rtf-output-is-experimental) the text is in one column.

## Text from right to left

A document in Hebrew runs from right to left when its `Language` says so:

```csharp sample=TextFromRightToLeft
using NuxPdf;
using NuxPdf.Layout;

// The language says the direction: the text, the list and the columns of the table begin at the right.
var doc = new Document { Title = "הצעת מחיר", Language = "he" };
var section = doc.AddSection();
section.AddHeading("הצעת מחיר 1042");
section.AddParagraph("שלום רב, תודה על פנייתך. המחירים בשקלים וכוללים מע״מ.");

var table = section.AddTable();
table.AddColumn(200);
table.AddColumn(60, TextAlignment.Right);
table.AddColumn(80, TextAlignment.Right);
table.AddHeaderRow("פריט", "כמות", "מחיר");
table.AddRow("שולחן עבודה (Example 200)", "2", "1,480.00");
table.AddRow("כיסא משרדי", "4", "1,960.00");
table.AddRow("סה״כ", "", "3,440.00");

section.AddBullet("ההצעה בתוקף עד 31.3.2027.");
section.AddBullet("לשאלות: office@example.com או 03-555-0142.");
section.Footer.AddParagraph("עמוד ").AddPageNumber().AddText(" מתוך ").AddPageCount();

doc.Save("quote.pdf");
foreach (var warning in doc.Warnings) Console.WriteLine(warning.Message);
```

- **`Language` decides**, that of the document or of a paragraph: `"he"`, `"yi"`, `"ar"`, `"fa"` and the others that are written so. `doc.RightToLeft = true` or `false` goes before it,
  and `table.RightToLeft` says it for one table and what is in it.
- **What begins at the right:** text, lists with their markers, the first column of a table, text columns, boxes beside one another, pictures, indents, tab stops, the
  line above footnotes, and new form fields. Charts have their titles at the right; their bars, lines and scales run from the left as always.
- **`TextAlignment.Left` and `Right` are sides of the paper.** Leave `Alignment` alone, and text begins where its language does. Set to `Left`, it stands at the left, and
  so does a column that is added with `AddColumn(80, TextAlignment.Left)`.
- **`LeftIndent`, `Borders.Left` and a tab stop with `TabAlignment.Left` count from where the text begins**, so that they are at the right here.
- **Mixed lines:** Latin words, amounts, dates, telephone numbers and brackets come in the order that Unicode sets for them (UAX 9). A plus or a minus stays in front of its
  number, `-12.50`, also where a browser puts it behind. A paragraph with Latin letters only, such as an address in English, keeps its order and stands at the right.
- Beside a Latin name that begins or ends with a sign, as ".NET" and "C#" do, write the invisible mark U+200E on the side of the sign, or the sign goes to the other side of the name.
- **In a document in another language**, Hebrew words are put in their order without a setting, and the paragraph stays at the left.
- **Vowel points** (niqqud) stand at their letters in Arimo, Tinos, Cousine, and in fonts of yours whose table `GPOS` places them.
- **Do not turn the text around yourself.** A text that your program has turned is turned a second time. Where a Hebrew word begins with a letter that only ends words
  (ם, ן, ך, ף or ץ), `doc.Warnings` says so (`TextLooksReversed`). To keep such a text as it is, put U+202D before it and U+202C behind it.
- A screen reader gets the text in the order of reading. Words without vowel points are found when a reader searches for them; words with points are not found in every viewer. Some viewers
  copy a line with both directions in another order, or with its brackets the wrong way round.
- Text that is drawn with `DrawString` and `DrawText` is put in order too. It begins where you place it: see [Draw](drawing.md).
- The letters of Arabic, Persian and Urdu are in the right order, but not joined yet, and a [warning](fonts.md#languages) says so.
- **No native reader has checked the Hebrew that NuxPdf makes.** The order of the text gives every result that Unicode's own test files ask for. Have a page read before you send out many.
- In [RTF](#rtf-output-is-experimental) paragraphs, tables and words have their direction, and the word processor puts the text in order. LibreOffice shows footnotes
  at the left all the same.

## Styles

A style is formatting with a name. Define it once on the document, and every paragraph that uses it
looks the same. Change the style, and all of them change.

```csharp sample=NamedStyles
using NuxPdf;
using NuxPdf.Layout;

var doc = new Document { Title = "Trail notes" };

// Every document has the styles Normal and Heading1 to Heading6. Normal
// is the base style: what it sets holds for the whole document.
doc.Styles.Normal.FontSize = 10;
doc.Styles.Heading1.FontSize = 18;
doc.Styles.Heading1.Color = PdfColor.FromRgb(0, 70, 140);

// A style of your own, for the text beneath the headings.
var body = doc.Styles.Add("Body");
body.Alignment = TextAlignment.Justify;
body.FirstLineIndent = 18;
body.SpaceAfter = 0;

// This one takes everything it does not set from the style Body.
var note = doc.Styles.Add("Note", basedOn: body);
note.Italic = true;
note.LeftIndent = 36;
note.SpaceBefore = 6;

var section = doc.AddSection();
section.AddHeading("The ridge trail");
section.AddParagraph(
    "The trail leaves the car park at its north end and climbs through " +
    "the wood for the first hour. It is steep in places and wet after " +
    "rain, so wear boots.",
    body);
// A paragraph takes a style as an object, or by its name.
section.AddParagraph(
    "Past the second gate the path divides. Keep to the left, along the " +
    "wall, until the ridge comes into view above the trees.",
    "Body");
section.AddParagraph(
    "The gate is locked from November to March. Ask for the key at the " +
    "farm before you set out, and bring it back the same day.",
    note);

section.AddHeading("The way back");
// What is set on a paragraph wins over its style.
var last = section.AddParagraph("Return the way you came.", body);
last.FirstLineIndent = 0;

section.AddHeading("What to bring");
section.AddParagraph("Water, something to eat, and a map on paper. There is no signal on the north side of the ridge.", body);
section.AddParagraph("Dogs are welcome on a lead. In May and June the ewes have their lambs on the upper meadow.", note);

doc.Save("styles.pdf");
```

- Every document has seven styles from the start: `doc.Styles.Normal`, the base style, and
  `doc.Styles.Heading1` to `Heading6`, which `AddHeading` uses. `doc.Styles.Add("Body")` adds a style of
  your own and returns it. `doc.Styles["Body"]` finds any style by its name. Upper and lower case make
  no difference in a name.
- A paragraph takes a style when it is added, `AddParagraph(text, style)` or
  `AddParagraph(text, "Body")`, or later through its `ParagraphStyle` or `Style` property.
- Every value of a style is optional. One that is not set (`null`) comes from the style it is based on,
  then from the style that one is based on, and in the end from `Normal`. A style you add is based on
  `Normal` unless you say otherwise, with `Add(name, basedOn: other)` or its `BasedOn` property. Styles
  cannot be based on each other in a circle, and a chain of styles, each based on the next, can be 100
  styles long. The call that would close a circle or make a longer chain throws, and its message names
  the styles.
- What is set on a paragraph itself wins over its style, value by value. The `TextStyle` of a run of
  text inside the paragraph wins over both.
- `Normal` holds for the whole document: text in tables, headers, footers and text frames as well. Its
  `Font`, `FontSize` and `Color` are the document's `Font`, `FontSize` and `TextColor`.
  Set either and you have set both.
- Styles are read when the document is saved, by `Save`, `Render` and `ToRtf`. So the order does not
  matter: a style that you change after its paragraphs were added still applies to all of them, and a
  paragraph can name a style that is added later.
- A name that the document does not have is an error, not a paragraph in the wrong look.
  `doc.Styles["Bodi"]` throws a `KeyNotFoundException` at once, and a paragraph that names such a style
  makes `Save`, `Render` and `ToRtf` throw it, with the start of the paragraph's text. The message
  lists the names the document has, the first ten of its own if there are more, and asks "Did you mean"
  when one of them is close to the name.

| Property of a style | What it sets |
|---|---|
| `Font`, `FontSize`, `Color`, `Bold`, `Italic`, `Underline`, `Strikethrough`, `Highlight`, `LetterSpacing` | The text of the paragraph |
| `Alignment`, `SpaceBefore`, `SpaceAfter`, `LineSpacing`, `LineHeight` | As on a paragraph |
| `LeftIndent`, `RightIndent`, `FirstLineIndent` | As on a paragraph |
| `KeepWithNext`, `PageBreakBefore`, `WidowControl`, `MaxLines`, `Language`, `Hyphenate` | As on a paragraph |
| `Borders`, `Padding` | As on a paragraph |
| `TabStops` | Tab stops. A paragraph or a style with stops of its own uses those and none of its style's |
| `ClearTabStops()` | Says that there are no tab stops, whatever the style has. A paragraph has the method too |
| `OutlineLevel` | 1 to 6 makes the paragraphs headings of that level, and 0 plain paragraphs |
| `BasedOn` | The style that every value comes from that this one does not set |
| `Name` | The name it was added under. It cannot be changed |

Where a value comes from, for a paragraph in a table cell or a text frame. The first of these that sets
the value decides it:

1. The paragraph itself.
2. The style the paragraph was given, and then the styles that one is based on, as far as `Normal` but
   without it.
3. What the paragraph is in. For its text, that is the `TextStyle` of its cell, its row and its table, or
   of its text frame. For its alignment, the `Alignment` of its cell or its column.
4. `Normal`.
5. What a paragraph has when nothing is set: left-aligned, 6 points beneath it, the document's font.

So `doc.Styles.Normal.Alignment = TextAlignment.Justify` leaves a right-aligned column right-aligned, and
a paragraph in a style that says `Center` is centred in that column. A column says nothing until its
alignment is given, so `Normal` decides there; add it with `AddColumn(80, TextAlignment.Left)` to keep it left-aligned
whatever `Normal` says.

- Reading a property of a paragraph that was added with one of the `Add...` methods (`AddParagraph`,
  `AddHeading`, `Add` and the others) gives the value it is laid out with: what was set on it, or else
  what its style says, or the styles that one is based on, or else `Normal`.
  `section.AddHeading("Title").SpaceAfter` is 8, from the heading style. Setting a property sets it
  for that paragraph alone. Two properties read only what the paragraph itself holds: `TextStyle`, where
  `null` means "not set here", and `TabStops`, which is the paragraph's own list. The `Alignment` of a
  cell or a column is not read through the paragraph either.
- A paragraph that is in no document yet, or that was put into a list directly
  (`section.Blocks.Add(paragraph)`), does not know its document. It reads its own value or else the
  built-in default (`null` for `Alignment`), whatever the styles of the document say, and is laid out with the styles of the
  document all the same: where `Normal` has a `SpaceAfter` of 30, it reads 6 and gets 30. It reads a
  heading style as every document starts with it, and other names as no style. Add paragraphs with the
  `Add...` methods, and what you read is what you get.
- A paragraph belongs to one document. One that is added to a second document reads the styles of the
  document it was added to last.
- A paragraph cannot set a value back to "not set", but for its `Alignment`, which `null` does that to. To take an exact line height or the border lines
  away from a paragraph whose style has them, set its `LineHeight` or its `Borders` to `null`, and to
  take the tab stops away, call its `ClearTabStops()`. In a style, `LineHeight = 0`,
  `Borders = Borders.None` and `ClearTabStops()` do the same to what the style is based on.
  `TabStops.Clear()` only empties the list, which then stands for "not set" again.
- The name of a style cannot be empty, start or end with a space, or hold a semicolon or a line break.
  `heading 1` to `heading 6`, written with the space, are not names of your own: RTF has them for the
  heading styles.
- A style belongs to the document it was added to. A paragraph that is given a style object of another
  document makes `Save` throw an `InvalidOperationException` that says so. For the same styles in many
  documents, write a method that adds them to a document, and call it for each one.
- A style is for paragraphs. Tables, rows, cells and text frames have none: the look of their text is set
  with their `TextStyle` property. A paragraph inside a cell or a text frame can use a style, and so
  can a list item, which is a paragraph.
- In [RTF output](#rtf-output-is-experimental) each paragraph is written with the formatting of its
  style and names the style. The styles you added are in the file's list of styles under their names,
  each with its formatting. That is so in a table inside a table cell too, which is written as a nested table
  with its list markers and pictures.

## Headings and their styles

A heading is a paragraph in the heading style of its level, and it is the style that makes it a
heading.

```csharp sample=HeadingStyles
using NuxPdf;
using NuxPdf.Layout;

var doc = new Document { Title = "Handbook" };

// The look of all headings of a level is in the style of that level.
doc.Styles.Heading1.FontSize = 16;

doc.PageSetup.Size = PageSize.A5;
var section = doc.AddSection();
// One heading larger than the rest: set the size on that heading.
// It stays bold, as its style says. The size of the others is
// read from their style. A heading's own TextStyle holds only what
// was set on that heading: title.TextStyle.FontSize is null before this.
var title = section.AddHeading("Handbook");
title.TextStyle.FontSize = doc.Styles.Heading1.FontSize + 12;

// What is set on a heading adds to its style, a whole TextStyle
// too: this heading is italic, and still bold and 16 points.
var hours = section.AddHeading("Opening hours");
hours.TextStyle = new TextStyle { Italic = true };
section.AddParagraph("Monday to Friday, 9 to 17.");

// A property reads what the heading is laid out with. Here that is
// the 14 points of its style, so the heading gets 24.
var contact = section.AddHeading("Contact");
contact.SpaceBefore += 10;
section.AddParagraph("Ask at the front desk.");

// A paragraph in a heading style is a heading, as with AddHeading.
section.AddParagraph("Visitors", "Heading1");
section.AddParagraph("Sign in when you arrive.");

// The look of a heading on a paragraph that is none: a style that
// is based on the heading style and has the outline level 0.
var banner = doc.Styles.Add("Banner", basedOn: doc.Styles.Heading1);
banner.OutlineLevel = 0;
section.AddParagraph("Welcome!", banner);

doc.Save("heading-styles.pdf");
```

- `AddHeading("Scope", level: 2)` and `AddParagraph("Scope", "Heading2")` make the same paragraph: a
  bookmark in the viewer, an entry for the table of contents and a heading for a screen reader. The
  heading styles have an `OutlineLevel` of 1 to 6, and a paragraph in a style with such a level is a
  heading, however it got the style.
- To change all headings of a level, change their style: `doc.Styles.Heading2.Color = PdfColor.Gray`.
- To change one heading, set the value on that heading: `heading.TextStyle.FontSize = 28`,
  `heading.SpaceBefore += 10`. What you do not set stays as the style has it. A whole `TextStyle`
  given to a heading adds to its style in the same way, value by value: in the sample,
  `hours.TextStyle = new TextStyle { Italic = true }` makes that heading italic and leaves it bold and 16
  points.
- The look of a heading is in its style, and the heading's own `TextStyle` holds only what your code set on
  that heading: on a new heading `heading.TextStyle.FontSize` reads `null`, and `other.TextStyle = heading.TextStyle`
  gives the other paragraph what was set on the heading and not the look of a heading. Read or change
  the look through the style of the document, as the sample does with `doc.Styles.Heading1.FontSize`, and
  give a paragraph the look of a heading without making it one through a style that is based on the
  heading style and has the outline level 0, as the sample does with `Banner`.
- A style that is based on a heading style makes headings too:
  `doc.Styles.Add("Chapter", basedOn: doc.Styles.Heading1)`. For a style that has the look of a heading
  and makes plain paragraphs, set its `OutlineLevel` to 0. A style of your own that is based on `Normal`
  makes headings once you give it an `OutlineLevel` from 1 to 6.
- A heading that is given another style afterwards is what that style says.
  `section.AddHeading("Appendix").Style = "Body"` is a plain paragraph in the style `Body`.
- On a single paragraph, `OutlineLevel` changes the bookmark and the entry in the table of contents,
  and `StructureType` changes what a screen reader is told. Both win over the style. The level is 1 to
  6, or 0 for no heading: another number throws `ArgumentOutOfRangeException`.
- A heading in a header or a footer only looks like one. It is on every page, so it is no bookmark, is
  not in the table of contents, and is skipped by a screen reader with the rest of the header or footer. In the header of
  the first page and the footer of the last it is read as a heading.

## RTF output is experimental

`ToRtf`, `SaveRtf` and `SaveRtfAsync` of a `Document` write it as Rich Text Format. This output is
experimental: it has been checked in LibreOffice Writer, and only briefly in Microsoft Word. What a
word processor shows may differ from the PDF, and the output may change between versions of NuxPdf.
Look at the result in the word processors your users have before you rely on it.

It writes sections, headers and footers with page-number fields, formatting, lists, tab stops, paragraph
borders, tables with spans and borders, images, footnotes, links and bookmarks. Known limits:

- **Layout.** The word processor does its own line and page breaking, so pagination can differ from
  the PDF. The content of a text frame is not at the frame's position: it is in the text flow, where
  the frame was added. Boxes [side by side](tables.md#side-by-side-without-a-table) are a table without lines,
  and the content of all of them starts as low as that of the box with the most padding. Their corners are square, and
  a box with a gradient has the color of its left edge.
  A spacer as tall as the text of a page or taller ends the page, as in the PDF. One that is less tall and does not fit is at
  the top of the next page in LibreOffice, where in the PDF what does not fit is dropped.
- **[Text in columns](#text-in-columns)** is in one column over the full width, with all of its text. A column break does nothing there.
- **Page breaks.** The RTF has those of the PDF, and one more in two rare cases: after a table of contents that
  finds no heading, and after spacers whose heights add up to nothing. The PDF takes such a page for empty and
  leaves the page break out. `AddPageBreak(unlessRoomFor: 200)` is not in the RTF, since only the word processor knows how much
  room is left. Blocks in `AddKeepTogether()` are marked as kept together (`\keep`, `\keepn`), and the word processor decides
  what it does with that.
- **Fields.** Page numbers, page references and the table of contents are fields that the word
  processor has to fill in. Until it does, a page number or page count reads 1, a page reference 0,
  and the table of contents only says to update the field.
- **Shortened text.** `MaxLines` does nothing in RTF, which has no word for it: the whole text is shown.
- **Divided words.** Where the document has patterns, the RTF asks the word processor to divide words itself, with its own dictionary for the language, so
  words can be divided elsewhere than in the PDF. It is not asked where RTF has no number for the language, nor in a program with `InvariantGlobalization`,
  as .NET does not know those numbers then. It can divide a name in code that stands within a line of a Markdown text, but not a block of code.
- **[Words in another language](#words-in-another-language)** have it in the RTF too, where RTF has a number for the language.
- **Where lines break** is for the word processor to say. With `KeepOneLetterWordsWithNext` the RTF has no-break spaces after the words of one letter.
- **Warnings.** Writing RTF adds nothing to `doc.Warnings`: only laying out the PDF does. An anchor that two
  paragraphs have is written once, where links lead in the PDF.
- **Footnotes** are footnotes of the word processor, which numbers and places them. LibreOffice shows the numbers in
  front of the notes in a font and size of its own, drops the alignment and the indents of notes, and shows the numbers in table
  cells small and in Times.
- **Fonts** are named in the file, not embedded. A computer without a font shows the text in another. A
  built-in family is named together with Arial, Times New Roman or Courier New, whose characters have the same
  widths, as the font to use when it is not installed. The fonts for the characters another one lacks (`WithFallback`) are not named: the
  word processor takes one of its own for these.
- **Carried forward and brought forward rows** of a [table](tables.md#carried-forward-brought-forward) are left out: only the word
  processor knows where its pages end.
- **LibreOffice leaves text out, without a word, in large rows of tables.** What it does not divide at the end of a page it cuts off there. The PDF
  has all of the text. A row that may be taller than a page is therefore not marked to stay whole (`\trkeep`), and tall blank space in a cell is several
  short lines. That is not enough for every document: text can still be missing where such a row holds tables, cells over several rows, footnotes or blocks that
  are kept together. A footnote in or near a row that goes on on the next page can also keep LibreOffice busy without end, so that the file does not open.
  Keep rows shorter than a page, and look at the whole file in LibreOffice before you rely on it. This was not looked at in Microsoft Word.
- **A table inside a table cell** is written as a nested table of RTF. A program that does not know these
  shows its cells below one another, without borders.
- **Border lines** are all solid, whatever the dash pattern of the pen, and at most 3.75 points thick, which is
  what RTF allows: a wider pen is reduced to that. A paragraph's line is at most 31 points from its text.
- **Paragraph borders in a word processor.** The marker of a list item with borders is expected to be
  inside the box, where in the PDF it is outside. Neighbouring paragraphs with the same borders may be
  joined into one box.
- **Colors.** RTF has room for 32,767 colors. From the 28,671st different one on, a color is written as the nearest of 4,096.
- **Styles.** Each paragraph carries its own formatting, and the styles you add are in the file's list
  of styles with theirs. The entries for `Normal` and the six heading styles hold no formatting, so
  text that is given one of them in the word processor does not take the look it has in NuxPdf.
- **[Page numbers that start again](page-setup.md#page-numbers-that-start-again).** The page count is a field for the pages
  of the section (`SECTIONPAGES`) where one section alone has numbers that start at 1. Where several sections count on
  together, or the first number is another one, it is the number of pages of the whole document. LibreOffice
  Writer 24.2 does not know the field and goes on showing 1, and it starts at 1 where another first number is set.
- **[Page numbers of another kind](page-setup.md#roman-numbers-letters-and-a-prefix)** are those of the word processor, with the prefix as text in front of them. A table of contents that
  the word processor builds shows no prefix: 1, not A-1. A reference to a page with a roman number or a letter shows digits in
  LibreOffice Writer 24.2. There is no field for the place of a page in the whole document: where numbers start
  again, `AddDocumentPageNumber()` shows the number in the section.
- **[Headers and footers of their own](page-setup.md#another-header-or-footer-on-the-first-page-on-even-pages-or-on-the-last-page).** Those of the first page and of even pages are those of the word processor.
  RTF knows no last page: the footer of the last page is written as text beneath the end of the section, and the header of the last page is left out.
- **Accessibility.** The alternative text of pictures is not written, nor the document's language where it has no hyphenation patterns, so
  the RTF is not the tagged output that the PDF is.

## Not supported

- Scripts whose letters have to be put together, such as Arabic, Hindi and Tamil. For each of these scripts, `doc.Warnings` has a warning of the
  kind `ScriptNotSupported`: see [Languages](fonts.md#languages).
- A chart whose bars or time run from the right.
- Ligatures.
- Patterns for hyphenation in NuxPdf itself: [a package beside it](#divide-words-at-the-end-of-a-line) has them for some languages. Words that change where they are divided,
  as "Schiffahrt" did in the old German spelling, are divided without the change.
- Chinese and Japanese lines that all end at the same right edge: `TextAlignment.Justify` makes only spaces wider.
- Columns of different width, a picture or a heading across some of the columns, and footnotes beneath their own column.
- Endnotes, footnotes that are numbered per page or section or with letters or symbols, and a mark of your own for a note.
- A decimal tab stop, and a tab leader other than dots.
- A background color behind a whole paragraph (`Highlight` is behind the words alone), a border with rounded corners or a double line, and a padding
  that differs from side to side. For a box with a background, use `AddSideBySide` with one box, which
  has a [`Background`, a `Padding`](tables.md#side-by-side-without-a-table) and [round corners](tables.md#round-corners-and-gradients), or a text frame where the box has a fixed place on the page.
- A character that the font does not have is taken from another font only where you give one: see
  [Fonts](fonts.md#characters-from-another-font). Without, it is drawn as the font's box for a missing character, or as `?` in the
  standard fonts, and `doc.Warnings` names it.
- Character styles, which format a run of text and not a paragraph. Keep a `TextStyle` object and pass
  it to `AddText`.
- Named styles for tables, rows and cells. They have a `TextStyle` for the text inside
  them.
- Predefined styles for the text of headers and footers, of links and of the entries of a table of
  contents. Text in a header or a footer is in `Normal` unless you give it a style, a link is blue and
  underlined unless you pass `AddLink` a `TextStyle`, and the entries of a table of contents have no
  style of their own: in a PDF they are drawn in the text style of what holds the list.
