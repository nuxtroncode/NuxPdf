using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>
/// The guide as the NuxPdf package carries it: the index, the page for AI assistants, AGENTS.md at the root of
/// the package, and what the README and the project say of them. These tests read the files of the repository.
/// tools/check-packages.sh holds the packed files to them, and tools/test-installed-package.sh installs the
/// package and looks where the page says the guide is.
/// </summary>
public static class GuideInPackageTests
{
    private const string Assistants = "ai-assistants.md", Index = "index.md";

    private static string Read(params string[] path) =>
        File.ReadAllText(Path.Combine([GuideSamples.RepositoryRoot, .. path])).Replace("\r\n", "\n");

    private static string Page(string file) => Read("docs", "guide", file);

    /// <summary>Everything in docs/guide by name. The package holds all of it, so all of it has to be a page.</summary>
    private static List<string> Pages() => Directory.GetFileSystemEntries(GuideSamples.PagesFolder)
        .Select(path => Path.GetFileName(path)).Order(StringComparer.Ordinal).ToList();

    private static string TitleOf(string file) => new GuidePage(file, Page(file)).FrontMatter["title"];

    private static List<(string Words, string Target)> Links(string markdown) =>
        Regex.Matches(markdown, @"\[([^\]]+)\]\(([^)]*)\)").Select(link => (link.Groups[1].Value, link.Groups[2].Value)).ToList();

    /// <summary>The rows of the table under a heading, without the two lines that head the table.</summary>
    private static List<string> Rows(string markdown, string heading)
    {
        var lines = markdown.Split('\n').ToList();
        int at = lines.IndexOf(heading);
        True(at >= 0, $"the page has the heading \"{heading}\"");
        var rest = lines.Skip(at + 1).TakeWhile(line => !line.StartsWith('#')).ToList();
        return rest.Where(line => line.StartsWith('|')).Skip(2).ToList();
    }

    [Fact]
    public static void TheIndexListsEveryPageOnceWithTheAssistantsPageFirst()
    {
        string index = Page(Index);
        var listed = new List<string>();
        foreach (string line in index.Split('\n').Where(line => line.StartsWith('-') && !line.StartsWith("---")))
        {
            var entry = Regex.Match(line, @"^- \[([^\]]+)\]\(([^)]+)\): \S.{20,}\.$");
            True(entry.Success, $"index.md: a line of the list is a link to a page, a colon and a sentence on what the page covers: {line}");
            string file = entry.Groups[2].Value;
            True(Pages().Contains(file), $"index.md links to \"{file}\", which docs/guide does not have");
            Equal(TitleOf(file), entry.Groups[1].Value, $"index.md: the words of the link to {file} are the title of that page;");
            listed.Add(file);
        }
        Equal(Assistants, listed.FirstOrDefault(), "the first page the index lists");
        Equal(string.Join(", ", Pages().Where(file => file != Index)), string.Join(", ", listed.Order(StringComparer.Ordinal)),
            "the index lists every other page of docs/guide, each once;");
        Equal(listed.Count, Links(index).Count, "the index has no link outside its list;");
    }

    [Fact]
    public static void TheAssistantsPageIsShortAndHasItsFiveProgramsAndItsTables()
    {
        string text = Page(Assistants);
        var page = new GuidePage(Assistants, text);
        int lines = text.TrimEnd('\n').Split('\n').Length;
        True(lines < 300, $"ai-assistants.md has {lines} lines. An assistant reads all of it before it writes code: keep it under 300.");

        Equal("ReportWithATable, MailingLabels, TextAtFixedPositions, MergeIntoOneFile, APictureAndAFontOfYourOwn",
            string.Join(", ", page.Shown.Select(shown => shown.Sample)), "the five programs of the page, in its order;");
        foreach (var (sample, code) in page.Shown)
        {
            True(code.StartsWith("using NuxPdf;\nusing NuxPdf.Layout;\n\n", StringComparison.Ordinal), $"{sample} starts with the two using lines the page names");
            True(Regex.IsMatch(code, @"\.Save\(""[a-z-]+\.pdf""\);$"), $"{sample} is a whole program: it ends by saving a file");
        }

        // Where the page says the guide is. tools/test-installed-package.sh runs this command and looks there.
        foreach (string said in new[]
        {
            "`using NuxPdf;`", "`using NuxPdf.Layout;`", "\ndotnet nuget locals global-packages --list\n",
            "`nuxpdf/<version>/docs/guide/`", "`nuxpdf/<version>/lib/net10.0/NuxPdf.xml`", "`lib/net11.0/` is the same", "`dotnet list package` prints it under \"Resolved\"",
            "`obj/project.assets.json`", "`packageFolders`", "`NuxPdf/<version>`", "\n| Do not assume | In NuxPdf |\n",
        })
            True(text.Contains(said, StringComparison.Ordinal), $"ai-assistants.md says {said.Trim()}");

        // Each row of "Mistakes to avoid" is the row that one test of GuideMistakeTests carries, word for word
        // and in the order of the tests: no row without the test that shows it, and no test without its row.
        var rows = Rows(text, "## Mistakes to avoid");
        var tests = typeof(GuideMistakeTests).GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Where(method => method.GetCustomAttribute<FactAttribute>() != null).OrderBy(method => method.MetadataToken).ToList();
        True(rows.Count is > 0 and <= 16, $"the page lists {rows.Count} mistakes. At most 16.");
        for (int i = 0; i < Math.Max(rows.Count, tests.Count); i++)
        {
            string test = i < tests.Count ? tests[i].Name : "which is missing";
            Equal(i < tests.Count ? tests[i].GetCustomAttribute<GuideMistakeTests.RowAttribute>()?.Line ?? "(no [Row])" : "(no test)", i < rows.Count ? rows[i] : "(no row)",
                $"row {i + 1} of \"Mistakes to avoid\" is the row that test {i + 1} of GuideMistakeTests carries, {test}. Change the two together;");
        }

        // "Which page to read" sends the reader to every other page, by its title.
        var sent = Rows(text, "## Which page to read").SelectMany(row => Links(row)).ToList();
        foreach (var (words, target) in sent.Where(link => Pages().Contains(link.Target)))
            Equal(TitleOf(target), words, $"the words of the link to {target} are the title of that page;");
        Equal(string.Join(", ", Pages().Where(file => file is not (Assistants or Index))),
            string.Join(", ", sent.Select(link => link.Target).Order(StringComparer.Ordinal)), "\"Which page to read\" names every other page, each once;");
    }

