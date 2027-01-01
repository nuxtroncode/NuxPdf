# Contributing

## The license will not change

NuxPdf is MIT licensed and is meant to stay that way. Two rules make that a structural fact
instead of a promise:

1. **No copyright assignment and no CLA.** Contributors keep the copyright in what they write and
   license it to everyone under MIT. Because copyright ends up spread across contributors, no single
   person or organization, including the original authors, can relicense the project.
2. **Developer Certificate of Origin.** Sign off each commit (`git commit -s`) to certify, per
   https://developercertificate.org, that you have the right to submit it under the MIT license.

## Clean-room rule

Code in this repository is written from the PDF specification (ISO 32000), the OpenType/TrueType
specification, the PNG/JPEG specifications and the RTF specification. Do not copy or adapt code from
any other PDF library, whatever its licence, and do not consult another PDF library's source while
implementing the same feature here. If you have recently worked in such a code base, say so in the
pull request so someone else can implement the overlapping part.

NuxPdf is described on its own terms. Its guide, comments, tests, commit messages and pull requests
name no other PDF library and do not compare NuxPdf with one. The programs that check NuxPdf's
output are named where the checking is described.

## Repository layout

    src/NuxPdf            the library
      Objects, IO             PDF object model, parser, serializer
      Graphics, Fonts, Imaging
      Barcodes                QR codes and barcodes
      Structure               tags and bookmarks
      Security                encryption
      Metadata                the XMP of a file
      Forms                   AcroForm reading, filling and flattening
      Layout                  flow-document model, layout engine, RTF writer
    src/NuxPdf.Signing    signs files; a package of its own, with Microsoft's package for the signature itself
    src/NuxPdf.Hyphenation  hyphenation patterns of others, with their notices; a package of its own
    src/NuxPdf.Fonts.Georgian  the fonts for Georgian, with their licence; a package of its own, as are .Armenian and .Amharic
    src/FontPackage.*         what those packages have in common: the code that reads the files, and the settings of the build
    tests/NuxPdf.Tests    xUnit tests, of all
    tests/readers             the programs that read codes back and check signatures for the tests
    docs/guide                one page for each task; the website shows these pages
    docs/public-api.txt       every public name; a test fails when one changes unnoticed
    docs/issue-review-bugs.md common PDF library bug classes, and how each was checked here
    samples/Docs              the programs the guide pages show, run by the tests
    samples/Demo              generates the sample PDFs and an RTF file
    tools/Benchmark           performance baseline
    tools/LayoutFuzzer        lays out random documents to find crashes and hangs
    tools/PdfFuzzer           damages PDF files and reads them, to find crashes, hangs and wrong exceptions
    tools/AgentTrial          set tasks for an AI assistant that has only the package
    tools/TestParts           divides the tests over the jobs of CI
    tools/ci-passed.sh        says whether the full CI run of a commit on main succeeded, for a release
    tools/ValidatorBaseline   compares veraPDF's reports with the recorded ones
    tools/PackageCheck        what a package may hold and has to say
    tools/packages.txt        the packages of a release, in the order they are published
    tools/AotCheck            a program that CI compiles with Native AOT and runs
    tools/PublicDescriptions  takes internal members out of the packed descriptions
    tools/gen_core_metrics.py generator for the standard-font width tables
    tools/gen_cousine_signs.py generator for the money signs that Cousine has from Arimo

## Building and testing

    dotnet build
    dotnet test
    dotnet run --project samples/Demo -- tests/assets out

The package has two builds of NuxPdf, one for .NET 10 and one for .NET 11, made from the same code with the same public
names and the same behaviour. Which SDK you have decides what those commands do:

- **The .NET 11 SDK, with the .NET 10 runtime beside it,** builds both, and runs the tests and the samples on .NET 10.
  This is what CI has. Without the .NET 10 runtime the tests of that build run on .NET 11.
- **The .NET 10 SDK alone** is enough for everyday work: it builds and tests NuxPdf for .NET 10. It cannot make the build
  for .NET 11, so `dotnet pack` stops and says so, and the package check needs .NET 11 too. CI tests the other build.

