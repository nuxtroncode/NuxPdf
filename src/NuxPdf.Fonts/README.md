# NuxPdf.Fonts

The fonts built into [NuxPdf](https://www.nuxpdf.com). You do not install this package yourself:
installing `NuxPdf` brings it in, and NuxPdf uses the fonts for you.

## What is inside

Twelve font files, embedded in the assembly:

| Family | Looks like | Same letter widths as | Styles |
|---|---|---|---|
| Arimo | sans serif | Arial, Helvetica | regular, bold, italic, bold italic |
| Tinos | serif | Times New Roman | regular, bold, italic, bold italic |
| Cousine | monospaced | Courier New | regular, bold, italic, bold italic |

They cover Latin, Greek, Cyrillic and Vietnamese text. A PDF made with them carries only the letters it uses,
so the 5.4 MB of font files does not end up in your documents.

## Licence

The font files are under the [SIL Open Font License, version 1.1](https://openfontlicense.org).
You may use them, bundle them with your own software and distribute them, free of charge, and the
documents you create with them carry no obligations. The licence asks that the fonts are not sold
by themselves and that the copyright notice and licence text stay with them: both are inside the
assembly and in the `licenses` folder of this package.

The copyright notices, as the font files themselves state them:

- Arimo: Copyright 2020 The Arimo Project Authors (https://github.com/googlefonts/arimo)
- Tinos: Copyright 2026 The Tinos Project Authors (https://github.com/googlefonts/tinos)
- Cousine: Copyright 2026 The Cousine Project Authors (https://github.com/googlefonts/cousine)

Arimo's own licence file gives the year as 2026 where its font files say 2020. Both are shipped
exactly as the Arimo project publishes them.

The few lines of code that hand the files to NuxPdf are under the MIT licence, like NuxPdf itself: the file
`LICENSE` of this package is for that code, and the `licenses` folder for the fonts.

## Where the files come from

Each font file and licence text is copied unchanged from the font's own repository at the commit
shown. NuxPdf's tests check every font file against the size and SHA-256 recorded when it was
copied, so a file that is changed or damaged afterwards fails the build.

| Family | Repository | Commit | Folder |
|---|---|---|---|
| Arimo | https://github.com/googlefonts/arimo | `22e482e2ce0ebb2e6f88ba49d029d60f558d5d67` | `fonts/ttf` |
| Tinos | https://github.com/googlefonts/tinos | `4106aab86ddefe26d58a69745e04ae9479d22993` | `fonts/ttf` |
| Cousine | https://github.com/googlefonts/cousine | `c0fbdb438443968c884a5c13f5f9bee916a7f89b` | `fonts/ttf` |

To update a font, replace its files and licence text from a newer commit, then update the commit
in this table and the sizes and checksums in `tests/NuxPdf.Tests/BundledFontFilesTests.cs`.
