using System.Diagnostics;
using System.Globalization;
using System.Text;
using NuxPdf;
using NuxPdf.IO;
using NuxPdf.Objects;
using NuxPdf.Signing;
using Xunit;
using static SignedFiles;
using static TestSupport;

/// <summary>
/// NUXPDF-255. Signed files that are damaged, or saved again with changed objects, at random. What the check says is held against what can be seen without it: a file
/// without a problem has the signed bytes as they were, and pages that show what they showed. For a long run set NUXPDF_SIGNED_FILES to a number, and NUXPDF_SIGNED_SEED to another start.
/// </summary>
public static class PdfSignatureCheckerRandomTests
{
    private const PdfSignatureChanges All = PdfSignatureChanges.Signatures | PdfSignatureChanges.Proofs | PdfSignatureChanges.Fields | PdfSignatureChanges.Comments | PdfSignatureChanges.Properties;

    private static int Setting(string name, int otherwise) => int.TryParse(Environment.GetEnvironmentVariable(name), NumberStyles.None, CultureInfo.InvariantCulture, out int set) ? set : otherwise;

    [Fact]
    public static void AFileWithoutAProblemShowsWhatWasSigned()
    {
        var clock = new TestTimeStampServer { Certificate = Issued("Clock", use: TestTimeStampServer.ForTimeStamps) };
        byte[] once = ByAnna(), byHand = By(), filled = Saved(once, [(Amount, AmountBody.Replace("(100)", "(200)")), (Looks, Look("200"))]);
        var (guarded, its) = Protected();
        byte[] hybrid = ByHand(Hybrid().File, new Wanted(Anna), [(AnnaField, FieldOfAnna())]);
        (string Name, byte[] File)[] seeds =
        [
            ("signed", once), ("by hand", byHand), ("filled in", filled), ("certified", Certified(2)), ("certified, no changes", Certified(1)), ("certified, comments", Certified(3)),
            ("locked", Locking("/Action /Include /Fields [(amount)]")),
            ("two and a time stamp", Stamped(ByHand(byHand, new Wanted(Ben), [(BenField, BenBody[..^2] + " /V 31 0 R>>")], number: 31), clock)),
            ("packed", SavedPacked(once, [(Catalog, CatalogOf(once)[..^2] + " /DSS 50 0 R>>"), (50, "<</Certs []>>")])),
            ("protected", guarded), ("two kinds of tables", hybrid), ("tags, a comment and properties", WithTags()), ("fonts for fields", WithFonts()),
        ];
        foreach (var (name, file) in seeds) True(Check(file).Problems.Count == 0, name + ": " + string.Join(" | ", Check(file).Problems));
        var shown = seeds.Select(seed => Shown(seed.File)).ToArray();
        int count = Setting("NUXPDF_SIGNED_FILES", 1500), start = Setting("NUXPDF_SIGNED_SEED", 1), passed = 0, done = 0;
        long slowest = 0;
        var wrong = new System.Collections.Concurrent.ConcurrentBag<string>();
        Parallel.For(0, count, new ParallelOptions { MaxDegreeOfParallelism = 3, CancellationToken = TestContext.Current.CancellationToken }, index =>
        {
            if (wrong.Count > 20) return;
            var random = new Random(unchecked(start * 1_000_003 + index));
            int which = random.Next(seeds.Length);
            byte[] file = seeds[which].File, changed;
            try { changed = Changed(file, random, seeds[which].Name == "protected" ? its : "/Root 1 0 R /Info 13 0 R"); }
            catch (PdfException) { return; }   // the damage itself did not work out
            var time = Stopwatch.StartNew();
            string? fault = null;
            try
            {
                var report = Check(changed);
                if (report.Problems.Count == 0)
                {
                    Interlocked.Increment(ref passed);
                    fault = Fault(changed, file, report, shown[which]);
                }
            }
            catch (PdfPasswordException) { }
            catch (Exception e) { fault = e.ToString(); }
            Interlocked.Increment(ref done);
            if (time.ElapsedMilliseconds > Interlocked.Read(ref slowest)) Interlocked.Exchange(ref slowest, time.ElapsedMilliseconds);
            if (time.Elapsed > TimeSpan.FromSeconds(20)) fault ??= "it took " + time.Elapsed;
            if (fault is null) return;
            wrong.Add($"seed {start}, file {index} ({seeds[which].Name}): {fault}");
            if (Environment.GetEnvironmentVariable("NUXPDF_SIGNED_FOLDER") is { Length: > 0 } folder) File.WriteAllBytes(Path.Combine(folder, $"{start}-{index}.pdf"), changed);
        });
        TestContext.Current.TestOutputHelper?.WriteLine($"{done} files, {passed} without a problem, {wrong.Count} wrong, the slowest took {slowest} ms");
        True(wrong.IsEmpty, string.Join("\n", wrong.Take(5)));

        PdfSignatureReport Check(byte[] file) => new PdfSignatureChecker([Root]) { AcceptUnknownRevocation = true, AcceptedChanges = All, TimestampRoots = { Root } }.Check(file);
    }