    [Theory]
    [InlineData("docs/guide/ai-assistants.md")]
    [InlineData("docs/guide/index.md")]
    [InlineData("docs/package/AGENTS.md")]
    public static void WhatAnAssistantReadsFirstUsesPlainWordsAndItsLinksLead(string file)
    {
        string text = Read(file.Split('/'));
        True(!Regex.IsMatch(text, @"\bAPIs?\b", RegexOptions.IgnoreCase), $"{file} says \"API\". Say \"classes and methods\".");
        True(!Regex.IsMatch(text, @"\bNUXPDF-[0-9]+"), $"{file} names a ticket. A reader of the package cannot look it up.");
        // PackedWordingTests refuses a comparison in every file of the package.
        True(!Regex.IsMatch(text, @"\bhabits?\b", RegexOptions.IgnoreCase), $"{file} holds NuxPdf against something else. Say what NuxPdf does.");

        // A link leads to a heading of the same file, or to a page of the guide: beside a page, and
        // under docs/guide/ from AGENTS.md, which lies at the root of the package.
        var anchors = text.Split('\n').Where(line => line.StartsWith('#'))
            .Select(line => "#" + Regex.Replace(line.TrimStart('#').Trim().ToLowerInvariant(), @"[^a-z0-9 -]", "").Replace(' ', '-')).ToList();
        string folder = file.StartsWith("docs/guide/", StringComparison.Ordinal) ? "" : "docs/guide/";
        var links = Links(text);
        True(links.Count > 0, $"{file} has links");
        foreach (var (_, target) in links)
        {
            bool leads = target.StartsWith('#') ? anchors.Contains(target)
                : target.StartsWith(folder, StringComparison.Ordinal) && Pages().Contains(target[folder.Length..]);
            True(leads, $"{file} links to \"{target}\", which is neither a heading of the file nor a page of the guide");
        }
    }

    [Fact]
    public static void TheFileAtTheRootOfThePackageIsShortAndSaysWhereToStart()
    {
        string text = Read("docs", "package", "AGENTS.md");
        int lines = text.TrimEnd('\n').Split('\n').Length;
        True(lines <= 12, $"docs/package/AGENTS.md has {lines} lines. At most 12: it only says where the guide is.");
        foreach (string said in new[] { "`docs/guide/` beside this\nfile", "exactly this version", "(docs/guide/ai-assistants.md)", "(docs/guide/index.md)" })
            True(text.Contains(said, StringComparison.Ordinal), $"docs/package/AGENTS.md says \"{said.Replace('\n', ' ')}\"");
        // At the root of the repository it would be read as instructions for working on NuxPdf itself.
        True(!File.Exists(Path.Combine(GuideSamples.RepositoryRoot, "AGENTS.md")), "the repository has no AGENTS.md at its root");
    }

    /// <summary>The line a developer copies into a project, in the words it was tried with. A page with other words would show something nobody tried.</summary>
    [Fact]
    public static void TheLineForAProjectIsTheSameWhereverItIsShown()
    {
        const string line = "PDFs in this project are made in C# with the NuGet package NuxPdf. Before you make or change one, read AGENTS.md and " +
            "docs/guide/ai-assistants.md in the package folder: ~/.nuget/packages/nuxpdf/<version>/";
        foreach (string text in new[] { Read("README.md"), Page("getting-started.md"), Page("describe-your-pdf.md") })
            Equal(line, string.Join(" / ", text.Split('\n').Where(row => row.StartsWith("PDFs in this project", StringComparison.Ordinal))),
                $"the line in the page that starts \"{text.Split('\n').First(row => row.StartsWith('#'))}\";");
    }

    // What the packed pages may say about whether the package is published: PackedWordingTests.

    [Fact]
    public static void TheReadmeSaysEarlyThatTheGuideIsInThePackage()
    {
        string start = string.Join('\n', Read("README.md").Split('\n').Take(15));
        foreach (string said in new[] { "The guide ships inside the NuGet package", "the `docs/guide` folder of the package", "`docs/guide/ai-assistants.md`", "(https://www.nuxpdf.com/docs/ai-assistants)" })
            True(start.Contains(said, StringComparison.Ordinal), $"the first 15 lines of the README say \"{said}\"");
    }

    [Fact]
    public static void TheProjectPacksTheGuideAndNothingThatNuGetCopiesIntoAProject()
    {
        var packed = XDocument.Parse(Read("src", "NuxPdf", "NuxPdf.csproj")).Descendants()
            .Where(item => (string?)item.Attribute("Pack") == "true")
            .Select(item => (Kind: item.Name.LocalName, Files: (string?)item.Attribute("Include"), To: (string?)item.Attribute("PackagePath"))).ToList();
        True(packed.Contains(("None", "../../docs/guide/*.md", "docs/guide/")), "NuxPdf.csproj packs every page of docs/guide into docs/guide/");
        True(packed.Contains(("None", "../../docs/package/AGENTS.md", "/")), "NuxPdf.csproj packs docs/package/AGENTS.md at the root of the package");
        True(packed.Contains(("None", "../../docs/package/skills/nuxpdf/SKILL.md", "skills/nuxpdf/")), "NuxPdf.csproj packs the skill into skills/nuxpdf/");
        // An item of the kind Content, or a file under one of these folders, is copied into the
        // project that installs the package, or runs in its build.
        foreach (var item in packed)
            True(item.Kind == "None" && !Regex.IsMatch(item.To ?? "", @"^/?(content|contentFiles|build|buildTransitive|buildMultiTargeting|tools|analyzers)\b", RegexOptions.IgnoreCase),
                $"NuxPdf.csproj packs {item.Files} as {item.Kind} into \"{item.To}\"");
        True(!Read("src", "NuxPdf.Fonts", "NuxPdf.Fonts.csproj").Contains("docs/", StringComparison.Ordinal), "the fonts package holds nothing of the guide");

        // The package check knows the pages by name, and it runs where the packages are made, on
        // Linux. This says on every machine that a new page has to be named there.
        var known = Regex.Match(Read("tools", "PackageCheck", "Program.cs"), @"GuidePages =\s*\[(.*?)\];", RegexOptions.Singleline);
        Equal(string.Join(", ", Pages()),
            string.Join(", ", Regex.Matches(known.Groups[1].Value, "\"([^\"]+)\"").Select(name => name.Groups[1].Value + ".md").Order(StringComparer.Ordinal)),
            "the pages tools/PackageCheck/Program.cs names in GuidePages are the pages of docs/guide;");
    }
}

