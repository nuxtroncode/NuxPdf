using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// NUXPDF-20. With <see cref="PdfDocument.Reproducible"/> on, the same document gives the same bytes: in one
/// process and in two, under another culture, a second and more apart. Without it, an opened file keeps its first
/// identifier and nothing else changes.
/// </summary>
public static class ReproducibleOutputTests
{
    /// <summary>Set in the process that saves every kind of document, which <see cref="EveryKindIsTheSameInTwoProcesses"/> starts: the folder to save to.</summary>
    private const string InChild = "NUXPDF_REPRODUCIBLE_CHILD";
    private static readonly TimeSpan MostTime = TimeSpan.FromSeconds(120);

    private static PdfDocument On(PdfDocument pdf) { pdf.Reproducible = true; return pdf; }

    private static void Fill(PdfDocument pdf)
    {
        foreach (var field in pdf.Form!.Fields)
        {
            if (field.IsReadOnly) continue;
            if (field.Type == PdfFieldType.Text) field.SetValue("Ada Lovelace");
            else if (field.Type == PdfFieldType.CheckBox) field.SetChecked(true);
            else if (field.Type == PdfFieldType.RadioGroup && field.States.Count > 0) field.SetValue(field.States[^1]);
        }
    }

    private static PdfDocument Drawn()
    {
        var pdf = new PdfDocument();
        var g = pdf.AddPage(PageSize.A4).Graphics;
        g.DrawString("Standard font, 1.5", new PdfFont(PdfFontFace.Helvetica, 12), PdfColor.Black, 50, 50);
        g.DrawString("Embedded: İstanbul ığ", new PdfFont(PdfFontFace.FromFile(Asset("DejaVuSans.ttf")), 12), PdfColor.Blue, 50, 80);
        g.DrawImage(PdfImage.FromFile(Asset("logo.png")), 50, 120, 120);
        return pdf;
    }

