using System.Collections.Concurrent;
using System.Diagnostics;
using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Objects;

// Damages PDF files and puts each damaged copy through opening (in the default mode and with
// PdfOpenOptions.Strict), reading every page and its text, changing, copying, saving and opening what was saved. Reports
// every exception that is not documented, every hang, and every file on which the two modes disagree:
//   dotnet run --project tools/PdfFuzzer -c Release -- <count> <seed> [folder for the files that failed] [first case]
// "svg <count> <seed> [folder]" does the same with SVG pictures.
//
// A seed and a case number always mean the same damage to the same file, for the test assets. The files that
// NuxPdf writes here differ from run to run in their dates, identifiers and encryption keys, so give a
// folder: every kind of failure leaves its first file there, and that file is what to keep. To put one file
// through the same steps and see what became of it:
//   dotnet run --project tools/PdfFuzzer -c Release -- file <path> [password]
// An exception that is not documented is not caught by that, and ends the program with its stack trace.
if (args.Length >= 2 && args[0] == "file")
{
    byte[] bytes = File.ReadAllBytes(args[1]);
    string given = args.Length > 2 ? args[2] : "";
    static string Told(DamagedPdfs.Outcome outcome) => outcome.Refused is { } why
        ? $"refused with {why.GetType().Name}: {why.Message}"
        : $"read and saved with {outcome.Warnings.Count} warnings" + (outcome.Reopened ? ", and what was saved was opened again" : "");
    for (int variant = 0; variant < 4; variant++)
    {
        var lenient = DamagedPdfs.Exercise(bytes, given, strict: false, variant);
        var strict = DamagedPdfs.Exercise(bytes, given, strict: true, variant);
        Console.WriteLine($"Variant {variant}, default mode: {Told(lenient)}");
        foreach (var warning in lenient.Warnings) Console.WriteLine($"    {warning.Kind}: {warning.Message}");
        Console.WriteLine($"Variant {variant}, strict mode: {Told(strict)}");
        if (DamagedPdfs.Disagreement(lenient, strict) is { } disagreement) Console.WriteLine("    The two modes disagree: " + disagreement);
    }
    return 0;
}
if (args.Length >= 3 && args[0] == "svg") return Svgs(int.Parse(args[1]), int.Parse(args[2]), args.Length > 3 ? args[3] : null);

if (args.Length < 2 || !int.TryParse(args[0], out int count) || !int.TryParse(args[1], out int seed))
{
    Console.WriteLine("usage: PdfFuzzer <count> <seed> [folder for the files that failed] [first case]");
    Console.WriteLine("       PdfFuzzer file <path> [password]");
    return 2;
}
string? outDir = args.Length > 2 && args[2].Length > 0 ? args[2] : null;
int firstCase = args.Length > 3 ? int.Parse(args[3]) : 0;
if (outDir != null) Directory.CreateDirectory(outDir);

// The files that are damaged: the test assets, protected ones included, and files this library writes, which
// have what the assets lack: tags, bookmarks, links, an image, an embedded font and XMP metadata.
string assets = Path.Combine(AppContext.BaseDirectory, "assets");
var corpus = new List<(string Name, byte[] Data, string Password)>();
foreach (string file in Directory.GetFiles(assets, "*.pdf").OrderBy(f => f, StringComparer.Ordinal))
    corpus.Add((Path.GetFileName(file), File.ReadAllBytes(file), DamagedPdfs.PasswordOf(Path.GetFileName(file))));