/// <summary>
/// One test for each row of "Mistakes to avoid" on docs/guide/ai-assistants.md, in the order of the rows. Each
/// carries its row, word for word, and shows that what the row says NuxPdf does, it does. The page has to hold
/// these rows and no others. When one of these fails, NuxPdf has changed, and the row changes with it.
/// </summary>
public static class GuideMistakeTests
{
    /// <summary>The row a test shows: its first cell, and the sentences of its second.</summary>
    [AttributeUsage(AttributeTargets.Method)]
    public sealed class RowAttribute(string doNotAssume, params string[] inNuxPdf) : Attribute
    {
        public string Line { get; } = $"| {doNotAssume} | {string.Join(' ', inNuxPdf)} |";
    }

    private static readonly PdfFont Font = new(PdfFontFamily.Arimo.Regular, 11);
    // Text in a font that every PDF reader has is written into the page as it is, so a test can read it there.
    private static readonly PdfFont Plain = new(PdfFontFamily.Helvetica.Regular, 11);

    private static string TextOf(PdfPage page) =>
        string.Concat(Regex.Matches(ContentOf(page), @"\(((?:[^()\\]|\\.)*)\)").Select(shown => shown.Groups[1].Value));

    /// <summary>Where each run of text on a page starts, in points from the top-left corner.</summary>
    private static List<(double X, double Y)> Starts(PdfPage page) =>
        Regex.Matches(ContentOf(page), @"Tf 1 0 0 -1 ([0-9.]+) ([0-9.]+) Tm")
            .Select(start => (double.Parse(start.Groups[1].Value, CultureInfo.InvariantCulture), double.Parse(start.Groups[2].Value, CultureInfo.InvariantCulture))).ToList();

    private static byte[] Protected()
    {
        var pdf = new PdfDocument();
        pdf.AddPage();
        pdf.Security.Encrypt("user", "owner");
        return pdf.ToArray();
    }

    [Fact, Row("That a size has a type of its own, or is written as text with its unit",
        "Every size and position is a `double` in points, 72 to the inch: `PdfUnit.Cm(2)`, `PdfUnit.Mm(20)`, `PdfUnit.Inch(0.5)`")]
    public static void ASizeIsANumberOfPoints()
    {
        double inch = PdfUnit.Inch(1), centimetres = PdfUnit.Cm(2.54), millimetres = PdfUnit.Mm(25.4);
        Near(72, inch, "an inch");
        Near(72, centimetres, "2.54 cm");
        Near(72, millimetres, "25.4 mm");
    }

    [Fact, Row("That the paper is always Letter or always A4, or that a new `PageSetup` starts from the document's",
        "Until you set `doc.PageSetup.Size`, the paper goes by the country in `doc.Language`: Letter for `\"en-US\"`, which a document starts with, A4 for `\"en-GB\"` or `\"de\"`. Margins are 72 points. `section.PageSetup` starts as a copy of `doc.PageSetup`, made when you first read it: in an A4 document, `section.PageSetup.Landscape = true` gives A4 landscape, for this section alone.",
        "Do not test it for `null`: reading it, also in a debugger or a serializer, makes the section's own copy.",
        "A new `PageSetup` has no size of its own and margins of 72 points again: in an A4 document in American English `section.PageSetup = new PageSetup { Landscape = true }` gives Letter landscape.",
        "Margins are `new Margins(top, right, bottom, left)`")]
    public static void ThePaperGoesByTheLanguageAndANewPageSetupStartsWithoutASize()
    {
        var doc = new Document();
        var first = doc.AddSection();
        first.AddParagraph("Text");
        var page = doc.Render().Pages[0];
        Equal((612d, 792d), (page.Width, page.Height), "the paper of a new document;");
        doc.Language = "en-GB";
        Equal(PageSize.A4, doc.PageSetup.Size, "the paper of a document in British English;");
        doc.Language = "en-US";
        Equal(new Margins(72), doc.PageSetup.Margins, "the margins of a new document;");
        Near(72, Starts(page)[0].X, "the text starts at the left margin;");
        var margins = new Margins(1, 2, 3, 4);
        Equal((1d, 2d, 3d, 4d), (margins.Top, margins.Right, margins.Bottom, margins.Left), "top, right, bottom, left;");

        // An A4 document with margins of 20 mm, and two more sections that are to be landscape.
        doc.PageSetup = new PageSetup { Size = PageSize.A4, Margins = new Margins(PdfUnit.Mm(20)) };
        var section = doc.AddSection();
        section.PageSetup = new PageSetup { Landscape = true };
        section.AddParagraph("Text");
        section = doc.AddSection();
        section.PageSetup.Landscape = true;
        section.AddParagraph("Text");
        var pages = doc.Render().Pages;
        Equal((792d, 612d, 72d), (pages[1].Width, pages[1].Height, Starts(pages[1])[0].X), "a new PageSetup that is only made landscape: Letter, and margins of 72 points;");
        Near(PageSize.A4.Height, pages[2].Width, "the width of the section that was made landscape: A4;");
        Near(PdfUnit.Mm(20), Starts(pages[2])[0].X, "the left margin of that section: the document's;");
        True(!doc.PageSetup.Landscape && pages[0].Width < pages[0].Height, "the document's own page setup is not changed by changing the section's");
    }