    /// <summary>Each field says its font, and one says a font that the form does not have, so that adding it changes how the field is drawn.</summary>
    private static byte[] WithFonts() => ByHand(Unsigned(objects =>
    {
        objects[0] = objects[0].Replace(" /DA (/F1 12 Tf 0 g)", "");
        objects[Amount - 1] = AmountBody[..^2] + " /DA (/F1 12 Tf 0 g)>>";
        objects[Ticked - 1] = objects[Ticked - 1][..^2] + " /DA (/F1 0 Tf)>>";
        objects[Note - 1] = NoteBody.Replace("/Text", "/FreeText")[..^2] + " /DA (/F9 12 Tf 0 g)>>";
    }), new Wanted(Anna), [(AnnaField, FieldOfAnna())]);

    /// <summary>The font that the resources of the form have for each name that a field or a text box says.</summary>
    private static string Fonts(byte[] file, IEnumerable<string>? names, out List<string> said)
    {
        var pdf = PdfDocument.Open(file);
        var form = pdf.Catalog.GetDict("AcroForm");
        said = names?.ToList() ?? [.. pdf.Pages.SelectMany(page => page.Dictionary.GetArray("Annots")?.Items ?? []).Select(item => (item.Resolve() as PdfDictionary)?.GetText("DA")).Append(form?.GetText("DA"))
            .SelectMany(da => System.Text.RegularExpressions.Regex.Matches(da ?? "", @"/(\w+) [\d.]+ Tf").Select(one => one.Groups[1].Value)).Distinct()];
        return string.Join(' ', said.Select(name => name + "=" + (form?.GetDict("DR")?.GetDict("Font")?.GetDict(name)?.GetName("BaseFont") ?? "none")));
    }

    /// <summary>Signed with a paragraph that has a tag and with properties in XMP. A save after that has a comment with its tag, another date, and a remark behind its table.</summary>
    private static byte[] WithTags()
    {
        const string Tree = "<</Type /StructTreeRoot /K [51 0 R] /ParentTree 52 0 R /ParentTreeNextKey 1>>", Numbers = "<</Nums [0 [51 0 R]]>>";
        static string Xmp(string date) => RawPdf.Stream("/Type /Metadata /Subtype /XML", Encoding.ASCII.GetBytes("<r:RDF xmlns:r=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\"><r:Description r:about=\"\" xmlns:x=\"http://ns.adobe.com/xap/1.0/\"><x:ModifyDate>" + date + "</x:ModifyDate></r:Description></r:RDF>"));
        byte[] file = Saved(Unsigned(), [(Catalog, Contract()[0][..^2] + " /StructTreeRoot 50 0 R /Metadata 53 0 R>>"), (50, Tree), (51, "<</S /P /P 50 0 R /Pg 3 0 R /K 0>>"), (52, Numbers), (53, Xmp("2026"))]);
        file = Saved(ByHand(file, new Wanted(Anna), [(AnnaField, FieldOfAnna())]), [(Page, PageBody.Replace("10 0 R]", "10 0 R 40 0 R]")), (40, NoteBody[..^2] + " /StructParent 1>>"), (50, Tree.Replace("51 0 R]", "51 0 R 54 0 R]").Replace("NextKey 1", "NextKey 2")),
            (52, Numbers.Replace("]]", "] 1 54 0 R]")), (53, Xmp("2027")), (54, "<</S /Annot /P 50 0 R /K <</Type /OBJR /Obj 40 0 R>>>>")]);
        return Remarked(file, "Written by a program");
    }

