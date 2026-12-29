# NuxPdf.Hyphenation

Hyphenation patterns for [NuxPdf](https://www.nuxpdf.com): with them, words are divided at the end of a line. An addition to NuxPdf, always in the same
version. NuxPdf works without it, and does not install it.

```text
dotnet add package NuxPdf.Hyphenation --prerelease
```

```csharp
using NuxPdf.Layout;

var doc = new Document { Title = "Wartungsvertrag", Language = "de-DE" };
doc.Hyphenation.Add(LanguagePatterns.For("de"));
doc.Styles.Normal.Alignment = TextAlignment.Justify;
doc.AddSection().AddParagraph("Die Instandhaltungsvereinbarung verlängert sich um ein Jahr.");
doc.Save("vertrag.pdf");
```

- **The text has to be in the same language.** It is that of `doc.Language`, which is "en-US" until you set it, or the `Language` of a paragraph or a style.
- `LanguagePatterns.For("de-AT")` gives the patterns for "de". English needs its region, as the two are divided differently: "en-GB" or "en-US". A language that is not
  in the table is refused, with a list of those that are.
- Text in "en-AU" or another English is not divided by either. Read a pattern file under its own name: `new HyphenationPatterns("en-AU", text)`.
- The two packages work only in the same version. With another one, `For` throws an `InvalidOperationException` that names both.
- The patterns of a language are read when they are first asked for, and kept: call it for each document, on several threads too.
- `LettersBefore` and `LettersAfter` are what the makers of the patterns say.
- Patterns do not know every word. Put a soft hyphen (U+00AD) in a word that is divided in the wrong place.

The guide has the rules: [Divide words at the end of a line](https://www.nuxpdf.com/docs/text-and-paragraphs#divide-words-at-the-end-of-a-line), or
`docs/guide/text-and-paragraphs.md` in the folder of the `NuxPdf` package.

## Languages, makers and licences

| Name | Language | Files | Licence |
|---|---|---|---|
| `da` | Danish | hyph-da | MIT (or LPPL 1.3 or later) |
| `de` | German, spelling since 2006 | hyph-de-1996 | MIT |
| `en-GB` | English, British | hyph-en-gb | MIT |
| `en-US` | English, American | hyph-en-us | a short notice of its own |
| `es` | Spanish | hyph-es | MIT |
| `fr` | French | hyph-fr | MIT |
| `it` | Italian | hyph-it | MIT (or LPPL 1.3 or later) |
| `nb` | Norwegian Bokmål | hyph-no, hyph-nb | a short notice of its own |
| `nn` | Norwegian Nynorsk | hyph-no, hyph-nn | a short notice of its own |
| `no` | Norwegian | hyph-no | a short notice of its own |
| `pl` | Polish | hyph-pl | MIT (or an older text) |
| `pt` | Portuguese | hyph-pt | BSD, 3 clauses |

The copyright notices, as the files themselves state them:

- hyph-da: Copyright (C) 1994 Frank Jensen
- hyph-de-1996: Copyright (c) 2013-2024 Stephan Hennig, Werner Lemberg, Günter Milde, Sander van Geloven, Georg Pfeiffer, Gisbert W. Selke, Tobias Wendorf, Keno Wehr
- hyph-en-gb: Copyright (C) 1992, 1996, 2005, 2016 Dominik Wujastyk, Graham Toal
- hyph-en-us: Copyright (C) 1990, 2004, 2005 Gerard D.C. Kuiken
- hyph-es: Copyright (C) 1993, 1997 Javier Bezos, 2001-2019 Javier Bezos, CervanTeX
- hyph-fr: Copyright (C) 1994-2002 Daniel Flipo, Bernard Gaulle, 2016 Arthur Reutenauer
- hyph-it: Copyright (C) 2008-2011 Claudio Beccari
- hyph-nb: Copyright (C) 2004–2005 Rune Kleveland, Ole Michael Selberg, 2007 Karl Ove Hufthammer
- hyph-nn: Copyright (C) 2007 Karl Ove Hufthammer
- hyph-no: Copyright (C) 2004, 2005 Rune Kleveland, Ole Michael Selberg
- hyph-pl: Copyright (C) 1987-1995 Hanna Kołodziejska, Bogusław Jackowski, Marek Ryćko
- hyph-pt: Copyright (C) 1987, 1994, 1996, 2015 Pedro J. de Rezende, 1996, 2015 J. Joao Dias Almeida, 2024 Leonardo Araujo and Aline Benevides

Each file is in the assembly whole and unchanged, with its notice at the top. The same notices are in the folder `licenses` of this package, one for
each file, and all of them, with the licence of the code (MIT), in the file `LICENSE`, which is in the assembly too.
You may use the patterns in your programs and pass them on, free of charge. **When you ship a program with this package, ship its `LICENSE` file as well**: the makers
ask that their notices stay with the patterns. The PDFs you make hold no patterns and need no notice.

## Where the files come from

From the collection hyph-utf8, https://github.com/hyphenation/tex-hyphen, folder `hyph-utf8/tex/generic/hyph-utf8/patterns/tex`, at the commit
`5684c0f51c0b81133db2efbe60a408b4155a3ff5` of 24 February 2026. In NuxPdf's repository each is compressed with `gzip -9 -n`, and the tests check
what comes out against the SHA-256 recorded when it was copied.

To update a file, compress the new one, replace its notice in `patterns/licenses` and in `LICENSE`, and update the commit here and the checksums in
`tests/NuxPdf.Tests/LanguagePatternsTests.cs`. Read its licence again first: it can have changed.