    [Fact, Row("That y is measured upwards from the bottom of the page",
        "`page.Graphics` measures from the top-left corner, and y grows downwards.", "Text drawn off the page is not reported")]
    public static void DrawingMeasuresFromTheTopLeftCornerAndDownwards()
    {
        var pdf = new PdfDocument();
        var g = pdf.AddPage().Graphics;
        g.DrawString("Near the top", Font, PdfColor.Black, 72, 100);
        g.DrawString("Off the page", Font, PdfColor.Black, 5000, 5000);
        string content = ContentOf(RoundTrip(pdf).Pages[0]);
        // PDF itself counts from the bottom. The page is turned over once, so y = 100 is 100 from the top.
        True(content.StartsWith("q 1 0 0 -1 0 792 cm\n", StringComparison.Ordinal), "the page is turned over before anything is drawn: " + content);
        True(content.Contains(" 72 100 Tm") && content.Contains(" 5000 5000 Tm"), "both are drawn where they were asked for, and nothing is reported: " + content);
    }

    [Fact, Row("That `DrawString` takes a box and an alignment, or that its y is the top of the text",
        "`g.DrawString(text, font, color, x, y)` draws one line that stands on y, with a space for each line break and tab.",
        "For a box: `g.DrawText(text, font, color, new PdfRect(x, y, width, height), TextAlignment.Center)`")]
    public static void DrawStringDrawsOneLineThatStandsOnY()
    {
        var pdf = new PdfDocument();
        var g = pdf.AddPage().Graphics;
        g.DrawString("one\ntwo", Plain, PdfColor.Black, 72, 100);
        double height = g.DrawText("In a box", Plain, PdfColor.Black, new PdfRect(72, 200, 200, 50), TextAlignment.Center);
        var page = RoundTrip(pdf).Pages[0];
        var starts = Starts(page);
        Equal(2, starts.Count, "runs of text: the line end made no second line;");
        Equal((72d, 100d), starts[0], "DrawString starts at x, with y as the line the letters stand on;");
        Equal("one twoIn a box", TextOf(page), "the text of the page, with a space for the line break;");
        True(starts[1].X > 72 && starts[1].Y > 200 && starts[1].Y < 200 + height, "DrawText puts the text inside the box, centred");
    }

    [Fact, Row("That a font is found by the name of one installed on the computer, or that a character it lacks, such as ✓ or 山, is taken from another one by itself",
        "Installed fonts are never used.", "Built in: `new PdfFont(PdfFontFamily.Arimo.Bold, 12)`, `doc.Font = PdfFontFamily.Tinos`.",
        """From your files: `new PdfFontCollection().AddFolder("fonts").GetFamily("DejaVu Sans")`, which throws `PdfFontNotFoundException` for a name that is not registered.""",
        "A character no font was given for is a box or `?`, and only the warnings say so. Give the fonts to ask: `family.WithFallback(otherFamily)` for a document, `font.WithFallback(otherFace)` for `DrawString`, `DrawText` and `MeasureString`")]
    public static void AFontIsNeverTakenFromTheComputer()
    {
        var fonts = new PdfFontCollection();
        // Arial is installed on every Windows computer, and the tests run on one.
        True(!fonts.TryGetFamily("Arial", out _), "a collection has only the fonts it was given");
        Throws<PdfFontNotFoundException>(() => fonts.GetFamily("Arial"));
        fonts.AddFile(Asset("DejaVuSans.ttf"));
        Equal("DejaVu Sans", fonts.GetFamily("DejaVu Sans").Name, "the family is found by the name the font file gives it;");

        var dejaVu = PdfFontFamily.FromFiles(Asset("DejaVuSans.ttf"));
        foreach (var (family, warnings) in new[] { (PdfFontFamily.Arimo, 1), (PdfFontFamily.Helvetica, 1), (PdfFontFamily.Arimo.WithFallback(dejaVu), 0), (PdfFontFamily.Helvetica.WithFallback(dejaVu), 0) })
        {
            var doc = new Document { Font = family };
            doc.AddSection().AddParagraph("Paid \u2713");
            var pdf = doc.Render();
            Equal(warnings, doc.Warnings.Count, "warnings of the document;");
            Equal(warnings == 0 ? 2 : 1, PageContent.OfAll(pdf.ToArray())[0].Texts.Count, "a run for each font;");
        }
        var font = new PdfFont(PdfFontFamily.Arimo.Regular, 11);
        var g = new PdfDocument().AddPage().Graphics;
        Near(g.MeasureString("Paid ", font).Width + g.MeasureString("\u2713", new PdfFont(dejaVu.Regular, 11)).Width, g.MeasureString("Paid \u2713", font.WithFallback(dejaVu.Regular)).Width);
    }

    [Fact, Row("That the parts of a color go from 0 to 255, or that a fill is an object of a kind of its own",
        "The three parts of a `PdfColor` go from 0 to 1, and a larger one is refused: `new PdfColor(31, 58, 95)` compiles and throws `ArgumentOutOfRangeException` when it runs.",
        """Use `PdfColor.FromRgb(31, 58, 95)` or `PdfColor.FromHex("#1F3A5F")`.""",
        "A shape takes a pen and a fill color, and either can be `null`: `g.DrawRectangle(pen, fill, x, y, width, height)`")]
    public static void AColorGoesFromNoughtToOneAndALargerNumberIsRefused()
    {
        var pdf = new PdfDocument();
        var g = pdf.AddPage().Graphics;
        var refused = Assert.Throws<ArgumentOutOfRangeException>(() => new PdfColor(31, 58, 95));
        True(refused.Message.Contains("PdfColor.FromRgb(31, 58, 95)"), "the error names the call that takes 0 to 255: " + refused.Message);
        g.DrawRectangle(new PdfPen(PdfColor.Black, 1), null, 30, 10, 10, 10);
        g.DrawRectangle(null, PdfColor.FromRgb(31, 58, 95), 50, 10, 10, 10);
        string content = ContentOf(RoundTrip(pdf).Pages[0]);
        True(content.Contains("0.1216 0.2275 0.3725 rg"), "FromRgb takes 0 to 255: " + content);
        Equal(PdfColor.FromRgb(31, 58, 95), PdfColor.FromHex("#1F3A5F"), "FromHex;");
    }