    /// <summary>Every kind of document and of saving, each saved with the option on.</summary>
    private static readonly (string Name, Func<string, Task<byte[]>> Save)[] Kinds =
    [
        ("drawn", _ => Task.FromResult(On(Drawn()).ToArray())),
        .. new[] { ReferenceDocuments.Labels, ReferenceDocuments.Report, ReferenceDocuments.Signatures, ReferenceDocuments.Listing, ReferenceDocuments.Form }.Select<string, (string, Func<string, Task<byte[]>>)>(name =>
            ("model-" + name, _ => Task.FromResult(On(ReferenceDocuments.Build(name).Render()).ToArray()))),
        ("model-without-object-streams", _ => { var pdf = On(ReferenceDocuments.Build(ReferenceDocuments.Report).Render()); pdf.CompressObjects = false; return Task.FromResult(pdf.ToArray()); }),
        ("untagged", _ => { var doc = ReferenceDocuments.Build(ReferenceDocuments.Listing); doc.Tagged = false; return Task.FromResult(On(doc.Render()).ToArray()); }),
        ("form-resaved", _ => Task.FromResult(On(PdfDocument.Open(Asset("form.pdf"))).ToArray())),
        ("form-filled", _ => { var pdf = On(PdfDocument.Open(Asset("form-objstm.pdf"))); Fill(pdf); return Task.FromResult(pdf.ToArray()); }),
        ("form-flattened", _ => { var pdf = On(PdfDocument.Open(Asset("form-multiline.pdf"))); Fill(pdf); pdf.Form!.Flatten(); return Task.FromResult(pdf.ToArray()); }),
        ("opened-and-changed", _ =>
        {
            var pdf = On(PdfDocument.Open(Asset("form.pdf")));
            pdf.Info.Title = "Changed";
            pdf.Pages[0].Graphics.DrawString("Stamped", new PdfFont(PdfFontFace.Courier, 9), PdfColor.Red, 20, 20);
            pdf.AddPage();
            return Task.FromResult(pdf.ToArray());
        }),
        ("opened-with-xmp", _ =>
        {
            var source = On(Drawn());
            source.Info.CreationDate = source.Info.ModificationDate = ReferenceDocuments.Date;
            var pdf = On(PdfDocument.Open(source.ToArray()));
            pdf.Info.Title = "A title in the XMP too";
            return Task.FromResult(pdf.ToArray());
        }),
        ("opened-saved-twice",_ => { var pdf = On(PdfDocument.Open(Asset("form-objstm.pdf"))); pdf.ToArray(); return Task.FromResult(pdf.ToArray()); }),
        ("merged", _ => Task.FromResult(On(PdfDocument.Merge(PdfDocument.Open(Asset("form.pdf")), ReferenceDocuments.Build(ReferenceDocuments.Labels).Render())).ToArray())),
        ("imported", _ =>
        {
            var pdf = On(ReferenceDocuments.Build(ReferenceDocuments.Signatures).Render());
            pdf.ImportPages(PdfDocument.Open(Asset("form-objstm.pdf")));
            pdf.ImportPages(PdfDocument.Open(Asset("enc-aes256.pdf"), "owner"));
            pdf.Security.RemoveEncryption();
            return Task.FromResult(pdf.ToArray());
        }),
        ("async-stream", async _ =>
        {
            using var stream = new MemoryStream();
            await On(ReferenceDocuments.Build(ReferenceDocuments.Report).Render()).SaveAsync(stream, TestContext.Current.CancellationToken);
            return stream.ToArray();
        }),
        ("async-file", async folder =>
        {
            string path = Path.Combine(folder, "async-file.tmp.pdf");
            await On(Drawn()).SaveAsync(path, TestContext.Current.CancellationToken);
            byte[] bytes = await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken);
            File.Delete(path);
            return bytes;
        }),
    ];

    private static async Task<Dictionary<string, byte[]>> SaveAll(string folder)
    {
        var saved = new Dictionary<string, byte[]>();
        foreach (var (name, save) in Kinds) saved[name] = await save(folder);
        return saved;
    }

    private static string NewFolder()
    {
        string folder = Path.Combine(Path.GetTempPath(), "nuxpdf-reproducible-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        return folder;
    }

    [Fact]
    public static async Task EveryKindIsTheSameInOneProcessSavedAgainAndMadeAgain()
    {
        string folder = NewFolder();
        try
        {
            var first = await SaveAll(folder);
            await Task.Delay(1100, TestContext.Current.CancellationToken);
            var second = await SaveAll(folder);
            foreach (var (name, bytes) in first)
            {
                Assert.True(bytes.AsSpan().SequenceEqual(second[name]), $"{name}: {ReferenceDocuments.FirstDifference(bytes, second[name])}");
                TestOutput.Record(bytes);
            }
        }
        finally { Directory.Delete(folder, true); }
    }

    /// <summary>
    /// The kinds are saved in a process of its own, under the culture tr-TR (and on Linux another time zone), and
    /// then here, more than a second later: the bytes are the same.
    /// </summary>
    [Fact]
    public static async Task EveryKindIsTheSameInTwoProcesses()
    {
        if (Environment.GetEnvironmentVariable(InChild) is { Length: > 0 } into)
        {
            CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("tr-TR");
            foreach (var (name, bytes) in await SaveAll(into)) await File.WriteAllBytesAsync(Path.Combine(into, name + ".pdf"), bytes, TestContext.Current.CancellationToken);
            return;
        }
        string folder = NewFolder();
        try
        {
            string assembly = typeof(ReproducibleOutputTests).Assembly.Location, host = Environment.ProcessPath!;
            bool viaDotnet = Path.GetFileNameWithoutExtension(host).Equals("dotnet", StringComparison.OrdinalIgnoreCase);
            var start = new ProcessStartInfo(host) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
            if (viaDotnet) { start.ArgumentList.Add("exec"); start.ArgumentList.Add(assembly); }
            foreach (string argument in new[] { "-method", $"{nameof(ReproducibleOutputTests)}.{nameof(EveryKindIsTheSameInTwoProcesses)}", "-noLogo", "-noColor" })
                start.ArgumentList.Add(argument);
            start.Environment[InChild] = folder;
            start.Environment["TZ"] = "Asia/Kathmandu";
            var watch = Stopwatch.StartNew();
            using var child = Process.Start(start)!;
            var output = child.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
            var errors = child.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
            bool ended = child.WaitForExit(MostTime);
            if (!ended) child.Kill(entireProcessTree: true);
            await child.WaitForExitAsync(TestContext.Current.CancellationToken);
            string said = await output + await errors;
            Assert.True(ended, $"the other process did not end in {MostTime.TotalSeconds} seconds and was stopped: {said}");
            Assert.True(child.ExitCode == 0 && said.Contains("Total: 1,") && said.Contains("Failed: 0"), "the other process ran the test, and it passed: " + said);
            if (watch.Elapsed < TimeSpan.FromSeconds(1.1)) await Task.Delay(TimeSpan.FromSeconds(1.1) - watch.Elapsed, TestContext.Current.CancellationToken);

            foreach (var (name, bytes) in await SaveAll(folder))
            {
                byte[] theirs = File.ReadAllBytes(Path.Combine(folder, name + ".pdf"));
                Assert.True(bytes.AsSpan().SequenceEqual(theirs), $"{name}: {ReferenceDocuments.FirstDifference(bytes, theirs)}");
            }
        }
        finally { Directory.Delete(folder, true); }
    }

    // ---- dates ------------------------------------------------------------------------------------------------------

    private static string Xmp(PdfDocument pdf) => Encoding.UTF8.GetString(Assert.IsType<PdfStream>(pdf.Catalog.Get("Metadata")).Decode());

    [Fact]
    public static void ANewDocumentIsSavedWithoutTheDatesNobodySetAndKeepsItsCreationDate()
    {
        var pdf = Drawn();
        var made = pdf.Info.CreationDate;
        byte[] saved = On(pdf).ToArray();
        var back = PdfDocument.Open(TestOutput.Record(saved), new PdfOpenOptions { Strict = true });
        Assert.Null(back.Info.CreationDate);
        Assert.Null(back.Info.ModificationDate);
        Assert.Equal("NuxPdf", back.Info.Producer);
        foreach (string property in new[] { "xmp:CreateDate", "xmp:ModifyDate", "xmp:MetadataDate" })
            Assert.DoesNotContain(property, Xmp(back));
        // Left out of the file, not of the document: saved without the option, it has the date it was made with.
        Assert.Equal(made, pdf.Info.CreationDate);
        pdf.Reproducible = false;
        var plain = PdfDocument.Open(pdf.ToArray());
        Assert.Equal(made, plain.Info.CreationDate);
        Assert.NotNull(plain.Info.ModificationDate);
        Assert.Contains("xmp:CreateDate", Xmp(plain));
        Assert.Contains("xmp:ModifyDate", Xmp(plain));
    }

    [Fact]
    public static void DatesThatWereSetAreWrittenInTheInformationAndInXmp()
    {
        var created = new DateTimeOffset(2025, 4, 5, 6, 7, 8, TimeSpan.FromHours(2));
        var changed = new DateTimeOffset(2026, 7, 8, 9, 10, 11, TimeSpan.FromHours(-3));
        var pdf = On(Drawn());
        pdf.Info.CreationDate = created;
        pdf.Info.ModificationDate = changed;
        var back = PdfDocument.Open(TestOutput.Record(pdf.ToArray()));
        Assert.Equal(created, back.Info.CreationDate);
        Assert.Equal(changed, back.Info.ModificationDate);
        Assert.Contains("2025-04-05T06:07:08+02:00", Xmp(back));
        Assert.Contains("2026-07-08T09:10:11-03:00", Xmp(back));
        // A creation date that is set to what it was still counts as set.
        var same = On(Drawn());
        same.Info.CreationDate = same.Info.CreationDate;
        Assert.NotNull(PdfDocument.Open(same.ToArray()).Info.CreationDate);
    }

    [Fact]
    public static void AnOpenedFileKeepsItsDatesInTheInformationAndInXmp()
    {
        var pdf = Drawn();
        pdf.Info.ModificationDate = ReferenceDocuments.Date;
        byte[] original = pdf.ToArray();
        var opened = PdfDocument.Open(original);
        var (created, xmp) = (opened.Info.CreationDate, Xmp(opened));
        opened.Pages[0].Graphics.DrawString("Changed", new PdfFont(PdfFontFace.Courier, 9), PdfColor.Red, 20, 20);
        var back = PdfDocument.Open(TestOutput.Record(On(opened).ToArray()));
        Assert.Equal(created, back.Info.CreationDate);
        Assert.Equal(ReferenceDocuments.Date, back.Info.ModificationDate);
        Assert.Equal(xmp, Xmp(back));
    }

    /// <summary>The five dates of a saved file: the two of the document information, as XMP writes them, and the three of the XMP, or "-".</summary>
    private static string Dates(byte[] pdf)
    {
        var doc = PdfDocument.Open(pdf);
        string xmp = doc.Catalog.Get("Metadata") is PdfStream s ? Encoding.UTF8.GetString(s.Decode()) : "";
        string Of(string name) => Regex.Match(xmp, $@"<xmp:{name}>([^<]*)<|xmp:{name}=""([^""]*)""") is { Success: true } m ? m.Groups[1].Value + m.Groups[2].Value : "-";
        static string Info(DateTimeOffset? d) => d is { } v ? v.ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture) : "-";
        return $"Info {Info(doc.Info.CreationDate)} {Info(doc.Info.ModificationDate)} | XMP {Of("CreateDate")} {Of("ModifyDate")} {Of("MetadataDate")}";
    }

    /// <summary>The document information and the XMP say the same dates.</summary>
    private static void AssertAgree(byte[] pdf, string what)
    {
        var d = Regex.Match(Dates(pdf), @"^Info (\S+) (\S+) \| XMP (\S+) (\S+) (\S+)$");
        Assert.True(d.Groups[1].Value == d.Groups[3].Value && d.Groups[2].Value == d.Groups[4].Value && d.Groups[4].Value == d.Groups[5].Value, $"{what}: {Dates(pdf)}");
    }

    /// <summary>The sources of the next test: a file with XMP and both dates, one with XMP and none, one without XMP.</summary>
    private static byte[] Source(string kind)
    {
        if (kind == "form") return File.ReadAllBytes(Asset("form.pdf"));
        if (kind is "odd" or "no-info")
        {
            // XMP dates written in another form than NuxPdf's, a later MetadataDate, and for one no document information.
            string packet = "<?xpacket begin=\"\" id=\"W5M0MpCehiHzreSzNTczkc9d\"?>\n<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"><rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\">"
                + "<rdf:Description rdf:about=\"\" xmlns:xmp=\"http://ns.adobe.com/xap/1.0/\"><xmp:CreateDate>2023-12-31T23:59:59.5Z</xmp:CreateDate>"
                + "<xmp:ModifyDate>2024-01-02T03:04:05.123+01:00</xmp:ModifyDate><xmp:MetadataDate>2024-03-03T10:00:00+01:00</xmp:MetadataDate></rdf:Description>"
                + "</rdf:RDF></x:xmpmeta>\n<?xpacket end=\"w\"?>";
            string[] objects = ["<</Type /Catalog /Pages 2 0 R /Metadata 4 0 R>>", "<</Type /Pages /Kids [3 0 R] /Count 1>>", "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 200]>>",
                RawPdf.Stream("/Type /Metadata /Subtype /XML", Encoding.UTF8.GetBytes(packet))];
            return kind == "odd"
                ? RawPdf.Build("/Root 1 0 R /Info 5 0 R /ID [<0A0B> <0A0B>]", [.. objects, "<</Title (Odd) /CreationDate (D:20231231235959Z) /ModDate (D:20240102030405+01'00')>>"])
                : RawPdf.Build("/Root 1 0 R /ID [<0A0B> <0A0B>]", objects);
        }
        var pdf = On(Drawn());
        if (kind == "dated") { pdf.Info.CreationDate = ReferenceDocuments.Date; pdf.Info.ModificationDate = ReferenceDocuments.Date.AddDays(1); }
        return pdf.ToArray();
    }

    [Theory]
    [InlineData("new")]
    [InlineData("dated")]
    [InlineData("undated")]
    [InlineData("form")]
    [InlineData("odd")]
    [InlineData("no-info")]
    public static void InEveryOrderOfSavesAReproducibleSaveIsTheSameAndHasNoDateNobodySet(string kind)
    {
        PdfDocument Make() => kind == "new" ? Drawn() : PdfDocument.Open(Source(kind));
        byte[] atOnce = On(Make()).ToArray();
        TestOutput.Record(atOnce);
        Assert.Equal(atOnce, On(Make()).ToArray());
        if (kind != "new") Assert.Equal(Dates(Source(kind)), Dates(atOnce));
        else Assert.Equal("Info - - | XMP - - -", Dates(atOnce));
        if (kind is not ("form" or "odd" or "no-info")) AssertAgree(atOnce, kind);
        // The packet of the file keeps its bytes: its dates are in a form of their own.
        if (kind is "odd" or "no-info") Assert.Contains("2024-01-02T03:04:05.123+01:00</xmp:ModifyDate><xmp:MetadataDate>2024-03-03T10:00:00+01:00", Xmp(PdfDocument.Open(atOnce)));

        // Saved without the option first, once or twice, and with it before, between and after; the title changed between.
        foreach (string order in new[] { "off on", "on off on", "off off on", "on on", "off on off on", "off title on" })
        {
            var doc = Make();
            byte[] last = [];
            foreach (string save in order.Split(' '))
            {
                if (save == "title") { doc.Info.Title = "Another"; continue; }
                doc.Reproducible = save == "on";
                last = doc.ToArray();
                if (save == "off") Assert.NotEqual(Dates(atOnce), Dates(last));   // the time of saving went in
            }
            byte[] expected = atOnce;
            if (order.Contains("title")) { var direct = On(Make()); direct.Info.Title = "Another"; expected = direct.ToArray(); }
            Assert.True(expected.AsSpan().SequenceEqual(last), $"{kind}, {order}: {Dates(expected)} against {Dates(last)}; {ReferenceDocuments.FirstDifference(expected, last)}");
        }
    }

    [Fact]
    public static void ADateTheCallerSetsToWhatASaveStampedCountsAsSet()
    {
        var doc = PdfDocument.Open(Source("dated"));
        var stamped = PdfDocument.Open(doc.ToArray()).Info.ModificationDate;
        Assert.NotEqual(ReferenceDocuments.Date.AddDays(1), stamped);
        doc.Info.ModificationDate = stamped;
        doc.Reproducible = true;
        Assert.Equal(stamped, PdfDocument.Open(doc.ToArray()).Info.ModificationDate);
    }

    [Theory]
    [InlineData("new")]
    [InlineData("dated")]
    public static void ADateTheCallerSetsAndClearsIsWrittenAndLeftOutInBothPlaces(string kind)
    {
        PdfDocument Make() => On(kind == "new" ? Drawn() : PdfDocument.Open(Source("dated")));
        var changed = new DateTimeOffset(2026, 7, 8, 9, 10, 11, TimeSpan.FromHours(-3));
        var set = Make();
        set.Info.ModificationDate = changed;
        byte[] withDate = set.ToArray();
        Assert.Contains("2026-07-08T09:10:11-03:00 2026-07-08T09:10:11-03:00", Dates(withDate));
        AssertAgree(withDate, "set");

        set.Info.ModificationDate = null;
        byte[] cleared = set.ToArray();
        Assert.Matches(@"^Info \S+ - \| XMP \S+ - -$", Dates(cleared));
        AssertAgree(cleared, "cleared");
        set.Info.CreationDate = null;
        byte[] none = set.ToArray();
        Assert.Equal("Info - - | XMP - - -", Dates(none));

        // A save without the option between puts the time of saving in, and the next reproducible save takes it out.
        set.Reproducible = false;
        set.ToArray();
        set.Reproducible = true;
        Assert.Equal(none, set.ToArray());
    }

    // ---- the file identifier ----------------------------------------------------------------------------------------

    [Theory]
    [InlineData("drawn")]
    [InlineData("model-without-object-streams")]
    [InlineData("opened-and-changed")]
    public static async Task TheIdentifierIsTheFirstHalfOfTheSha256OfTheFileWithoutIt(string kind)
    {
        byte[] saved = TestOutput.Record(await Kinds.Single(k => k.Name == kind).Save(Path.GetTempPath()));
        // The file as it is written without /ID: the entry and the space in front of it taken out of the trailer.
        string text = Encoding.Latin1.GetString(saved);
        var entries = Regex.Matches(text, @" /ID \[<[0-9A-F]{32}> <([0-9A-F]{32})>\]");
        Assert.Single(entries);
        byte[] without = Encoding.Latin1.GetBytes(text.Remove(entries[0].Index, entries[0].Length));
        string expected = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(without).AsSpan(0, 16));
        Assert.Equal(expected, entries[0].Groups[1].Value);
        if (kind != "opened-and-changed") Assert.Equal(expected, Identifiers(saved).First);
    }

    /// <summary>The first and second file identifier of a saved file, as hexadecimal text.</summary>
    internal static (string First, string Second) Identifiers(byte[] pdf)
    {
        var id = Regex.Match(Encoding.Latin1.GetString(pdf), @"/ID\s*\[\s*<([0-9A-Fa-f]+)>\s*<([0-9A-Fa-f]+)>\s*\]");
        Assert.True(id.Success, "the trailer has a file identifier");
        return (id.Groups[1].Value, id.Groups[2].Value);
    }

    [Fact]
    public static void TheIdentifierIsMadeFromTheContent()
    {
        static byte[] Saved(string text)
        {
            var pdf = On(new PdfDocument());
            pdf.AddPage().Graphics.DrawString(text, new PdfFont(PdfFontFace.Helvetica, 12), PdfColor.Black, 50, 50);
            return pdf.ToArray();
        }
        var (first, second) = Identifiers(Saved("one"));
        Assert.Equal(32, first.Length);
        Assert.Equal(first, second);
        Assert.Equal((first, second), Identifiers(Saved("one")));
        Assert.NotEqual(first, Identifiers(Saved("two")).First);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void AnOpenedFileKeepsItsFirstIdentifierAndGetsANewSecond(bool reproducible)
    {
        foreach (string asset in new[] { "form.pdf", "form-objstm.pdf", "form-multiline.pdf" })
        {
            byte[] original = File.ReadAllBytes(Asset(asset));
            string first = Convert.ToHexString(Assert.IsType<PdfString>(new NuxPdf.IO.PdfReader(original, "").Trailer.GetArray("ID")![0]).Bytes);
            var doc = PdfDocument.Open(original);
            doc.Reproducible = reproducible;
            byte[] once = doc.ToArray();
            doc.Pages[0].Graphics.DrawString("Changed", new PdfFont(PdfFontFace.Courier, 9), PdfColor.Red, 20, 20);
            byte[] changed = doc.ToArray();
            byte[] again = PdfDocument.Open(TestOutput.Record(changed)).ToArray();
            foreach (var saved in new[] { once, changed, again })
                Assert.Equal(first, Identifiers(saved).First);
            Assert.NotEqual(Identifiers(once).Second, Identifiers(changed).Second);
            Assert.NotEqual(first, Identifiers(once).Second);
            // Without the option every save has a second identifier of its own; with it, equal content has an equal one.
            Assert.Equal(reproducible, Identifiers(changed).Second == Identifiers(doc.ToArray()).Second);
        }
    }

    [Theory]
    [InlineData("missing", "")]
    [InlineData("empty array", "/ID []")]
    [InlineData("empty strings", "/ID [<> <>]")]
    [InlineData("numbers", "/ID [1 2]")]
    [InlineData("not an array", "/ID (abc)")]
    [InlineData("indirect", "/ID 4 0 R")]
    [InlineData("a name", "/ID [/Name <0102>]")]
    public static void AFileWithoutAUsableFirstIdentifierIsGivenANewOne(string what, string id)
    {
        byte[] source = RawPdf.Build($"/Root 1 0 R {id}",
            "<</Type /Catalog /Pages 2 0 R>>", "<</Type /Pages /Kids [3 0 R] /Count 1>>", "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 200]>>", "[<0102> <0304>]");
        foreach (bool reproducible in new[] { false, true })
        {
            var doc = PdfDocument.Open(source);
            doc.Reproducible = reproducible;
            byte[] saved = TestOutput.Record(doc.ToArray());
            var (first, second) = Identifiers(saved);
            Assert.True(first.Length == 32 && first != "0102", $"{what}: a new first identifier, {first}");
            if (reproducible) Assert.Equal(first, second);
            Assert.Single(PdfDocument.Open(saved, new PdfOpenOptions { Strict = true }).Pages);
        }
        // A first identifier that is a string of its own is kept, whatever the second is.
        Assert.Equal("0A0B", Identifiers(PdfDocument.Open(RawPdf.Build("/Root 1 0 R /ID [<0A0B> 7]",
            "<</Type /Catalog /Pages 2 0 R>>", "<</Type /Pages /Kids [3 0 R] /Count 1>>", "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 200]>>")).ToArray()).First);
    }

    [Fact]
    public static void WithoutTheOptionTwoSavesOfANewDocumentStillDiffer()
    {
        var pdf = Drawn();
        Assert.False(pdf.Reproducible);
        byte[] a = pdf.ToArray();
        Thread.Sleep(1100);
        byte[] b = pdf.ToArray();
        Assert.NotEqual(Identifiers(a).First, Identifiers(b).First);
        Assert.NotEqual(PdfDocument.Open(a).Info.ModificationDate, PdfDocument.Open(b).Info.ModificationDate);
        Assert.NotNull(PdfDocument.Open(a).Info.CreationDate);
    }
}
