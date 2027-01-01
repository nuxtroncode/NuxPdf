# NuxPdf.Fonts.Armenian

The font for Armenian text in PDFs made with [NuxPdf](https://www.nuxpdf.com), whose built-in fonts do not have the letters.
An addition to NuxPdf, always in the same version. NuxPdf works without it, and does not install it.

```text
dotnet add package NuxPdf.Fonts.Armenian --prerelease
```

```csharp
using NuxPdf;
using NuxPdf.Layout;

var doc = new Document { Title = "Հաշիվ", Language = "hy-AM", Font = PdfFontFamily.Arimo.WithFallback(PdfFontFamily.Armenian) };
doc.AddSection().AddParagraph("Հաշիվ № 2027-0042");
doc.Save("invoice.pdf");
```

- **Put it behind another font, as here.** It has the letters of its script and no Latin letters, digits, full stops or commas: those come from
  Arimo, or from the font you use.
- **NuxPdf does not find it by itself.** Without this line, `doc.Warnings` names the package and the line.
- With `PdfFontFamily.Tinos` or a font of your own it is the same: `WithFallback(PdfFontFamily.Armenian)`. Several can stand there, with commas between them.
- For text that you draw at a place: `new PdfFont(PdfFontFamily.Arimo.Regular, 12).WithFallback(PdfFontFamily.Armenian.Regular)`.
- `PdfFontFamily.Armenian` needs `using NuxPdf;` and C# 14, the default with .NET 10. VB, F# and a C# project that sets an older `LangVersion` write
  `ArmenianFontFamily.get_Armenian()` in its place.
- A PDF holds only the letters it uses.
- The font is read when it is first asked for, and kept. It can be used for many documents, on several threads.

The guide has more: [Documents in your language](https://www.nuxpdf.com/docs/languages), or `docs/guide/languages.md` in the folder of the `NuxPdf` package.

## What is inside

Two font files, regular and bold, embedded in the assembly:

| In a program | Font | For |
|---|---|---|
| `PdfFontFamily.Armenian` | Noto Sans Armenian 2.008 | Armenian |

Text in italic is slanted. There is no font with serifs. Letters that a font can join in pairs, such as մ and ի, are drawn side by side.
No native reader has checked how the texts look.

## Licence

The font files are under the [SIL Open Font License, version 1.1](https://openfontlicense.org).
You may use them, bundle them with your own software and distribute them, free of charge, and the
documents you create with them carry no obligations. The licence asks that the fonts are not sold
by themselves and that the copyright notice and licence text stay with them: both are inside the
assembly and in the `licenses` folder of this package.

The copyright notice, as the font files themselves state it:

- Noto Sans Armenian: Copyright 2022 The Noto Project Authors (https://github.com/notofonts/armenian)

No font name is reserved. Noto is a trademark of Google LLC.

The few lines of code that hand the files to NuxPdf are under the MIT licence, like NuxPdf itself: the file
`LICENSE` of this package is for that code, and the `licenses` folder for the fonts.

## Where the files come from

The font files are copied unchanged from a release of their maker, from the folder `unhinted/ttf` in the release's `.zip` file. NuxPdf's tests check
them against the size and SHA-256 recorded when they were copied, so a file that is changed or damaged afterwards fails the build.

| Family | Repository | Release | SHA-256 of the `.zip` file |
|---|---|---|---|
| Noto Sans Armenian | https://github.com/notofonts/armenian | `NotoSansArmenian-v2.008` | `eab89b99e134177ca6a3f9f0412a7cb812aafceb13175d686b4c45cb237f64ac` |

To update the font, replace its files and licence text from a newer release, then update the version and the release
in these tables and the sizes and checksums in `tests/NuxPdf.Tests/FontPackagesTests.cs`. Read its licence again first: it can have changed.