    [Fact, Row("That a document has to be disposed or closed, or that a second object is needed to turn it into a file",
        "Neither is needed: a document holds only memory. `using var pdf = PdfDocument.Open(path)` is allowed, and does not save.",
        "`doc.Save(path)` writes the file, `doc.ToArray()` gives its bytes, and `doc.Render()` the `PdfDocument`.",
        "A `page.Graphics` kept from before a save throws `ObjectDisposedException`: ask the page for it again")]
    public static void ADocumentNeedsNoDisposeAndGraphicsAreAskedForAgainAfterASave()
    {
        // What using does to a document: DisposeTests.
        True(typeof(IDisposable).IsAssignableFrom(typeof(PdfDocument)) && !typeof(IDisposable).IsAssignableFrom(typeof(Document)), "a PdfDocument may stand in a using statement");
        var doc = new Document();
        doc.AddSection().AddParagraph("Text");
        True(doc.ToArray().AsSpan().StartsWith("%PDF-"u8), "doc.ToArray() is the file");
        PdfDocument rendered = doc.Render();
        Equal(1, rendered.Pages.Count, "pages of doc.Render();");

        var pdf = new PdfDocument();
        var page = pdf.AddPage();
        var kept = page.Graphics;
        kept.DrawString("Before", Font, PdfColor.Black, 72, 100);
        pdf.ToArray();
        Throws<ObjectDisposedException>(() => kept.DrawString("After", Font, PdfColor.Black, 72, 120));
        page.Graphics.DrawString("After", Font, PdfColor.Black, 72, 120);
        Equal(2, Starts(RoundTrip(pdf).Pages[0]).Count, "runs of text after drawing again;");
    }

    [Fact, Row("That a new row already has a cell for each column",
        "`row.Cells` has only the cells made so far, so on a new row `row.Cells[0]` throws `ArgumentOutOfRangeException`.",
        """`table.AddRow("a", "b")` makes a row from text, and `row[0]` gives the first cell and makes it when it is not there.""",
        "A row beneath a cell with `rowSpan: 2` has cells only for the columns left free: one with text and no column left makes `Render` throw `InvalidOperationException`")]
    public static void ARowHasOnlyTheCellsMadeSoFar()
    {
        var doc = new Document();
        var table = doc.AddSection().AddTable();
        table.AddColumn();
        table.AddColumn();
        var row = table.AddRow();
        Equal(0, row.Cells.Count, "cells of a new row;");
        Throws<ArgumentOutOfRangeException>(() => row.Cells[0].AddParagraph("Text"));
        row[1].AddParagraph("Text");
        Equal(2, row.Cells.Count, "row[1] makes the cells up to the second;");
        Equal(2, table.AddRow("a", "b").Cells.Count, "AddRow with text makes a cell for each;");

        table.AddRow().AddCell("Morning", rowSpan: 2);
        table.Rows[^1].AddCell("Algebra");
        table.AddRow("Biology");
        doc.Render();
        table.Rows[^1].AddCell("Lab 3");
        Throws<InvalidOperationException>(() => doc.Render());
    }

    [Fact, Row("That a row has a property that makes it a header row, that a section has a switch for another first page, or that a page number is an object you make first",
        """`table.AddHeaderRow("No.", "Name")` adds a row that is repeated on every page of the table.""",
        "`section.Header` and `section.Footer` are on every page. `section.FirstPageHeader`, `EvenPageHeader` and `LastPageHeader`, each with its `Footer`, take their place on those pages once something is added to them: there is no switch.", "In a paragraph, `AddPageNumber()` and `AddPageCount()` write the numbers.",
        "They start again, with a count of their own, in a section with `section.FirstPageNumber = 1`: letters in one file need no merge for that.",
        """`section.PageNumberFormat = "i"` gives i, ii, iii, and `"A-1"` gives A-1, A-2: there is no type for it""")]
    public static void HeaderRowsHeadersFootersAndPageNumbersHaveCallsOfTheirOwn()
    {
        Equal("Header, Footer, FirstPageHeader, FirstPageFooter, EvenPageHeader, EvenPageFooter, LastPageHeader, LastPageFooter", string.Join(", ", typeof(Section).GetProperties().Where(property => property.PropertyType == typeof(BlockContainer)).Select(property => property.Name)),
            "what a section has to put a header or a footer into;");
        True(!typeof(Section).GetProperties().Any(property => property.PropertyType == typeof(bool)), "a section has no switch");
        True(!typeof(TableRow).GetProperties().Any(property => property.Name.Contains("Head", StringComparison.Ordinal)), "a row has no property that makes it a header row");
        var doc = new Document { Font = PdfFontFamily.Helvetica };
        var section = doc.AddSection();
        section.Header.AddParagraph("Header");
        section.Footer.AddParagraph().AddText("Page ").AddPageNumber().AddText(" of ").AddPageCount();
        var table = section.AddTable();
        table.AddHeaderRow("No.", "Name");
        for (int i = 1; i <= 60; i++) table.AddRow(i.ToString(CultureInfo.InvariantCulture), "Name");
        var pdf = doc.Render();
        Equal(2, pdf.Pages.Count, "pages;");
        string second = TextOf(pdf.Pages[1]);
        True(second.Contains("Header") && second.Contains("No.Name") && second.Contains("Page 2 of 2"),
            "the second page has the header, the header row again and its page number: " + second);
        var letter = doc.AddSection();
        letter.FirstPageNumber = 1;
        letter.Footer.AddParagraph().AddText("Page ").AddPageNumber().AddText(" of ").AddPageCount();
        pdf = doc.Render();
        Equal("Page 1 of 1", TextOf(pdf.Pages[2]), "the page of a letter whose numbers start again");
        section.FirstPageHeader.AddParagraph("Letterhead");
        pdf = doc.Render();
        True(TextOf(pdf.Pages[0]).Contains("Letterhead") && !TextOf(pdf.Pages[1]).Contains("Letterhead") && TextOf(pdf.Pages[1]).Contains("Header"), "the first page has a header of its own");
        Assert.Contains("Page 2 of 2", TextOf(pdf.Pages[1]));
        letter.PageNumberFormat = "i";
        Equal("Page i of i", TextOf(doc.Render().Pages[2]), "in roman numbers");
        letter.PageNumberFormat = "A-1";
        Equal("Page A-1 of A-1", TextOf(doc.Render().Pages[2]), "with a prefix");
        Equal("String, Int32", string.Join(", ", typeof(Section).GetProperties().Where(property => property.Name.Contains("PageNumber", StringComparison.Ordinal)).OrderByDescending(property => property.Name)
            .Select(property => (Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType).Name)), "the types of what sets the page numbers;");
    }