corpus.Add(("text.pdf", DamagedPdfs.ToRead(), ""));
corpus.Add(("text-more.pdf", DamagedPdfs.ToReadMore(), ""));
foreach (bool compress in new[] { true, false })
{
    var d = new Document { Title = "Fuzz seed", Author = "PdfFuzzer", Tagged = true };
    var s = d.AddSection();
    s.Footer.AddParagraph().AddText("Page ").AddPageNumber().AddText(" of ").AddPageCount();
    s.AddTableOfContents();
    s.AddHeading("Heading one");
    s.AddParagraph().AddText("Text with a ").AddLink("link", "https://example.org/").AddText(" and more.");
    s.AddImage(PdfImage.FromFile(Path.Combine(assets, "logo.png")), 60, altText: "logo");
    var t = s.AddTable();
    t.AddHeaderRow("A", "B");
    for (int i = 0; i < 60; i++) t.AddRow("row " + i, "value");
    s.AddHeading("Heading two", 2);
    var pdf = d.Render();
    pdf.CompressObjects = compress;
    corpus.Add(($"generated-{(compress ? "objstm" : "plain")}.pdf", pdf.ToArray(), ""));
    if (!compress)
    {
        // What another program writes to describe pages, and NuxPdf does not: labels, places by name, types and classes of tags. And attached files.
        var described = PdfDocument.Open(pdf.ToArray());
        described.CompressObjects = false;
        described.AttachFile("list.csv", "a;b"u8.ToArray(), "text/csv");
        PdfDictionary Dict(string key, PdfObject value) => new() { [key] = value };
        described.Catalog["PageLabels"] = Dict("Nums", new PdfArray(new PdfObject[] { new PdfNumber(0L), Dict("S", new PdfName("r")), new PdfNumber(1L), Dict("P", PdfString.FromText("A-")) }));
        described.Catalog.GetOrCreateDict("Names")["Dests"] = Dict("Names", new PdfArray(new PdfObject[] { PdfString.FromText("two"), new PdfArray(new PdfObject[] { described.Catalog.GetDict("Pages")!.GetArray("Kids")!.Items[1], new PdfName("Fit") }) }));
        described.Pages[0].AddLink(new PdfRect(10, 10, 20, 20), described.Pages[1]);
        ((PdfDictionary)described.Pages[0].Dictionary.GetArray("Annots")!.Items[^1].Resolve())["Dest"] = PdfString.FromText("two");
        var root = described.Catalog.GetDict("StructTreeRoot")!;
        root["RoleMap"] = new PdfDictionary { ["Big"] = new PdfName("Head"), ["Head"] = new PdfName("H1") };
        root["ClassMap"] = Dict("c", new PdfDictionary { ["O"] = new PdfName("Layout"), ["SpaceAfter"] = new PdfNumber(1L) });
        var tag = (PdfDictionary)((PdfDictionary)root.GetArray("K")![0].Resolve()).GetArray("K")![0].Resolve();
        (tag["C"], tag["S"], tag["AF"]) = (new PdfName("c"), new PdfName("Big"), described.Catalog["AF"]!);
        corpus.Add(("generated-described.pdf", described.ToArray(), ""));
        // Values that stand for thousands and that all tags and bookmarks name, tags that go over two pages, and high numbers of marks.
        PdfObject nested = new PdfArray(new PdfObject[] { new PdfNumber(1L) });
        for (int i = 0; i < 6; i++) { var one = new PdfRef(nested); nested = new PdfArray(new PdfObject[] { one, one, one }); }
        var shared = new PdfRef(nested);
        // One action with a file in it, each an object of its own, that all bookmarks name.
        var file = new PdfRef(new PdfDictionary { ["F"] = PdfString.FromText("other.pdf"), ["UF"] = shared, ["Desc"] = PdfString.FromText(new string('d', 1500)) });
        var action = new PdfRef(new PdfDictionary { ["S"] = new PdfName("GoToR"), ["F"] = file, ["D"] = shared });
        foreach (var bookmark in described.Outline.Items) { bookmark.Dictionary.Remove("Dest"); bookmark.Dictionary["A"] = action; }
        described.Outline.Items[0].Dictionary["C"] = shared;
        var pageOf = described.Catalog.GetDict("Pages")!.GetArray("Kids")!.Items;
        int mark = 900;
        foreach (var item in ((PdfDictionary)root.GetArray("K")![0].Resolve()).GetArray("K")!.Items)
            if (item.Resolve() is PdfDictionary each)
            {
                each["A"] = new PdfArray(new PdfObject[] { new PdfRef(new PdfDictionary { ["O"] = new PdfName("Table"), ["Summary"] = PdfString.FromText("both"), ["Headers"] = shared, ["Widths"] = shared }) });
                each["ActualText"] = PdfString.FromText("words of both pages");
                var kids = each.Get("K") is PdfArray list ? new List<PdfObject>(list.Items) : each["K"] is { } only ? [only] : [];
                foreach (var on in pageOf.Take(2)) kids.Add(new PdfDictionary { ["Type"] = new PdfName("MCR"), ["Pg"] = on, ["MCID"] = new PdfNumber((long)mark++) });
                each["K"] = new PdfArray(kids);
            }
        corpus.Add(("generated-shared.pdf", described.ToArray(), ""));
    }
    if (!compress)
    {
        // Comments of every kind, with an answer and a decision, each with its tag.
        var commented = d.Render();
        commented.CompressObjects = false;
        foreach (var kind in Enum.GetValues<PdfCommentKind>().Where(kind => kind != PdfCommentKind.Other))
            commented.Pages[0].AddComment(new PdfRect(300, 80 + 60 * (int)kind, 120, 40), new PdfComment(kind, "Comment <1> &\n\"two\"") { Author = "Somebody" }).Reply("Answer", "Another", PdfCommentStatus.Accepted);
        corpus.Add(("generated-commented.pdf", commented.ToArray(), ""));
    }
    if (compress) { pdf.Security.Encrypt("", "owner"); corpus.Add(("generated-aes256.pdf", pdf.ToArray(), "owner")); }
}
Console.WriteLine($"{corpus.Count} files to damage: {string.Join(", ", corpus.Select(c => $"{c.Name} ({c.Data.Length:N0} bytes)"))}");

