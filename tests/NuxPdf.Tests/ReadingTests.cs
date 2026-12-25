using System.Text;
using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.IO;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

public static class ReadingTests
{
    // ---- NUXPDF-77 -------------------------------------------------------------------------------------------

    [Fact]
    public static async Task ABareNewInACallToOpenIsTheOptions()
    {
        // The second argument of Open is a password or options, and a bare new() could be either. It is the
        // options: the three overloads that take them come first where both fit.
        byte[] file = File.ReadAllBytes(Asset("form.pdf"));
        int pages = PdfDocument.Open(file).Pages.Count;
        Equal(pages, PdfDocument.Open(file, new()).Pages.Count, "bytes:");
        Equal(pages, PdfDocument.Open(new MemoryStream(file), new()).Pages.Count, "a stream:");
        Equal(pages, PdfDocument.Open(Asset("form.pdf"), new()).Pages.Count, "a path:");
        Equal(pages, PdfDocument.Open(file, new() { Strict = true }).Pages.Count, "with something set:");

        // A password still goes where it should, and options written out do too.
        Assert.Throws<PdfPasswordException>(() => PdfDocument.Open(Asset("enc-aes256.pdf"), new()));
        True(PdfDocument.Open(Asset("enc-aes256.pdf"), "owner").Security.HasOwnerAccess, "a string is the password");
        True(PdfDocument.Open(Asset("enc-aes256.pdf"), new() { Password = "owner" }).Security.HasOwnerAccess, "the password in the options");

        // null and default in that place are options as well, and are refused as a null argument is.
        Assert.Equal("options", Assert.Throws<ArgumentNullException>(() => PdfDocument.Open(file, null!)).ParamName);
        Assert.Equal("options", Assert.Throws<ArgumentNullException>(() => PdfDocument.Open(new MemoryStream(file), default!)).ParamName);
        Assert.Equal("options", Assert.Throws<ArgumentNullException>(() => PdfDocument.Open(Asset("form.pdf"), null!)).ParamName);

        // OpenAsync is as it was: there a bare new() is a cancellation token, one that is never cancelled, so
        // the options are written out. The protected file shows which overload was taken.
#pragma warning disable xUnit1051 // the literal new() and default are what is under test: which overload they select
        Equal(pages, (await PdfDocument.OpenAsync(new MemoryStream(file), new())).Pages.Count);
        Equal(pages, (await PdfDocument.OpenAsync(new MemoryStream(file), default)).Pages.Count, "default is a token for a stream:");
        Equal(pages, (await PdfDocument.OpenAsync(Asset("form.pdf"), default)).Pages.Count, "and for a path:");
#pragma warning restore xUnit1051
        await Assert.ThrowsAsync<PdfPasswordException>(() => PdfDocument.OpenAsync(Asset("enc-aes256.pdf"), new()));
        True((await PdfDocument.OpenAsync(Asset("enc-aes256.pdf"), new PdfOpenOptions { Password = "owner" }, TestContext.Current.CancellationToken)).Security.HasOwnerAccess, "options written out");
    }

    /// <summary>What the guide warns of: a program that writes down the value of every field writes these down too.</summary>
    [Theory]
    [InlineData("a password field", 1 << 13, 4)]
    [InlineData("a hidden field", 0, 2)]
    public static void TheFieldsOfAFormHoldTheValuesThatThePageDoesNotShow(string what, int fieldFlags, int placeFlags)
    {
        var made = PdfDocument.Open(Asset("form.pdf"));
        var field = made.Form!["name"];
        field.SetValue("secret");
        field.Dictionary["Ff"] = new PdfNumber(fieldFlags);
        field.Dictionary["F"] = new PdfNumber(placeFlags);
        Equal("secret", PdfDocument.Open(made.ToArray()).Form!.Fields.Single(one => one.Name == "name").Value, what + ":");
    }

