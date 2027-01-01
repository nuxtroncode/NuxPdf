---
title: Fonts
description: The fonts that come with NuxPdf, the languages they work with, fonts of your own by name, and characters from another font.
order: 60
---

# Fonts

## The fonts that come with NuxPdf

```csharp sample=BuiltInFonts
using NuxPdf;
using NuxPdf.Layout;

var doc = new Document { Title = "Fonts" };
// A serif font for the whole document.
doc.Font = PdfFontFamily.Tinos;
doc.FontSize = 12;

doc.PageSetup.Size = new PageSize(612, 396);    // half a Letter sheet
var section = doc.AddSection();
section.AddParagraph("Body text in Tinos.");
section.AddParagraph()
    .AddText("A word in ")
    .AddText("Arimo", new TextStyle { Font = PdfFontFamily.Arimo })
    .AddText(" and some code in ")
    .AddText("Cousine", new TextStyle { Font = PdfFontFamily.Cousine })
    .AddText(".");

foreach (var family in new[] { PdfFontFamily.Arimo, PdfFontFamily.Tinos, PdfFontFamily.Cousine })
    section.AddParagraph("Boats, buoys and 1,204 berths").TextStyle = new TextStyle { Font = family, FontSize = 24 };

doc.Save("fonts.pdf");
```

| Family | Looks like | Has the character widths of |
|---|---|---|
| `PdfFontFamily.Arimo`, the default | sans-serif | Arial |
| `PdfFontFamily.Tinos` | serif | Times New Roman |
| `PdfFontFamily.Cousine` | monospaced | Courier New |