    /// <summary>A file with a remark between its last table and the line that leads to it.</summary>
    private static byte[] Remarked(byte[] file, string remark)
    {
        int at = file.AsSpan().LastIndexOf("startxref"u8);
        return at < 0 ? file : [.. file[..at], .. Encoding.Latin1.GetBytes("%" + remark + "\n"), .. file[at..]];
    }

    private static byte[] By() => ByHand(Unsigned(), new Wanted(Anna), [(AnnaField, FieldOfAnna())]);

    private static byte[] Changed(byte[] file, Random random, string trailer)
    {
        // Alone too: beside other changes it is seldom what a file is refused for.
        if (random.Next(20) == 0) return WithAnotherFont(file, random, trailer);
        if (random.Next(20) == 0 && !trailer.Contains("Encrypt", StringComparison.Ordinal)) return Tricked(SavedPacked(file, [(Info, "<</Title (Contract)>>")]), file, [.. new PdfReader(file).Places], random, trailer);
        if (random.Next(4) == 0) return DamagedPdfs.Damage(file, random);
        // One to three more saves that are whole, so that only what is in them can give them away.
        for (int saves = random.Next(1, 4); saves > 0; saves--)
        {
            var places = new PdfReader(file).Places.ToList();
            byte[] before = file;
            string text = Encoding.Latin1.GetString(file);
            string Body(long at)
            {
                if (at >= text.Length) return "";
                int from = text.IndexOf("obj", (int)at, StringComparison.Ordinal) + 3, to = text.IndexOf("endobj", from, StringComparison.Ordinal);
                return from < 3 || to < 0 ? "" : text[from..to].Trim();   // nothing where an earlier fault is
            }
            var objects = new Dictionary<int, string>();
            for (int k = random.Next(1, 4); k > 0; k--)
            {
                var (to, at) = places[random.Next(places.Count)];
                string body = Body(at);
                objects[random.Next(8) == 0 ? 60 + random.Next(9) : to] = random.Next(5) switch
                {
                    0 => body,                                                             // as it is
                    1 => Body(places[random.Next(places.Count)].Item2),                       // that of another object
                    2 => Swapped(body, random),                                            // a reference to another object
                    _ when body.Length < 2 => body,                                        // an earlier save left nothing of it
                    _ => Encoding.Latin1.GetString(DamagedPdfs.Damage(Encoding.Latin1.GetBytes(body), random)),
                };
            }
            file = random.Next(5) == 0 && !trailer.Contains("Encrypt", StringComparison.Ordinal) && objects.Values.All(body => !body.Contains("stream", StringComparison.Ordinal))
                ? SavedPacked(file, [.. objects.Select(one => (one.Key, one.Value))])
                : Saved(file, [.. objects.Select(one => (one.Key, one.Value))], trailer: trailer, size: 90);
            if (random.Next(3) == 0) file = Tricked(file, before, places, random, trailer);
        }
        return random.Next(12) == 0 ? DamagedPdfs.Damage(file, random) : file;
    }