    /// <summary>A program often has the password in a variable that is null when there is none.</summary>
    [Fact]
    public static async Task ANullPasswordIsNoPassword()
    {
        var cancel = TestContext.Current.CancellationToken;
        string? none = null;
        var ways = new (string Name, Func<string, Task<PdfDocument>> Open)[]
        {
            ("a path", path => Task.FromResult(PdfDocument.Open(path, none))),
            ("a stream", path => Task.FromResult(PdfDocument.Open(new MemoryStream(File.ReadAllBytes(path)), none))),
            ("bytes", path => Task.FromResult(PdfDocument.Open(File.ReadAllBytes(path), none))),
            ("options", path => Task.FromResult(PdfDocument.Open(path, new PdfOpenOptions { Password = none }))),
            ("a path, asynchronously", path => PdfDocument.OpenAsync(path, none, cancel)),
            ("a stream, asynchronously", path => PdfDocument.OpenAsync(new MemoryStream(File.ReadAllBytes(path)), none, cancel)),
        };
        // One that anybody opens for reading: it has a user password that is empty.
        var open = PdfDocument.Open(Asset("form.pdf"));
        open.Security.Encrypt("", "owner", PdfPermissions.Print);
        string forAll = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".pdf");
        open.Save(forAll);
        try
        {
            string asked = Assert.Throws<PdfPasswordException>(() => PdfDocument.Open(Asset("enc-aes256.pdf"))).Message;
            foreach (var (name, way) in ways)
            {
                Equal(3, (await way(Asset("form.pdf"))).Form!.Fields.Count, name + ", a file without a password:");
                var read = await way(forAll);
                True(read.Security.WasEncrypted && !read.Security.HasOwnerAccess, name + ": a file that anybody opens is open for reading, and no more");
                Equal(asked, (await Assert.ThrowsAsync<PdfPasswordException>(() => way(Asset("enc-aes256.pdf")))).Message, name + ", a file that needs one:");
            }
        }
        finally { File.Delete(forAll); }
        Equal("", new PdfOpenOptions { Password = none }.Password);
    }

    [Theory]
    [InlineData("enc-rc4.pdf")]
    [InlineData("enc-aes128.pdf")]
    [InlineData("enc-aes256.pdf")]
    public static void FilesSavedAtDifferentTimesDifferInLengthOnlyByTheirDates(string name)
    {
        // Point 5 of NUXPDF-77. Pages imported from a protected file and saved on several threads gave files a
        // few bytes apart in length. Neither the threads nor the keys do that: the date of the save does. It is
        // written into the document information, which is compressed with the other objects, and other digits
        // compress to a byte or two more or less. With the dates given, every save is as long as every other.
        byte[] source = File.ReadAllBytes(Asset(name));
        byte[] Saved(DateTimeOffset at, bool protect)
        {
            var into = new PdfDocument();
            into.ImportPages(PdfDocument.Open(source, "owner"));
            into.Info.CreationDate = at;
            into.Info.ModificationDate = at;
            if (protect) into.Security.Encrypt("user", "owner", PdfPermissions.Print); else into.Security.RemoveEncryption();
            return into.ToArray();
        }
        var day = new DateTimeOffset(2026, 12, 13, 15, 35, 31, TimeSpan.FromHours(-5));
        foreach (bool protect in new[] { false, true })
        {
            var files = new byte[24][];
            Parallel.For(0, files.Length, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i => files[i] = Saved(day, protect));
            byte[] alone = TestOutput.Record(Saved(day, protect), protect ? "owner" : null);
            foreach (byte[] file in files) Equal(alone.Length, file.Length, $"{name}, protected {protect}: the length of a file saved beside others, against one saved alone:");
            // Without protection nothing but the file identifier is left to differ, which is made anew for each save.
            if (!protect)
                foreach (byte[] file in files)
                    Equal(WithoutIdentifier(alone), WithoutIdentifier(file), $"{name}: a file saved beside others, against one saved alone:");
        }

        // And the dates do change what is in the file: over a minute of saves, second by second, not every one
        // compresses to the same bytes.
        var contents = Enumerable.Range(0, 60).Select(second => WithoutIdentifier(Saved(day.AddSeconds(second), protect: false))).Distinct().Count();
        Equal(60, contents, "each second gives a file of its own:");
    }

    private static string WithoutIdentifier(byte[] file) => Regex.Replace(Encoding.Latin1.GetString(file), @"/ID\s*\[[^\]]*\]", "/ID []");

    [Fact]
    public static void DamagedCrossReferenceTableIsRebuilt()
    {
        var doc = new PdfDocument();
        doc.AddPage().Graphics.DrawString("Recover me", new PdfFont(PdfFontFace.Helvetica, 12), PdfColor.Black, 50, 50);
        var bytes = doc.ToArray();
        var text = Encoding.Latin1.GetString(bytes);
        int sx = text.LastIndexOf("startxref", StringComparison.Ordinal);
        var broken = Encoding.Latin1.GetBytes(text[..sx] + "startxref\n7\n%%EOF\n"); // points at garbage
        var back = PdfDocument.Open(broken);
        Equal(1, back.Pages.Count);
        True(ContentOf(back.Pages[0]).Contains("(Recover me)"), "content recovered");
        Throws<PdfFormatException>(() => PdfDocument.Open(Encoding.ASCII.GetBytes("this is not a pdf")));
    }

    [Fact]
    public static void ParserHandlesTrickySyntax()
    {
        var p = new PdfParser(Encoding.Latin1.GetBytes("<< /A#20B (a\\(b\\)\\101\\\n c) /N [1 -2.5 +3 .5 4.] /H <48 65 6C6C 6F> /T true /Z null %c\n /D << /X 12 >> >>"), null);
        var d = (PdfDictionary)p.ParseObject();
        Equal("a(b)A c", d.GetText("A B"));
        var n = d.GetArray("N")!;
        Near(-2.5, n.Number(1)); Near(0.5, n.Number(3)); Near(4, n.Number(4));
        Equal("Hello", d.GetText("H"));
        Equal(12, d.GetDict("D")!.GetInt("X"));
        True(d.Get("Z") is null, "null reads as missing");
        Equal("café 中", PdfString.FromText("café 中").ToText());
    }

    [Fact]
    public static void NumbersFromExistingFilesKeepTheirPrecision()
    {
        var doc = new PdfDocument();
        doc.AddPage();
        doc.Catalog["Probe"] = new PdfArray(0.00001234, 123456.789012, -0.5, 3);
        var probe = RoundTrip(RoundTrip(doc)).Catalog.GetArray("Probe")!;
        Equal(0.00001234, probe.Number(0));
        Equal(123456.789012, probe.Number(1));
        Equal(-0.5, probe.Number(2));
    }

    [Fact]
    public static void HostileInputIsRejectedWithoutCrashing()
    {
        // Nesting deep enough to overflow the stack if it were followed.
        var deep = Encoding.ASCII.GetBytes(new string('[', 100_000) + new string(']', 100_000));
        Throws<PdfFormatException>(() => new PdfParser(deep, null).ParseObject());

        string raw = "%PDF-1.4\n1 0 obj <</Type /Catalog /Pages 2 0 R /X 4 0 R>> endobj\n" +
                     "2 0 obj <</Type /Pages /Kids [3 0 R 2 0 R] /Count 2>> endobj\n" +          // the tree contains itself
                     "3 0 obj <</Type /Page /Parent 2 0 R /MediaBox [0 0 100 100]>> endobj\n" +
                     "4 0 obj " + new string('[', 5000) + new string(']', 5000) + " endobj\n" +
                     "5 0 obj <</Type /ObjStm /N 2147483647 /First 10 /Length 4>> stream\nabcd\nendstream endobj\n" +
                     "trailer <</Root 1 0 R>>\n";                                                 // no cross-reference table at all
        var doc = PdfDocument.Open(Encoding.ASCII.GetBytes(raw));
        Equal(1, doc.Pages.Count, "a cyclic page tree is walked once");
        Equal(1, PdfDocument.Open(doc.ToArray()).Pages.Count, "the damaged file can still be re-saved");

        // A small stream that expands enormously must not be inflated without bound.
        var bomb = Filters.Deflate(new byte[20_000_000]);
        True(bomb.Length < 100_000, "test data compresses well");
        Throws<PdfFormatException>(() => Filters.Inflate(bomb, limit: 1_000_000));

        Throws<PdfNotSupportedException>(() => PdfFontFace.FromBytes(new byte[64]));
        var font = File.ReadAllBytes(Asset("DejaVuSubset.ttc"));
        Throws<PdfNotSupportedException>(() => PdfFontFace.FromBytes(font[..(font.Length / 3)]));
        var png = File.ReadAllBytes(Asset("logo.png"));
        Throws<PdfNotSupportedException>(() => PdfImage.FromBytes(png[..40]));
    }

    [Fact]
    public static async Task DamagedFilesOnlyThrowDocumentedExceptions()
    {
        // A short, repeatable fuzz run. tools/PdfFuzzer makes the long one, with the same damage and the same checks:
        //   dotnet run --project tools/PdfFuzzer -c Release -- 200000 1
        // Every asset is damaged in every way DamagedPdfs knows, and each damaged copy is opened, read, changed,
        // copied, saved and opened again, in the default mode and in strict mode. An exception that is not
        // documented is not caught by that, and fails the test under the number of its case.
        const int Cases = 640;
        var assets = Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "assets"), "*.pdf").OrderBy(f => f, StringComparer.Ordinal)
            .Select(f => (Name: Path.GetFileName(f), Data: File.ReadAllBytes(f), Password: Path.GetFileName(f).StartsWith("enc-") ? "owner" : "")).ToArray();
        True(assets.Length >= 8, "the assets are there");
        int clean = 0, repaired = 0, refused = 0, strictRefused = 0, reopened = 0;
        var failures = new System.Collections.Concurrent.ConcurrentBag<string>();
        var cancel = TestContext.Current.CancellationToken;
        var run = Task.Run(() => Parallel.For(0, Cases, index =>
        {
            // Each case has its own generator, so a case is the same file whatever the others did.
            var rng = new Random(20261124 + index * 7919);
            var (name, original, password) = assets[index % assets.Length];
            var data = DamagedPdfs.Damage(original, rng);
            if (rng.Next(4) == 0) data = DamagedPdfs.Damage(data, rng);
            int variant = rng.Next(4);
            try
            {
                var lenient = DamagedPdfs.Exercise(data, password, strict: false, variant);
                var strict = DamagedPdfs.Exercise(data, password, strict: true, variant);
                if (lenient.Refused != null) Interlocked.Increment(ref refused);
                else if (lenient.Warnings.Count > 0) Interlocked.Increment(ref repaired);
                else Interlocked.Increment(ref clean);
                if (lenient.Reopened) Interlocked.Increment(ref reopened);
                if (strict.Refused != null) Interlocked.Increment(ref strictRefused);
                if (DamagedPdfs.Disagreement(lenient, strict) is { } disagreement) failures.Add($"case {index} ({name}): {disagreement}");
            }
            catch (Exception e) { failures.Add($"case {index} ({name}): {e}"); }
        }), cancel);
        True(await Task.WhenAny(run, Task.Delay(TimeSpan.FromMinutes(3), cancel)) == run, "every damaged file is dealt with in the end: none makes the library hang");
        await run;
        True(failures.IsEmpty, $"{failures.Count} of {Cases} damaged files met an exception that is not documented, or were treated differently by the two modes. The first:\n{failures.OrderBy(f => f, StringComparer.Ordinal).FirstOrDefault()}");
        True(clean > 20 && repaired > 150 && refused > 50, $"every outcome occurs (read without a warning {clean}, repaired {repaired}, refused {refused})");
        True(reopened > 150, $"what was saved is opened again ({reopened})");
        True(strictRefused >= repaired + refused, $"strict mode refuses what the default mode repairs or refuses ({strictRefused} of {repaired + refused})");
    }

    [Fact]
    public static void ReaderCopesWithCommonFileDefects()
    {
        var source = new PdfDocument { CompressObjects = false };
        source.Info.Title = "Old title";
        source.AddPage().Graphics.DrawString("Body", new PdfFont(PdfFontFace.Helvetica, 12), PdfColor.Black, 50, 50);
        var bytes = source.ToArray();
        string text = Encoding.Latin1.GetString(bytes);

        // Junk before the header and padding after the end shift every offset in the file.
        var shifted = Encoding.Latin1.GetBytes("HTTP/1.1 200 OK\r\n\r\n" + text + new string('\0', 3000));
        var doc = PdfDocument.Open(shifted);
        Equal(1, doc.Pages.Count); Equal("Old title", doc.Info.Title);
        True(ContentOf(doc.Pages[0]).Contains("(Body)"), "content readable despite shifted offsets");

        // A cross-reference entry with an absurd offset.
        int xref = text.LastIndexOf("\nxref\n", StringComparison.Ordinal);
        int firstEntry = text.IndexOf(" 00000 n ", xref, StringComparison.Ordinal) - 10;
        var absurd = Encoding.Latin1.GetBytes(text[..firstEntry] + "9999999999" + text[(firstEntry + 10)..]);
        Equal("Old title", PdfDocument.Open(absurd).Info.Title, "bad offset is repaired");

        // An incremental update: a newer version of the info dictionary appended to the file.
        var info = System.Text.RegularExpressions.Regex.Match(text, @"/Info (\d+) 0 R");
        var root = System.Text.RegularExpressions.Regex.Match(text, @"/Root (\d+) 0 R");
        var size = System.Text.RegularExpressions.Regex.Match(text, @"/Size (\d+)");
        int oldXref = int.Parse(text[(text.LastIndexOf("startxref", StringComparison.Ordinal) + 10)..].Split('\n')[0]);
        string update = $"{info.Groups[1].Value} 0 obj\n<</Title (New title)>>\nendobj\n";
        int newXref = text.Length + update.Length;
        update += $"xref\n{info.Groups[1].Value} 1\n{text.Length:D10} 00000 n \ntrailer\n<</Size {size.Groups[1].Value} /Root {root.Groups[1].Value} 0 R /Info {info.Groups[1].Value} 0 R /Prev {oldXref}>>\nstartxref\n{newXref}\n%%EOF\n";
        var updated = PdfDocument.Open(Encoding.Latin1.GetBytes(text + update));
        Equal("New title", updated.Info.Title, "the newest version of an object wins");
        Equal(1, updated.Pages.Count);

        // A hand-written file with many small defects at once.
        string odd = "%PDF-1.4\n" +
            "1 0 obj <</Type /Catalog /Pages 2 0 R>> endobj\n" +
            "2 0 obj <</Type /Pages /Count 99 /Kids [3 0 R null 7 4 0 R 9 0 R 5 0 R]>> endobj\n" +   // wrong count, null, a number, a missing object
            "3 0 obj <</Parent 2 0 R /MediaBox [500 700 100 100] /Contents 6 0 R / 5>>\n" +          // no /Type, reversed box, empty key, no endobj
            "4 0 obj <</Type /Page /Parent 2 0 R /Contents 99 0 R>> endobj\n" +                     // no page size, content missing
            "5 0 obj <</Type /Pages /Kids [8 0 R] /MediaBox [0 0 200 300] /Rotate 90>> endobj\n" +  // inherited box and rotation
            "6 0 obj <</Length 3>> stream\nBT (wrong length) Tj ET\nendstream endobj\n" +
            "8 0 obj <</Type /Page /Parent 5 0 R>> endobj\n" +
            "trailer <</Root 1 0 R>>\n";
        var repaired = PdfDocument.Open(Encoding.ASCII.GetBytes(odd));
        Equal(3, repaired.Pages.Count, "pages found despite a broken tree");
        Near(400, repaired.Pages[0].Width); Near(600, repaired.Pages[0].Height);
        True(ContentOf(repaired.Pages[0]).Contains("(wrong length)"), "stream with a wrong /Length is read up to endstream");
        Near(612, repaired.Pages[1].Width, "missing page size falls back to Letter");
        Near(300, repaired.Pages[2].Width, "inherited size, rotated"); Equal(90, repaired.Pages[2].Rotation);
        foreach (var p in repaired.Pages) { using var g = p.CreateGraphics(); g.DrawString("ok", new PdfFont(PdfFontFace.Helvetica, 8), PdfColor.Black, 5, 10); }
        Equal(3, RoundTrip(repaired).Pages.Count, "and the result can be saved");
    }

    [Fact]
    public static void APageThatDoesNotSayItIsOneOrHasNoResourcesIsSavedSayingBoth()
    {
        // Both are required of a page. The first page leaves out what it is, the second its resources.
        var file = RawPdf.Build("/Root 1 0 R",
            "<</Type /Catalog /Pages 2 0 R>>",
            "<</Type /Pages /Kids [3 0 R 4 0 R] /Count 2>>",
            "<</Parent 2 0 R /MediaBox [0 0 200 300] /Resources <</ProcSet [/PDF]>>>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 300]>>");
        var doc = PdfDocument.Open(file);
        Equal(2, doc.Pages.Count);
        Equal(0, doc.Warnings.Count, "neither is reported:");
        string saved = PageTests.SavedInTheClear(doc);
        Equal(2, System.Text.RegularExpressions.Regex.Matches(saved, @"/Type\s*/Page(?![A-Za-z])").Count, "pages that say they are one, in " + saved);
        Equal(2, System.Text.RegularExpressions.Regex.Matches(saved, @"/Resources\s*<<").Count, "pages with resources, in " + saved);
        var pages = PdfDocument.Open(Encoding.Latin1.GetBytes(saved)).Pages;
        Equal("PDF", ((PdfName)pages[0].Dictionary.GetDict("Resources")!.GetArray("ProcSet")!.Items[0]).Value, "resources that a page has stay");
        foreach (var page in doc.Pages)
        {
            Equal("Page", page.Dictionary.GetName("Type"));
            True(page.Dictionary.Get("Resources") is PdfDictionary, "each page has resources once the file is opened");
        }
    }

    /// <summary>
    /// Pages whose resources are a number, an array, a reference to an object the file does not have, and null, under
    /// a group of pages with resources of its own when <paramref name="inherited"/> is set. Each page shows text in the
    /// font that the group's resources name F1.
    /// </summary>
    private static byte[] PagesWithResourcesThatAreNone(bool inherited)
    {
        string content = RawPdf.Stream("", Encoding.Latin1.GetBytes("BT /F1 12 Tf 10 10 Td (Shown) Tj ET"));
        string Page(string resources) => $"<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 300] /Resources {resources} /Contents 7 0 R>>";
        return RawPdf.Build("/Root 1 0 R",
            "<</Type /Catalog /Pages 2 0 R>>",
            $"<</Type /Pages /Kids [3 0 R 4 0 R 5 0 R 6 0 R] /Count 4{(inherited ? " /Resources <</Font <</F1 8 0 R>>>>" : "")}>>",
            Page("12"), Page("[/PDF]"), Page("99 0 R"), Page("null"),
            content,
            "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica>>");
    }

    [Theory]
    [InlineData("opened and saved")]
    [InlineData("opened, drawn on and saved")]
    [InlineData("imported")]
    public static void ResourcesOfAPageThatAreNotADictionaryAreNoneAndThoseAboveApply(string how)
    {
        foreach (bool inherited in new[] { true, false })
        {
            var doc = PdfDocument.Open(PagesWithResourcesThatAreNone(inherited));
            Equal(4, doc.Pages.Count);
            if (how == "imported")
            {
                var target = new PdfDocument();
                target.ImportPages(doc);
                doc = target;
            }
            if (how == "opened, drawn on and saved")
                foreach (var page in doc.Pages) page.Graphics.DrawString("Added", new PdfFont(PdfFontFace.Courier, 8), PdfColor.Black, 10, 50);
            // Without resources above, the text names a font that is nowhere, so the file is not kept for the checker.
            var back = inherited ? RoundTrip(doc) : PdfDocument.Open(doc.ToArray(), new PdfOpenOptions { Strict = true });
            for (int i = 0; i < 4; i++)
            {
                string what = $"{how}, {(inherited ? "under resources" : "with none above")}, page {i + 1}:";
                var resources = back.Pages[i].Dictionary.Get("Resources") as PdfDictionary;
                True(resources is not null, what + " its resources are a dictionary");
                var font = resources!.GetDict("Font")?.GetDict("F1");
                True(inherited ? font?.GetName("BaseFont") == "Helvetica" : font is null, what + " the font of the group is " + (inherited ? "there" : "not there"));
                if (how == "opened, drawn on and saved")
                    True(resources.GetDict("Font")!.Entries.Values.Any(f => f.Resolve() is PdfDictionary d && d.GetName("BaseFont") == "Courier"), what + " the font drawn with is there");
                else if (!inherited) Equal(0, resources.Entries.Count, what + " entries of its empty resources");
            }
        }
    }

    [Theory]
    [InlineData("opened and saved")]
    [InlineData("opened, drawn on and saved")]
    [InlineData("imported")]
    public static void ResourcesOfAPageThatAreAStreamAreItsDictionary(string how)
    {
        string content = RawPdf.Stream("", Encoding.Latin1.GetBytes("BT /F1 12 Tf 10 10 Td (Shown) Tj ET"));
        var doc = PdfDocument.Open(RawPdf.Build("/Root 1 0 R",
            "<</Type /Catalog /Pages 2 0 R>>",
            "<</Type /Pages /Kids [3 0 R] /Count 1 /Resources <</Font <</F9 5 0 R>>>>>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 300] /Resources 6 0 R /Contents 4 0 R>>",
            content,
            "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica>>",
            RawPdf.Stream(" /Font <</F1 5 0 R>>", "xyz"u8.ToArray())));
        if (how == "imported")
        {
            var target = new PdfDocument();
            target.ImportPages(doc);
            doc = target;
        }
        if (how == "opened, drawn on and saved")
            doc.Pages[0].Graphics.DrawString("Added", new PdfFont(PdfFontFace.Courier, 8), PdfColor.Black, 10, 50);
        var back = RoundTrip(doc);
        var resources = back.Pages[0].Dictionary.GetDict("Resources");
        Equal("Helvetica", resources?.GetDict("Font")?.GetDict("F1")?.GetName("BaseFont"));
        True(resources!.GetDict("Font")!.GetDict("F9") is null, how + ": the resources of the page are its own, not those above");
        True(!resources.ContainsKey("Length"),how + ": what made them a stream is gone");
    }

    private sealed class ForwardOnly : Stream
    {
        private readonly Stream _inner;
        private readonly bool _write;
        public ForwardOnly(Stream inner, bool write) { _inner = inner; _write = write; }
        public override bool CanRead => !_write;
        public override bool CanSeek => false;
        public override bool CanWrite => _write;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() => _inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, Math.Min(count, 100));
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => _inner.Write(buffer, offset, count);
    }

    [Fact]
    public static void NonSeekableStreamsWork()
    {
        // Typical of HTTP request and response bodies.
        using var input = new ForwardOnly(File.OpenRead(Asset("form.pdf")), write: false);
        var doc = PdfDocument.Open(input);
        var sink = new MemoryStream();
        using (var output = new ForwardOnly(sink, write: true)) doc.Save(output);
        Equal(2, PdfDocument.Open(sink.ToArray()).Pages.Count);
        using var imageStream = new ForwardOnly(File.OpenRead(Asset("logo.png")), write: false);
        Equal(240, PdfImage.FromStream(imageStream).PixelWidth);
    }

    // ---- from the code review; a test with a KnownDefect trait starts to fail when its ticket is fixed ----

    // The review's sample. Two fonts whose resource names hold one byte above 127: one written as it is (0xE9),
    // one escaped (#E8).
    private const string TwoFontSample = "%PDF-1.4\n1 0 obj <</Type /Catalog /Pages 2 0 R>> endobj\n2 0 obj <</Type /Pages /Kids [3 0 R] /Count 1>> endobj\n" +
            "3 0 obj <</Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Resources <</Font <</F\u00E9 5 0 R /F#E8 6 0 R>>>> /Contents 4 0 R>> endobj\n" +
            "4 0 obj <</Length 43>> stream\nBT /F\u00E9 12 Tf (one) Tj /F\u00E8 12 Tf (two) Tj ET\nendstream endobj\n" +
            "5 0 obj <</Type /Font /Subtype /Type1 /BaseFont /Helvetica>> endobj\n" +
            "6 0 obj <</Type /Font /Subtype /Type1 /BaseFont /Courier>> endobj\ntrailer <</Root 1 0 R>>\n";

    [Fact]
    public static void NamesThatAreNotUtf8SurviveOpenAndSave()
    {
        const string raw = TwoFontSample;
        var doc = PdfDocument.Open(Encoding.Latin1.GetBytes(raw));
        int fontsAfterOpen = doc.Pages[0].Dictionary.GetDict("Resources")!.GetDict("Font")!.Entries.Count;
        doc.CompressObjects = false;
        byte[] bytes = doc.ToArray();
        string content = ContentOf(PdfDocument.Open(bytes).Pages[0]), saved = Encoding.Latin1.GetString(bytes);
        True(content.Contains("/F\u00E9 12 Tf") && content.Contains("/F\u00E8 12 Tf"), "the page content still asks for both fonts by their original names");
        // A font name followed by the reference to its font, wherever the writer puts the font dictionary (inside
        // the page or as an object of its own). The #xx escapes are resolved first, so either spelling of the same
        // bytes is accepted.
        static string Unescaped(string file) => Regex.Replace(file, "#([0-9A-Fa-f]{2})", m => ((char)Convert.ToInt32(m.Groups[1].Value, 16)).ToString());
        const string firstName = "/F\u00E9\\s+\\d+\\s+\\d+\\s+R", secondName = "/F\u00E8\\s+\\d+\\s+\\d+\\s+R";
        True(Regex.IsMatch(Unescaped(raw), firstName) && Regex.IsMatch(Unescaped(raw), secondName), "both patterns find their name in the file as it was before it was opened");
        string written = Unescaped(saved);

        // Until NUXPDF-22 both names decoded to the same replacement character: one font was lost, the other renamed.
        Assert.Equal(2, fontsAfterOpen);
        Assert.Matches(firstName, written);
        Assert.Matches(secondName, written);
    }

    [Fact]
    public static void AnIndependentReaderFindsBothFontsOfTheSavedFile()
    {
        var doc = PdfDocument.Open(Encoding.Latin1.GetBytes(TwoFontSample));
        doc.CompressObjects = false;
        byte[] saved = doc.ToArray();
        var reading = IndependentReader.Read(saved);

        // How this reader says that a font is missing is taken from the reader, not from memory: the control is
        // the same saved file with its content asking for a font the page does not have.
        static bool SaysAFontIsMissing(string messages) => messages.Split('\n').Any(line =>
            line.Contains("font", StringComparison.OrdinalIgnoreCase) &&
            new[] { "not found", "unknown", "no current", "no font" }.Any(phrase => line.Contains(phrase, StringComparison.OrdinalIgnoreCase)));
        string file = Encoding.Latin1.GetString(saved);
        True(file.Contains("/F\u00E8 12 Tf"), "the saved content names the second font as the original did");
        var control = IndependentReader.Read(Encoding.Latin1.GetBytes(file.Replace("/F\u00E8 12 Tf", "/Zz 12 Tf")));
        True(SaysAFontIsMissing(control.Messages), $"{IndependentReader.Name} says so when a font is missing. It printed: {control.Messages}");

        True(!SaysAFontIsMissing(reading.Messages), $"{IndependentReader.Name} finds both fonts in the saved file. It printed: {reading.Messages}");
        True(reading.Text.Contains("one") && reading.Text.Contains("two"), $"{IndependentReader.Name} reads the text drawn in both fonts. It gave: {reading.Text}");
    }

    /// <summary>A one-page file whose font is named with the given bytes, in the page's resources and in its content.</summary>
    private static byte[] PageWithFontNamed(byte[] name, bool escaped)
    {
        // In a dictionary a name may hold any byte as #xx. In page content this file writes the bytes as they are.
        string inDictionary = escaped
            ? string.Concat(name.Select(b => "#" + b.ToString("X2")))
            : Encoding.Latin1.GetString(name);
        string content = "BT /" + Encoding.Latin1.GetString(name) + " 12 Tf 20 100 Td (kept) Tj ET";
        string raw = "%PDF-1.4\n1 0 obj <</Type /Catalog /Pages 2 0 R>> endobj\n2 0 obj <</Type /Pages /Kids [3 0 R] /Count 1>> endobj\n" +
            "3 0 obj <</Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Resources <</Font <</" + inDictionary + " 5 0 R>>>> /Contents 4 0 R>> endobj\n" +
            "4 0 obj <</Length " + content.Length + ">> stream\n" + content + "\nendstream endobj\n" +
            "5 0 obj <</Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding>> endobj\ntrailer <</Root 1 0 R>>\n";
        return Encoding.Latin1.GetBytes(raw);
    }

    /// <summary>The names of a page's fonts as the bytes a saved file holds, with #xx escapes resolved.</summary>
    private static List<byte[]> FontNamesIn(byte[] pdf)
    {
        var fonts = PdfDocument.Open(pdf).Pages[0].Dictionary.GetDict("Resources")!.GetDict("Font")!;
        return fonts.Entries.Keys.Select(NuxPdf.Objects.NameText.Encode).ToList();
    }

    public static TheoryData<string, byte[]> NamesInOtherEncodings() => new()
    {
        // What "Fé", "フォント" and "字体" are in the encodings older producers wrote names in. None is valid UTF-8.
        { "Latin-1", new byte[] { 0x46, 0xE9 } },
        { "Windows-1252 with a byte that Latin-1 has no letter for", new byte[] { 0x46, 0x80, 0x99 } },
        { "Shift-JIS", new byte[] { 0x83, 0x74, 0x83, 0x48, 0x83, 0x93, 0x83, 0x67 } },
        { "GBK", new byte[] { 0xD7, 0xD6, 0xCC, 0xE5 } },
        { "UTF-8 cut off in the middle of a character", new byte[] { 0x46, 0xE5, 0xAD } },
        { "UTF-8, which is what the standard asks for", new byte[] { 0x46, 0xC3, 0xA9, 0xE5, 0xAD, 0x97 } },
    };

    [Theory]
    [MemberData(nameof(NamesInOtherEncodings))]
    public static void AFontNameInAnyEncodingIsSavedWithTheBytesItHad(string encoding, byte[] name)
    {
        foreach (bool escaped in new[] { false, true })
        {
            byte[] original = PageWithFontNamed(name, escaped);
            Equal(Convert.ToHexString(name), Convert.ToHexString(FontNamesIn(original).Single()));

            var doc = PdfDocument.Open(original);
            doc.CompressObjects = false;
            byte[] saved = doc.ToArray();

            Equal(Convert.ToHexString(name), Convert.ToHexString(FontNamesIn(saved).Single()));
            // A control, not a check of the fix: the page content is never rewritten, so it asks for the font by
            // these bytes before and after. It is here to show that the two sides still agree.
            string content = ContentOf(PdfDocument.Open(saved).Pages[0]);
            True(content.Contains("/" + Encoding.Latin1.GetString(name) + " 12 Tf"), $"{encoding}: the content still names the font the same way");
        }
    }

    [Fact]
    public static void EveryByteSurvivesInAName()
    {
        // The property the fix rests on: bytes to text and back gives the same bytes, whatever they are.
        var random = new Random(22);
        var bytes = new byte[1];
        for (int value = 0; value < 256; value++)
        {
            bytes[0] = (byte)value;
            Equal(Convert.ToHexString(bytes), Convert.ToHexString(NuxPdf.Objects.NameText.Encode(NuxPdf.Objects.NameText.Decode(bytes))));
        }
        for (int round = 0; round < 20000; round++)
        {
            var name = new byte[random.Next(1, 12)];
            random.NextBytes(name);
            // Half the rounds are mostly ASCII and UTF-8 with a little damage, which is what real names look like.
            if (round % 2 == 0)
            {
                var valid = Encoding.UTF8.GetBytes("F\u00E9\u5B57\uD83D\uDE00x");
                name = valid.ToArray();
                name[random.Next(name.Length)] = (byte)random.Next(256);
            }
            Equal(Convert.ToHexString(name), Convert.ToHexString(NuxPdf.Objects.NameText.Encode(NuxPdf.Objects.NameText.Decode(name))));
        }
    }

    [Fact]
    public static void ANameIsWrittenIntoPageContentAsTheSameName()
    {
        // Page content the library writes is built as text. A name goes into it in escaped form, so that the
        // bytes are the ones the page's resources have, whatever they are.
        Equal("/Helv", PdfName.Token("Helv"));
        Equal("/F#E9", PdfName.Token(NameText.Decode(new byte[] { 0x46, 0xE9 })));
        Equal("/F#C3#A9", PdfName.Token("F\u00E9"));
        Equal("/A#20B#23#2F", PdfName.Token("A B#/"));

        // A page that already lists a font under such a name: drawing with that font again uses the name.
        var doc = new PdfDocument();
        var page = doc.AddPage();
        var font = new PdfFont(PdfFontFace.Helvetica, 12);
        page.Graphics.DrawString("first", font, PdfColor.Black, 20, 20);
        doc.FlushGraphics();
        var fonts = page.Dictionary.GetDict("Resources")!.GetDict("Font")!;
        string given = fonts.Entries.Keys.Single(), odd = NameText.Decode(new byte[] { 0x83, 0x74, 0xE9 });
        fonts.Entries[odd] = fonts.Entries[given];
        fonts.Entries.Remove(given);
        page.ResourceNames.Clear();
        using (var again = page.CreateGraphics(PdfContentLayer.Over)) again.DrawString("second", font, PdfColor.Black, 20, 40);

        var saved = PdfDocument.Open(doc.ToArray()).Pages[0];
        Equal("8374E9", Convert.ToHexString(NameText.Encode(saved.Dictionary.GetDict("Resources")!.GetDict("Font")!.Entries.Keys.Single())));
        True(ContentOf(saved).Contains("/#83t#E9 12 Tf"), "the new content asks for the font by the name the page has it under");
    }

    [Fact]
    public static void NamesThatAreUtf8ReadAsText()
    {
        // The other half: a name that is UTF-8 is still the text a developer expects, and plain names are untouched.
        Equal("F\u00E9\u5B57", NuxPdf.Objects.NameText.Decode(new byte[] { 0x46, 0xC3, 0xA9, 0xE5, 0xAD, 0x97 }));
        Equal("Helvetica", NuxPdf.Objects.NameText.Decode(Encoding.ASCII.GetBytes("Helvetica")));
        Equal("\uD83D\uDE00", NuxPdf.Objects.NameText.Decode(new byte[] { 0xF0, 0x9F, 0x98, 0x80 }));
        // Two names that differ only in a byte that is not UTF-8 stay two names.
        True(NuxPdf.Objects.NameText.Decode(new byte[] { 0x46, 0xE9 }) != NuxPdf.Objects.NameText.Decode(new byte[] { 0x46, 0xE8 }), "different bytes, different names");
    }

    [Fact]
    public static void PdfDocEncodedTextIsReadWithItsOwnCharacterTable()
    {
        // A title as other producers write it. In PDFDocEncoding 0x84 is a dash, 0x80 a bullet, 0x8D and 0x8E
        // curly quotes, 0xA0 the euro sign and 0x92 the trademark sign; Latin-1 has control characters there.
        // TextStringTests has the whole table and the other kinds of text string.
        string raw = "%PDF-1.4\n1 0 obj <</Type /Catalog /Pages 2 0 R>> endobj\n2 0 obj <</Type /Pages /Kids [3 0 R] /Count 1>> endobj\n" +
            "3 0 obj <</Type /Page /Parent 2 0 R /MediaBox [0 0 200 200]>> endobj\n" +
            "6 0 obj <</Title (Q1 \u0084 Plan \u0080 \u008DDraft\u008E \u00A0 5 \u0092)>> endobj\ntrailer <</Root 1 0 R /Info 6 0 R>>\n";
        string? title = PdfDocument.Open(Encoding.Latin1.GetBytes(raw)).Info.Title;
        Assert.Equal("Q1 \u2014 Plan \u2022 \u201CDraft\u201D \u20AC 5 \u2122", title);
    }

    [Fact]
    public static void ANullArgumentToOpenIsNotReportedAsADamagedPdf()
    {
        // The caller's mistake, not the file's. Until NUXPDF-27 the NullReferenceException inside the reader was
        // caught with the other "data errors" and came out as "The PDF is damaged and could not be read".
        // ArgumentNullException is what .NET callers expect for a null argument, so the exact type is asserted.
        // DamagedFileTests has the other overloads and arguments.
        Equal("data", Assert.Throws<ArgumentNullException>(() => PdfDocument.Open((byte[])null!)).ParamName);
    }

    [Fact]
    public static void LzwCompressedStreamsAreDecoded()
    {
        const string content = "BT /F1 12 Tf 20 100 Td (LZW text) Tj ET";
        // The simplest valid LZW data: the clear code, every byte as its own 9-bit code, then the end code.
        // (Codes stay 9 bits wide for the first 253 bytes, so no dictionary is needed to write them.)
        var bits = new LzwData.Bits();
        bits.Write(LzwData.Clear, 9);
        foreach (char c in content) bits.Write(c, 9);
        bits.Write(LzwData.End, 9);
        byte[] lzw = bits.ToArray();
        string raw = "%PDF-1.4\n1 0 obj <</Type /Catalog /Pages 2 0 R>> endobj\n2 0 obj <</Type /Pages /Kids [3 0 R] /Count 1>> endobj\n" +
            "3 0 obj <</Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Resources <</Font <</F1 5 0 R>>>> /Contents 4 0 R>> endobj\n" +
            $"4 0 obj <</Length {lzw.Length} /Filter /LZWDecode>> stream\n" + Encoding.Latin1.GetString(lzw) + "\nendstream endobj\n" +
            "5 0 obj <</Type /Font /Subtype /Type1 /BaseFont /Helvetica>> endobj\ntrailer <</Root 1 0 R>>\n";
        var stream = (PdfStream)PdfDocument.Open(Encoding.Latin1.GetBytes(raw)).Pages[0].Dictionary.Get("Contents")!;
        Equal("LZWDecode", stream.Dictionary.GetName("Filter"));

        // Until NUXPDF-29: NotSupportedException, "... is packed with the filter 'LZWDecode', which NuxPdf cannot unpack."
        Assert.Equal(content, Encoding.Latin1.GetString(stream.Decode()));
    }
}