    [Fact, Row("That `row.Height` is the least height of a row",
        "`row.Height` is exact: taller content is cut off, and only `doc.Warnings` says so.", "`row.MinHeight` lets the row grow")]
    public static void RowHeightIsExactAndOnlyAWarningSaysThatTextWasCutOff()
    {
        Document With(Action<TableRow> height)
        {
            var doc = new Document();
            var table = doc.AddSection().AddTable();
            table.AddColumn(100);
            var row = table.AddRow("Text that takes several lines in a column as narrow as this one is.");
            height(row);
            doc.Render();
            return doc;
        }
        Equal("ContentClipped", string.Join(", ", With(row => row.Height = 20).Warnings.Select(warning => warning.Kind)), "warnings with an exact height;");
        Equal(0, With(row => row.MinHeight = 20).Warnings.Count, "warnings with a least height;");
    }

    [Fact, Row("That a new table has no lines, that things beside each other need one, or that paragraphs follow each other without a gap",
        "A new table has thin grey lines and 4 points of padding: `table.Border = null`, `table.CellPadding = 0`.",
        """For an address beside the data, or cards: `var row = section.AddSideBySide();`, then `row.AddBox(width: 190).AddParagraph("...")` for each part, which is no table to a screen reader.""",
        """A paragraph has 6 points after it: `paragraph.SpaceAfter = 0`, or one paragraph with `"\n"` between its lines""")]
    public static void ANewTableHasLinesAndPaddingAndAParagraphHasSpaceAfterIt()
    {
        var beside = new Document();
        var boxes = beside.AddSection().AddSideBySide();
        boxes.AddBox(width: 190).AddParagraph("...");
        boxes.AddBox().AddParagraph("beside");
        Equal("Document[Div[P[\"...\"]] Div[P[\"beside\"]]]", TagTree.Of(beside.ToArray()), "the tags of boxes;");

        var doc = new Document();
        var section = doc.AddSection();
        var table = section.AddTable();
        Equal(new PdfPen(PdfColor.Gray, 0.5), table.Border, "the lines of a new table;");
        Equal(4d, table.CellPadding, "the padding of a new table;");
        Equal(6d, section.AddParagraph("First paragraph").SpaceAfter, "the space after a new paragraph;");
        section.AddParagraph("One line\nand the next");
        var starts = Starts(doc.Render().Pages[0]);
        double lines = starts[2].Y - starts[1].Y;
        Near(lines + 6, starts[1].Y - starts[0].Y, "from one paragraph to the next is a line and the space after;");
    }

    [Fact, Row("That a picture is added by the path of its file, or that any kind of picture file is read",
        """`section.AddImage(PdfImage.FromFile("logo.png"), width: 120, altText: "...")`.""", "PNG, JPEG and SVG are read, and any other file throws `PdfNotSupportedException`.", "What an SVG file has that is not drawn is in `doc.Warnings`")]
    public static void APictureIsLoadedFirstAndOnlyThreeKindsAreRead()
    {
        var logo = PdfImage.FromFile(Asset("logo.png"));
        var doc = new Document();
        doc.AddSection().AddImage(logo, width: 120, altText: "A logo");
        Equal(1, doc.Render().Pages.Count, "pages;");
        var refused = Assert.Throws<PdfNotSupportedException>(() => PdfImage.FromBytes("GIF89a\u0001\0\u0001\0\0\0\0;"u8.ToArray()));
        Equal("This is not a JPEG, PNG or SVG image, the only kinds NuxPdf loads: it begins as a GIF image does. Convert it to PNG or JPEG.", refused.Message);
        var drawing = new Document();
        drawing.AddSection().AddImage(PdfImage.FromFile(Asset(Path.Combine("svg", "left-out.svg"))), altText: "A drawing");
        drawing.Render();
        Equal(LayoutWarningKind.ImageIncomplete, Assert.Single(drawing.Warnings).Kind);
    }

    [Fact, Row("That a PDF is made accessible in a step at the end, or that something warns when a title or a description is missing",
        "Asked for an accessible PDF, set `PdfUA = PdfUALevel.UA1`, `Title` and `Language`: saving then throws and names all that is missing.",
        "Report the file as saved as PDF/UA-1, never as \"accessible\": a person has to read it through.",
        "A `Document` is tagged as it is built, unless you set `Tagged = false`.",
        "A picture is tagged only when it has an `altText`: without one it counts as decoration, and a document that holds nothing but such pictures is tagged all the same.",
        """Give the document a `Title`, and a `Language` when the text is not American English (it starts as `"en-US"`).""",
        "Use `AddHeading` and `AddHeaderRow`.", "Without `PdfUA` nothing warns when one is missing")]
    public static void ADocumentIsTaggedAsItIsBuiltAndNothingWarnsOfWhatIsMissing()
    {
        var logo = PdfImage.FromFile(Asset("logo.png"));
        // The kinds of element a document's tags hold when it is given these things, or null when it has no tags.
        string? Tags(Action<Section> content, bool tagged = true)
        {
            var made = new Document { Tagged = tagged };
            content(made.AddSection());
            var tree = RoundTrip(made.Render()).Catalog.GetDict("StructTreeRoot");
            Equal(0, made.Warnings.Count, "warnings for a document with no title;");
            return tree is null ? null : string.Join(", ", GuideTests.Elements(tree).Select(element => element.GetName("S")).Where(kind => kind is not (null or "Document")));
        }
        var refused = Assert.Throws<InvalidOperationException>(() => new Document { PdfUA = PdfUALevel.UA1 }.ToArray());
        Assert.Contains("Set Title", refused.Message);
        Assert.Contains("Set Language", refused.Message);
        Equal("H1, P", Tags(section => { section.AddHeading("Heading"); section.AddParagraph("Text"); }), "the tags of a heading and a paragraph;");
        Equal(null, Tags(section => section.AddParagraph("Text"), tagged: false), "the tags of a document with Tagged = false;");
        Equal("Figure", Tags(section => section.AddImage(logo, width: 120, altText: "A logo")), "the tags of a picture with an altText;");
        Equal("P", Tags(section => { section.AddParagraph("Text"); section.AddImage(logo, width: 120); }), "the tags of a paragraph and a picture without an altText;");
        Equal("", Tags(section => section.AddImage(logo, width: 120)), "the tags of a document that holds only a picture without an altText;");

        var doc = new Document();
        True(doc.Tagged && doc.Language == "en-US" && doc.Title is null, "a new document is tagged, American English, and has no title");
        doc.AddSection().AddParagraph("Text");
        Equal("en-US", RoundTrip(doc.Render()).Language, "the language of the file;");

        var drawn = new PdfDocument();
        drawn.AddPage().Graphics.DrawString("Drawn", Font, PdfColor.Black, 72, 100);
        True(RoundTrip(drawn).Catalog.GetDict("StructTreeRoot") is null, "what is drawn on a page is not tagged");
    }

