# NuxPdf.Fonts.Amharic

The font for Amharic text in PDFs made with [NuxPdf](https://www.nuxpdf.com), whose built-in fonts do not have the letters.
It is for Tigrinya too, and other languages in Ethiopic letters. An addition to NuxPdf, always in the same version. NuxPdf works without it, and does not install it.

```text
dotnet add package NuxPdf.Fonts.Amharic --prerelease
```

```csharp
using NuxPdf;
using NuxPdf.Layout;

var doc = new Document { Title = "ደረሰኝ", Language = "am-ET", Font = PdfFontFamily.Arimo.WithFallback(PdfFontFamily.Amharic) };
doc.AddSection().AddParagraph("ደረሰኝ № 2027-0042");
doc.Save("invoice.pdf");
```

- **Put it behind another font, as here.** It has the letters of its script and no Latin letters, digits, full stops or commas: those come from
  Arimo, or from the font you use.
- **NuxPdf does not find it by itself.** Without this line, `doc.Warnings` names the package and the line.
- With `PdfFontFamily.Tinos` or a font of your own it is the same: `WithFallback(PdfFontFamily.Amharic)`. Several can stand there, with commas between them.
- For text that you draw at a place: `new PdfFont(PdfFontFamily.Arimo.Regular, 12).WithFallback(PdfFontFamily.Amharic.Regular)`.
- `PdfFontFamily.Amharic` needs `using NuxPdf;` and C# 14, the default with .NET 10. VB, F# and a C# project that sets an older `LangVersion` write
  `AmharicFontFamily.get_Amharic()` in its place.
- A PDF holds only the letters it uses.
- The font is read when it is first asked for, and kept. It can be used for many documents, on several threads.

The guide has more: [Documents in your language](https://www.nuxpdf.com/docs/languages), or `docs/guide/languages.md` in the folder of the `NuxPdf` package.

## What is inside

Two font files, regular and bold, embedded in the assembly:

| In a program | Font | For |
|---|---|---|
| `PdfFontFamily.Amharic` | Noto Sans Ethiopic 2.102 | Amharic, Tigrinya and other languages in Ethiopic (Ge'ez) letters |

Text in italic is slanted. There is no font with serifs. Of these languages, business text was tried in Amharic; for Tigrinya a test checks that its letters are there. The others were not tried.
No native reader has checked how the texts look.

## Licence

The font files are under the [SIL Open Font License, version 1.1](https://openfontlicense.org).
You may use them, bundle them with your own software and distribute them, free of charge, and the
documents you create with them carry no obligations. The licence asks that the fonts are not sold
by themselves and that the copyright notice and licence text stay with them: both are inside the
assembly and in the `licenses` folder of this package.

The copyright notice, as the font files themselves state it:

- Noto Sans Ethiopic: Copyright 2022 The Noto Project Authors (https://github.com/notofonts/ethiopic)

No font name is reserved. Noto is a trademark of Google LLC.

The few lines of code that hand the files to NuxPdf are under the MIT licence, like NuxPdf itself: the file
`LICENSE` of this package is for that code, and the `licenses` folder for the fonts.

## Where the files come from

The font files are copied unchanged from a release of their maker, from the folder `unhinted/ttf` in the release's `.zip` file. NuxPdf's tests check
them against the size and SHA-256 recorded when they were copied, so a file that is changed or damaged afterwards fails the build.

| Family | Repository | Release | SHA-256 of the `.zip` file |
|---|---|---|---|
| Noto Sans Ethiopic | https://github.com/notofonts/ethiopic | `NotoSansEthiopic-v2.102` | `4e3e53aa1586344ba842f310ab35c65281fa11e8cc2d259613ad06a9ae994d52` |

To update the font, replace its files and licence text from a newer release, then update the version and the release
in these tables and the sizes and checksums in `tests/NuxPdf.Tests/FontPackagesTests.cs`. Read its licence again first: it can have changed.