// Every good file must come through both modes without a word.
foreach (var (name, data, password) in corpus)
    for (int variant = 0; variant < 4; variant++)
        foreach (bool strict in new[] { false, true })
        {
            var outcome = DamagedPdfs.Exercise(data, password, strict, variant);
            if (outcome.Refused != null || outcome.Warnings.Count > 0 || !outcome.Reopened)
            {
                Console.WriteLine($"The good file {name} did not come through (strict {strict}, variant {variant}): {outcome.Refused?.ToString() ?? outcome.Warnings.FirstOrDefault()?.Message ?? "not opened again"}");
                return 1;
            }
        }

var problems = new ConcurrentDictionary<string, (int Count, int FirstCase, string Sample)>();
var refusals = new ConcurrentDictionary<string, int>();
var warningKinds = new ConcurrentDictionary<PdfWarningKind, int>();
int next = firstCase - 1, done = 0, clean = 0, repaired = 0, refused = 0, strictRefused = 0, reopened = 0, saved = 0;
long slowestMs = 0;
int slowestCase = -1;
int workers = Math.Max(1, Environment.ProcessorCount - 1);
// For each worker the case it is on and when it started, so that a case that never ends is noticed.
var current = new (int Case, long Started)[workers];
for (int w = 0; w < workers; w++) current[w] = (-1, 0);
var clock = Stopwatch.StartNew();

(string Name, byte[] Data, string Password, int Variant) Make(int index)
{
    var rng = new Random(unchecked(seed * 1_000_003 + index));
    var (name, original, password) = corpus[rng.Next(corpus.Count)];
    var data = DamagedPdfs.Damage(original, rng);
    if (rng.Next(4) == 0) data = DamagedPdfs.Damage(data, rng);
    int variant = rng.Next(4);
    // Now and then with the user password, which opens a protected file for reading only.
    if (password.Length > 0 && name.StartsWith("enc-") && rng.Next(8) == 0) password = "user";
    return (name, data, password, variant);
}

void Problem(string key, int index, string name, byte[] data, string detail)
{
    problems.AddOrUpdate(key, _ =>
    {
        string sample = "";
        if (outDir != null)
        {
            sample = Path.Combine(outDir, $"case-{seed}-{index}-{name}");
            File.WriteAllBytes(sample, data);
        }
        return (1, index, detail + (sample.Length > 0 ? " | " + sample : ""));
    }, (_, known) => (known.Count + 1, known.FirstCase, known.Sample));
}

var threads = new List<Thread>();
for (int w = 0; w < workers; w++)
{
    int worker = w;
    // A large stack does not hide deep recursion: the library is used on threads with the usual one megabyte.
    var thread = new Thread(() =>
    {
        while (true)
        {
            int index = Interlocked.Increment(ref next);
            if (index >= firstCase + count) break;
            var (name, data, password, variant) = Make(index);
            current[worker] = (index, clock.ElapsedMilliseconds);
            long started = clock.ElapsedMilliseconds;
            try
            {
                var lenient = DamagedPdfs.Exercise(data, password, strict: false, variant);
                var strict = DamagedPdfs.Exercise(data, password, strict: true, variant);
                if (lenient.Refused is { } why)
                {
                    Interlocked.Increment(ref refused);
                    refusals.AddOrUpdate(why.GetType().Name, 1, (_, n) => n + 1);
                }
                else if (lenient.Warnings.Count > 0) Interlocked.Increment(ref repaired);
                else Interlocked.Increment(ref clean);
                if (lenient.Reopened) Interlocked.Increment(ref reopened);
                if (lenient.Refused is null) Interlocked.Increment(ref saved);
                if (strict.Refused != null) Interlocked.Increment(ref strictRefused);
                foreach (var warning in lenient.Warnings) warningKinds.AddOrUpdate(warning.Kind, 1, (_, n) => n + 1);
                if (DamagedPdfs.Disagreement(lenient, strict) is { } disagreement)
                    Problem("The two modes disagree: " + disagreement.Split(':')[0], index, name, data, disagreement);
            }
            catch (Exception e)
            {
                string where = (e.StackTrace ?? "").Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Contains("NuxPdf.")) ?? "?";
                Problem($"{e.GetType().Name} {where}", index, name, data, e.Message);
            }
            long took = clock.ElapsedMilliseconds - started;
            lock (current)
                if (took > slowestMs) { slowestMs = took; slowestCase = index; }
            current[worker] = (-1, 0);
            Interlocked.Increment(ref done);
        }
    }) { IsBackground = true, Name = "fuzz " + w };
    thread.Start();
    threads.Add(thread);
}

