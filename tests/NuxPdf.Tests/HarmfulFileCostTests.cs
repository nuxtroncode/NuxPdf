using System.Text;
using NuxPdf;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// NUXPDF-169. Small files that were made to use up time or memory: what each of them costs goes with its size.
/// </summary>
public static class HarmfulFileCostTests
{
    private const string Catalog = "<</Type /Catalog /Pages 2 0 R>>";

    private static long Allocated(Action what)
    {
        long before = GC.GetAllocatedBytesForCurrentThread();
        what();
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    private static byte[] Repeated(string text, int times)
    {
        var unit = Encoding.Latin1.GetBytes(text);
        var data = new byte[unit.Length * times];
        for (int at = 0; at < data.Length; at += unit.Length) unit.CopyTo(data, at);
        return data;
    }

    private static string Flate(byte[] data, string entries = "") => RawPdf.Stream(entries + " /Filter /FlateDecode", PdfStream.Create(data).RawData.ToArray());

    /// <summary>
    /// A file whose objects 1 to 3, a catalog and one page, are in object stream 4, with one more object, 5. The cross-reference stream
    /// is object 6.
    /// </summary>
    /// <param name="fifth">Object 5, as it stands in the stream.</param>
    /// <param name="protection">How the file is protected. The object stream is not compressed then.</param>
    /// <param name="attachmentsInTheClear">It is, and /EFF leaves attachments as they are. The page has content, object 7.</param>
    internal static byte[] WithPacked(byte[] fifth, RawPdf.Rc4Protection? protection = null, bool attachmentsInTheClear = false)
    {
        string[] objects = [Catalog, "<</Type /Pages /Kids [3 0 R] /Count 1>>", "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Extra 5 0 R" + (attachmentsInTheClear ? " /Contents 7 0 R>>" : ">>")];
        var list = new StringBuilder();
        var body = new StringBuilder();
        for (int i = 0; i < 3; i++)
        {
            list.Append(i + 1).Append(' ').Append(body.Length).Append(' ');
            body.Append(objects[i]).Append('\n');
        }
        list.Append("5 ").Append(body.Length).Append(' ');
        byte[] data = [.. Encoding.Latin1.GetBytes(list.ToString() + body), .. fifth, (byte)'\n'];
        var sb = new StringBuilder("%PDF-1.7\n");
        int stream = sb.Length;
        sb.Append("4 0 obj\n").Append(protection is null ? Flate(data, $"/Type /ObjStm /N 4 /First {list.Length}")
            : attachmentsInTheClear ? RawPdf.Stream($"/Type /ObjStm /N 4 /First {list.Length} /Filter /FlateDecode", protection.Encrypt(4, PdfStream.Create(data).RawData.ToArray()))
            : RawPdf.Stream($"/Type /ObjStm /N 4 /First {list.Length}", protection.Encrypt(4, data))).Append("\nendobj\n");
        int content = sb.Length;
        if (attachmentsInTheClear) sb.Append("7 0 obj\n").Append(RawPdf.Stream("", protection!.Encrypt(7, "q Q"u8.ToArray()))).Append("\nendobj\n");
        int table = sb.Length;
        byte[] rows = new byte[7 * (attachmentsInTheClear ? 8 : 7)];
        void Row(int number, int type, int a, int b)
        {
            rows[number * 7] = (byte)type;
            System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(rows.AsSpan(number * 7 + 1), a);
            rows[number * 7 + 6] = (byte)b;
        }
        for (int i = 0; i < 3; i++) Row(i + 1, 2, 4, i);
        Row(5, 2, 4, 3);
        Row(4, 1, stream, 0);
        Row(6, 1, table, 0);
        if (attachmentsInTheClear) Row(7, 1, content, 0);
        sb.Append("6 0 obj\n").Append(RawPdf.Stream($"/Type /XRef /Size {rows.Length / 7} /W [1 4 2] /Root 1 0 R {(attachmentsInTheClear ? protection!.TrailerEntries.Replace("/StmF", "/EFF /Identity /StmF", StringComparison.Ordinal) : protection?.TrailerEntries)}", rows)).Append($"\nendobj\nstartxref\n{table}\n%%EOF\n");
        return Encoding.Latin1.GetBytes(sb.ToString());
    }

    // ---- the table of the file

    /// <summary>A file with a catalog and a page, and a cross-reference stream that lists so many objects in one byte each, all of them free.</summary>
    private static byte[] ManyListed(int count, int times = 1)
    {
        var sb = new StringBuilder("%PDF-1.7\n1 0 obj\n" + Catalog + "\nendobj\n2 0 obj\n<</Type /Pages /Kids [3 0 R] /Count 1>>\nendobj\n3 0 obj\n<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 200]>>\nendobj\n");
        int table = sb.Length;
        string index = string.Join(' ', Enumerable.Repeat($"10 {count}", times));
        sb.Append("4 0 obj\n").Append(Flate(new byte[count * times], $"/Type /XRef /Size {count + 10} /Index [{index}] /W [1 0 0] /Root 1 0 R")).Append($"\nendobj\nstartxref\n{table}\n%%EOF\n");
        return Encoding.Latin1.GetBytes(sb.ToString());
    }

    [Theory]
    [InlineData(8 << 20, 1)]        // more objects than the file can hold
    [InlineData(1 << 20, 20)]       // the same objects again and again
    public static void ATableThatListsMoreThanTheFileCanHoldIsSetAside(int count, int times)
    {
        byte[] file = ManyListed(count, times);
        True(file.Length < 40_000, $"sanity: the file is small: {file.Length}");
        PdfDocument? doc = null;
        long allocated = Allocated(() => doc = PdfDocument.Open(file));
        Equal(1, doc!.Pages.Count, "the objects are found without the table:");
        var warning = Assert.Single(doc.Warnings);
        Equal(PdfWarningKind.CrossReferenceRebuilt, warning.Kind);
        Assert.Contains($"to more than a file of {file.Length} bytes can hold", warning.Message, StringComparison.Ordinal);
        // The data of the table is unpacked, which may take a few times its size. A table of eight million took 400 MB more.
        True(allocated < 5L * count * times + 150_000_000, $"no room is made for the entries: {allocated:N0} bytes");
        Throws<PdfFormatException>(() => PdfDocument.Open(file, new PdfOpenOptions { Strict = true }));
    }

    [Fact]
    public static void ATableWithAMillionFreeEntriesIsRead()
    {
        // Not a catalog in the table: the file is only here for its table, which is not what is complained of.
        var doc = PdfDocument.Open(ManyListed(1_000_000));
        Assert.DoesNotContain("can hold", Assert.Single(doc.Warnings).Message, StringComparison.Ordinal);
    }

    // ---- numbers that fall together

    /// <summary>
    /// So many references to objects the file does not have, and then one of them again and again. A table of .NET with 17,519
    /// places has numbers that are that far apart all in one place.
    /// </summary>
    private static byte[] ManyReferences(int apart)
    {
        var array = new StringBuilder("[");
        for (int i = 1; i <= 17_000; i++) array.Append(10L + (long)i * apart).Append(" 0 R ");
        array.Insert(array.Length, $"{10 + apart} 0 R ", 100_000).Append(']');
        return WithPacked(Encoding.Latin1.GetBytes(array.ToString()));
    }

    [Fact]
    public static void ObjectNumbersThatFallTogetherCostNoMoreThanOthers()
    {
        byte[] together = ManyReferences(17_519), others = ManyReferences(17_520);
        double Seconds(byte[] file) => ThreadCpu.Cost(() => PdfDocument.Open(file)).Seconds;
        Seconds(others);
        double usual = Seconds(others), taken = Seconds(together);
        True(taken < 5 * usual + 0.3, $"{taken:F2} seconds, and {usual:F2} with other numbers");
    }

    [Fact]
    public static void KerningPairsThatFallTogetherCostNoMoreThanOthers()
    {
        // 17,000 pairs that a table of 17,519 places had in one place, and then the first of them in 50,000 more records.
        static byte[] Kern(int apart)
        {
            const int InOne = 10_000;
            var pairs = Enumerable.Range(1, 17_000).Select(i => (uint)(10 + i * apart)).Concat(Enumerable.Repeat((uint)(10 + apart), 53_000)).ToArray();
            var table = new List<byte> { 0, 0, 0, (byte)(pairs.Length / InOne) };
            void Add(int value) { table.Add((byte)(value >> 8)); table.Add((byte)value); }
            foreach (var part in pairs.Chunk(InOne))
            {
                foreach (int value in new[] { 0, 14 + 6 * part.Length, 1, part.Length, 0, 0, 0 }) Add(value);
                foreach (uint pair in part) { Add((int)(pair >> 16)); Add((int)(pair & 0xFFFF)); Add(-50); }
            }
            return [.. table];
        }
        byte[] together = Kern(17_519), others = Kern(17_520);
        double Seconds(byte[] kern) => ThreadCpu.Cost(() =>
        {
            var read = new NuxPdf.Fonts.KerningData(kern, null, (0, kern.Length));
            uint last = kern == together ? 10 + 17_000 * 17_519u : 10 + 17_000 * 17_520u;
            Equal(-50, read.Get((int)(last >> 16), (int)(last & 0xFFFF)));
            Equal(0, read.Get(0, 1));
        }).Seconds;
        Seconds(others);
        double usual = Seconds(others), taken = Seconds(together);
        True(taken < 5 * usual + 0.1, $"{taken:F2} seconds, and {usual:F2} with other pairs");
    }

    // ---- the smallest values

    [Theory]
    [InlineData("[]")]
    [InlineData("0 ")]
    [InlineData("()")]
    [InlineData("<<>>")]
    [InlineData("/A")]
    [InlineData("<</A 0>>")]
    public static void AnObjectStreamOfTheSmallestValuesIsRefusedBeforeItFillsTheMemory(string value)
    {
        const int Read = 4 << 20, Made = 4 * Read;
        byte[] file = WithPacked([(byte)'[', .. Repeated(value, Made), (byte)']']);
        True(file.Length < 800_000, $"sanity: the file is small: {file.Length}");
        foreach (bool strict in new[] { false, true })
        {
            PdfFormatException? refused = null;
            long allocated = Allocated(() => refused = Assert.Throws<PdfFormatException>(() => PdfDocument.Open(file, new PdfOpenOptions { Strict = strict })));
            Assert.Contains("hold more values than NuxPdf reads from a file of that size: object stream 4 went past that", refused!.Message, StringComparison.Ordinal);
            // An empty array takes 56 bytes, and its place in a list 8, or 24 while the list grows. All of them took three times that.
            True(allocated < 90L * (Read + 4 * file.Length) + 6L * value.Length * Made, $"reading stops at the bound: {allocated:N0} bytes");
        }
    }

    [Fact]
    public static void AnObjectStreamWithMillionsOfValuesIsRead()
    {
        var doc = PdfDocument.Open(WithPacked([(byte)'[', .. Repeated("0 ", 4_000_000), (byte)']']), new PdfOpenOptions { Strict = true });
        Equal(4_000_000, doc.Pages[0].Dictionary.GetArray("Extra")!.Count);
    }

    [Fact]
    public static void ValuesThatAreReadAgainToFindTheAttachmentsCountBesideThoseThatAreKept()
    {
        static PdfDocument Open(int values) => PdfDocument.Open(WithPacked([(byte)'[', .. Repeated("0 ", values), (byte)']'], new RawPdf.Rc4Protection("user", "owner", true), attachmentsInTheClear: true), new PdfOpenOptions { Password = "owner" });
        static void ReadContent(PdfDocument doc) => Equal("q Q", Encoding.Latin1.GetString(((PdfStream)doc.Pages[0].Dictionary["Contents"]!.Resolve()).Decode()));

        ReadContent(Open(1_900_000));
        var many = Open(3_000_000);
        Assert.Contains("hold more values", Assert.Throws<PdfFormatException>(() => ReadContent(many)).Message, StringComparison.Ordinal);
    }

    // ---- pages that share

    /// <summary>So many pages that share one list of as many links or fields.</summary>
    private static byte[] SharedAnnotations(int count, bool fields = false)
    {
        int first = 5 + count;
        var objects = new List<string>
        {
            $"<</Type /Catalog /Pages 2 0 R{(fields ? " /AcroForm <</Fields 3 0 R>>" : "")}>>",
            $"<</Type /Pages /MediaBox [0 0 200 200] /Kids [{string.Join(' ', Enumerable.Range(5, count).Select(n => n + " 0 R"))}] /Count {count}>>",
            $"[{string.Join(' ', Enumerable.Range(first, count).Select(n => n + " 0 R"))}]",
            RawPdf.Stream("", "0 0 1 1 re f"u8.ToArray()),
        };
        for (int i = 0; i < count; i++) objects.Add("<</Type /Page /Parent 2 0 R /Contents 4 0 R /Annots 3 0 R>>");
        for (int i = 0; i < count; i++)
            objects.Add(fields ? $"<</Subtype /Widget /FT /Tx /T (f{i}) /Rect [0 0 10 10]>>" : "<</Subtype /Link /Rect [0 0 10 10] /Dest [5 0 R /Fit]>>");
        return RawPdf.Build("/Root 1 0 R", [.. objects]);
    }

    [Fact]
    public static void PagesThatShareMoreAnnotationsThanTheFileCanHoldAreRefusedWhereAllAreGoneThrough()
    {
        byte[] file = SharedAnnotations(1_500), form = SharedAnnotations(1_500, fields: true);
        static void Refused(Action what) => Assert.Contains("share their lists of annotations (/Annots)", Assert.Throws<PdfFormatException>(what).Message, StringComparison.Ordinal);
        PdfDocument Changed(byte[] pdf) { var doc = PdfDocument.Open(pdf); _ = doc.Catalog; return doc; }

        Equal(1_500, PdfDocument.Open(PdfDocument.Open(file).ToArray()).Pages.Count, "it opens and is saved as before:");
        Refused(() => new PdfDocument().ImportPages(PdfDocument.Open(file)));
        Refused(() => new PdfDocument().ImportPages(PdfDocument.Open(file), 0, 1));
        Refused(() => new PdfDocument().ImportPages(Changed(file)));
        Refused(() => PdfDocument.Merge(PdfDocument.Open(file), PdfDocument.Open(file)));
        Refused(() => PdfDocument.Open(form).Form!.Flatten());
        Refused(() => { var doc = PdfDocument.Open(file); doc.RemovePage(3); doc.ToArray(); });
        Refused(() =>
        {
            var doc = PdfDocument.Open(file);
            using var graphics = doc.AddPage().CreateGraphics();
            for (int i = 0; i < 1_500; i++) graphics.DrawPage(doc.Pages[i], 0, 0, 10);
        });
    }

    [Fact]
    public static void PagesThatShareAMillionAnnotationsAreImportedAndEachImportGoesThroughTheListOnce()
    {
        // 1,000,000 and the bytes of the file.
        byte[] file = SharedAnnotations(1_000);
        var target = new PdfDocument();
        target.ImportPages(PdfDocument.Open(file));
        Equal(1_000, target.Pages.Count);
        Equal(1_000, target.Pages[^1].Dictionary.GetArray("Annots")!.Count);

        // A source that may have been changed is read again for each import: page by page that was a thousand million entries.
        var changed = PdfDocument.Open(file);
        _ = changed.Catalog;
        double all = ThreadCpu.Cost(() => new PdfDocument().ImportPages(PdfDocument.Open(file))).Seconds, one = double.MaxValue;
        for (int i = 0; i < 5; i++) one = Math.Min(one, ThreadCpu.Cost(() => new PdfDocument().ImportPages(changed, i, 1)).Seconds);
        True(one < all / 4 + 0.002, $"{one:N4} s to import a page, and {all:N4} s for all");
    }

    /// <summary>So many pages that share one content stream, each with a stream of its own before it or not.</summary>
    private static byte[] SharedContent(int count, string content, int times, bool own = false)
    {
        var objects = new List<string>
        {
            "<</Type /Catalog /Pages 2 0 R>>",
            $"<</Type /Pages /MediaBox [0 0 200 200] /Kids [{string.Join(' ', Enumerable.Range(4, count).Select(n => n + " 0 R"))}] /Count {count}>>",
            Flate(Repeated(content, times)),
        };
        for (int i = 0; i < count; i++) objects.Add($"<</Type /Page /Parent 2 0 R /Contents {(own ? $"[{4 + count + i} 0 R 3 0 R]" : "3 0 R")}>>");
        if (own) for (int i = 0; i < count; i++) objects.Add(RawPdf.Stream("", "q Q"u8.ToArray()));
        return RawPdf.Build("/Root 1 0 R", [.. objects]);
    }

    private static PdfDocument Stamped(byte[] file)
    {
        var doc = PdfDocument.Open(file);
        foreach (var page in doc.Pages)
        {
            using var graphics = page.CreateGraphics();
            graphics.DrawLine(new PdfPen(PdfColor.Black, 1), 10, 10, 50, 50);
        }
        return doc;
    }

    [Theory]
    [InlineData("q Q ", 1 << 20)]
    [InlineData("Q q Q                                                           ", 1 << 16)]    // a restore too many each time
    public static void ContentThatAllPagesShareIsReadOnceToDrawOverIt(string content, int times)
    {
        byte[] Build(int pages) => SharedContent(pages, content, times);
        long one = Allocated(() => Stamped(Build(1))), all = 0;
        PdfDocument? doc = null;
        all = Allocated(() => doc = Stamped(Build(100)));
        Equal(0, doc!.Warnings.Count);
        True(all < 2 * one + 10_000_000, $"{all:N0} bytes for 100 pages, and {one:N0} for one");
        // Each page is as it is when it is the only one.
        static string Content(PdfPage page) => string.Join('|', page.Dictionary.GetArray("Contents")!.Items.Select(part => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(((PdfStream)part.Resolve()).Decode()))));
        string alone = Content(Stamped(Build(1)).Pages[0]);
        foreach (int i in new[] { 0, 1, 99 }) Equal(alone, Content(doc.Pages[i]), $"page {i + 1}:");
    }

