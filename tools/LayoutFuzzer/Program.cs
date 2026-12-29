using NuxPdf;

// Lays out random documents and reports any that throw, hang or run slowly:
//   dotnet run --project tools/LayoutFuzzer -c Release -- <count> <seed> [folder for sample output]
if (args.Length < 2 || !int.TryParse(args[0], out int count) || !int.TryParse(args[1], out int seed))
{
    Console.WriteLine("usage: LayoutFuzzer <count> <seed> [folder for sample output]");
    return 2;
}

var image = PdfImage.FromFile(Path.Combine(AppContext.BaseDirectory, "assets", "logo.png"));
int problems = 0, pages = 0;
for (int i = 0; i < count; i++)
{
    var rng = new Random(seed * 100003 + i);
    var doc = RandomDocuments.Create(rng, image);
    if (i % 2 == 1) RandomDocuments.KeepRows(doc, new Random(i));
    if (i % 3 == 1) RandomDocuments.LinesBeneathRows(doc, new Random(i));
    if (i % 3 == 2) RandomDocuments.AddObjectTables(doc, new Random(i), byHand: false);
    if (i % 5 == 1) RandomDocuments.AddBoxes(doc, new Random(i), image);
    if (i % 5 == 2) RandomDocuments.AddKeptBlocks(doc, new Random(i), image);
    if (i % 5 == 3) RandomDocuments.AddMarkdown(doc, new Random(i), image);
    if (i % 5 == 4) RandomDocuments.AddColumns(doc, new Random(i), image);
    byte[]? bytes = null;
    Exception? error = null;
    var clock = System.Diagnostics.Stopwatch.StartNew();
    var task = Task.Run(() => { try { bytes = doc.Render().ToArray(); _ = doc.ToRtf(); } catch (Exception e) { error = e; } });
    // By the processor time of this program, which works at one document: another program that keeps the machine busy is no hang.
    // What waits and uses no processor is given up after ten minutes.
    var used = System.Diagnostics.Process.GetCurrentProcess().TotalProcessorTime;
    bool done;
    while (!(done = task.Wait(TimeSpan.FromSeconds(1))) && clock.Elapsed < TimeSpan.FromMinutes(10) && System.Diagnostics.Process.GetCurrentProcess().TotalProcessorTime - used < TimeSpan.FromSeconds(60)) { }
    // It cannot be stopped, and what it goes on using would count for the next ones too.
    if (!done) { Console.WriteLine($"HANG seed {seed} case {i}: stopped here, after {i} random documents and {problems} other problems"); return 1; }
    if (clock.ElapsedMilliseconds > 3000 && bytes != null) Console.WriteLine($"slow: seed {seed} case {i} took {clock.ElapsedMilliseconds} ms for {PdfDocument.Open(bytes).Pages.Count} pages");
    if (error != null)
    {
        problems++;
        var where = (error.StackTrace ?? "").Split('\n').FirstOrDefault(l => l.Contains("NuxPdf.") && !l.Contains("RandomDocuments."))?.Trim();
        Console.WriteLine($"ERROR seed {seed} case {i}: {error.GetType().Name}: {error.Message} {where}");
        continue;
    }
    pages += PdfDocument.Open(bytes!).Pages.Count;
    if (args.Length > 2 && i % 25 == 0) File.WriteAllBytes(Path.Combine(args[2], $"layout-{seed}-{i}.pdf"), bytes!);
}
Console.WriteLine($"{count} random documents, {pages} pages, {problems} problems");
return problems == 0 ? 0 : 1;