- Each has regular, bold, italic and bold italic, and covers Latin, Greek, Cyrillic and Vietnamese text: [49 languages](#languages) were tried.
- They are embedded in the PDF, so the text looks the same in every viewer and can be searched and
  copied. Only the characters a document uses are embedded.
- They need no setup. They are in the `NuxPdf.Fonts` package, which is installed with `NuxPdf`.
- A document with one short line of text is 9 to 14 KB, and each further style it uses (bold, italic) adds
  7 to 12 KB. More different characters make it larger.
- Pairs of letters are kerned as the font says, in these fonts and in your own. `face.WithKerning(false)` gives
  the same font without it. A document that draws with both embeds the font once.

## Languages

[Documents in your language](languages.md) says for each language what to do, with programs. This is what the fonts have.

Arimo, Tinos and Cousine work with these 49 languages: Afrikaans, Albanian, Azerbaijani, Basque, Belarusian, Bosnian, Bulgarian,
Catalan, Croatian, Czech, Danish, Dutch, English, Estonian, Filipino, Finnish, French, Galician, German, Greek, Hausa, Hungarian,
Icelandic, Indonesian, Irish, Italian, Kazakh, Latvian, Lithuanian, Macedonian, Malay, Maltese, Mongolian, Norwegian, Polish,
Portuguese, Romanian, Russian, Serbian, Slovak, Slovenian, Spanish, Swahili, Swedish, Turkish, Ukrainian, Vietnamese, Welsh and
Zulu.

Serbian works in both its alphabets. For each language a test draws a sentence of business text and the language's letters, small
and capital, in regular and bold. No letter is missing, and another program reads the same text out of the file. **No native
reader has checked the texts.** Set `Language` to the language of the document, so that a screen reader says it right.

**Hebrew** works with these fonts too, from right to left and with vowel points: see
[Text from right to left](text-and-paragraphs.md#text-from-right-to-left).

Good to know:

- Cousine has six money signs from Arimo: ₹, ₽, ₺, ₸, ₼ and ₾. They are made as wide as its other characters, so amounts beneath each
  other stay in line. [Fonts that you name](#characters-from-another-font) for missing characters are asked for these signs first.
- French has a space before `?`, `!`, `:`, `;` and `»`. The mark [stays on the line of its word](text-and-paragraphs.md#where-a-line-breaks), also after
  an ordinary space. Words of one letter, such as the Polish `w`, go to the next line with the word after them once `doc.KeepOneLetterWordsWithNext` is `true`.
  A space inside an amount, as in `1 250,00 €`, has to be a no-break space (U+00A0), or the line can break there.
- Serbian and Macedonian in Cyrillic letters have the shapes that are usual in Russian. In italic text, readers there expect
  others for some letters, such as г, д, п and т.
- Azerbaijani `ə` and Kazakh `ә` look the same in these fonts and are two characters. Each is copied and found as itself, also in a
  document that has both.
- Letters with two marks for which there is no one character work too: Yoruba, Igbo and Navajo, Lithuanian with the accents of a dictionary, and accents on
  Greek and Cyrillic letters. See [Marks on letters](#marks-on-letters).

**With a [font of your own](#a-font-of-your-own):**

- **Korean, Armenian, Georgian and Amharic** work, tried with the Noto fonts, Georgian capitals included. For the last three
  [there is a package each](#fonts-for-more-languages). Armenian letters that a
  font can join in pairs, such as մ and ի, are drawn side by side. In Amharic a line breaks at a space, and not after the word
  mark `፡`: put a zero-width space (U+200B) after it.
- **Chinese and Japanese** work, and lines [break where readers expect it](text-and-paragraphs.md#where-a-line-breaks).
- **Thai** has its vowels and tone marks in the right place, also two above one letter and beside the tall letters ป, ฝ, ฟ and ฬ, tried with Noto Sans Thai. A line can end inside a word
  unless you put a zero-width space (U+200B) between the words. **Lao** goes by the same rules, tried with DejaVu Sans. No native reader has checked either.
- Many of these fonts are one `.ttf` file with all weights in it. That file is enough: see
  [One file with all weights](#one-file-with-all-weights).

**Not working yet,** whatever the font. A `ScriptNotSupported` warning names the script and says what is wrong:

- **From right to left:** the letters of Arabic, Persian and Urdu, of Syriac, and of the Manden languages in N'Ko letters are not joined.
  In Dhivehi the vowel signs are not fitted to their letters. The [order of the text](text-and-paragraphs.md#text-from-right-to-left) is right in all of them.
- **Letters in the wrong place or not joined:** Hindi, Marathi, Nepali, Bengali, Assamese, Punjabi, Gujarati, Odia, Tamil, Telugu, Kannada,
  Malayalam, Sinhala, Burmese, Khmer, Tibetan and Dzongkha. Vowel signs stand on the wrong side of a letter or beside it, marks above and under a letter are not fitted to it, and letters that should be joined or stand
  under one another are not. Hindi, Bengali and Tamil were tried; what is said of the others comes from the Unicode Standard.
- **Thai and Lao in a font that does not say where marks go** (it has no table `GPOS` for them): tone marks run into the vowels above a letter, and marks into tall letters. Take another font.

About the warning:

- It is in `PdfDocument.Warnings`, and for a `Document` also in `Document.Warnings` after it is rendered.
- It is given once for each script, however many texts are in it, with the page and the beginning of the first one.
- It is given where a text comes out wrong: a Hindi text without marks has none, and neither has one whose vowel signs
  all stand after their letter, as in का.
- A program that treats every warning as an error stops on such a text.
- Characters the font does not have give a `MissingCharacter` warning instead. Another font takes that away, and the script is still not right.
- To show such a text right, put it in as a picture, with the text as its `AltText`.
- A script that is not named on this page, such as Mongolian or Javanese, was not tried, and no warning says how it comes out.

## Fonts for more languages

Georgian, Armenian and Amharic have a package each, always in the same version as `NuxPdf`. Add those you need:

```text
dotnet add package NuxPdf.Fonts.Georgian --prerelease
dotnet add package NuxPdf.Fonts.Armenian --prerelease
dotnet add package NuxPdf.Fonts.Amharic --prerelease
```

```csharp sample=FontsOfThreeLanguages
using NuxPdf;
using NuxPdf.Layout;

var doc = new Document { Title = "Invoices", Language = "en-GB" };
// Each is from the package of its name, NuxPdf.Fonts.Georgian and so on, and they stand behind the font of the document.
doc.Font = PdfFontFamily.Arimo.WithFallback(PdfFontFamily.Georgian, PdfFontFamily.Armenian, PdfFontFamily.Amharic);

doc.PageSetup.Size = new PageSize(595, 421);    // half an A4 sheet
var section = doc.AddSection();
section.AddHeading("The word invoice in three languages");
var table = section.AddTable();
table.CellPadding = 8;
table.AddHeaderRow("Language", "Word");
table.AddRow("Georgian", "ინვოისი");
table.AddRow("Armenian", "Հաշիվ");
table.AddRow("Amharic", "ደረሰኝ");
doc.Save("invoices-in-three-languages.pdf");
```

- Each package adds one family to `PdfFontFamily`, in regular and bold. Italic is slanted. They are Noto Sans fonts, under the SIL Open Font License. The one for
  Amharic has all Ethiopic letters, those of Tigrinya too.
- `PdfFontFamily.Georgian` and its like need `using NuxPdf;` and C# 14, the default with .NET 10. VB, F# and a C# project that sets an older `LangVersion` write
  `GeorgianFontFamily.get_Georgian()` in its place.
- **They stand behind another font.** They have no Latin letters, digits, full stops or commas: these come from Arimo here, and could come from Tinos or a font of
  your own.
- They are not found by themselves. Without the line, a warning names the package and the line, once for each script.
- Only the letters a document uses go into the PDF. The package for Amharic is about 0.3 MB, and the others are less than 0.1 MB.
- For text that is drawn, give the face: `new PdfFont(PdfFontFamily.Arimo.Regular, 12).WithFallback(PdfFontFamily.Georgian.Regular)`.
- A program that uses such a package and is shipped keeps the licence: it is inside the assembly, such as `NuxPdf.Fonts.Georgian.dll`.
- **From `NuxPdf.Fonts.MoreLanguages`**, the one package before 1.0.0: remove it and add the new ones you need. `LanguageFonts.Georgian` becomes
  `PdfFontFamily.Georgian`, `LanguageFonts.Ethiopic` is now `PdfFontFamily.Amharic`, and in place of `LanguageFonts.All` name the families:
  `PdfFontFamily.Arimo.WithFallback(PdfFontFamily.Georgian)`.

## A font of your own

When the application starts, make one `PdfFontCollection`, register the application's font files and keep
the collection. From then on a font is asked for by the name of its family. The font files can be built
into the application or lie in a folder beside it.

To build them into the application, embed them in the project file:

```xml
<ItemGroup>
  <EmbeddedResource Include="fonts/*.ttf" />
</ItemGroup>
```

`AddResources` registers every font that is embedded in the assembly:

```csharp sample=FontsInsideTheApplication
using System.Reflection;
using NuxPdf;
using NuxPdf.Layout;

// When the application starts: one collection, with the font files that are built into the application.
var fonts = new PdfFontCollection();
fonts.AddResources(Assembly.GetExecutingAssembly());

// For any document, at any time: ask for a family by its name.
var doc = new Document { Title = "Fonts inside the application" };
doc.Font = fonts.GetFamily("DejaVu Sans");
doc.AddSection().AddParagraph()
    .AddText("Regular and ")
    .AddBold("bold")
    .AddText(" come from two resources.");

doc.Save("embedded-font.pdf");
```

For font files in a folder, `AddFolder` does the same:

```csharp sample=AFontOfYourOwn
using NuxPdf;
using NuxPdf.Layout;

// When the application starts: one collection, with the folder that holds its font files.
var fonts = new PdfFontCollection();
fonts.AddFolder("fonts");

// For any document, at any time: ask for a family by its name.
var doc = new Document { Title = "A font of your own" };
doc.Font = fonts.GetFamily("DejaVu Sans");

doc.PageSetup.Size = new PageSize(612, 396);    // half a Letter sheet
var section = doc.AddSection();
section.AddParagraph()
    .AddText("Regular and ")
    .AddBold("bold")
    .AddText(" come from the two files.");
// The folder has no italic file, so italic is the regular face, slanted.
section.AddParagraph().AddItalic("Italic is made from the regular file.");

foreach (double size in new double[] { 14, 20, 28, 36 })
    section.AddParagraph("Boats, buoys and berths").TextStyle = new TextStyle { FontSize = size };

doc.Save("own-font.pdf");
```

- `AddResources` registers every embedded resource whose name ends in `.ttf`, `.otf`, `.ttc` or
  `.otc`. To take the fonts of one folder of the project only, give the start of their resource names:
  `AddResources(assembly, "MyApp.fonts.")`.
- `AddFolder` registers every `.ttf`, `.otf`, `.ttc` and `.otc` file in the folder. The folders inside
  it are left out unless you ask for them: `AddFolder("fonts", includeSubfolders: true)`.
- `AddFile`, `AddBytes` and `AddStream` register one font file. `AddBytes` and `AddStream` take a name
  for what they are given, and their error messages use it: `AddBytes(bytes, "font of customer 12")`.
- A `.ttc` or `.otc` file registers every font in it.
- The family name and the style are read from the font, not from the name of its file. The name to ask
  for is the one a word processor shows for the font. Upper and lower case make no difference, nor do
  spaces around the name.
- Regular, bold, italic and bold italic are found for you. When a family has no bold or italic file,
  that style is made from the regular one by thickening or slanting it.
- The fonts that come with NuxPdf are in every collection: `"Arimo"`, `"Tinos"`, `"Cousine"`,
  `"Helvetica"`, `"Times"` and `"Courier"`. So a name from a settings file can be a built-in font or one
  of your own. A font of your own that has one of these names is used in place of the built-in one, in
  that collection only.
- Registering a font that is registered already changes nothing.
- Registering reads the names out of each file and checks the tables that text is measured and drawn
  through: the character map, the index of the glyphs, the kerning and the character identifiers of a font
  that has them. So a font that is registered is one that can be loaded. The outlines of the glyphs, which are most of a font, are not read. A font is
  loaded when it is first used, once, and every document shares it. So the files have to stay where
  they are, and as they are, while the application runs. What happens when one has not, at the first
  use of its font:

  | The file by then | What is thrown |
  |---|---|
  | Has gone, or cannot be read | `IOException` that names the font and the file |
  | Holds another font, another version of the font, or is cut short | `IOException` that names the font and the file |
  | Holds the font that was registered, by its names and its list of tables, and is damaged inside a table | `PdfNotSupportedException` that names the font and the file and says what was found |

  An `IOException` is not a `PdfException`: `catch (PdfException)` around `Save` does not cover a font file
  that is gone or was replaced.

  Nothing else is loaded in the font's place, and the failure is not remembered: once the file is as
  it was, the font loads.
- A collection is an ordinary object. Nothing is set for the whole process, an application can have
  more than one, and any number of threads can register fonts and ask for them at the same time.
  Asking for a font never waits for another thread.
- Only the characters a document uses are embedded. The exception is an OpenType font with PostScript
  outlines, which most `.otf` files are: its outlines are embedded whole, for most fonts as the whole file, and add
  their full size to the PDF.
- Fonts that are installed on the computer are not looked up. Register the font's file.

## A name that is not registered

`GetFamily` throws a `PdfFontNotFoundException`. Its message says which name was asked for, which names
are registered, and which of them is closest.

```csharp sample=AFontNameThatIsNotThere
using NuxPdf;
using NuxPdf.Layout;

var fonts = new PdfFontCollection().AddFolder("fonts");
try
{
    var doc = new Document { Font = fonts.GetFamily("Deja Vu Sans") };
}
catch (PdfFontNotFoundException e)
{
    Console.WriteLine(e.Message);
}
```

It prints:

```text output=AFontNameThatIsNotThere
The font family "Deja Vu Sans" is not in this font collection. Did you mean "DejaVu Sans"?
Registered families: Arimo, Courier, Cousine, DejaVu Sans, Helvetica, Times, Tinos.
Register the font's .ttf, .otf or .ttc file with AddFile, AddFolder, AddResources, AddBytes or AddStream before asking for it. NuxPdf does not look for the fonts that are installed on the computer.
```

- The exception has the same facts as properties: `FamilyName`, `RegisteredFamilies` and
  `ClosestName`.
- When the name is a family and a style that the family has no face for, such as
  `"DejaVu Sans Light"`, the message says so and lists the faces the family has. That is for names
  that go on with the words of a style (Light, SemiBold, Condensed, Italic and the like).
  `"DejaVu Sans Mono"` is another family, and the message says that it is not registered.
- Arial, Times New Roman and Courier New are on most computers, and their names are in many settings
  files. They do not come with NuxPdf, and asking for one that you have not registered is an error
  like any other: no other font is used in its place. The message adds which built-in family has the
  same character widths (Arimo, Tinos, Cousine), so that you can choose it yourself.
- `TryGetFamily(name, out var family)` returns `false` instead of throwing.
- `FamilyNames` lists the names of the collection.

## A file that is not a font

```csharp sample=AFontFileYouDoNotTrust
using NuxPdf;
using NuxPdf.Layout;

var fonts = new PdfFontCollection();
try
{
    // The name is for the message. For a file there is AddFile, which names the file.
    fonts.AddBytes(File.ReadAllBytes("upload.ttf"), "the font of customer 12");
    Console.WriteLine("The font is registered.");
}
catch (PdfNotSupportedException e)
{
    // Not a font, damaged, or of a kind NuxPdf does not read. The message says which.
    Console.WriteLine(e.Message);
}
```

For a font file with eleven bytes of its kerning overwritten, it prints:

```text output=AFontFileYouDoNotTrust
'the font of customer 12' is not a font that can be used: The font's 'GPOS' table is cut short or damaged: it points at byte 100,281 of itself, and it is 34,870 bytes long.
```

- `AddFile`, `AddBytes` and `AddStream` throw when what they are given is not a font NuxPdf can use: a
  `PdfNotSupportedException` whose message gives the reason and names the file, or the name you gave the
  bytes. A file that does not exist throws a `FileNotFoundException`, and a file that another program
  has locked throws an `IOException`.
- A damaged font is found when it is registered or loaded, not later. The names, the character map,
  the index of the glyphs, the kerning and the character identifiers (CIDs), which many `.otf` fonts for
  Chinese, Japanese and Korean have, are checked then, and every number in them is checked against
  the length of its table before it is used. A font that is registered, or that
  `PdfFontFace.FromFile` or `PdfFontFace.FromBytes` has loaded, does not fail when text is measured or
  drawn with it or when the document is saved. The outlines of the glyphs are not checked: they are
  copied into the PDF as they are, and the program that shows the PDF draws them as well as it can.
- `AddFolder` and `AddResources` register the fonts they can use and leave the others out. Nothing is
  lost: the `SkippedFiles` of the collection list every file and resource that was left out, each with
  its `Source` (the path of the file or the name of the resource) and the `Reason`, and the message of
  a `PdfFontNotFoundException` names them too. Look at `SkippedFiles` after registering if your
  application must not start without one of its fonts. A folder that does not exist throws a
  `DirectoryNotFoundException`.
- Of the character maps of a font, those for Unicode in the formats 4, 6 and 12 are read. A font that has only
  others is refused, and the reason says which one it has.
- Web fonts (`.woff` and `.woff2` files) are not read. Use the font's `.ttf` or `.otf` file.
- A collection file whose fonts have PostScript outlines (CFF), which most `.otc` files have, is not
  read, whether it is named `.otc` or `.ttc`. It is refused like any other file that is not a usable
  font: `PdfFontFace.FromFile`, `PdfFontFace.FromBytes`, `AddFile` and `AddBytes` throw a
  `PdfNotSupportedException`, and `AddFolder` leaves the file out and lists it in `SkippedFiles`, each
  with the reason "Collections of CFF-flavoured OpenType fonts are not supported; use a single .otf
  file." Use the single `.otf` files.
- A font whose license flags forbid embedding is not registered.
- What a file says about itself is not trusted, so that a damaged file among your fonts cannot hold the
  application up: what registering a font costs is bounded by the length of its file. A collection file of
  more than 4,096 fonts, a font of more than 256 tables, and a font whose family, style, full or
  PostScript name is longer than 512 bytes (256 characters) are not fonts NuxPdf can use, and are
  refused like the others, with the limit in the reason. Of the name records of a font, the first
  4,096 are looked at.
- The same holds for the tables that are checked. A character map whose ranges add up to more than
  1,114,112 characters, which is every character there is, repeats its ranges. An index of the glyphs
  in which a glyph ends before it starts, kerning that claims more classes of glyphs than its table has
  room for, kerning that names its parts more often than its table has bytes are damaged, and so is a list of
  identifiers that leaves a glyph without one or gives two glyphs the same. Each is
  refused with what was found in the reason. Glyphs that are made of each other in a circle are each
  embedded once. A font whose kerning names more than 1,024 subtables of pairs is refused too: each
  is searched for every pair of letters, and real fonts have some tens at most. These limits are fixed: nothing in a font file is compressed, so what a font can cost
  is bounded by its length, and there is nothing to raise.
- A font spells its names for several systems and languages, in any order, and is known by one
  spelling of each. The spelling is chosen in this order: the one for Windows in US English; another
  English one for Windows; one for Unicode; the English one for the Macintosh; any other one for
  Windows. Of two that are preferred alike, the first in the file counts. The family name is the
  typographic family of the font (name 16) when it has one, and its family of four styles (name 1)
  when it has not.
- The rule is the same for a font in a collection and for a face that is loaded with
  `PdfFontFace.FromFile` or `PdfFontFace.FromBytes`; a loaded face whose font has no family name at
  all is known by its PostScript name. For a font whose file has
  the Chinese spelling before the English one, such as Microsoft JhengHei (`msjh.ttc`), the name is the
  English one.

## Two fonts with the same name

A collection keeps one font under a name.

- The same font again, from a second file or from bytes, changes nothing.
- A different font that has a name of a registered one is not registered, and you are told: two
  versions of one font, for example, or a variable font file beside the separate files of its family.
  The names that count are the ones by which one face is asked for: the family name with the style,
  the full name and the PostScript name. One shared name is enough, so two fonts with different full
  names and the same PostScript name clash too. `AddFile`, `AddBytes` and `AddStream` throw an
  `InvalidOperationException` that names both fonts and the name they share. `AddFolder` and
  `AddResources` keep the first one, in the order of the paths or the resource names, and list the
  other in `SkippedFiles` with the name of the one that was kept.
- The faces of one family share its family name, and that is no clash.
- To use both, give each a collection of its own.

## One file with all weights

Some fonts, such as many of the Noto fonts, are one `.ttf` file that holds every weight from thin to black (a variable font). Its name often
has `VF`, `Variable` or `[wght]` in it. Give that one file, as any other:

- Normal text gets the regular weight (400) and bold text the font's own bold (700), or the nearest the font has. This holds for
  `PdfFontFamily.FromFiles("NotoSansJP-VF.ttf")`, for a font collection, for a font that others fall back on, and for what people type into a form.
- Bold is taken from the file when it is at least semi-bold (600) there and heavier than regular. Otherwise it is imitated, as for a font without a bold file.
- An italic file that holds all weights gives bold italic too. Without one, italic is slanted.
- Text that you draw is in the face you give: `family.Bold`, or `fonts.GetFont("Noto Sans JP", 12, bold: true)`.
- In the PDF, the font is named as the file names that weight, such as `NotoSansJP-Bold`. Where the file has no such name, it is the
  file's own name with the weight: the bold of `NotoSansThai[wdth,wght].ttf` is `NotoSansThai-Regular-wght700`.
- In the PDF each weight is an ordinary font with the characters that are used, so a document with both is larger than one with imitated bold.
  Saving takes longer too, which only shows with a thousand different characters and more.
- When NuxPdf cannot read what the file has for its weights, a `FontWeightNotDrawn` warning names the font and says why. The text is then drawn
  in the weight the outlines are stored in, which can be the thinnest, and bold is imitated. Where only single characters
  are damaged, the others are right, and the warning comes when the document is saved.
- For another weight, such as Light or Medium, take the font's file for that one weight. The width is always the normal one, and other settings of the font, such
  as optical size, stay as the font has them.
- An `.otf` file with all weights has PostScript outlines (CFF2), and is refused. Take the font's `.ttf` file, or its `.otf` file for one weight.

## A family with more than four faces

Many families have more than regular, bold, italic and bold italic: light, medium, semi-bold and black
faces, and condensed ones. Register them all. For a family by its name, the four faces are chosen like
this:

- Regular is the upright face whose weight is nearest to normal (400).
- Bold is the upright face whose weight is nearest to bold (700), among the faces that are heavier than
  regular and semi-bold (600) at least. For a font with [all weights in one file](#one-file-with-all-weights), the bold in that file counts too.
- Italic and bold italic are chosen in the same way from the italic faces.
- The four faces have one width: the width nearest to normal among those that have an upright face of
  ordinary weight (light to medium, 300 to 500). So condensed and expanded faces are left out when the
  family has such a face of normal width, and one black face of normal width does not become the four
  faces of a condensed family. When no width has such a face, it is the width nearest to normal.
- Of two widths that are equally near to normal, the narrower one is taken: semi-condensed before
  semi-expanded.
- Of two weights that are equally near, the heavier one is taken.

Every other face has a name of its own:

- A face such as Light is the regular face of a family of its own, with the light italic as its italic:
  `fonts.GetFamily("Noto Sans Light")`. This is the family name that programs which know only four
  styles show for it.
- The full name of a face works too, and so does its PostScript name: `"Noto Sans SemiBold Italic"`,
  `"NotoSans-SemiBoldItalic"`. The faces of the fonts that come with NuxPdf have these names as well:
  `"Arimo Bold"`, `"Times-Roman"`.
- For any other combination, build the family from faces:
  `new PdfFontFamily(fonts.GetFace("Noto Sans Light"), bold: fonts.GetFace("Noto Sans SemiBold"))`.

## Drawing with a font of your own

```csharp sample=DrawWithAFontOfYourOwn
using NuxPdf;
using NuxPdf.Layout;

var fonts = new PdfFontCollection().AddFolder("fonts");

var pdf = new PdfDocument();
var g = pdf.AddPage().Graphics;
// A family name, a size in points and a style give the font to draw with.
g.DrawString("Drawn in bold", fonts.GetFont("DejaVu Sans", 14, bold: true), PdfColor.Black, 72, 72);
// The folder has no italic file, so this is drawn with the regular face, slanted.
g.DrawString("Drawn in italic", fonts.GetFont("DejaVu Sans", 14, italic: true), PdfColor.Black, 72, 96);

pdf.Save("own-font-drawn.pdf");
```

- `GetFont(family, size, bold, italic)` gives the font to draw with. A style the family has no file for
  is imitated, as it is in a document.
- `GetFace(family, bold, italic)` gives the face alone, for `new PdfFont(face, size)`. Nothing is
  imitated: when the family has no bold file, the face is the regular one.
- Both give the same face object each time, so a font is embedded once however often it is asked for.
  See [Drawing on a page](drawing.md).

## A font from its files, without a collection

For one family in a small program, name the files yourself:

```csharp sample=AFontFromItsFiles
using NuxPdf;
using NuxPdf.Layout;

// Load a family once and keep it. Every document can share it.
var dejaVu = PdfFontFamily.FromFiles("fonts/DejaVuSans.ttf", bold: "fonts/DejaVuSans-Bold.ttf");

var doc = new Document { Title = "A font from its files", Font = dejaVu };
doc.AddSection().AddParagraph().AddText("Regular and ").AddBold("bold");

doc.Save("font-files.pdf");
```

- For one font out of a `.ttc` collection, or from bytes, use `PdfFontFace.FromFile(path, faceIndex)` or
  `PdfFontFace.FromBytes(bytes)` and build the family with
  `new PdfFontFamily(regular, bold, italic, boldItalic)`.
- Load a family once and share it. Loading reads the whole file, and a file that is loaded twice is
  embedded twice in a document that uses both.
- A file that is not a font NuxPdf can use, or that is damaged, throws a `PdfNotSupportedException` when
  it is loaded, as it does when it is registered: see [A file that is not a font](#a-file-that-is-not-a-font).
  A `faceIndex` that the file does not have throws an `ArgumentOutOfRangeException` that names the
  parameter: a collection of three fonts has the indexes 0, 1 and 2, and a file of one font has the
  index 0 and no other.

## The standard PDF fonts

`PdfFontFamily.Helvetica`, `PdfFontFamily.Times` and `PdfFontFamily.Courier` are there when you ask for them.
Nothing is embedded for them, which makes the smallest files. The price: every viewer draws them with a
font of its own, they cover only Western European text, and accessibility standards do not allow fonts
that are not embedded.

In the built-in Arimo, Tinos and Cousine, every letter, digit and punctuation mark is as wide as in the
standard Helvetica, Times and Courier. Only a few symbols differ:

- **Arimo:** ƒ ¯ ± µ · ÷ in all four styles. Its ƒ is half as wide as Helvetica's; the others differ by less.
- **Tinos:** ¯ ± µ · ÷ in regular and bold, ¯ ± µ ÷ in italic, ¯ ± ÷ in bold italic.
- **Cousine:** none.

Two other things can move a line: text in a built-in font is kerned, which the standard fonts are not,
so a line can come out slightly shorter; and Cousine's lines sit about 1.5% closer together than the
standard Courier's. A test compares every Windows-1252 character of all twelve faces.

## A character the font does not have

A character that the font has no glyph for is drawn as the font's box for a missing character, or as `?`
in the standard fonts, and a `MissingCharacter` warning names it, the font and the page it is first drawn
on: in `PdfDocument.Warnings`, and for a `Document` also in `Document.Warnings` after it is rendered.

```text
The font Arimo-Regular has no glyph for the character '日' (U+65E5). It is first drawn on page 1, as the
font's box for a missing character, and a reader of the file gets no text for it. ...
```

- There is one warning for each font and character, however often it is drawn, for the first 100; one more
  then says there are more. A font file loaded twice is one font here.
- Georgian, Armenian and Amharic letters are the exception: a font that has none of them gives one warning for the script and not one for each letter. It
  names the package [with the font for it](#fonts-for-more-languages).
- The list a `Document` hands out after a render does not change: what you draw on the rendered
  `PdfDocument` afterwards is in that document's own `Warnings`, with its page.
- `face.CanDisplay(text)` tells beforehand whether a font has every character of a text, so a program can
  choose another font. It is true exactly when drawing the text with that font gives no such warning.
- To have the character taken from another font, see [below](#characters-from-another-font). The warning then comes only for a character
  that none of the fonts has, and names them all.
- The soft hyphen and characters that show nothing of their own, such as the zero-width joiner, the marks
  of direction that come with copied phone numbers and dates, and the variation selectors, are never drawn,
  have no width and are never missing, whatever the font has for them. The Hangul fillers, such as U+3164, are
  a blank with a width in a font that has them. Line ends (U+2028 and U+2029 too) and tabs are not missing from a
  paragraph, where they break the line or go to a tab stop. `DrawString`, which draws one line, draws a space
  for each, so there, and for `CanDisplay`, they are missing from a font without a space.
  A no-break space or a non-breaking hyphen that the font does not have is drawn as a space or a hyphen,
  and at a soft hyphen where the line breaks a font without `-` draws nothing. An accent the font does not have is missing, unless it
  is joined with its letter as the next section says, and so is a control character of U+0080 to U+009F,
  which is nearly always text read with the wrong encoding.
- The standard fonts have the characters of Windows-1252 only. Arimo, Tinos and Cousine have Latin, Greek,
  Cyrillic and Vietnamese.

## Characters from another font

Give a font others to take from what it lacks: a name in another script, a check mark in a table.

```csharp sample=AFontThatHasTheCharacters
using NuxPdf;
using NuxPdf.Layout;

var fonts = new PdfFontCollection().AddFolder("fonts");
// Text in Arimo, and what Arimo lacks from DejaVu Sans. Make the family once and keep it.
var text = PdfFontFamily.Arimo.WithFallback(fonts.GetFamily("DejaVu Sans"));

var doc = new Document { Title = "Guests", Font = text };
var table = doc.AddSection().AddTable();
table.AddHeaderRow("Name", "Paid");
table.AddRow("Ada Winter", "✓");
table.AddRow("Գրիգոր (Grigor)", "✓");
table.AddRow("山田", "–");
doc.Save("guests.pdf");

// Neither font has the Japanese name: there it needs one more.
foreach (var warning in doc.Warnings) Console.WriteLine(warning.Message);
```

It prints:

```text output=AFontThatHasTheCharacters
The font Arimo-Regular has no glyph for the character '山' (U+5C71), and neither has its fallback font DejaVuSans. It is first drawn on page 1, as the font's box for a missing character, and a reader of the file gets no text for it. Add a font that has the character to the fallback fonts (PdfFontFamily.WithFallback, or PdfFont.WithFallback for text that is drawn); PdfFontFace.CanDisplay tells beforehand whether a font has every character of a text.
The font Arimo-Regular has no glyph for the character '田' (U+7530), and neither has its fallback font DejaVuSans. It is first drawn on page 1, as the font's box for a missing character, and a reader of the file gets no text for it. Add a font that has the character to the fallback fonts (PdfFontFamily.WithFallback, or PdfFont.WithFallback for text that is drawn); PdfFontFace.CanDisplay tells beforehand whether a font has every character of a text.
```

- `family.WithFallback(other, another)` gives a new family, for `doc.Font`, a `TextStyle` or a named style. The others are asked
  in this order. For text that is drawn there is `font.WithFallback(face, anotherFace)`: see
  [Drawing on a page](drawing.md#a-name-in-any-script). Nothing is taken from another font unless you ask for it, and fonts that are installed on
  the computer are not looked at.
- A character that the first font has stays in it. One that it lacks comes from the first of the others that has it. What is one
  character to a reader, a letter with its accents or an emoji, comes as a whole from one font. So a letter that the first font has comes from another
  one where the first cannot place its accent. Only a joined emoji that no font has as a whole is drawn as its parts, each from
  the first font that has it.
- Put a font of emoji last: it often has digits and signs of its own, which would otherwise be taken from it before the fonts after it. It has to have
  outlines, in one color. Many fonts of emoji have only layers or pictures in color, which NuxPdf does not draw: such a character
  counts as missing from that font, so the next font is asked, or a box and a warning stand for it. DejaVu Sans has some faces and signs as outlines.
- A space or a punctuation mark between two characters of one of the other fonts comes from that font too, and so does a bracket whose
  partner does. So in `山田(太郎) Works` both brackets are from the font of the name, and in `Tanaka (田中)` from the first one.
- The other fonts change neither the height of a line nor where its letters stand. A glyph that is higher than the
  first font's line can reach into the line above: set `LineSpacing` then.
- Bold and italic text has the bold and italic faces of each family, imitated where one has none. With `font.WithFallback` you give
  the bold face yourself. A bold face can lack a character that the regular one of its family has, as DejaVu Sans Bold lacks some signs. The character then comes from the next
  font that has it, or is a box with a warning. Give one more family then, made of the regular face alone, as below.
- A font is embedded when a character comes from it, and once. `CanDisplay` is still about one face.
- A link has one area for each line, whatever fonts are in it. Text can be searched and copied as it was written.
- A page number, a page count, the mark of a footnote and a carried value are each in one font. The dots of a leader are in the first font that has a dot.
- The value that a [form field](make-forms.md) starts with can have the others too. What people type is drawn by their viewer. For a form that is there already, set
  [`form.Font`](forms.md#names-in-japanese-thai-and-other-scripts).
- [RTF output](text-and-paragraphs.md#rtf-output-is-experimental) names the first font alone, and the word processor chooses for what that lacks.

A sign that the regular face of a family has and the bold face lacks is missing from headings, header rows and other bold text. One more
family at the end, made of the regular face, has it. Bold text then shows the sign in an imitated bold:

```csharp sample=ASignThatTheBoldFaceLacks
using NuxPdf;
using NuxPdf.Layout;

var fonts = new PdfFontCollection().AddFolder("fonts");
// First the family with both its faces, and last its regular face alone, for what the bold one lacks.
var signs = fonts.GetFamily("DejaVu Sans");
var signsOfTheRegularFace = new PdfFontFamily(fonts.GetFace("DejaVu Sans"));

var doc = new Document { Title = "Equations" };
doc.Font = PdfFontFamily.Arimo.WithFallback(signs, signsOfTheRegularFace);
var section = doc.AddSection();
// A heading is bold. DejaVu Sans Bold has the check mark, and lacks the letter 𝖠.
section.AddHeading("The matrix 𝖠 ✓");
section.AddParagraph("Here 𝖠 is a matrix with as many rows as columns.");

doc.Save("equations.pdf");
```

For text that is drawn, give the two faces: `new PdfFont(bold, 12).WithFallback(signsBold, signsRegular)`.

## Text written from right to left

Arimo, Tinos and Cousine have the Hebrew letters and the vowel points. How a document runs from right to left is in
[Text from right to left](text-and-paragraphs.md#text-from-right-to-left). For the fonts:

- **Vowel points** stand where the font says it, in its table `GPOS`. A letter with a dot is drawn as the one character that the font has for
  the two. In a font that says nothing about points, they stand where their outlines are, which can be beside the letter.
- **Arabic, Persian, Urdu, Syriac and N'Ko** need a font file of yours. The words are in the right order, but the letters of a word are not joined, in no font.
  A [`ScriptNotSupported` warning](#languages) says so, once for each script. One such letter alone has none to join with and gives no warning.
- Characters the font does not have give a `MissingCharacter` warning, as in any text.

## Accents that are characters of their own

A text can have an accented letter as one character, `é` (U+00E9), or as the letter and a combining mark,
`e` and U+0301. File names on macOS have the second form, and so has some text copied from elsewhere.
NuxPdf draws and measures both as the one character, where the font has it:

- You need not call `string.Normalize()` first. NuxPdf does not use it, so the result is the same in a
  program that runs without ICU (`InvariantGlobalization`), where that method returns such a text as it is.
- Several marks are joined as far as the font has characters: `e`, U+0302 and U+0323 become `ệ` in Arimo,
  Tinos and Cousine. At most 30 marks are looked at; a letter with more is left as it is.
- Only a letter and its marks are joined. Characters that stand alone, such as U+212B, stay what they are.
- Text that is copied from the page or searched for has the joined character. Bookmarks, the title of the
  document and the values of form fields keep the text you gave.

### Marks on letters

A mark that is not joined is a glyph of its own, and NuxPdf puts it where it belongs:

- It goes where the font says (the tables `GPOS` and `GSUB` of an OpenType font). Where the font says nothing of an accent, it goes over or under the letter by the outlines of the two,
  and a second one over or under the first. An i or j loses its dot under an accent.
- This works in Latin, Greek, Cyrillic, Armenian, Georgian and Ethiopic letters, in Thai and in Lao, and for the [vowel points of Hebrew](text-and-paragraphs.md#text-from-right-to-left).
- Text that is copied or searched for has the letter with all of its marks. Some programs put a space after it. A letter with marks is as wide as it is without them.
- A mark on a high letter can reach above the line, and two marks over one another nearly always do. Where they touch the line above, make the `LineSpacing` larger.
- A mark with other formatting or another link than its letter is a text of its own, and is drawn beside the letter. So is a mark that the font has no place for and that goes neither over nor under a
  letter. It gives a `MissingCharacter` warning, once for each font and mark, and `CanDisplay` is false.

## Not supported

- Fonts that are installed on the computer are not found by their names. Register the font's file.
- Of a font with [all weights in one file](#one-file-with-all-weights), the weights other than regular and bold.
- Chinese, Japanese and Korean text needs a font file of your own that has those characters; Georgian, Armenian and Amharic text too, or
  [the package for the language](#fonts-for-more-languages). See [Languages](#languages).
- Scripts whose letters have to be put together, such as Arabic, Hindi and Tamil: they [come out wrong](#languages), with a warning.
- Korean text whose syllables are in separate letters (jamo), as in file names on macOS, is not joined:
  call `string.Normalize()` on it.
- Two characters that share one glyph in a font with CFF outlines, which most `.otf` files have. In a document that uses both,
  such as the space and the no-break space, text copied from the PDF has the one that was drawn first in place of the other. In the
  built-in fonts, and in other fonts with TrueType outlines, each is copied and found as itself.
- A character that the font does not have is taken from another font only where you [give one](#characters-from-another-font). Without, it is drawn
  as the font's box for a missing character, or as `?` in the standard fonts, and warned about.
- Emoji in color: they are drawn in the color of the text, from a font that has them as outlines, and are missing from one that has them only in color. The parts of a joined emoji, such as a
  family, are drawn side by side.