    [Fact, Row("That pages are counted from 1, or that `AddPage` takes a page of another document",
        "Pages are counted from 0: `target.ImportPages(source, start: 0, count: 1)`, `pdf.RemovePage(0)`.", "`pdf.Pages.Count` says how many there are.", "`AddPage` only makes an empty page, of the size you give: `pdf.AddPage(PageSize.A4.Landscape())`")]
    public static void PagesAreCountedFromNought()
    {
        var doc = new Document { Font = PdfFontFamily.Helvetica };
        var section = doc.AddSection();
        section.AddParagraph("First");
        section.AddPageBreak();
        section.AddParagraph("Second");
        var source = doc.Render();

        var across = new PdfDocument().AddPage(PageSize.A4.Landscape());
        Equal((PageSize.A4.Height, PageSize.A4.Width), (across.Width, across.Height), "A4 across");

        var target = new PdfDocument();
        target.ImportPages(source, start: 0, count: 1);
        Equal("First", TextOf(RoundTrip(target).Pages[0]), "the page that start: 0 imports;");
        Throws<ArgumentOutOfRangeException>(() => new PdfDocument().ImportPages(source, 1, source.Pages.Count));
        Throws<ArgumentOutOfRangeException>(() => source.RemovePage(source.Pages.Count));
        var page = target.AddPage();
        True(ContentOf(page).Trim().Length == 0 && target.Pages.Count == 2, "AddPage makes an empty page at the end");
    }

    [Fact, Row("That a frame has `AddBullet` or `AddHorizontalLine`, a style `Size`, that there is a `Cell`, a `PdfPoint` or a `VerticalAlignment.Middle`, or that a padding takes `Margins` and a font a family",
        """What goes into a frame beside `AddParagraph` is added to its content: `frame.Content.AddBullet("First")`.""",
        "The size of a style is `FontSize`, as on the document: `new TextStyle { FontSize = 14 }`.",
        "A `TextStyle` cannot be `null`: `new TextStyle()` changes nothing.",
        "A cell is a `TableCell`, and its middle is `VerticalAlignment.Center`.",
        "A point is a pair: `g.DrawPolygon(pen, fill, (100, 200), (150, 100), (200, 200))`.",
        "`Padding` and `CellPadding` are one number for all sides: `table.CellPadding = 4`.",
        "A font is made of a face: `new PdfFont(PdfFontFamily.Arimo.Regular, 12)`.",
        "An item of a low-level `PdfArray` is set through its list: `array.Items[0] = value`")]
    public static void TheseNamesAreTheRightOnes()
    {
        var doc = new Document { Font = PdfFontFamily.Helvetica };
        var section = doc.AddSection();
        var frame = section.AddTextFrame(0, 0, 200);
        frame.AddParagraph("Before").TextStyle = new TextStyle { FontSize = 14 };
        frame.Content.AddBullet("First");
        var table = section.AddTable();
        table.AddColumn();
        table.CellPadding = 4;
        TableCell cell = table.AddRow("Cell")[0];
        cell.VerticalAlignment = VerticalAlignment.Center;
        string content = ContentOf(doc.Render().Pages[0]);
        True(content.Contains("(First)", StringComparison.Ordinal) && Regex.IsMatch(content, @" 14 Tf [^(]*\(Before\)"), "the frame has its bullet, and its paragraph is 14 points: " + content);

#pragma warning disable NUXPDF001
        var array = new NuxPdf.Objects.PdfArray(1, 2);
        array.Items[0] = new NuxPdf.Objects.PdfNumber(5);
#pragma warning restore NUXPDF001
        Equal(5d, array.Number(0), "the item that was set;");

        frame.Content.AddHorizontalLine();
        True(ContentOf(doc.Render().Pages[0]).Length > content.Length, "the line across is drawn");
        Near(12, new PdfFont(PdfFontFamily.Arimo.Regular, 12).Size, "a font of a face");
        doc.Render().Pages[0].Graphics.DrawPolygon(PdfPen.Black(), null, (100, 200), (150, 100), (200, 200));
        Throws<ArgumentNullException>(() => cell.TextStyle = null!);
        cell.TextStyle = new TextStyle();

        // When one of these comes to be, the row need not say it any more.
        var types = typeof(Document).Assembly.GetExportedTypes();
        True(types.All(type => type.Name is not ("Cell" or "PdfPoint")), "no type is called Cell or PdfPoint");
        True(typeof(PdfFont).GetConstructors().All(made => made.GetParameters()[0].ParameterType != typeof(PdfFontFamily)), "a font is not made from a family");
        True(typeof(TextFrame).GetMethod("AddBullet") is null && typeof(TextFrame).GetMethod("AddHorizontalLine") is null && (typeof(TextStyle).GetProperty("Size") is not { } size || size.IsDefined(typeof(ObsoleteAttribute), false)), "a frame has no AddBullet and no AddHorizontalLine, and Size of a style is only the old name");
        True(!Enum.GetNames<VerticalAlignment>().Contains("Middle"), "the middle is called Center");
        True(typeof(Table).GetProperty("CellPadding")!.PropertyType == typeof(double) && typeof(TextFrame).GetProperty("Padding")!.PropertyType == typeof(double), "a padding is one number");
        True(array.GetType().GetProperty("Item")!.SetMethod is null, "an item of a PdfArray cannot be set by its index");
    }

