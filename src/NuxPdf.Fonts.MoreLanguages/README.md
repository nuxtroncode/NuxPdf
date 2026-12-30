# NuxPdf.Fonts.MoreLanguages

Fonts for [NuxPdf](https://www.nuxpdf.com), for languages whose letters its built-in fonts do not have: Georgian, Armenian and Amharic. An addition to
NuxPdf, always in the same version. NuxPdf works without it, and does not install it.

```text
dotnet add package NuxPdf.Fonts.MoreLanguages --prerelease
```

```csharp
using NuxPdf;
using NuxPdf.Layout;

var doc = new Document { Title = "ინვოისი", Language = "ka-GE", Font = PdfFontFamily.Arimo.WithFallback(LanguageFonts.All) };
doc.AddSection().AddParagraph("ინვოისი № 2027-0042");
doc.Save("invoice.pdf");
```

- **Put them behind another font, as here.** They have the letters of their script and no Latin letters, digits, full stops or commas: those come from
  Arimo, or from the font you use.
- **NuxPdf does not find them by itself.** Without this line, `doc.Warnings` names the package and the line, once for each script.
- With `PdfFontFamily.Tinos` or a font of your own it is the same: `WithFallback(LanguageFonts.All)`.
- For text that you draw at a place: `new PdfFont(PdfFontFamily.Arimo.Regular, 12).WithFallback(LanguageFonts.Georgian.Regular)`.
- A PDF holds only the letters it uses.
- A font is read when it is first asked for, and kept. The families can be used for many documents, on several threads.

The guide has more: [Fonts](https://www.nuxpdf.com/docs/fonts#characters-from-another-font), or `docs/guide/fonts.md` in the folder of the `NuxPdf` package.

## What is inside

Six font files, embedded in the assembly:

| In a program | Font | For | Styles |
|---|---|---|---|
| `LanguageFonts.Georgian` | Noto Sans Georgian 2.005 | Georgian, with its capitals (Mtavruli) | regular, bold |
| `LanguageFonts.Armenian` | Noto Sans Armenian 2.008 | Armenian | regular, bold |
| `LanguageFonts.Ethiopic` | Noto Sans Ethiopic 2.102 | Amharic, and other languages in Ethiopic letters | regular, bold |

Text in italic is slanted. There are no fonts with serifs. Armenian letters that a font can join in pairs, such as մ and ի, are drawn side by side.
Of the languages in Ethiopic letters, only Amharic was tried. No native reader has checked how the texts look.

## Licence

The font files are under the [SIL Open Font License, version 1.1](https://openfontlicense.org).
You may use them, bundle them with your own software and distribute them, free of charge, and the
documents you create with them carry no obligations. The licence asks that the fonts are not sold
by themselves and that the copyright notice and licence text stay with them: both are inside the
assembly and in the `licenses` folder of this package.

The copyright notices, as the font files themselves state them:

- Noto Sans Georgian: Copyright 2022 The Noto Project Authors (https://github.com/notofonts/georgian)
- Noto Sans Armenian: Copyright 2022 The Noto Project Authors (https://github.com/notofonts/armenian)
- Noto Sans Ethiopic: Copyright 2022 The Noto Project Authors (https://github.com/notofonts/ethiopic)

No font name is reserved. Noto is a trademark of Google LLC.

The few lines of code that hand the files to NuxPdf are under the MIT licence, like NuxPdf itself: the file
`LICENSE` of this package is for that code, and the `licenses` folder for the fonts.

## Where the files come from

Each font file is copied unchanged from a release of its maker, from the folder `unhinted/ttf` in the release's `.zip` file. NuxPdf's tests check
every font file against the size and SHA-256 recorded when it was copied, so a file that is changed or damaged afterwards fails the build.

| Family | Repository | Release | SHA-256 of the `.zip` file |
|---|---|---|---|
| Noto Sans Georgian | https://github.com/notofonts/georgian | `NotoSansGeorgian-v2.005` | `10e85011008108308e6feab0408242acb07804da61ede3d3ff236461ae07ab1b` |
| Noto Sans Armenian | https://github.com/notofonts/armenian | `NotoSansArmenian-v2.008` | `eab89b99e134177ca6a3f9f0412a7cb812aafceb13175d686b4c45cb237f64ac` |
| Noto Sans Ethiopic | https://github.com/notofonts/ethiopic | `NotoSansEthiopic-v2.102` | `4e3e53aa1586344ba842f310ab35c65281fa11e8cc2d259613ad06a9ae994d52` |

To update a font, replace its files and licence text from a newer release, then update the version and the release
in these tables and the sizes and checksums in `tests/NuxPdf.Tests/LanguageFontsTests.cs`. Read its licence again first: it can have changed.