`dotnet test -p:TestFramework=net11.0` tests the build for .NET 11, and the same property on `dotnet build` and
`dotnet run --project samples/Demo` takes it there (`Directory.Build.props`). The two lie beside each other, in a folder each under `tests/NuxPdf.Tests/bin/Release`.

`NuxPdf` has no dependencies outside this repository; keep it that way. `NuxPdf.Signing` has one, `System.Security.Cryptography.Pkcs` from Microsoft, and `NuxPdf.Hyphenation` and the packages with the fonts of one language have none. Tests use xUnit. If generated PDFs change, also check them
with an independent tool such as `qpdf --check` and by opening them in a viewer.

CI divides the tests over several jobs; you do not have to. A new test class needs nothing for that. Only one that reads
barcodes back has to be in the part `guide` (`tools/TestParts/Parts.cs`), whose job has the programs for it.
`dotnet run --project tools/TestParts -c Release -- run files` runs one part as CI does, after a
Release build, and with `net11.0` at the end the same part for .NET 11. docs/working-agreement.md, "CI", says how the parts are made.

A check that something is fast enough calls `InTime` (`tests/NuxPdf.Tests/TestSupport.cs`), not `True`:
every comparison of two times, and every limit that is less than about ten times what was measured.
On GitHub it gives a warning instead of a failure. What does not depend on the machine, such as the
memory a call takes or the number of times something is done, is checked with `True` and apart from the
time, so that it still fails there.

The tests need .NET as Microsoft builds it, from https://dotnet.microsoft.com/download,
which CI uses too. It brings its own zlib, the same in .NET 10 and .NET 11, and some tests expect the exact bytes, or sizes, that it
compresses to. Another build, such as a Linux distribution's package that uses the system's zlib,
compresses differently. The tests that depend on that are then skipped and say why, or run what they
can first and are reported as skipped; all other tests run. On GitHub Actions they fail instead, so
that CI cannot stop checking them unnoticed. A test that expects exact compressed bytes calls
`PinnedCompression.Require()` before what depends on them
(`tests/NuxPdf.Tests/PinnedCompression.cs`). With Microsoft's build nothing is skipped for this.

## A package with the fonts of a language

Each has one property, such as `PdfFontFamily.Georgian`, and needs nothing beside NuxPdf. Another one is a folder like `src/NuxPdf.Fonts.Georgian`: the font
files, their licence, a readme, the class with the property, and a project with the description and the tags. `src/FontPackage.targets` does the rest. The class
is named after the language, `GeorgianFontFamily`, so that no two packages have one of the same name. Then the package is added to `NuxPdf.slnx`,
`tools/packages.txt`, `tools/PackageCheck/Program.cs`, `publish.yml`, `tools/test-installed-languages.sh`, `tools/AotCheck`, `FontPackagesTests`, `PublicApiTests` and
THIRD-PARTY-NOTICES.md. A warning that names it is in `src/NuxPdf/PdfDocument.MissingCharacters.cs`.

## Guide pages and samples

`docs/guide` holds one Markdown page for each task. It is written for an AI assistant that reads it in the
installed package, and for a developer who has never seen NuxPdf.

**This is the only place where these pages are changed.** They change in the same pull request as the code
they describe. The website takes them out of each version that is published on nuget.org, and has no copy of
its own. Its marketing pages, such as the home page, are in the website's repository. It shows its own
Getting started in place of the page of that name here.

- **Every C# program on a page is a sample that the tests run.** The samples are in
  `samples/Docs`, each between `#region Sample: Name` and `#endregion`. A page shows one in a
  block that starts ````csharp sample=Name````. What a sample prints is shown in a block that
  starts ````text output=Name````. Classes that a program needs for its data go in a region
  `#region Types: Name` right after its method: the page shows them beneath the code, where C# wants them.
- **The README's C# is held the same way.** It is the page of the package on nuget.org too, where only whole
  addresses lead anywhere: its links start with `https://` or `#`, and the tests check that a page and a heading of the
  guide they name exist. It holds no HTML and no comments, which nuget.org would show.