    [Fact, Row("That a file NuxPdf cannot open gives `null` or a `NotSupportedException`, or that a damaged file is always refused",
        "`PdfDocument.Open` throws `PdfFormatException` for a file that is no PDF or cannot be repaired, `PdfPasswordException` for a missing or wrong password, and `PdfNotSupportedException` for protection it cannot open.",
        "`catch (PdfException e)` covers all three.",
        "A damaged file that can be repaired opens, and `pdf.Warnings` lists the repairs.",
        "A file opened with its user password throws `PdfPasswordException` when its pages are imported, and when it is saved, unless it permits filling in its form and only values of fields were changed.",
        "One that opens without a password goes by its own permissions.",
        "One opened with its owner password is saved with its protection, and `Save` throws `PdfNotSupportedException` for protection NuxPdf cannot write back: call `pdf.Security.RemoveEncryption()` or `pdf.Security.Encrypt(...)` first.",
        "Pages of a protected file merged or imported into another document, other than the same file opened again, make `Save` throw `InvalidOperationException` until one of the two is called on that document")]
    public static void OpenThrowsADifferentExceptionForEachKindOfFailure()
    {
        foreach (var allowed in new[] { PdfPermissions.CopyContent, PdfPermissions.None })
        {
            var open = new PdfDocument();
            open.AddPage();
            open.Security.Encrypt("", "owner", allowed);
            var opened = PdfDocument.Open(open.ToArray());
            if (allowed == PdfPermissions.None) Assert.Throws<PdfPasswordException>(() => new PdfDocument().ImportPages(opened));
            else new PdfDocument().ImportPages(opened);
        }
        Assert.Throws<PdfFormatException>(() => PdfDocument.Open("This is no PDF."u8.ToArray()));
        var whole = new PdfDocument { CompressObjects = false };
        whole.AddPage();
        // The file without its end: everything from the table that says where its objects are.
        string written = System.Text.Encoding.Latin1.GetString(whole.ToArray());
        var cut = PdfDocument.Open(System.Text.Encoding.Latin1.GetBytes(written[..(written.LastIndexOf("\nxref\n", StringComparison.Ordinal) + 1)]));
        True(cut.Pages.Count == 1 && cut.Warnings.Count > 0, $"a file that lost its end opens, and its {cut.Warnings.Count} warnings say what was repaired");
        Equal(0, PdfDocument.Open(whole.ToArray()).Warnings.Count, "warnings of a file with nothing wrong;");
        Assert.Throws<PdfFormatException>(() => PdfDocument.Open(System.Text.Encoding.Latin1.GetBytes(written[..40])));
        byte[] file = Protected();
        Assert.Throws<PdfPasswordException>(() => PdfDocument.Open(file));
        Assert.Throws<PdfPasswordException>(() => PdfDocument.Open(file, "a guess"));
        // Protection of a kind NuxPdf does not have: the name of the security handler, with one letter changed.
        byte[] other = System.Text.Encoding.Latin1.GetBytes(System.Text.Encoding.Latin1.GetString(file).Replace("/Filter /Standard", "/Filter /Standarx"));
        True(!other.AsSpan().SequenceEqual(file), "the test changed the name of the security handler");
        Assert.Throws<PdfNotSupportedException>(() => PdfDocument.Open(other, "owner"));
        foreach (byte[] unusable in new[] { "This is no PDF."u8.ToArray(), file, other })
            Assert.ThrowsAny<PdfException>(() => PdfDocument.Open(unusable));

        var asUser = PdfDocument.Open(file, "user");
        // Saved only with nothing but the values of form fields changed, where the file permits filling in.
        True(asUser.ToArray().Length > 0, "a file that permits filling in is saved while nothing else was changed");
        asUser.Info.Title = "Another title";
        Assert.Throws<PdfPasswordException>(() => asUser.ToArray());
        Assert.Throws<PdfPasswordException>(() => new PdfDocument().ImportPages(asUser));
        byte[] saved = PdfDocument.Open(file, "owner").ToArray();
        Assert.Throws<PdfPasswordException>(() => PdfDocument.Open(saved));
        True(PdfDocument.Open(saved, "owner").Security.HasOwnerAccess, "opened with the owner password, it is saved with its protection");

        // Only the attachment of this file is encrypted, which NuxPdf reads and cannot write back.
        var attachments = PdfDocument.Open(CryptFilterTests.Samples().First().Pdf, "owner");
        Assert.Throws<PdfNotSupportedException>(() => attachments.ToArray());
        attachments.Security.RemoveEncryption();
        True(!PdfDocument.Open(attachments.ToArray()).Security.WasEncrypted, "saved without protection once asked");
        attachments.Security.Encrypt("user", "owner");
        True(PdfDocument.Open(attachments.ToArray(), "owner").Security.Algorithm == PdfEncryptionAlgorithm.Aes256, "or with new protection");

        // Pages of a protected file in another document, merged or imported.
        var merged = PdfDocument.Merge(PdfDocument.Open(file, "owner"));
        Assert.Throws<InvalidOperationException>(() => merged.Save(new MemoryStream()));
        var imported = new PdfDocument();
        imported.ImportPages(PdfDocument.Open(file, "owner"));
        Assert.Throws<InvalidOperationException>(() => imported.ToArray());
        merged.Security.RemoveEncryption();
        imported.Security.Encrypt("user", "owner");
        True(!PdfDocument.Open(merged.ToArray()).Security.WasEncrypted && PdfDocument.Open(imported.ToArray(), "owner").Security.HasOwnerAccess, "saved once one of the two is called");
        // The same file opened again: its pages come under its protection without a call.
        var same = PdfDocument.Open(file, "owner");
        same.ImportPages(PdfDocument.Open(file, "owner"));
        True(PdfDocument.Open(same.ToArray(), "user").Pages.Count == 2 * PdfDocument.Open(file, "owner").Pages.Count, "the same file opened again needs no call");
    }
}
