// Rough performance baseline. Run in Release:
//   dotnet run --project tools/Benchmark -c Release -- tests/assets
// What it costs to register a folder of font files in a PdfFontCollection, and to use a family of it:
//   dotnet run --project tools/Benchmark -c Release -- fonts src/NuxPdf.Fonts/fonts 100
using System.Diagnostics;
using NuxPdf;
using NuxPdf.Layout;

if (args.Length > 0 && args[0] == "fonts")
{
    FontRegistration.Run(args.Length > 1 ? args[1] : "src/NuxPdf.Fonts/fonts", args.Length > 2 ? int.Parse(args[2]) : 100);
    return;
}

string assets = args.Length > 0 ? args[0] : "tests/assets";
var dejavu = PdfFontFamily.FromFiles(Path.Combine(assets, "DejaVuSans.ttf"), bold: Path.Combine(assets, "DejaVuSans-Bold.ttf"));
const string Lorem = "Lorem ipsum dolor sit amet, consectetur adipiscing elit, sed do eiusmod tempor incididunt ut labore et dolore magna aliqua. " +
                     "Ut enim ad minim veniam, quis nostrud exercitation ullamco laboris nisi ut aliquip ex ea commodo consequat. ";

Console.WriteLine($"{"scenario",-46}{"pages",7}{"ms",9}{"alloc MB",10}{"file KB",10}");
void Measure(string name, Func<(int Pages, long Bytes)> run)
{
    run(); // warm up the JIT so the numbers describe steady state
    GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
    long before = GC.GetTotalAllocatedBytes(true);
    var sw = Stopwatch.StartNew();
    var (pages, bytes) = run();
    sw.Stop();
    long allocated = GC.GetTotalAllocatedBytes(true) - before;
    Console.WriteLine($"{name,-46}{pages,7}{sw.ElapsedMilliseconds,9}{allocated / 1048576.0,10:F0}{bytes / 1024.0,10:F0}");
}

Document TableDoc(int rows, PdfFontFamily font, bool tagged)
{
    var doc = new Document { Font = font, FontSize = 9, Tagged = tagged, Title = "Table" };
    var s = doc.AddSection();
    s.Footer.AddParagraph().AddText("Page ").AddPageNumber().AddText(" of ").AddPageCount();
    var t = s.AddTable();
    t.AddColumn(50, TextAlignment.Right); t.AddColumn(); t.AddColumn(90); t.AddColumn(80); t.AddColumn(70, TextAlignment.Right);
    t.AddHeaderRow("#", "Name", "Department", "Status", "Amount");
    for (int i = 0; i < rows; i++)
        t.AddRow(i.ToString(), "Student Name Number " + i, i % 3 == 0 ? "Science" : "Education", i % 2 == 0 ? "Active" : "Waiting", (i * 37.5).ToString("N2"));
    return doc;
}

Document TextDoc(int paragraphs, PdfFontFamily font)
{
    var doc = new Document { Font = font, Title = "Text" };
    var s = doc.AddSection();
    s.Footer.AddParagraph().AddText("Page ").AddPageNumber().AddText(" of ").AddPageCount();
    for (int i = 0; i < paragraphs; i++)
    {
        if (i % 12 == 0) s.AddHeading("Chapter " + (i / 12 + 1), 2);
        s.AddParagraph(Lorem + Lorem).Alignment = TextAlignment.Justify;
    }
    return doc;
}

(int, long) Render(Document d) { var pdf = d.Render(); var bytes = pdf.ToArray(); return (pdf.Pages.Count, bytes.Length); }

Measure("table 10,000 rows, standard font, tagged", () => Render(TableDoc(10_000, PdfFontFamily.Helvetica, true)));
Measure("table 10,000 rows, standard font, untagged", () => Render(TableDoc(10_000, PdfFontFamily.Helvetica, false)));
Measure("table 10,000 rows, embedded font + kerning", () => Render(TableDoc(10_000, dejavu, true)));
Measure("text report, 3,000 justified paragraphs", () => Render(TextDoc(3_000, PdfFontFamily.Helvetica)));
Measure("text report, embedded font + kerning", () => Render(TextDoc(3_000, dejavu)));

var fivePages = TextDoc(22, PdfFontFamily.Helvetica).Render().ToArray();
Measure("merge 200 three-page files", () =>
{
    var merged = new PdfDocument();
    for (int i = 0; i < 200; i++) merged.ImportPages(PdfDocument.Open(fivePages));
    return (merged.Pages.Count, merged.ToArray().Length);
});