- **Never type code into a page.** Change the sample, then run the tests once with the environment
  variable `NUXPDF_UPDATE_GUIDE` set to `1`. That writes every sample, and what it prints, into
  the pages. Without the variable, the tests fail when a page and its sample differ.
- **A sample is a whole program.** A page shows the `using` lines of the sample's file and then
  the code of its region, so a reader can paste it into `Program.cs` and run it. Keep each sample
  short, and name the files it reads and writes in the code. A sample relies on the implicit
  `using` lines of a new .NET project, and on the files it names being there.
- **Every sample has a check** in `GuideTests`, which looks at what the sample made. A sample
  without one fails, and so does a sample that no page shows. A check should fail when the sample
  stops doing what its comments say: where a sample promises a position or a size, the check
  measures it. Numbers in the prose of a page are not tested, so check them against the code when
  you write them.
- **The website shows the PDF beside its sample.** The tests put every PDF that a sample saves into one ZIP file
  with a list. With the environment variable `NUXPDF_EXAMPLES` set to the path of a file, they write it there. So a sample
  should make something worth looking at: by good data, a logo or a photo, a smaller paper, and not by more code. Names of companies and people
  are made up. The password of a protected PDF goes into `GuideExamples`, and so does a sample whose PDF shows nothing, with the reason:
  it has no link.
- **A page needs** `title`, `description` (160 characters at most) and a whole-number `order` of
  its own at the top, then one `# ` heading that repeats the title. Its file name is lower-case
  letters, digits and hyphens. Use plain Markdown: no images and no HTML, which the website does not
  show. Start a code block with three backticks at the start of a line. A block made with `~~~`,
  and a line indented by four spaces outside a block, are refused: the tests would not see the
  code in them.
- **Say what is not supported.** A page ends with it wherever there is something to say. An assistant that is not told will make up
  a method that does not exist.
- **The guide ships inside the NuGet package**, in its folder `docs/guide`, so that an assistant
  finds the guide of the version a project has installed. `docs/guide` therefore holds pages and
  nothing else, and no page says that the package cannot be installed yet: its reader has it. A
  new page gets a line in `docs/guide/index.md` and a row in the last table of
  `docs/guide/ai-assistants.md`, and its name goes into `GuidePages` in
  `tools/PackageCheck/Program.cs`. The tests fail until all three are done.
- **`docs/guide/ai-assistants.md` is the page an assistant reads first**, and all of it, so it
  stays under 300 lines. Each row of its "Mistakes to avoid" says what NuxPdf does, and is written
  twice: on the page, and in the `[Row]` of the test in `GuideMistakeTests` that shows it (in the
  file `GuideInPackageTests.cs`). The tests fail when the two differ, so change the test with the row. `docs/package/AGENTS.md` is
  packed at the root of the package and only says where the guide is. It is not at the root of
  this repository, where it would be read as instructions for working on NuxPdf itself.
- **`docs/package/skills/nuxpdf/SKILL.md` is the skill in the package,** which a developer copies into a project. A
  copy is not renewed with the package, so it only leads to the guide: no version, no code, no names of classes.

## Descriptions of public classes and methods

The `///` descriptions in `src/NuxPdf` ship in the package, beside the assembly. They are what an editor and
an AI assistant read first, often instead of the guide.

- **A public class, method, property or value without a description fails the build** (CS1591). The compiler
  passes over the properties that a record makes from its parameters: give each a `<param>`, or
  `DescriptionExampleTests` fails.
- **Say what the name does not:** the unit of a number (points), the default, what null means, what is
  returned, and which exception a wrong argument gives. Look in the code, and run it where that leaves a doubt.
- **An `<example>` is compiled and run.** Its text is also a method of `tests/NuxPdf.Tests/DescriptionExamples.cs`,
  with a check in `DescriptionExampleTests`. The tests fail when the two differ, so change both.
  Its first line is a comment with the `using` lines it needs.

- **The file that ships describes only what a program can use.** The compiler describes internal and private
  members too; the build takes those out (`tools/PublicDescriptions`). A `cref` in the description of something
  public that leads to something internal fails the build: say in words what it is.

## The list of public names

