---
name: nuxpdf
description: Make or change PDF files in C# with the NuGet package NuxPdf, such as a price list, invoice, report, letter, labels or a form, and merge, stamp, fill in, protect or read the text of existing PDFs. Use when the user wants a PDF and a project here references NuxPdf. Not for turning HTML into PDF or for reading scanned pages.
license: MIT
---

# PDFs with NuxPdf

The package holds its own guide, for exactly the version that is installed. Read it before you write code with NuxPdf.

1. Find the package folder. In `obj/project.assets.json` of the project that references NuxPdf, `packageFolders` names NuGet's
   folder, and `libraries` names the version, as `NuxPdf/<version>`. The package folder is `nuxpdf/<version>/` in NuGet's folder.
   If that file is missing, run `dotnet restore` first.
2. Read `AGENTS.md` in the package folder, then `docs/guide/ai-assistants.md` and, for a new PDF, `docs/guide/good-documents.md`.
3. `docs/guide/index.md` lists the other pages. Read those your task needs.

If no project here references NuxPdf, say so, ask whether to add it, and end your turn with that question. Until the user has
answered, make no PDF in another way either: not with something else on the computer, and not by writing the code of a PDF file by hand.
What the user and the project's own instructions say goes before this skill.