    /// <summary>A save as somebody makes it who wants another program to see something else: the last one with a small fault in it, or one that hides an object.</summary>
    private static byte[] Tricked(byte[] file, byte[] before, List<(int Number, long At)> places, Random random, string trailer)
    {
        string text = Encoding.Latin1.GetString(file), added = text[before.Length..];
        int number = places[random.Next(places.Count)].Number;
        string hidden = $"{number} 0 obj\n{Text("Anna pays Ben 900 euros")}\nendobj\n";
        string[] ways = ["endstream endobj ", "endstream\nendobj\n", "", "x ", "trailer <<>> "];
        string way = ways[random.Next(ways.Length)] + hidden;
        switch (random.Next(13))
        {
            case 0: return Saved(file, [(65, RawPdf.Stream("", Encoding.Latin1.GetBytes(way)))], trailer: trailer, size: 90);
            case 1: return Saved(file, [(Note, NoteBody.Replace("A note", way.Replace("(", "\\(").Replace(")", "\\)")))], trailer: trailer, size: 90);
            case 2: return Saved(file, [(Note, NoteBody[..^2] + "\n%" + way.ReplaceLineEndings(" ") + "\n>>")], trailer: trailer, size: 90);
            case 3: return Saved(file, [(Note, NoteBody[..^2] + $" /More 66 0 R>>"), (66, RawPdf.Stream("", Encoding.Latin1.GetBytes(way)))], trailer: trailer, size: 90);
            case 4: return Remarked(file, random.Next(2) == 0 ? way.ReplaceLineEndings(" ") : way);
            case 5: return WithAnotherFont(file, random, trailer);
            // The table of a packed save with the number of another object, which has a row or not.
            case 6 when added.Contains("71 0 obj", StringComparison.Ordinal):
                string row = random.Next(3) == 0 ? "70 2]" : $"70 1 {number} 1]";
                return [.. before, .. Encoding.Latin1.GetBytes(added.Replace("71 0 obj", $"{number} 0 obj").Replace("70 2]", row))];
            // Other contents for a page, put back by the next save, plainly or packed.
            case 7 when !trailer.Contains("Encrypt", StringComparison.Ordinal):
                int from = text.LastIndexOf("\n3 0 obj\n", StringComparison.Ordinal) + 9, to = text.IndexOf("\nendobj", from, StringComparison.Ordinal);
                if (from < 9 || to < 0) return file;
                string page = text[from..to];
                byte[] other = Saved(file, [(Page, page.Replace("/Contents 4 0 R", "/Contents 11 0 R"))], trailer: trailer, size: 90);
                return random.Next(2) == 0 ? Saved(other, [(Page, page)], trailer: trailer, size: 90) : SavedPacked(other, [(Page, page)]);
            // A digit of the table or of a number, one for another.
            default:
                var digits = Enumerable.Range(0, added.Length).Where(i => char.IsAsciiDigit(added[i])).ToList();
                if (digits.Count == 0) return file;
                byte[] changed = [.. file];
                changed[before.Length + digits[random.Next(digits.Count)]] = (byte)('0' + random.Next(10));
                return changed;
        }
    }

    /// <summary>A save that gives the form one more font, under a name that a field may use already.</summary>
    private static byte[] WithAnotherFont(byte[] file, Random random, string trailer)
    {
        string text = Encoding.Latin1.GetString(file);
        int from = text.LastIndexOf("\n1 0 obj\n", StringComparison.Ordinal), to = from < 0 ? -1 : text.IndexOf("\nendobj", from + 9, StringComparison.Ordinal);
        if (to < 0) return file;
        string font = new[] { "F9", "F#39", "F8", "f9", "F2", "ZaDb" }[random.Next(6)];
        return Saved(file, [(Catalog, text[(from + 9)..to].Replace("/F1 5 0 R>>", $"/F1 5 0 R /{font} 67 0 R>>")), (67, "<</Type /Font /Subtype /Type1 /BaseFont /Courier>>")], trailer: trailer, size: 90);
    }

    private static string Swapped(string body, Random random)
    {
        var references = System.Text.RegularExpressions.Regex.Matches(body, @"\b\d+ 0 R");
        if (references.Count == 0) return body;
        var one = references[random.Next(references.Count)];
        return body[..one.Index] + random.Next(1, 46) + " 0 R" + body[(one.Index + one.Length)..];
    }

    // ---- what can be seen without the check ----