// Wait for the workers, and watch for a case that does not end.
int reported = 0;
while (threads.Any(t => t.IsAlive))
{
    Thread.Sleep(500);
    long now = clock.ElapsedMilliseconds;
    foreach (var (index, startedAt) in current)
    {
        if (index < 0 || now - startedAt < 60_000) continue;
        var (name, data, _, _) = Make(index);
        if (outDir != null) File.WriteAllBytes(Path.Combine(outDir, $"hang-{seed}-{index}-{name}"), data);
        Console.WriteLine($"HANG: seed {seed} case {index} ({name}) has run for a minute. Stopping.");
        return 3;
    }
    if (done - reported >= 20_000) { reported = done; Console.WriteLine($"  {done:N0} of {count:N0} after {clock.Elapsed.TotalSeconds:F0} s, {problems.Count} kinds of problem"); }
}

Console.WriteLine($"{done:N0} damaged files (seed {seed}, cases {firstCase} to {firstCase + count - 1}) in {clock.Elapsed.TotalSeconds:F0} s on {workers} threads; the slowest was case {slowestCase} with {slowestMs} ms.");
Console.WriteLine($"Default mode: {clean:N0} read and saved without a warning, {repaired:N0} with warnings, {refused:N0} refused ({string.Join(", ", refusals.OrderBy(r => r.Key).Select(r => $"{r.Key} {r.Value:N0}"))}).");
Console.WriteLine($"Of those that were saved, {reopened:N0} of {saved:N0} were opened again; the rest were opened with the user password, which does not allow saving.");
Console.WriteLine($"Strict mode refused {strictRefused:N0}.");
Console.WriteLine($"Warnings by kind: {string.Join(", ", warningKinds.OrderBy(k => k.Key).Select(k => $"{k.Key} {k.Value:N0}"))}.");
if (problems.IsEmpty) { Console.WriteLine("No undocumented exception, no hang, and the two modes agree on every file."); return 0; }
Console.WriteLine($"{problems.Count} kinds of problem:");
foreach (var (key, (n, index, sample)) in problems.OrderByDescending(p => p.Value.Count))
    Console.WriteLine($"  {n,7:N0} x  {key}\n             first in case {index}: {sample}");
return 1;

// Damaged SVG pictures: each is refused with PdfNotSupportedException or is drawn, and the PDF opens again. Every hundredth PDF is written to the folder, for other
// programs to look at.
static int Svgs(int count, int seed, string? folder)
{
    var files = Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "assets", "svg"), "*.svg").Order(StringComparer.Ordinal).Select(File.ReadAllBytes).ToList();
    var problems = new ConcurrentBag<string>();
    int drawn = 0, slowest = 0;
    Parallel.For(0, count, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 4) }, i =>
    {
        byte[] file = DamagedSvgs.Damage(files[i % files.Count], new Random(seed + i));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var image = PdfImage.FromBytes(file);
            var doc = new PdfDocument { Reproducible = true };
            doc.AddPage().Graphics.DrawImage(image, 50, 50, 300, 300);
            byte[] pdf = doc.ToArray();
            PdfDocument.Open(pdf, new PdfOpenOptions { Strict = true });
            Interlocked.Increment(ref drawn);
            if (folder is not null && i % 100 == 0) File.WriteAllBytes(Path.Combine(folder, $"svg-{seed + i}.pdf"), pdf);
        }
        catch (PdfNotSupportedException) { }
        catch (Exception e) { problems.Add($"Seed {seed + i}: {e}"); }
        int took = (int)watch.ElapsedMilliseconds;
        for (int before = slowest; took > before; before = slowest) Interlocked.CompareExchange(ref slowest, took, before);
        if (took > 10_000) problems.Add($"Seed {seed + i} took {took:N0} ms.");
    });
    Console.WriteLine($"{count:N0} damaged SVG pictures: {drawn:N0} drawn, the others refused. The slowest took {slowest:N0} ms.");
    foreach (string problem in problems.Take(20)) Console.WriteLine(problem);
    return problems.IsEmpty ? 0 : 1;
}
