---
title: Documents in your language
description: For each language, whether NuxPdf can write it, which free font it needs and where to get it, a short program, and what does not work yet.
order: 65
---

# Documents in your language

## Does it work?

| Language | Works | Font |
|---|---|---|
| German, French, Spanish, Polish, Turkish, Vietnamese, Greek, Russian, Ukrainian, Swahili and more: [49 languages](fonts.md#languages) in Latin, Greek and Cyrillic letters | Yes | Built in: nothing to do |
| Georgian, Armenian, Amharic | Yes | A package for each: [`NuxPdf.Fonts.Georgian`, `NuxPdf.Fonts.Armenian`, `NuxPdf.Fonts.Amharic`](#georgian-armenian-and-amharic) |
| Japanese, Chinese, Korean | Yes | [One file](#japanese-chinese-and-korean) that you download |
| Yoruba, Igbo, Navajo | Yes | Built in: nothing to do |
| Thai | Mostly: tone marks and vowels stand right, but a line can end inside a word | One file that you download, such as [Noto Sans Thai](https://fonts.google.com/noto/specimen/Noto+Sans+Thai) |
| Hebrew, Yiddish | Yes, [from right to left](text-and-paragraphs.md#text-from-right-to-left) | Built in: set `Language` to `"he"` or `"yi"` |
| Arabic, Persian, Urdu | No: the text is in the right order, but its letters are not joined | None helps |
| Hindi, Marathi, Nepali, Bengali, Punjabi, Gujarati, Odia, Tamil, Telugu, Kannada, Malayalam, Sinhala, Burmese, Khmer, Tibetan | No: signs in the wrong place, letters not joined | None helps |

"Yes" means that a sentence of business text was drawn in regular and bold, that no letter is missing, and that another program reads the same text out
of the file. **No native reader has checked the texts or how they look.** Ask one before you send documents to customers. A language that is not in the
table was not tried.

If the user asks for a language with "no" or "not right", say so before you write the program. See [what does not work yet](#what-does-not-work-yet).

## A language that the built-in fonts have

Write the text, set `Language`, and give each date and number the culture of the country.

```csharp sample=ALetterInPolish
using System.Globalization;
using NuxPdf;
using NuxPdf.Layout;

// Dates, numbers and money are written as this country does. NuxPdf does not translate or change a text.
var culture = CultureInfo.GetCultureInfo("pl-PL");
decimal amount = 1250m;
var due = new DateTime(2027, 3, 31);

// Language tells a screen reader how to say the text. The built-in fonts have the letters.
var doc = new Document { Title = "Faktura 42", Language = culture.Name };
doc.PageSetup.Size = new PageSize(595, 281);    // a third of an A4 sheet
var section = doc.AddSection();
section.AddHeading(doc.Title);
section.AddParagraph("Dziękujemy za zamówienie!");
section.AddParagraph("Prosimy o zapłatę kwoty ").AddBold(amount.ToString("C2", culture))
    .AddText(" do " + due.ToString("d MMMM yyyy", culture) + ".");
doc.Save("faktura.pdf");
```

For another of the 49 languages, change the text and the name of the culture, such as `de-AT`, `tr-TR` or `vi-VN`.

- `Language` is "en-US" until you set it, and nothing warns. A screen reader then says a Polish text as if it were English.
- The language also chooses the paper: A4 for `pl-PL`, Letter for `en-US`. A [size that you set](page-setup.md) wins.
- For one paragraph in another language there is `paragraph.Language`: see [Text and paragraphs](text-and-paragraphs.md).
- `ToString("C2", culture)` puts no-break spaces (U+00A0) into the amount, so it stays on one line. In an amount that you write yourself, put them in.
- Lines break as the language asks in French, before `?`, `!`, `:`, `;` and `»`, and with `doc.KeepOneLetterWordsWithNext = true` in Polish, Czech and Slovak: see
  [where a line breaks](text-and-paragraphs.md#where-a-line-breaks).
- Danish, English, French, German, Italian, Norwegian, Polish, Portuguese and Spanish words can be
  [divided at the end of a line](text-and-paragraphs.md#divide-words-at-the-end-of-a-line), with the package `NuxPdf.Hyphenation`.

## Georgian, Armenian and Amharic

Each has its font in a package, always in the same version as `NuxPdf`. Add the one you need:

```text
dotnet add package NuxPdf.Fonts.Georgian --prerelease
dotnet add package NuxPdf.Fonts.Armenian --prerelease
dotnet add package NuxPdf.Fonts.Amharic --prerelease
```

```csharp sample=AnInvoiceInGeorgian
using System.Globalization;
using NuxPdf;
using NuxPdf.Layout;

var culture = CultureInfo.GetCultureInfo("ka-GE");

var doc = new Document { Title = "ანგარიშ-ფაქტურა 42", Language = culture.Name };
// From the package NuxPdf.Fonts.Georgian, behind the built-in font.
doc.Font = PdfFontFamily.Arimo.WithFallback(PdfFontFamily.Georgian);
doc.PageSetup.Size = new PageSize(595, 281);    // a third of an A4 sheet
var section = doc.AddSection();
section.AddHeading(doc.Title);
section.AddParagraph("გმადლობთ შეკვეთისთვის!");
section.AddParagraph("სულ: ").AddBold(1250m.ToString("C2", culture));
doc.Save("georgian.pdf");

// Nothing is printed when the font has every character and the script comes out right.
foreach (var warning in doc.Warnings) Console.WriteLine(warning.Message);
```

For Armenian or Amharic, change the culture (`hy-AM`, `am-ET`), the text and the font: `PdfFontFamily.Armenian` or `PdfFontFamily.Amharic`. For several
languages in one document, name them all: `WithFallback(PdfFontFamily.Georgian, PdfFontFamily.Armenian)`.

- The fonts have no Latin letters, digits, full stops or commas, so they stand behind a built-in one. [Fonts](fonts.md#fonts-for-more-languages) has the details.
- `PdfFontFamily.Georgian` and its like need `using NuxPdf;` and C# 14, the default with .NET 10. VB, F# and a C# project that sets an older `LangVersion` write
  `GeorgianFontFamily.get_Georgian()` in its place.
- **Georgian** capitals (Mtavruli, `ᲐᲑᲒ`) are in the font.
- **Armenian** letters that a font can join in pairs, such as մ and ի, are drawn side by side.
- **Amharic** lines break at a space. Where words are divided by `፡` alone, put a zero-width space (U+200B) after it. Dates of .NET for `am-ET` are in the
  Gregorian calendar, not the Ethiopian one: 31 March 2027 is `31/03/2027`.

## Japanese, Chinese and Korean

Download one file, put it in the project so that it is copied beside the program, and give it to the document:
`doc.Font = PdfFontFamily.FromFiles("noto/NotoSansJP[wght].ttf");`. It holds Latin letters and digits too, and regular and bold.

| Language | `Language` | File | Size | Folder |
|---|---|---|---|---|
| Japanese | `ja-JP` | `NotoSansJP[wght].ttf` | 10 MB | https://github.com/google/fonts/tree/main/ofl/notosansjp |
| Chinese, simplified | `zh-CN` | `NotoSansSC[wght].ttf` | 18 MB | https://github.com/google/fonts/tree/main/ofl/notosanssc |
| Chinese, traditional | `zh-TW` | `NotoSansTC[wght].ttf` | 12 MB | https://github.com/google/fonts/tree/main/ofl/notosanstc |
| Korean | `ko-KR` | `NotoSansKR[wght].ttf` | 10 MB | https://github.com/google/fonts/tree/main/ofl/notosanskr |

- They are free under the SIL Open Font License, which allows their use in PDFs. If you ship a font file with your program, ship its licence (`OFL.txt`, in the
  same folder) too.
- Only the characters a document uses go into the PDF.
- Japanese and Chinese lines [break where readers expect it](text-and-paragraphs.md#where-a-line-breaks), and Korean ones at a space.
- Fonts that are installed on the computer are not used, and nothing is downloaded by itself.
- NuxPdf does not read web fonts (`.woff2`). From an `.otf` file all outlines go into the PDF, which is megabytes here: take the `.ttf`.

## Names from many countries

For a document in one language with names in others, put the fonts behind the main one. A character comes from the first font that has it.

```csharp sample=NamesFromManyCountries
using NuxPdf;
using NuxPdf.Layout;

// Make the family once, when the program starts, and keep it. The fonts are asked in this order.
// PdfFontFamily.Georgian is from the package NuxPdf.Fonts.Georgian, and the file from the list above.
var japanese = PdfFontFamily.FromFiles("noto/NotoSansJP[wght].ttf");
var font = PdfFontFamily.Arimo.WithFallback(PdfFontFamily.Georgian, japanese);

var doc = new Document { Title = "Guests", Language = "en-GB", Font = font };
var table = doc.AddSection().AddTable();
table.AddHeaderRow("Name", "Country");
table.AddRow("Zoë Müller", "Austria");
table.AddRow("გიორგი ბერიძე", "Georgia");
table.AddRow("田中 太郎", "Japan");
doc.Save("guests-from-everywhere.pdf");

foreach (var warning in doc.Warnings) Console.WriteLine(warning.Message);
```

- Many characters are shared by Japanese and Chinese and are drawn a little differently in each. Put the font of the language you have most of first.
- A line stays as high as the main font makes it.
- For text that you draw, `WithFallback` is on the font: see [Fonts](fonts.md#characters-from-another-font).

## What does not work yet

- **Arabic, Persian and Urdu, the scripts of India, Burmese, Khmer** and **Tibetan** do not come out right with any font. Do not
  write a program that turns Hebrew round itself: NuxPdf does that. A program can put Arabic letters into their joined forms itself. NuxPdf draws them as
  they are given and does not check them: let somebody who reads the language look at the page, and know that a search in the PDF may not find the words. A `ScriptNotSupported` warning [names the script](fonts.md#languages) and says what is wrong. An empty
  `doc.Warnings` is no proof for a language that is not in the table above.
- To show a text in one of these scripts right, put it in as a picture that another program made, with the text as its `altText`: see [Images](images.md).
- **Lines in Thai** can end inside a word, as Thai has no spaces between words. Put a zero-width space (U+200B) between the words, and lines end there or at a space where they can.
  No native reader has checked the Thai.
- **Thai and Arabic dates:** .NET writes the year 2027 as 2570 for `th-TH`, and an Islamic date for `ar-SA`. Use another culture, such as
  `CultureInfo.InvariantCulture`, where that is not wanted.
- **Vertical text** and small reading aids above the characters (furigana) are not there.
- **Form fields:** a value in letters that the built-in fonts lack is stored and not drawn when an existing form is filled in: see [Fill in PDF forms](forms.md).
- **NuxPdf does not translate.** The few words that it writes itself, such as "Bar chart" in the description of a chart, are English until you set them, and are marked as
  English for a screen reader: see [Charts](charts.md).