    /// <summary>So many pages with a stream of their own beside one that they share: before it, or behind it.</summary>
    private static byte[] Letters(int count, string shared, int times, bool before = false, string own = "BT (page) Tj ET")
    {
        string Own(int i) => $"{4 + count + i} 0 R";
        return RawPdf.Build("/Root 1 0 R", ["<</Type /Catalog /Pages 2 0 R>>", $"<</Type /Pages /MediaBox [0 0 200 200] /Kids [{Refs(4, count)}] /Count {count}>>", Flate(Repeated(shared, times)),
            .. Enumerable.Range(0, count).Select(i => $"<</Type /Page /Parent 2 0 R /Contents [{(before ? Own(i) + " 3 0 R" : "3 0 R " + Own(i))}]>>"),
            .. Enumerable.Range(0, count).Select(i => RawPdf.Stream("", Encoding.Latin1.GetBytes($"{own} % {i}")))]);
    }

    /// <summary>What each page draws, put together from its streams or from the form it was made into.</summary>
    private static string Drawing(PdfPage page) => string.Join('\n', page.Dictionary.Get("Contents") is PdfArray several
        ? several.Items.Select(part => Encoding.Latin1.GetString(((PdfStream)part.Resolve()).Decode())) : []);

    [Theory]
    [InlineData("q 1 0 0 1 0 0 cm 0 0 9 9 re f Q ", false, "BT (page) Tj ET")]
    [InlineData("q 1 0 0 1 0 0 cm 0 0 9 9 re f Q ", true, "q BT (page) Tj ET")]            // under a state that is saved
    [InlineData("/Artifact BMC 0 0 9 9 re f EMC q 0 0 9 9 re f Q ", false, "/Artifact BMC EMC Q")]
    [InlineData("0 0 9 9 re f Q q ", false, "BT (page) Tj ET Q")]                           // a restore too many, and a state left
    [InlineData("0 0 9 9 re f Q q ", true, "q")]                                             // which is none where one is saved
    [InlineData("q BI /W 8 /H 1 /BPC 1 /CS /G ID x EI Q ", false, "q EI Q")]                 // makes the end of the image doubtful
    [InlineData("0 0 9 9 re f ", true, "BT (page) Tj")]                                      // in a text object that is open
    public static void PagesThatShareAStreamBesideOneOfTheirOwnAreDrawnAsWhenEachIsAlone(string shared, bool before, string own)
    {
        // Longer than 4,096 bytes, from which it is left out.
        const int Pages = 5, Times = 300;
        byte[] many = Letters(Pages, shared, Times, before, own);
        var stamped = Stamped(many);
        var source = PdfDocument.Open(many);
        var placed = new PdfDocument();
        for (int i = 0; i < Pages; i++)
        {
            // Each page in a document of its own, where nothing was read before.
            var single = PdfDocument.Open(many);
            using (var graphics = single.Pages[i].CreateGraphics()) graphics.DrawLine(new PdfPen(PdfColor.Black, 1), 10, 10, 50, 50);
            Equal(Drawing(single.Pages[i]), Drawing(stamped.Pages[i]), $"page {i + 1}:");

            byte[] Form(PdfDocument from)
            {
                var into = new PdfDocument();
                using (var graphics = into.AddPage().CreateGraphics()) graphics.DrawPage(from.Pages[i], 0, 0, 100);
                var form = (PdfStream)into.Pages[0].Dictionary.GetDict("Resources")!.GetDict("XObject")!.Entries.Values.Single().Resolve();
                // Read by another reader of the format too.
                using var unpacked = new MemoryStream();
                using (var z = new System.IO.Compression.ZLibStream(new MemoryStream(form.RawData.ToArray()), System.IO.Compression.CompressionMode.Decompress)) z.CopyTo(unpacked);
                True(unpacked.ToArray().AsSpan().SequenceEqual(form.Decode()), "the form unpacks to the same");
                return form.Decode();
            }
            Equal(Encoding.Latin1.GetString(Form(PdfDocument.Open(many))), Encoding.Latin1.GetString(Form(source)), $"page {i + 1} as a form:");
        }
        Equal(0, stamped.Warnings.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void LettersThatShareTheBackgroundOfAFirmAreDrawnOnAndDrawnWithoutAWarning(bool strict)
    {
        // 1.5 MB for each of 1,000 pages: 1.5 GB, which was over what is read again.
        var random = new Random(1);
        var background = new StringBuilder("q ");
        while (background.Length < 1_500_000) background.Append(System.Globalization.CultureInfo.InvariantCulture, $"{random.Next(800)}.{random.Next(100)} {random.Next(800)} m {random.Next(800)} {random.Next(800)} l S\n");
        byte[] file = Letters(1_000, background.Append("Q ").ToString(), 1);
        PdfDocument Open() => PdfDocument.Open(file, new PdfOpenOptions { Strict = strict });
        var doc = Open();
        long stamping = Allocated(() => { foreach (var page in doc.Pages) page.Graphics.DrawLine(new PdfPen(PdfColor.Black, 1), 10, 10, 50, 50); doc.ToArray(); });
        True(stamping < 100_000_000, $"{stamping:N0} bytes to draw on the pages");
        Equal(0, doc.Warnings.Count);
        // Each form has a copy of the background, packed. 300 of them are enough here.
        var source = Open();
        using var graphics = new PdfDocument().AddPage().CreateGraphics();
        foreach (var page in source.Pages.Take(300)) graphics.DrawPage(page, 0, 0, 10);
        var target = new PdfDocument();
        target.ImportPages(Open());
        Equal(1_000, target.Pages.Count);
        Equal(0, source.Warnings.Count + target.Warnings.Count);
    }

    [Fact]
    public static void CopiesOfABackgroundInTheFormsOfPagesHaveABound()
    {
        // It leaves the line width changed, so each form has it. It packs to 2.8 MB, and 4 GB of copies is the bound.
        var data = new byte[2_800_000];
        new Random(1).NextBytes(data);
        byte[] file = Letters(2_000, "2 w (" + Convert.ToBase64String(data).Replace('/', '-') + ") Tj ", 1);
        var source = PdfDocument.Open(file, new PdfOpenOptions { Strict = true });
        using var graphics = new PdfDocument().AddPage().CreateGraphics();
        int drawn = 0;
        PdfNotSupportedException? refused = null;
        long bytes = Allocated(() => refused = Assert.Throws<PdfNotSupportedException>(() => { foreach (var page in source.Pages) { graphics.DrawPage(page, 0, 0, 10); drawn++; } }));
        True(drawn is > 1_200 and < 1_800, $"{drawn} pages");
        Assert.Contains("opened anew", refused!.Message, StringComparison.Ordinal);
        // The copies are made when they are written, and not before.
        True(bytes < 300_000_000, $"{bytes:N0} bytes");
        // What the message says works.
        using var other = new PdfDocument().AddPage().CreateGraphics();
        foreach (var page in PdfDocument.Open(file).Pages.Skip(drawn).Take(20)) other.DrawPage(page, 0, 0, 10);
    }

    [Fact]
    public static void ManyBackgroundsThatFewPagesShareAreNotRefused()
    {
        // Invoices of three pages merged into one file, each with a letterhead of its own that its pages share.
        const int Invoices = 40;
        string head = "q " + string.Concat(Enumerable.Repeat("0 0 m 9 9 l S ", 75_000)) + "Q ";
        byte[] file = RawPdf.Build("/Root 1 0 R", ["<</Type /Catalog /Pages 2 0 R>>", $"<</Type /Pages /MediaBox [0 0 200 200] /Kids [{Refs(3, 3 * Invoices)}] /Count {3 * Invoices}>>",
            .. Enumerable.Range(0, 3 * Invoices).Select(i => $"<</Type /Page /Parent 2 0 R /Contents [{3 + 3 * Invoices + i / 3} 0 R {3 + 4 * Invoices} 0 R]>>"),
            .. Enumerable.Range(0, Invoices).Select(i => Flate(Encoding.Latin1.GetBytes($"{head}% {i}\n"))), RawPdf.Stream("", "BT (page) Tj ET"u8.ToArray())]);
        Equal(0, Stamped(file).Warnings.Count);
        using var graphics = new PdfDocument().AddPage().CreateGraphics();
        foreach (var page in PdfDocument.Open(file, new PdfOpenOptions { Strict = true }).Pages) graphics.DrawPage(page, 0, 0, 10);
    }

    [Fact]
    public static void StreamsThatTakeTurnsInTheContentAreNotReadAgainForEachOther()
    {
        // The large one is left out for the third page and those after it, and what is before it was read from the start each time.
        const int Pairs = 1_000;
        static byte[] File(int pairs) => RawPdf.Build("/Root 1 0 R", ["<</Type /Catalog /Pages 2 0 R>>", "<</Type /Pages /MediaBox [0 0 200 200] /Kids [5 0 R 6 0 R 7 0 R 8 0 R] /Count 4>>",
            Flate(Encoding.Latin1.GetBytes("q " + Repeat("0 0 m 9 9 l S ", 320) + "Q ")), Flate(Encoding.Latin1.GetBytes("Q q " + Repeat("0 0 m 9 9 l S ", 280) + "q ")),
            .. Enumerable.Repeat($"<</Type /Page /Parent 2 0 R /Contents [4 0 R {Repeat("3 0 R 4 0 R ", pairs)}]>>", 4)]);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var doc = Stamped(File(Pairs));
        using (var graphics = new PdfDocument().AddPage().CreateGraphics()) foreach (var page in PdfDocument.Open(File(Pairs)).Pages) graphics.DrawPage(page, 0, 0, 10);
        // Under a second, and 15 before.
        True(watch.Elapsed.TotalSeconds < 6, $"{watch.Elapsed.TotalSeconds:F1} s");
        Equal(0, doc.Warnings.Count);
        // What was left open and restored too often is counted as when all of it is read.
        var few = Stamped(File(7));
        for (int i = 1; i < 4; i++) Equal(Drawing(few.Pages[0]), Drawing(few.Pages[i]), $"page {i + 1}:");
    }

    [Fact]
    public static void ContentThatPagesShareAndThatCannotBeLeftOutIsNotUnpackedWithoutEnd()
    {
        // It leaves a text object open, so what is behind it cannot be read without it.
        const int Size = 32 << 20, Pages = 60;
        byte[] file = Letters(Pages, "BT ", Size / 3, own: "ET");
        PdfDocument? doc = null;
        long stamping = Allocated(() => doc = Stamped(file));
        Assert.Contains("share their content", doc!.Warnings[0].Message, StringComparison.Ordinal);
        True(stamping < 14L * 8 * Size, $"{stamping:N0} bytes");
        Equal(Pages, PdfDocument.Open(doc.ToArray()).Pages.Count);

        var source = PdfDocument.Open(file);
        using var graphics = new PdfDocument().AddPage().CreateGraphics();
        var refused = Assert.Throws<PdfNotSupportedException>(() => { foreach (var page in source.Pages) graphics.DrawPage(page, 0, 0, 10); });
        Assert.Contains("share their content", refused.Message, StringComparison.Ordinal);
        // A page that was read is read again as often as the program draws it.
        for (int i = 0; i < 3; i++)
        {
            using var other = new PdfDocument().AddPage().CreateGraphics();
            other.DrawPage(source.Pages[0], 0, 0, 10);
        }
    }

    // ---- lists that are named many times

    private static string Refs(int first, int count) => string.Join(' ', Enumerable.Range(first, count).Select(n => n + " 0 R"));

    [Theory]
    [InlineData("3 0 R ")]
    [InlineData("0 ")]
    public static void GroupsOfPagesThatShareOneListAreGoneThroughOnce(string entry)
    {
        const int Count = 3_000;
        // Page 3 is listed by itself, and by each group.
        byte[] file = RawPdf.Build("/Root 1 0 R", ["<</Type /Catalog /Pages 2 0 R>>", $"<</Type /Pages /Kids [3 0 R {Refs(5, Count)}] /Count 1>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 200]>>", $"[{Repeat(entry, Count)}]", .. Enumerable.Repeat("<</Type /Pages /Parent 2 0 R /Kids 4 0 R>>", Count)]);
        PdfDocument? doc = null;
        long opening = Allocated(() => doc = PdfDocument.Open(file));
        Equal(1, doc!.Pages.Count);
        True(opening < 60_000_000, $"{opening:N0} bytes");
        Assert.Contains(doc.Warnings, warning => warning.Kind == PdfWarningKind.PageTreeNodeSkipped);
    }

    [Fact]
    public static void AGroupWhoseListIsThatOfAnotherIsReportedOnceAndRefusedInStrictMode()
    {
        byte[] file = RawPdf.Build("/Root 1 0 R", "<</Type /Catalog /Pages 2 0 R>>", "<</Type /Pages /Kids [5 0 R 6 0 R] /Count 4>>", "<</Type /Page /MediaBox [0 0 200 200]>>", "<</Type /Page /MediaBox [0 0 100 100]>>",
            "<</Type /Pages /Parent 2 0 R /Kids 7 0 R>>", "<</Type /Pages /Parent 2 0 R /Kids 7 0 R>>", "[3 0 R 4 0 R]");
        var doc = PdfDocument.Open(file);
        Equal(2, doc.Pages.Count);
        Assert.Contains("is that of another group too", Assert.Single(doc.Warnings).Message, StringComparison.Ordinal);
        Assert.Throws<PdfFormatException>(() => PdfDocument.Open(file, new PdfOpenOptions { Strict = true }));
    }

    private static string Repeat(string text, int times) => string.Concat(Enumerable.Repeat(text, times));

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public static void UsesOfLayersThatShareTheirListsAreReadOnce(bool categories, bool own)
    {
        const int Count = 3_000;
        // Each use is named many times, or each is one of its own and they share the lists.
        string Use(int layers) => $"<</Event /View /Category 7 0 R /OCGs {layers} 0 R>>";
        byte[] file = RawPdf.Build("/Root 1 0 R", ["<</Type /Catalog /Pages 2 0 R /OCProperties <</OCGs [4 0 R 5 0 R] /D <</AS 6 0 R>>>>>>", "<</Type /Pages /Kids [3 0 R] /Count 1>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Resources <</Properties <</L 4 0 R>>>>>>", "<</Type /OCG /Name (a)>>", "<</Type /OCG /Name (b)>>",
            $"[{(own ? Refs(10, Count) : Repeat("10 0 R 11 0 R ", Count / 2))}]", $"[{Repeat("/View ", categories ? Count : 1)}]",
            $"[{Repeat("4 0 R ", categories ? 1 : Count)}]", $"[{Repeat("5 0 R ", categories ? 1 : Count)}]", .. Enumerable.Range(0, Count).Select(i => Use(8 + i % 2))]);
        foreach (bool changed in new[] { false, true })
        {
            var source = PdfDocument.Open(file);
            if (changed) _ = source.Catalog;
            var target = new PdfDocument();
            long importing = Allocated(() => target.ImportPages(source));
            True(importing < 20_000_000, $"{importing:N0} bytes");
            Equal(0, source.Warnings.Count);
            var uses = target.Catalog.GetDict("OCProperties")!.GetDict("D")!.GetArray("AS")!;
            Equal(1, uses.Count);
            Equal(1, ((PdfDictionary)uses[0].Resolve()).GetArray("OCGs")!.Count);
        }
    }

    [Fact]
    public static void UsesOfLayersWithListsOfTheirOwnOfOneLongNameAreCountedBeforeTheNamesArePutTogether()
    {
        const int Count = 1_000;
        byte[] file = RawPdf.Build("/Root 1 0 R", ["<</Type /Catalog /Pages 2 0 R /OCProperties <</OCGs [4 0 R] /D <</AS 5 0 R>>>>>>", "<</Type /Pages /Kids [3 0 R] /Count 1>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Resources <</Properties <</L 4 0 R>>>>>>", "<</Type /OCG /Name (a)>>",
            $"[{Refs(7, 20)}]", "/" + new string('V', 60_000), .. Enumerable.Repeat($"<</Event /View /Category [{Repeat("6 0 R ", Count)}] /OCGs [4 0 R]>>", 20)]);
        var source = PdfDocument.Open(file);
        long importing = Allocated(() => new PdfDocument().ImportPages(source));
        True(importing < 20_000_000, $"{importing:N0} bytes");
        Assert.Contains("names more than 1,000,000", Assert.Single(source.Warnings).Message, StringComparison.Ordinal);
    }

    [Fact]
    public static void UsesOfLayersThatDifferAndShareALongListAreNotReadWithoutEnd()
    {
        const int Count = 3_000;
        byte[] file = RawPdf.Build("/Root 1 0 R", ["<</Type /Catalog /Pages 2 0 R /OCProperties <</OCGs [4 0 R] /D <</AS 5 0 R>>>>>>", "<</Type /Pages /Kids [3 0 R] /Count 1>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Resources <</Properties <</L 4 0 R>>>>>>", "<</Type /OCG /Name (a)>>",
            $"[{Refs(7, Count)}]", $"[{Repeat("/View ", Count)}]", .. Enumerable.Range(0, Count).Select(i => $"<</Event /E{i} /Category 6 0 R /OCGs [4 0 R]>>")]);
        var source = PdfDocument.Open(file);
        var target = new PdfDocument();
        long importing = Allocated(() => target.ImportPages(source));
        True(importing < 60_000_000, $"{importing:N0} bytes");
        Assert.Contains("/AS of its settings for layers (/OCProperties) names more than 1,000,000", Assert.Single(source.Warnings).Message, StringComparison.Ordinal);
    }

    [Fact]
    public static void ALongTitleThatGroupsOfLayersShareIsWrittenOnceForThem()
    {
        const int Count = 100, Size = 200_000;
        byte[] file = RawPdf.Build("/Root 1 0 R", [$"<</Type /Catalog /Pages 2 0 R /OCProperties <</OCGs [4 0 R] /D <</Order [{Repeat("[5 0 R 4 0 R] ", Count)}]>>>>>>", "<</Type /Pages /Kids [3 0 R] /Count 1>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Resources <</Properties <</L 4 0 R>>>>>>", "<</Type /OCG /Name (a)>>", "(" + new string('t', Size) + ")"]);
        var target = new PdfDocument();
        byte[] saved = [];
        long importing = Allocated(() => { target.ImportPages(PdfDocument.Open(file, new PdfOpenOptions { Strict = true })); saved = target.ToArray(); });
        True(importing < 10_000_000, $"{importing:N0} bytes");
        var order = PdfDocument.Open(saved).Catalog.GetDict("OCProperties")!.GetDict("D")!.GetArray("Order")!;
        Equal(Count, order.Count);
        foreach (var group in order.Items) Equal(Size, ((PdfString)((PdfArray)group.Resolve())[0].Resolve()).Bytes.Length);
    }

    /// <summary>So many pages that share one array of as many empty content streams.</summary>
    private static byte[] SharedArray(int count) => RawPdf.Build("/Root 1 0 R", ["<</Type /Catalog /Pages 2 0 R>>", $"<</Type /Pages /MediaBox [0 0 200 200] /Kids [{Refs(5, count)}] /Count {count}>>",
        $"[{Repeat("4 0 R ", count)}]", RawPdf.Stream("", " "u8.ToArray()), .. Enumerable.Repeat("<</Type /Page /Parent 2 0 R /Contents 3 0 R>>", count)]);

    [Fact]
    public static void PagesThatShareALongArrayOfContentAreNotDrawnOnWithoutEnd()
    {
        const int Count = 1_500;    // 2,250,000 entries for all pages, and 1,150,000 are gone through again
        byte[] file = SharedArray(Count);
        static void Refused(Action what) => Assert.Contains("share an array of 1,500 content streams (/Contents)", Assert.Throws<PdfFormatException>(what).Message, StringComparison.Ordinal);
        Refused(() => Stamped(file));
        Refused(() =>
        {
            var source = PdfDocument.Open(file);
            using var graphics = new PdfDocument().AddPage().CreateGraphics();
            foreach (var page in source.Pages) graphics.DrawPage(page, 0, 0, 10);
        });
        // It opens, is saved and is imported, and a page of it is drawn on.
        var doc = PdfDocument.Open(file);
        for (int i = 0; i < 3; i++) doc.Pages[0].CreateGraphics().Dispose();
        Equal(Count, PdfDocument.Open(doc.ToArray()).Pages.Count);
        var target = new PdfDocument();
        target.ImportPages(PdfDocument.Open(file));
        Equal(Count, target.Pages.Count);
        Equal(0, Stamped(SharedArray(900)).Warnings.Count, "fewer:");
    }

    [Fact]
    public static void ThePagesAreNotCountedThroughForEachPageThatIsDrawnOnOrDrawn()
    {
        // That took ten times as long as opening the file, and now it takes one or two times as long.
        const int Count = 40_000;
        byte[] file = RawPdf.Build("/Root 1 0 R", ["<</Type /Catalog /Pages 2 0 R>>", $"<</Type /Pages /MediaBox [0 0 200 200] /Kids [{Refs(4, Count)}] /Count {Count}>>", RawPdf.Stream("", "q Q"u8.ToArray()),
            .. Enumerable.Repeat("<</Type /Page /Parent 2 0 R /Contents [3 0 R 3 0 R]>>", Count)]);
        double opening = double.MaxValue, drawing = double.MaxValue;
        for (int i = 0; i < 3; i++)
        {
            PdfDocument? doc = null;
            opening = Math.Min(opening, ThreadCpu.Cost(() => doc = PdfDocument.Open(file)).Seconds);
            drawing = Math.Min(drawing, ThreadCpu.Cost(() => { foreach (var page in doc!.Pages) page.ReadContent(page.Dictionary.GetArray("Contents")!, 0, 2, out _); }).Seconds);
            Equal(0L, doc!.ContentChecks, "steps to find the places of pages:");
        }
        True(drawing < 4 * opening + 0.1, $"{drawing:N2} s to read the content of the pages, and {opening:N2} s to open the file");
    }

    /// <summary>A stream that never ends.</summary>
    private sealed class Endless : Stream
    {
        public long Given;
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) { Given += buffer.Length; return new(buffer.Length); }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    [Fact]
    public static async Task AStreamWithoutAnEndIsReadNoFurtherThanAnArrayHolds()
    {
        const int Most = 1_000_000;     // in place of the 2 GB that an array holds
        var stream = new Endless();
        var refused = await Assert.ThrowsAsync<IOException>(() => PdfDocument.ReadAllAsync(stream, -1, new CancellationTokenSource(TimeSpan.FromSeconds(20)).Token, Most));
        Assert.Contains("larger than 2 GB", refused.Message, StringComparison.Ordinal);
        True(stream.Given <= Most + ChunkedBuffer.Size, $"{stream.Given:N0} bytes were read");
    }

    /// <summary>NUXPDF-169. The file that ToArray gives is put together in chunks of 80 KiB. A small file took such a chunk too, 80 KiB for 1 KiB.</summary>
    [Fact]
    public static void ASmallFileTakesLittleMemoryToSave()
    {
        var doc = PdfDocument.Open(RawPdf.Build("/Root 1 0 R", "<</Type /Catalog /Pages 2 0 R>>", "<</Type /Pages /Count 1 /Kids [3 0 R]>>", "<</Type /Page /Parent 2 0 R /MediaBox [0 0 300 120]>>"));
        doc.ToArray();
        long allocated = Allocated(() => doc.ToArray());
        True(allocated < 60_000, $"a file of {doc.ToArray().Length:N0} bytes takes {allocated:N0} bytes to save");
    }

    /// <summary>The chunks grow to 80 KiB and no further, and hold what was written, however it was cut.</summary>
    [Theory, InlineData(1), InlineData(4096), InlineData(5000), InlineData(400_000)]
    public static void ChunksThatGrowHoldWhatWasWritten(int cut)
    {
        byte[] data = Enumerable.Range(0, 400_000).Select(i => (byte)(i * 31 >> 3)).ToArray();
        var buffer = new ChunkedBuffer(first: 4096);
        Equal(0, buffer.Chunks.Count());
        for (int at = 0; at < data.Length; at += cut) buffer.Write(data.AsSpan(at, Math.Min(cut, data.Length - at)));
        Equal("4096 8192 16384 32768 65536 81920 81920 81920 27264", string.Join(' ', buffer.Chunks.Select(chunk => chunk.Length)));
        True(buffer.ToArray().AsSpan().SequenceEqual(data), "the bytes are the same");
        Equal(400_000L, buffer.Length);
    }
}