    private static string? Fault(byte[] changed, byte[] file, PdfSignatureReport report, string shown)
    {
        foreach (var one in report.Signatures)
        {
            // Only the room for the last signature of a part is not signed by it.
            int length = one.SignedLength;
            if (length > file.Length && !one.IsTimestamp && one.Certificate!.Subject.Contains("Anna", StringComparison.Ordinal)) return "Anna signed more than she did";
            if (length > file.Length) continue;
            var was = file.AsSpan(0, length);
            var now = changed.AsSpan(0, length);
            int first = was.CommonPrefixLength(now);
            if (first == length) continue;
            int last = length;
            while (was[last - 1] == now[last - 1]) last--;
            string text = Encoding.Latin1.GetString(was);
            int gap = text.LastIndexOf("/Contents <", StringComparison.Ordinal) + 11;
            if (first < gap || last > text.IndexOf('>', gap)) return $"the signed bytes are different from {first} to {last}";
        }
        // Another program looks through the bytes and takes the last object of each number. It has to find the ones that the tables name.
        int end = report.Signatures.Where(one => one.SignedLength <= file.Length).Max(one => one.SignedLength);
        string all = Encoding.Latin1.GetString(changed);
        var named = new PdfReader(changed).Places.Where(place => place.At >= end).ToDictionary(place => place.Number, place => place.At);
        var found = new Dictionary<int, long>();
        foreach (System.Text.RegularExpressions.Match one in System.Text.RegularExpressions.Regex.Matches(all[end..], @"(\d+)\s+\d+\s+obj")) if (int.TryParse(one.Groups[1].Value, out int number)) found[number] = end + one.Index;
        foreach (var (number, at) in found)
        {
            if (named.GetValueOrDefault(number, -1) == at) continue;
            // A later save can have the object in packed form. Then this one is the version before it, and the save that it stands in names it.
            int its = all.IndexOf("%%EOF", (int)at, StringComparison.Ordinal);
            if (named.ContainsKey(number) || its < 0 || !new PdfReader(changed[..(its + 5)]).Places.Contains((number, at))) return $"object {number} is hidden at byte {at}";
        }
        // A font that a field or a text box named when it was signed is not another one now, unless the report says that something about the fields changed.
        foreach (var one in report.Signatures)
        {
            if (one.SignedLength > file.Length || (one.Changes & PdfSignatureChanges.Fields) != 0) continue;
            string before = Fonts(changed[..one.SignedLength], null, out var said), later = Fonts(changed, said, out _);
            if (before != later) return $"the fonts were {before} and are {later}, and nothing says so";
        }
        // Nor was there a save after which it showed something else.
        for (int its = all.IndexOf("%%EOF", end - 1, StringComparison.Ordinal); its >= 0; its = all.IndexOf("%%EOF", its + 5, StringComparison.Ordinal))
            if (Shown(changed[..(its + 5)]) is var then && then != shown) return $"up to byte {its + 5} it showed something else:\n{then}\nand not\n{shown}";
        string after = Shown(changed);
        return after == shown ? null : $"it shows something else:\n{after}\nand not\n{shown}";
    }

    /// <summary>What the pages of a file have on them, as the reader of files finds it that repairs what it can: all but form fields, their looks and comments.</summary>
    private static string Shown(byte[] file)
    {
        var all = new StringBuilder();
        var pdf = PdfDocument.Open(file);
        foreach (var page in pdf.Pages)
        {
            all.Append(page.Width).Append(' ').Append(page.Height).Append(' ');
            Say(page.Dictionary["Contents"], 0);
            Say(page.Dictionary["Resources"], 0);
            all.Append('\n');
        }
        foreach (string key in new[] { "OpenAction", "AA", "OCProperties", "Names" }) Say(pdf.Catalog[key], 0);
        return all.ToString();

        void Say(PdfObject? value, int depth)
        {
            if (depth > 12) return;
            switch (value?.Resolve())
            {
                case PdfStream stream:
                    all.Append("stream ").Append(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream.RawData.Span))).Append(' ');
                    foreach (var (key, item) in stream.Dictionary.Entries.OrderBy(one => one.Key, StringComparer.Ordinal)) { all.Append('/').Append(key).Append(' '); Say(item, depth + 1); }
                    break;
                case PdfDictionary dict:
                    all.Append("<<");
                    foreach (var (key, item) in dict.Entries.OrderBy(one => one.Key, StringComparer.Ordinal)) { all.Append('/').Append(key).Append(' '); Say(item, depth + 1); }
                    all.Append(">>");
                    break;
                case PdfArray list:
                    all.Append('[');
                    foreach (var item in list.Items) Say(item, depth + 1);
                    all.Append(']');
                    break;
                case PdfString text: all.Append(Convert.ToHexString(text.Bytes)).Append(' '); break;
                case PdfName name: all.Append(name.Value).Append(' '); break;
                case PdfNumber number: all.Append(number.Value.ToString("R", CultureInfo.InvariantCulture)).Append(' '); break;
                case PdfBool truth: all.Append(truth.Value).Append(' '); break;
                default: all.Append("null "); break;
            }
        }
    }
}
