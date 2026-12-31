---
title: Getting started
description: Install NuxPdf, tell your AI assistant what PDF you want, and it writes the C#. Or write it yourself.
order: 6
---

# Getting started

Install NuxPdf, then tell your AI assistant what you want. It writes the C# in your project.

## 1. Install

In a project for .NET 10 or later:

```text
dotnet add package NuxPdf --prerelease
```

That is all: no licence key and no setup. `--prerelease` takes the newest version, pre-releases included.
This is a release candidate: the names are meant to stay, and only faults are cured until 1.0.0.

For a security review: the [release of this version on GitHub](https://github.com/nuxtroncode/NuxPdf/releases) holds the packages and a
list of what is inside each (an SBOM, SPDX 2.3), and [RemoveNuGetSignature.cs](https://github.com/nuxtroncode/NuxPdf/blob/main/tools/RemoveNuGetSignature.cs)
takes nuget.org's signature off a downloaded package, which leaves the file on the release, byte for byte.
To check that the Release workflow built that file from the public code, with the [GitHub CLI](https://cli.github.com):
`gh attestation verify <file> --repo nuxtroncode/NuxPdf --signer-workflow nuxtroncode/NuxPdf/.github/workflows/release.yml --deny-self-hosted-runners`.

The package brings its own guide for assistants. So that yours finds it, copy this line into your project, once:

```text
PDFs in this project are made in C# with the NuGet package NuxPdf. Before you make or change one, read AGENTS.md and docs/guide/ai-assistants.md in the package folder: ~/.nuget/packages/nuxpdf/<version>/
```

Claude Code reads `CLAUDE.md` and Codex reads `AGENTS.md`, both in the folder of your project: put the line into the file of
your assistant, or into both. On Windows, `~` is your user folder, such as `C:\Users\Ada`. Leave `<version>` as
it is written. If your packages are in another folder, `dotnet nuget locals global-packages --list` prints which. You add the line
yourself: NuxPdf writes nothing into your project.

Or copy the skill that lies in the package, in place of the line: the folder `skills/nuxpdf` of the package folder, to
`.claude/skills/nuxpdf` in your project for Claude Code, or to `.agents/skills/nuxpdf` for Codex. You copy it yourself: having the
package does not load the skill.

If your assistant asks for permission to read the guide, allow it.

## 2. Say what you want

Open the project with your assistant, such as Claude Code or Codex, and type:

> Use NuxPdf to write a method that makes a PDF with a table of our four offices: name, city and phone number.

Run the program and look at the PDF. Then say what to change:

> Make the heading dark green, and put "Page 1 of 2" at the bottom of every page.

**Have a PDF you like, or a screenshot of one?** Give it to your assistant:

> Here is our invoice, sample.pdf. Use NuxPdf to write a method that makes this from our Order class, looking the same.

An assistant can be wrong, so look at the result, and try it with your own data. More examples:
[Describe your PDF](describe-your-pdf.md) and [Rebuild a PDF from an example](rebuild-from-an-example.md).

## What can I ask for?

Anything in this table. Each page also shows the code, if you want to read it or change it yourself.

| You want | Read |
|---|---|
| A report, a letter or an invoice | [Text and paragraphs](text-and-paragraphs.md), [Tables](tables.md) |
| Headers, footers and page numbers | [Page setup](page-setup.md) |
| Pictures, or your own fonts | [Images](images.md), [Fonts](fonts.md) |
| Labels, or things at exact places | [Labels](labels-and-fixed-positions.md), [Drawing](drawing.md) |
| To merge, split or stamp PDFs | [Existing PDFs](existing-pdfs.md) |
| To make a form that people fill in | [Make PDF forms](make-forms.md) |
| To fill in a form | [Forms](forms.md) |
| To protect a PDF with a password | [Password protection](password-protection.md) |
| To sign a PDF | [Sign PDFs](signing.md) |
| A PDF that works with a screen reader | [Accessibility](accessibility.md) |
| To send a PDF from a web application | [Saving](saving.md) |

## Or write it yourself

Put this in `Program.cs`, run it, and open `hello.pdf`:

```csharp sample=Hello
using NuxPdf;
using NuxPdf.Layout;

var doc = new Document { Title = "Hello", Language = "en-US" };
var section = doc.AddSection();

section.AddHeading("Hello, PDF");
section.AddParagraph().AddText("Made with ").AddBold("NuxPdf").AddText(".");

var visitors = new Dictionary<string, int>
{
    ["Mon"] = 120, ["Tue"] = 145, ["Wed"] = 160, ["Thu"] = 152,
    ["Fri"] = 210, ["Sat"] = 340, ["Sun"] = 305,
};
section.AddBarChart("Visitors this week", visitors, day => day.Key, day => day.Value);

var table = section.AddTable();
table.AddHeaderRow("Day", "Visitors");
foreach (var (day, count) in visitors) table.AddRow(day, $"{count}");

doc.Save("hello.pdf");
```

## What NuxPdf does not do

It does not turn HTML into PDF, turn pages into pictures, or read text that is in a picture, as on a scan. It [reads the text of a PDF](read-text.md), as lines and words and not as tables. Packages beside it [sign files](signing.md) and have the patterns to [divide words at the end of a line](text-and-paragraphs.md#divide-words-at-the-end-of-a-line).
Of [barcodes](barcodes.md), it makes QR codes, Data Matrix, Code 128, GS1-128, EAN-13 and UPC-A, and of [charts](charts.md) bars, lines, areas, pies, rings, waterfalls, Gantt charts, heat maps and progress bars. What it makes itself, it can save as [PDF/A](pdf-a.md) and as [PDF/UA](accessibility.md).

Scripts whose letters change shape or place, such as Arabic and Hindi, [come out wrong](fonts.md#languages), and a warning names the script. Hebrew [works](text-and-paragraphs.md#text-from-right-to-left).