`docs/public-api.txt` lists every public type, member and value of all packages, one a line. From 1.0.0 on, what
is in it stays as it is until the next major version. Names can be added, and so can the values of an enum, each with a number of its
own: the description of an enum that is likely to get more says so. `PublicApiTests` fails when the code and the list differ, and says
which lines are gone and which are new. A line that ends with `[Experimental NUXPDF001]` is a name that may change in any
version, also after 1.0.0: the low-level objects of a PDF. `[Obsolete]` marks a name that will go in a later major version.

When the change is meant, run the tests once with the environment variable `NUXPDF_UPDATE_API` set to `1`, which writes
the list anew, and commit it with the change. A maintainer signs off new names. The order of the lines does not matter to the
test, and Git keeps the lines of both sides when two branches add some, so a merge seldom needs a hand. When the test fails
after one, update the list again.

## Validators in CI

CI checks NuxPdf's output with six tools that share no code with NuxPdf. The first two run on
every sample the demo produces, the others inside the unit tests:

- **qpdf** (`qpdf --check`): the file structure. Any error or warning fails the build. On Linux it also checks the PDFs the unit tests save (`NUXPDF_TEST_OUTPUT`, see `tests/NuxPdf.Tests/TestOutput.cs`), by the same rule: a test whose file is faulty on purpose does not save it there.
- **veraPDF** (PDF/UA-1 profile): the accessibility rules a machine can check. The samples that are saved with
  `PdfUA` pass all of them. Those saved without it do not, so the failures that exist today are recorded in
  `tests/validation/verapdf-ua1-baseline.json` and the build fails only when a file gets worse: a
  rule that passed now fails, a file that was compliant no longer is, veraPDF can no longer check a
  file, or a sample disappears or is left out of the reports. A report the tool cannot fully trust
  (empty, cut short, or contradicting itself) also fails the build.
  It also holds the samples in `out/pdfa` to the level of PDF/A that each says it has. They pass every
  rule, and `tests/validation/verapdf-pdfa-baseline.json` says so: a file that fails one fails the build, and so does one that
  was checked against another level than the one recorded for it.
- **Apache PDFBox** (text extraction): whether the text NuxPdf wrote can be read back by another
  reader, which is what a search or a signing service looking for its anchor depends on. It says
  nothing about screen readers, which go by the document's structure; that is veraPDF's subject.
  It also checks the signatures that `NuxPdf.Signing` makes, with Bouncy Castle, which is inside its app jar
  (`SignatureReader.Read`, `tests/readers/CheckSignatures.java`).
  CI downloads a pinned version and checks it against the checksum Apache publishes.
- **ZXing, ZBar and dmtxread** (barcodes, QR codes and Data Matrix): whether a scanner reads what a code was made from. "Checking codes with independent readers" below has more.

qpdf and veraPDF run on Linux. PDFBox and ZXing run wherever the tests run, on both systems, and ZBar and dmtxread on Linux.

"Worse" is judged per rule, not per occurrence. A rule that already fails in a file may fail in
more places without failing the build, because that number moves whenever a sample's content
changes; CI prints the change as a note.

When a change fixes a rule, CI says so and uploads a `validation-reports` artifact containing
`verapdf-ua1-proposed.json` and `verapdf-pdfa-proposed.json`. Copy the one that changed over the baseline in the same pull request so the gain is
kept. Do the same, deliberately, when a new sample is added. `tools/ValidatorBaseline` does the
comparison and has its own unit tests.

Passing these tools is necessary, not sufficient: veraPDF cannot judge whether alternative text or
reading order make sense, so no conformance is claimed from it alone.

### Checking text with an independent reader

A test that must prove text is findable calls `IndependentReader.TextOf(pdfBytes)`, which returns
the text with every run of white space made one space, or `RawTextOf` for the reader's exact
output. Pass the password as the second argument for a protected file, and `page:` to read one
page. `IndependentReader.Read` also returns what the reader printed, for a failure message.
`IndependentReaderTests` has examples.

Which reader runs depends on the machine:

- **In CI:** Apache PDFBox. GitHub keeps the jar between the runs, and its checksum is checked each
  time. The workflow sets `NUXPDF_PDFBOX_JAR` to it and
  `NUXPDF_REQUIRE_INDEPENDENT_READER` to 1, which makes a missing reader a failure. On GitHub
  Actions a missing reader is a failure even without that variable.
- **On your machine:** PDFBox if you set `NUXPDF_PDFBOX_JAR` yourself (it needs Java). Otherwise
  `pdftotext`, if it is installed: Git for Windows includes it, and on Linux it is in
  `poppler-utils`.
- **With neither:** these tests are skipped and say why. The rest of the suite is unaffected.

Compare whole strings where you can. The readers agree on words and their order, not on where
lines end, which is why `TextOf` flattens white space. Three more things to know:

- **An empty result means the reader found no text.** A test that checks text is absent should
  also check text that is present, or an empty read would pass it.
- **A reader that cannot read the file throws `IndependentReaderException`**, with what the reader
  printed. PDFBox exits with code 0 even when it fails, so the helper goes by what it printed and
  by whether it wrote its output file.
- **A reader may split slanted text.** PDFBox reads a word drawn at an angle, such as a DRAFT
  stamp, as `DR AFT`. Look for such text with the spaces taken out.
- **The readers differ on permissions.** For a file that forbids copying, opened with the user
  password, PDFBox gives no text; the `pdftotext` in Git for Windows gives it anyway. A test of a
  restriction has to say which reader it holds to it.

This check has earned its place: on its second run in CI, PDFBox refused a password that NuxPdf
accepted, which was a defect in NuxPdf's AES-256 password hash (NUXPDF-55).

To move to a newer PDFBox, change the version and the checksum together in
`.github/workflows/ci.yml`, taking the checksum from the `.sha512` file next to the jar on
Apache's download site (`downloads.apache.org/pdfbox/<version>/` for the current release,
`archive.apache.org/dist/pdfbox/<version>/` for older ones).

### Checking codes with independent readers

`CodeReader.Read(places)` has barcodes and QR codes read by [ZXing](https://github.com/zxing/zxing) (Apache License 2.0), each given with its file, page
and place. PDFBox paints the page first, smoothed as on a screen or, with `Smooth: false`, in dots of black and white as a label printer
does. The work is done by `tests/readers/ReadCodes.java`, which Java runs from its source. Starting Java takes longer than reading a
hundred codes, so give one call many codes. `CodeReader.ReadWithZBar` has the same pictures read by [ZBar](https://github.com/mchehab/zbar)
(LGPL 2.1), a program of another origin. ZBar does not know Data Matrix: `CodeReader.ReadWithDmtx` has those read by `dmtxread` of
[dmtx-utils](https://github.com/dmtx/dmtx-utils) (LGPL 2 or later). So each kind of code has two readers. What to know of dmtxread:

- It does not know the mark for UTF-8 (ECI) in a Data Matrix. It gives the mark as one byte and the text as its bytes, which `CodeReader.FromDmtx` puts together, so a wrong mark is for ZXing to find.
- It misses about one in two hundred small pictures in black and white, and reads them at half the size: `ReadWithDmtx` tries both. Of codes that are damaged up to the limit of their
  correction it misses about one in twelve; ZXing reads them all.

And of ZXing: it looks for a Data Matrix in the middle of a picture, so give the place of the code. It takes the check symbol of a GS1-128 for a separator where it has the same number.

Where they run:

- **In CI:** the workflow downloads ZXing, checks it, and sets `NUXPDF_ZXING_JAR`; on Linux it installs the packages `zbar-tools` and `dmtx-utils`. A missing
  reader is a failure there, and wherever `NUXPDF_REQUIRE_INDEPENDENT_READER` is 1.
- **On your machine:** set `NUXPDF_ZXING_JAR` to ZXing's `core-<version>.jar` from Maven Central and `NUXPDF_PDFBOX_JAR` as above, and on
  Linux install `zbar-tools` and `dmtx-utils`. Without them these tests are skipped and say why.

They are used for the tests alone: none is in a package of NuxPdf, and none of their code is in this repository. To move to a newer
ZXing, change the version and the checksum together in `.github/workflows/ci.yml`.