var big = TextDoc(3_000, PdfFontFamily.Helvetica).Render().ToArray();
Measure("open 500+ page file, stamp every page, save", () =>
{
    var doc = PdfDocument.Open(big);
    var font = new PdfFont(PdfFontFace.HelveticaBold, 40);
    foreach (var p in doc.Pages)
    {
        using var g = p.CreateGraphics();
        g.SetOpacity(0.2);
        g.DrawString("DRAFT", font, PdfColor.Red, 200, 400);
    }
    return (doc.Pages.Count, doc.ToArray().Length);
});
Measure("open 500+ page file, save with AES-256", () =>
{
    var doc = PdfDocument.Open(big);
    doc.Security.Encrypt("", "owner");
    return (doc.Pages.Count, doc.ToArray().Length);
});
Console.WriteLine($"peak working set: {Process.GetCurrentProcess().PeakWorkingSet64 / 1048576} MB");

/// <summary>
/// Registering a folder of font files in a <see cref="PdfFontCollection"/>: the time it takes and what it
/// allocates, against loading every file, which is what registering saves.
/// </summary>
static class FontRegistration
{
    /// <param name="source">A folder of .ttf files, such as the built-in ones in src/NuxPdf.Fonts/fonts.</param>
    /// <param name="files">How many files to register: the files of the folder, copied in turn until there are that many.</param>
    public static void Run(string source, int files)
    {
        string[] originals = Directory.GetFiles(source, "*.ttf").Order(StringComparer.Ordinal).ToArray();
        if (originals.Length == 0) throw new ArgumentException($"There are no .ttf files in '{Path.GetFullPath(source)}'.");
        string folder = Directory.CreateTempSubdirectory("nuxpdf-benchmark-fonts-").FullName;
        try
        {
            long onDisk = 0;
            for (int i = 0; i < files; i++)
            {
                string original = originals[i % originals.Length];
                File.Copy(original, Path.Combine(folder, $"{i:000}-{Path.GetFileName(original)}"));
                onDisk += new FileInfo(original).Length;
            }
            // The copies are the same fonts under other file names, so every file is read for its names and one
            // of each font is registered.
            Console.WriteLine($"{files} font files, {onDisk / 1048576.0:F1} MB on disk, {Math.Min(files, originals.Length)} different fonts");
            Console.WriteLine($"{"step",-58}{"ms",9}{"alloc KB",12}");

            new PdfFontCollection().AddFolder(folder).GetFamily("Arimo").Get(true, true).GetAdvance('A');   // warm up the JIT and the file cache
            var fonts = new PdfFontCollection();
            Measure("register the folder", () => fonts.AddFolder(folder));
            Measure("register the folder again", () => fonts.AddFolder(folder));
            PdfFontFamily? family = null;
            Measure("ask for a family (nothing is loaded)", () => family = fonts.GetFamily("Tinos"));
            Measure("use its regular face for the first time (one file)", () => family!.Regular.GetAdvance('A'));
            Measure("use its other three faces for the first time", () => { family!.Bold.GetAdvance('A'); family.Italic.GetAdvance('A'); family.BoldItalic.GetAdvance('A'); });
            var faces = new[] { family!.Regular, family.Bold, family.Italic, family.BoldItalic };
            bool same = true;
            Measure("ask for the family and its four faces 1,000 times", () =>
            {
                for (int i = 0; i < 1000; i++)
                {
                    var again = fonts.GetFamily("Tinos");
                    same &= ReferenceEquals(again, family) && ReferenceEquals(again.Regular, faces[0]) && ReferenceEquals(again.Bold, faces[1])
                        && ReferenceEquals(again.Italic, faces[2]) && ReferenceEquals(again.BoldItalic, faces[3]);
                }
            });
            Console.WriteLine(same ? "every request gave the same family and the same four face objects" : "FAULT: a later request gave another family or face object");
            Measure("for comparison: load every file with PdfFontFace.FromFile", () => { foreach (string file in Directory.GetFiles(folder)) PdfFontFace.FromFile(file); });
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    private static void Measure(string step, Action run)
    {
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        long before = GC.GetTotalAllocatedBytes(true);
        var watch = Stopwatch.StartNew();
        run();
        watch.Stop();
        long allocated = GC.GetTotalAllocatedBytes(true) - before;
        Console.WriteLine($"{step,-58}{watch.Elapsed.TotalMilliseconds,9:F2}{allocated / 1024.0,12:F1}");
    }
}
