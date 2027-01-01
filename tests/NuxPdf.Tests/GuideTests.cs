using System.Globalization;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// The samples write files with plain names, as a reader's own program would, so they are run in a folder of
/// their own that is made the current one. Nothing else may run meanwhile.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class GuideCollection
{
    public const string Name = "Guide samples";
}

/// <summary>
/// The guide in docs/guide and the samples in samples/Docs that it shows. Every sample is run and what it makes
/// is checked; every page shows its samples exactly as they are in the code, and what they print exactly as they
/// print it; and a page holds no C# that is not a sample. To write the samples into the pages after changing
/// one, run the tests once with the environment variable NUXPDF_UPDATE_GUIDE set to 1.
/// </summary>
[Collection(GuideCollection.Name)]
public static class GuideTests
{
    private const string UpdateVariable = "NUXPDF_UPDATE_GUIDE";

    /// <summary>What running the samples left behind.</summary>
    /// <param name="Made">The PDFs that each sample wrote, as they were right after it. A later sample may write a file of the same name.</param>
    private sealed record Run(string Folder, Dictionary<string, string> Printed, Dictionary<string, Exception> Failed, SortedDictionary<string, List<GuideExamples.Made>> Made)
    {
        public string Path(string file) => System.IO.Path.Combine(Folder, file);
        public byte[] Bytes(string file) => File.ReadAllBytes(Path(file));
        public PdfDocument Open(string file, string password = "") => PdfDocument.Open(Bytes(file), password);
    }

    private static readonly Lazy<Run> Samples = new(RunAll);

    private static IEnumerable<MethodInfo> SampleMethods() =>
        typeof(GettingStartedSamples).Assembly.GetExportedTypes()
            .Where(type => type.Name.EndsWith("Samples", StringComparison.Ordinal))
            .OrderBy(type => type.Name, StringComparer.Ordinal)
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
                .OrderBy(method => method.Name, StringComparer.Ordinal));

    private static byte[] Numbered(string name, int pages)
    {
        var doc = new Document { Title = name };
        var section = doc.AddSection();
        for (int i = 1; i <= pages; i++)
        {
            if (i > 1) section.AddPageBreak();
            section.AddParagraph($"{name}, page {i}");
        }
        return doc.Render().ToArray();
    }

    /// <summary>The colours of the corners of a page of <see cref="CornerPages"/>: top left, top right, bottom left, bottom right.</summary>
    internal static readonly PdfColor[] Corners = [PdfColor.FromRgb(255, 0, 0), PdfColor.FromRgb(0, 255, 0), PdfColor.FromRgb(0, 0, 255), PdfColor.FromRgb(255, 255, 0)];

    /// <summary>
    /// Pages that are turned and show only a part of their paper: 300 by 200 points of it, or 200 by 300, all grey with a
    /// square of 40 points in each corner as it is seen. The rest of the paper is black. The crop box names its corners the
    /// other way round, which a file may do.
    /// </summary>
    internal static byte[] CornerPages(params int[] rotations)
    {
        var pdf = new PdfDocument();
        foreach (int rotation in rotations)
        {
            var page = pdf.AddPage(new PageSize(400, 330));
            using (var all = page.CreateGraphics()) all.DrawRectangle(null, PdfColor.Black, 0, 0, 400, 330);
            page.Dictionary["CropBox"] = new PdfArray(360, 230, 60, 30);
            page.Rotation = rotation;
            using var g = page.CreateGraphics();
            g.DrawRectangle(null, PdfColor.FromRgb(200, 200, 200), 0, 0, page.Width, page.Height);
            for (int i = 0; i < 4; i++) g.DrawRectangle(null, Corners[i], i % 2 * (page.Width - 40), i / 2 * (page.Height - 40), 40, 40);
        }
        return pdf.ToArray();
    }

    /// <summary>The file members.json of the sample LettersFromJson, as the page shows it.</summary>
    private const string Members = """
        [
          { "name": "Ada Winter", "street": "1 Mill Lane", "city": "Springfield", "joined": "2019-04-01", "due": 45.5 },
          { "name": "Ben Okafor", "street": "7 High Street", "city": null, "joined": "2024-11-15" }
        ]
        """;

    private static readonly byte[] InvoiceData = [0xEF, 0xBB, 0xBF, .. InvoiceTests.Xml("urn:cen.eu:en16931:2017", "\r\n<own  number = '2027-0042' >\t</own >\r\n")];
    private static readonly DateTime InvoiceDataChanged = new(2027, 1, 13, 9, 30, 15, DateTimeKind.Utc);

    /// <summary>The white rectangles that codes are drawn on.</summary>
    private static List<PdfRect> WhiteSquares(PdfPage page) => PageContent.Of(page).Fills.Where(fill => fill.Color == PdfColor.White).Select(fill => fill.Area).ToList();

    /// <summary>What another program reads in the codes, one after the other. Without one the test is skipped, so this comes last in it.</summary>
    private static string TextsOfCodes(Run run, string file, params PdfRect[] codes)
    {
        byte[] pdf = run.Bytes(file);
        return string.Join("|", CodeReader.Read([.. codes.Select(at => new CodeReader.Place(pdf, 1, at.X, at.Y, at.Width, at.Height))]).Select(code => code?.Text));
    }

    /// <summary>What an independent program says of the signatures of a file, whose names have to be these. Without one the test is skipped, so this comes last in it.</summary>
    private static string SignedAs(Run run, string file, string names)
    {
        var fields = run.Open(file).OwnForm!.Dictionary.GetArray("Fields")!.Items.Select(item => (PdfDictionary)item.Resolve()).Where(field => field.GetName("FT") == "Sig");
        Equal(names, string.Join(", ", fields.Select(field => ((PdfString)field.GetDict("V")!.Get("Name")!).ToText())));
        return SignatureReader.Read((run.Bytes(file), ""))[0];
    }

    /// <summary>One of the places of a field, from the bottom left of its page.</summary>
    private static PdfRect FieldPlace(PdfFormField field, int which)
    {
        var r = ((PdfDictionary)field.Dictionary.GetArray("Kids")!.Items[which].Resolve()).GetArray("Rect")!;
        return new PdfRect(r.Number(0), r.Number(1), r.Number(2) - r.Number(0), r.Number(3) - r.Number(1));
    }

    /// <summary>The files the samples read, under the names the samples use.</summary>
    private static void Prepare(string folder)
    {
        void Copy(string asset, string? name = null) => File.Copy(Asset(asset), Path.Combine(folder, name ?? asset));
        void Write(string name, PdfDocument pdf) => File.WriteAllBytes(Path.Combine(folder, name), pdf.ToArray());
        Write("form.pdf", GuideInputs.Form());
        File.Copy(GuideInputs.Picture("logo.png"), Path.Combine(folder, "logo.png"));
        File.Copy(GuideInputs.Picture("chart.png"), Path.Combine(folder, "chart.png"));
        Copy(Path.Combine("svg", "logo.svg"), "logo.svg");
        Copy(Path.Combine("svg", "plan.svg"), "plan.svg");
        Write("contract.pdf", GuideInputs.Contract());
        File.Copy(GuideInputs.Picture("harbour.jpg"), Path.Combine(folder, "photo.jpg"));
        File.Copy(GuideInputs.Picture("harbour.jpg"), Path.Combine(folder, "site.jpg"));
        // The folder of fonts an application brings along.
        Directory.CreateDirectory(Path.Combine(folder, "fonts"));
        Copy("DejaVuSans.ttf", Path.Combine("fonts", "DejaVuSans.ttf"));
        Copy("DejaVuSans-Bold.ttf", Path.Combine("fonts", "DejaVuSans-Bold.ttf"));
        // For the page on languages: DejaVu Sans with the characters of its program, under the name of the file that the page says to download, which is not in the repository.
        Directory.CreateDirectory(Path.Combine(folder, "noto"));
        File.WriteAllBytes(Path.Combine(folder, "noto", "NotoSansJP[wght].ttf"), HostileFiles.WithTable(File.ReadAllBytes(Asset("DejaVuSans.ttf")), "cmap",
            HostileFiles.CharacterMapOfGroups([(0x20u, 0x7Eu, 3u), (0x4E2Du, 0x4E2Du, 100u), (0x592Au, 0x592Au, 101u), (0x7530u, 0x7530u, 102u), (0x90CEu, 0x90CEu, 103u)])));
        // A font with the characters of the sample alone, under the name that the guide gives: no font for Japanese is in the repository.
        File.WriteAllBytes(Path.Combine(folder, "NotoSansJP-Regular.ttf"), TestFonts.WithCharacters(TestFonts.BuiltIn("Arimo-Regular"), "Noto Sans JP", "田中太郎"));
        Write("a.pdf", GuideInputs.Report());
        Write("b.pdf", GuideInputs.Plan());
        Write("our-letter.pdf", GuideInputs.Letter());
        File.WriteAllBytes(Path.Combine(folder, "received.pdf"), Received());
        File.WriteAllBytes(Path.Combine(folder, "received-signed.pdf"), SignedFiles.ByAnna());
        File.WriteAllBytes(Path.Combine(folder, "company-root.cer"), SignedFiles.Root.RawData);
        Write("letterhead.pdf", GuideInputs.Letterhead());
        Write("slides.pdf", GuideInputs.Slides());
        // The same sample runs a second time in a folder of its own, with pages that are turned and cropped.
        string corners = Directory.CreateDirectory(Path.Combine(folder, "corners")).FullName;
        File.WriteAllBytes(Path.Combine(corners, "our-letter.pdf"), Numbered("A", 3));
        File.WriteAllBytes(Path.Combine(corners, "letterhead.pdf"), CornerPages(90));
        File.WriteAllBytes(Path.Combine(corners, "slides.pdf"), CornerPages(0, 90, 180, 270));
        Write("chapters.pdf", GuideInputs.Handbook());
        foreach (string region in new[] { "north", "south" }) Write(region + ".pdf", GuideInputs.Region(region));
        File.WriteAllText(Path.Combine(folder, "members.json"), Members);
        File.WriteAllText(Path.Combine(folder, "upload.pdf"), "This is a text file that somebody named upload.pdf.");
        // A PNG file of a hundred bytes whose header claims 30,000 by 30,000 pixels, and a font with eleven
        // bytes of its kerning overwritten (a sample of the code review behind NUXPDF-28).
        File.WriteAllBytes(Path.Combine(folder, "upload.png"), HostileFiles.Png(30_000, 30_000, colorType: 2, bitDepth: 8, interlaced: false, HostileFiles.Zlib(new byte[10])));
        Copy(Path.Combine("damaged", "DejaVuSans-Bold-kerning-classes-65535.ttf"), "upload.ttf");

        // Data of an invoice that another program made: a byte order mark, Windows line ends and white space, all of which have to stay.
        File.WriteAllBytes(Path.Combine(folder, "invoice-data.xml"), InvoiceData);
        File.SetLastWriteTimeUtc(Path.Combine(folder, "invoice-data.xml"), InvoiceDataChanged);

        // A file that lost its end: everything from its cross-reference table on is missing.
        var whole = PdfDocument.Open(GuideInputs.Plan().ToArray());
        whole.CompressObjects = false;
        string report = Encoding.Latin1.GetString(whole.ToArray());
        File.WriteAllBytes(Path.Combine(folder, "cut-off.pdf"), Encoding.Latin1.GetBytes(report[..(report.LastIndexOf("\nxref\n", StringComparison.Ordinal) + 1)]));

        var secret = PdfDocument.Open(GuideInputs.Confidential().ToArray());
        secret.Security.Encrypt("open-me", "change-me", PdfPermissions.Print);
        secret.Save(Path.Combine(folder, "protected.pdf"));

        // A form with a drop-down whose options have values of their own, and a text field that takes five characters.
        OrderForm().Save(Path.Combine(folder, "order-form.pdf"));

        TwoPlaces().Save(Path.Combine(folder, "two-places.pdf"));

        // Contracts to search: one with the words over the end of a line, one that is a picture, and one that forbids copying.
        Directory.CreateDirectory(Path.Combine(folder, "contracts"));
        Write(Path.Combine("contracts", "lease.pdf"), GuideInputs.Lease());
        var scan = new PdfDocument();
        var sheet = scan.AddPage(PageSize.A4);
        sheet.Graphics.DrawImage(PdfImage.FromFile(Asset("photo.jpg")), 0, 0, sheet.Width, sheet.Height);
        scan.Save(Path.Combine(folder, "contracts", "scan.pdf"));
        var closed = PdfDocument.Open(Numbered("notice period", 1));
        closed.Security.Encrypt("", "the-author", PdfPermissions.Print);
        closed.Save(Path.Combine(folder, "contracts", "sealed.pdf"));
        // A bill as a supplier sends it.
        var bill = new Document { Title = "Bill", Language = "en-GB" };
        var rows = bill.AddSection().AddTable();
        foreach (string[] row in new string[][] { ["Item", "Amount"], ["Work", "1,000.00"], ["Net", "1,040.00"], ["VAT 20%", "208.00"], ["Total", "1,248.00"] }) rows.AddRow(row);
        bill.Render().Save(Path.Combine(folder, "bill.pdf"));

        // A form as many are published: anyone opens it, it permits filling in, and only the publisher can change it.
        var locked = PdfDocument.Open(GuideInputs.Form().ToArray());
        locked.Security.Encrypt("", "the-publisher", PdfPermissions.Print | PdfPermissions.FillForms);
        locked.Save(Path.Combine(folder, "locked-form.pdf"));
    }

    /// <summary>
    /// A tagged file that says more than its pages show. What has to go is a text that begins with Secret, each another
    /// one, in every place that the sample BeforeYouPassAFileOn names.
    /// </summary>
    private static byte[] Received()
    {
        static PdfRef Stream(string text, string type) =>
            new(PdfStream.Create(Encoding.ASCII.GetBytes(text), compress: false, new PdfDictionary { ["Type"] = new PdfName(type) }));
        static PdfDictionary Script(string text) => new() { ["S"] = new PdfName("JavaScript"), ["JS"] = PdfString.FromText(text) };
        static PdfDictionary Mark(string type) => new() { ["Type"] = new PdfName("Annot"), ["Subtype"] = new PdfName(type), ["Rect"] = new PdfArray(10, 10, 30, 30) };

        var doc = new Document { Title = "SecretTitle", Author = "SecretAuthor" };
        doc.AddSection().AddHeading("SecretPage");
        var kept = doc.AddSection();
        kept.AddHeading("Application for a berth");
        kept.AddParagraph("I would like to rent a berth for a sailing boat of eight metres, from April to October 2027. The boat has a motor of 6 horsepower and is insured.");
        kept.AddParagraph("I sail with two friends, mostly at weekends. A berth near the ramp would help us, because one of us uses a wheelchair.");
        kept.AddParagraph("Pictures of the boat: ").AddLink("www.example.com/boat", "https://www.example.com/boat");
        var pdf = PdfDocument.Open(doc.Render().ToArray());
        var form = PdfDocument.Open(GuideInputs.Form().ToArray());
        form.Form["name"].SetValue("Eva Lindgren");
        pdf.ImportPages(form);
        pdf.Trailer.GetDict("Info")!["Company"] = PdfString.FromText("SecretCompany");

        var attached = new PdfRef(new PdfDictionary { ["Type"] = new PdfName("Filespec"), ["F"] = PdfString.FromText("SecretFileName"), ["EF"] = new PdfDictionary { ["F"] = Stream("SecretFile", "EmbeddedFile") } });
        pdf.Catalog["Names"] = new PdfDictionary
        {
            ["EmbeddedFiles"] = new PdfDictionary { ["Names"] = new PdfArray(new PdfObject[] { PdfString.FromText("SecretKey"), attached }) },
            ["JavaScript"] = new PdfDictionary { ["Names"] = new PdfArray(new PdfObject[] { PdfString.FromText("SecretScriptName"), Script("SecretScript") }) },
        };
        pdf.Catalog["OpenAction"] = Script("SecretOpening");
        var page = pdf.Pages[1];
        foreach (var holder in new[] { pdf.Catalog, page.Dictionary })
        {
            string where = ReferenceEquals(holder, pdf.Catalog) ? "File" : "Page";
            holder["AF"] = new PdfArray(new PdfObject[] { attached });
            holder["AA"] = new PdfDictionary { ["O"] = Script("SecretAction" + where) };
            holder["PieceInfo"] = new PdfDictionary { ["Program"] = PdfString.FromText("SecretPiece" + where) };
        }
        page.Dictionary["Metadata"] = Stream("<x>SecretPageData</x>", "Metadata");
        page.Dictionary["Thumb"] = Stream("SecretSmallPicture", "XObject");
        page.Dictionary.GetDict("Resources")!["Properties"] = new PdfDictionary { ["MC0"] = new PdfRef(new PdfDictionary { ["Metadata"] = Stream("<x>SecretGraphic</x>", "Metadata") }) };
        var comment = Mark("Text");
        comment["Contents"] = PdfString.FromText("SecretComment");
        comment["T"] = PdfString.FromText("SecretPerson");
        var file = Mark("FileAttachment");
        file["FS"] = attached;
        var remark = new PdfRef(comment);
        foreach (var mark in new[] { remark, new PdfRef(file) }) page.Dictionary.GetArray("Annots")!.Add(mark);
        // The tags lead to the comment too.
        var tags = pdf.Catalog.GetDict("StructTreeRoot")!;
        tags["K"] = new PdfArray(new PdfObject[] { tags["K"]!, new PdfRef(new PdfDictionary { ["S"] = new PdfName("Annot"), ["K"] = new PdfDictionary { ["Type"] = new PdfName("OBJR"), ["Obj"] = remark } }) });
        pdf.CompressObjects = false;
        return pdf.ToArray();
    }

    /// <summary>The texts that begin with Secret in a file: in its strings and in its streams, unpacked.</summary>
    private static SortedSet<string> SecretsIn(byte[] file)
    {
        var found = new SortedSet<string>(StringComparer.Ordinal);
        var seen = new HashSet<PdfObject>(ReferenceEqualityComparer.Instance);
        var left = new Stack<PdfObject>([PdfDocument.Open(file).Trailer]);
        void Look(string text) { foreach (Match match in Regex.Matches(text, "Secret[A-Za-z]+")) found.Add(match.Value); }
        while (left.TryPop(out var next))
        {
            var value = next.Resolve();
            if (!seen.Add(value)) continue;
            if (value is PdfString text) Look(text.ToText());
            if (value is PdfStream stream) Look(Encoding.Latin1.GetString(stream.Decode()));
            if (value is PdfDictionary dictionary) foreach (var entry in dictionary.Entries.Values) left.Push(entry);
            if (value is PdfStream { Dictionary: var about }) left.Push(about);
            if (value is PdfArray array) foreach (var item in array.Items) left.Push(item);
        }
        return found;
    }

    /// <summary>Where the field of <see cref="TwoPlaces"/> stands on each of its pages, as the page is shown.</summary>
    private static readonly PdfRect[] Places = [new(100, 50, 200, 24), new(40, 70, 150, 30)];

    /// <summary>A form with one text field, of five characters at most, on an upright page and on one that is turned and cropped.</summary>
    private static PdfDocument TwoPlaces()
    {
        var made = new PdfDocument();
        var kids = new PdfArray();
        var field = new PdfRef(new PdfDictionary { ["FT"] = new PdfName("Tx"), ["T"] = PdfString.FromText("reference"), ["MaxLen"] = new PdfNumber(5), ["Kids"] = kids });
        foreach (var place in Places)
        {
            var page = made.AddPage();
            if (kids.Count == 1)
            {
                page.Dictionary["CropBox"] = new PdfArray(500, 700, 50, 30);
                page.Rotation = 90;
            }
            var (x1, y1) = page.ToPdf(place.X, place.Y);
            var (x2, y2) = page.ToPdf(place.Right, place.Bottom);
            var widget = new PdfRef(new PdfDictionary
            {
                ["Type"] = new PdfName("Annot"), ["Subtype"] = new PdfName("Widget"), ["P"] = page.Ref, ["F"] = new PdfNumber(4), ["Parent"] = field,
                ["Rect"] = new PdfArray(x1, y1, x2, y2), ["MK"] = new PdfDictionary { ["R"] = new PdfNumber(page.Rotation) },
            });
            kids.Add(widget);
            page.Dictionary["Annots"] = new PdfArray(new PdfObject[] { widget });
            using var g = page.CreateGraphics();
            PdfFont bold = new(PdfFontFamily.Arimo.Bold, 20), regular = new(PdfFontFamily.Arimo.Regular, 11);
            g.DrawString(kids.Count == 1 ? "Delivery note" : "Packing list", bold, PdfColor.FromHex("#0B3C5D"), 40, 34);
            g.DrawString(kids.Count == 1 ? "Reference" : "Reference, as on the delivery note", regular, PdfColor.Black, 40, kids.Count == 1 ? 66 : 62);
            g.DrawRectangle(new PdfPen(PdfColor.Gray, 0.75), null, place.X, place.Y, place.Width, place.Height);
            string[] goods = kids.Count == 1 ? ["To: Quillworth Boats, 7 High Street, Springfield", "By our own van, on 12 March 2027, before noon", "Received by:"] : ["Box 1: twelve lamps", "Box 2: posts and screws", "On a reel: 180 m of cable"];
            for (int i = 0; i < goods.Length; i++) g.DrawString(goods[i], regular, PdfColor.Black, 40, 130 + i * 22);
        }
        made.Catalog["AcroForm"] = new PdfRef(new PdfDictionary { ["Fields"] = new PdfArray(new PdfObject[] { field }), ["DA"] = FlattenForms.Operators("/Helv 10 Tf 0 g"),
            ["DR"] = FlattenForms.One("Font", FlattenForms.One("Helv", new PdfDictionary { ["Type"] = new PdfName("Font"), ["Subtype"] = new PdfName("Type1"), ["BaseFont"] = new PdfName("Helvetica"), ["Encoding"] = new PdfName("WinAnsiEncoding") })) });
        return made;
    }

    private static PdfDocument OrderForm()
    {
        static PdfString Text(string text) => PdfString.FromText(text);
        var made = new PdfDocument();
        var page = made.AddPage(PageSize.Letter);
        PdfFont bold = new(PdfFontFamily.Arimo.Bold, 20), regular = new(PdfFontFamily.Arimo.Regular, 10);
        page.Graphics.DrawString("Order a rain jacket", bold, PdfColor.FromHex("#0B3C5D"), 72, 60);
        foreach (var (caption, y) in new[] { ("Country", 88), ("Size", 128), ("Postcode", 178) })
        {
            page.Graphics.DrawString(caption, regular, PdfColor.Black, 72, y);
            page.Graphics.DrawRectangle(new PdfPen(PdfColor.Gray, 0.75), null, 72, y + 4, 200, caption == "Size" ? 30 : 20);
        }
        page.Graphics.DrawString("We send it within three days. The jacket costs 48.00 with the postage.", regular, PdfColor.Black, 72, 240);
        PdfRef Field(string name, string type, int flags, double top)
        {
            var field = new PdfDictionary
            {
                ["Type"] = new PdfName("Annot"), ["Subtype"] = new PdfName("Widget"), ["P"] = page.Ref, ["F"] = new PdfNumber(4),
                ["Rect"] = new PdfArray(72, top - (name == "size" ? 30 : 20), 272, top), ["FT"] = new PdfName(type), ["T"] = Text(name), ["Ff"] = new PdfNumber(flags),
            };
            return new PdfRef(field);
        }
        var country = Field("country", "Ch", 1 << 17, 700);
        ((PdfDictionary)country.Value)["Opt"] = new PdfArray(new PdfObject[] { new PdfArray(new PdfObject[] { Text("DE"), Text("Germany") }), new PdfArray(new PdfObject[] { Text("FR"), Text("France") }) });
        var size = Field("size", "Ch", 0, 660);
        ((PdfDictionary)size.Value)["Opt"] = new PdfArray(new PdfObject[] { Text("Small"), Text("Large") });
        // The greatest length stands on the group that the field is in.
        var postcode = Field("postcode", "Tx", 0, 610);
        var address = new PdfRef(new PdfDictionary { ["T"] = Text("address"), ["MaxLen"] = new PdfNumber(5), ["Kids"] = new PdfArray(new PdfObject[] { postcode }) });
        ((PdfDictionary)postcode.Value)["Parent"] = address;
        page.Dictionary["Annots"] = new PdfArray(new PdfObject[] { country, size, postcode });
        made.Catalog["AcroForm"] = new PdfRef(new PdfDictionary { ["Fields"] = new PdfArray(new PdfObject[] { country, size, address }), ["DA"] = FlattenForms.Operators("/Helv 10 Tf 0 g"),
            ["DR"] = FlattenForms.One("Font", FlattenForms.One("Helv", new PdfDictionary { ["Type"] = new PdfName("Font"), ["Subtype"] = new PdfName("Type1"), ["BaseFont"] = new PdfName("Helvetica"), ["Encoding"] = new PdfName("WinAnsiEncoding") })) });
        return made;
    }

    private static Run RunAll()
    {
        string folder = Directory.CreateTempSubdirectory("nuxpdf-guide-").FullName;
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try { Directory.Delete(folder, recursive: true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        };
        Prepare(folder);
        var run = new Run(folder, new(), new(), new(StringComparer.Ordinal));
        string before = Directory.GetCurrentDirectory();
        var console = Console.Out;
        // The samples do not go online: the time stamp server is one of the tests, and it sees what a real one would.
        HttpClient.Server = async request =>
        {
            Equal("POST https://timestamp.example.com/ application/timestamp-query", $"{request.Method} {request.RequestUri} {request.Content!.Headers.ContentType}");
            return new HttpResponseMessage { Content = new ByteArrayContent(new TestTimeStampServer().Answer(await request.Content.ReadAsByteArrayAsync())) };
        };
        try
        {
            Directory.SetCurrentDirectory(folder);
            GuideExamples.TakeWritten(folder); // the files the samples read are not what they make
            foreach (var method in SampleMethods())
            {
                using var printed = new StringWriter();
                Console.SetOut(printed);
                try
                {
                    // A sample that uses await returns a task. It runs to its end before the next one starts.
                    if (method.Invoke(null, null) is Task task) task.GetAwaiter().GetResult();
                }
                catch (TargetInvocationException e) { run.Failed[method.Name] = e.InnerException ?? e; }
                catch (Exception e) when (typeof(Task).IsAssignableFrom(method.ReturnType)) { run.Failed[method.Name] = e; }
                run.Printed[method.Name] = printed.ToString().ReplaceLineEndings("\n");
                if (GuideExamples.TakeWritten(folder) is { Count: > 0 } made) run.Made[method.Name] = made;
            }
            // The one that checks a file is asked about one more: a second person of the same company signed, whose box can cover the text.
            File.WriteAllBytes("received-signed.pdf", new NuxPdf.Signing.PdfSigner(SignedFiles.Ben) { Box = new(0, new(0, 0, 300, 300)) }.Sign(SignedFiles.ByAnna()));
            using var again = new StringWriter();
            Console.SetOut(again);
            SampleMethods().Single(method => method.Name == "CheckASignedFile").Invoke(null, null);
            run.Printed["CheckASignedFile, signed by two"] = again.ToString().ReplaceLineEndings("\n");
            Directory.SetCurrentDirectory(Path.Combine(folder, "corners"));
            PageOnPageSamples.APageOnAPage();
        }
        finally
        {
            Console.SetOut(console);
            Directory.SetCurrentDirectory(before);
        }
        return run;
    }

    private static int Count(PdfPage page, string kind) => page.Dictionary.GetDict("Resources")?.GetDict(kind)?.Entries.Count ?? 0;
    private static int Annotations(PdfPage page) => page.Dictionary.GetArray("Annots")?.Count ?? 0;
    private static bool IsLandscape(PdfPage page) => page.Width > page.Height;

    private static void Pages(Run run, string file, int expected) => Equal(expected, run.Open(file).Pages.Count, "pages of " + file);

    /// <summary>
    /// Where each run of text on a page starts: the size of its font, and x and y in points from the top-left
    /// corner. With it a check can tell that text is where the comments of a sample say it is.
    /// </summary>
    private static List<(double Size, double X, double Y)> TextStarts(PdfPage page) =>
        Regex.Matches(ContentOf(page), @"/\S+ ([0-9.]+) Tf 1 0 0 -1 ([0-9.]+) ([0-9.]+) Tm")
            .Select(match => (Number(match.Groups[1]), Number(match.Groups[2]), Number(match.Groups[3]))).ToList();

    /// <summary>The structure elements of a tagged file, from its root down.</summary>
    internal static IEnumerable<PdfDictionary> Elements(PdfObject? node) => node?.Resolve() switch
    {
        PdfDictionary element => new[] { element }.Concat(Elements(element.Get("K"))),
        PdfArray kids => kids.Items.SelectMany(Elements),
        _ => [],
    };

    /// <summary>The lines of a page from the top, each with its texts from the left, separated by |.</summary>
    private static List<string> Lines(PdfPage page) => PageContent.Of(page).Texts.GroupBy(text => Math.Round(text.Y, 1)).OrderBy(line => line.Key)
        .Select(line => string.Join("|", line.OrderBy(text => text.X).Select(text => text.Value))).ToList();

    private static double Number(Group group) => double.Parse(group.Value, CultureInfo.InvariantCulture);

    /// <summary>Where the text ends on the line whose letters stand at y, measured in the saved file with the widths of its font.</summary>
    private static double EndOfLine(PdfPage page, double y) => PageContent.Of(page).Texts.Where(text => Math.Abs(text.Y - y) < 0.05).Max(text => text.ShownRight);

    private static void Close(double expected, double actual, double within, string what) =>
        True(Math.Abs(expected - actual) <= within, FormattableString.Invariant($"{what}: expected {expected:0.###} but was {actual:0.###}"));

    /// <summary>
    /// The one page of a look of good-documents.md, after what holds for all three: title, language, paper, tags, text
    /// between the margins, none smaller than 8.5 points, and each text with a contrast of 4.5 to 1 against what is behind it.
    /// </summary>
    private static PageContent Look(Run run, string file, string title, string language, PageSize paper, double margin)
    {
        var pdf = run.Open(file);
        Equal(title, pdf.Info.Title);
        Equal(language, pdf.Language);
        True(pdf.Catalog.GetDict("StructTreeRoot") is not null, file + " is tagged");
        var page = pdf.Pages.Single();
        Close(paper.Width, page.Width, 0.01, "the paper is as wide as the sample says");
        Close(paper.Height, page.Height, 0.01, "the paper is as high as the sample says");
        var content = PageContent.Of(page);
        foreach (var text in content.Texts.Where(text => text.Value.Trim() != ""))
        {
            True(text.X >= margin - 0.05 && text.ShownRight <= paper.Width - margin + 0.05, $"\"{text.Value}\" is between the margins of {file}");
            True(text.Size >= 8.5, $"\"{text.Value}\" is {text.Size} points");
            var behind = content.Fills.LastOrDefault(fill => fill.Area.X <= text.X && fill.Area.X + fill.Area.Width >= text.X
                && fill.Area.Y <= text.Y && fill.Area.Y + fill.Area.Height >= text.Y)?.Color ?? PdfColor.White;
            double a = Luminance(text.Color), b = Luminance(behind), contrast = (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
            True(contrast >= 4.5, $"\"{text.Value}\" in {file} has a contrast of {contrast:0.0} to 1");
        }
        return content;

        // As the accessibility rules for web content (WCAG 2) define it.
        static double Luminance(PdfColor color) => 0.2126 * Linear(color.R) + 0.7152 * Linear(color.G) + 0.0722 * Linear(color.B);
        static double Linear(double part) => part <= 0.04045 ? part / 12.92 : Math.Pow((part + 0.055) / 1.055, 2.4);
    }

    private static PdfFont BodyFont => new(PdfFontFamily.Arimo.Regular, 11);
    private static double WidthOf(string text) => BodyFont.MeasureWidth(text);

    /// <summary>The files attached to a document: the name, what each is to the document, and what it holds.</summary>
    private static List<(string Name, string? Relationship, string Holds)> AttachedTo(PdfDocument pdf) =>
        [.. (pdf.Catalog.GetArray("AF")?.Items ?? []).Select(item => (PdfDictionary)item.Resolve()).Select(file =>
            (file.GetText("UF")!, file.GetName("AFRelationship"), Encoding.UTF8.GetString(((PdfStream)file.GetDict("EF")!.Get("F")!).Decode())))];

    /// <summary>What each sample must have made. A sample without an entry here fails the test.</summary>
    private static readonly Dictionary<string, Action<Run>> Checks = new()
    {
        ["Hello"] = run => Pages(run, "hello.pdf", 1),
        ["SaveToAStreamOrBytes"] = run =>
        {
            Pages(run, "receipt.pdf", 1);
            Pages(run, "receipt-copy.pdf", 1);
            Equal("Receipt", run.Open("receipt-copy.pdf").Info.Title);
        },
        ["SameBytesEveryTime"] = run =>
        {
            var pdf = run.Open("price-list.pdf");
            Equal("Price list", pdf.Info.Title);
            Equal(null, pdf.Info.CreationDate, "the creation date nobody set");
            Equal(null, pdf.Info.ModificationDate, "the modification date nobody set");
            Equal("The same bytes.\n", run.Printed["SameBytesEveryTime"]);
        },
        ["SaveAsynchronously"] = run =>
        {
            Equal("Invoice", run.Open("invoice.pdf").Info.Title);
            Equal("Invoice", run.Open("invoice-copy.pdf").Info.Title);
            Pages(run, "invoice-copy.pdf", 1);
        },
        ["PriceListFromBytes"] = run =>
        {
            var pdf = run.Open("juice-prices.pdf");
            Pages(run, "juice-prices.pdf", 1);
            Equal("Price list", pdf.Info.Title);
            var texts = PageContent.Of(pdf.Pages[0]).Texts;
            True(texts.Count > 4 && texts.All(text => text.Font.Contains("DejaVuSans", StringComparison.Ordinal)), "all text is in the font that was given as bytes: " + string.Join(", ", texts.Select(text => text.Font).Distinct()));
            Equal(1, PageContent.Of(pdf.Pages[0]).Pictures.Count, "the picture that was given as bytes");
        },
        ["NoSetup"] = run =>
        {
            var pdf = run.Open("no-setup.pdf");
            Equal("Welcome", pdf.Info.Title);
            Equal("en-GB", pdf.Language);
            var logo = PdfImage.FromFile(run.Path("logo.png"));
            Equal($"1 page; the logo is {logo.PixelWidth} by {logo.PixelHeight} pixels.\n", run.Printed["NoSetup"]);
        },
        ["LayoutAsText"] = run =>
        {
            string[] pages = run.Printed["LayoutAsText"].Split("\n\n");
            Equal(4, pages.Length); // how to read it, two pages, and the end
            True(pages[1].Contains("\n! This text frame and the Paragraph at 72 103 are drawn over each other.\n"), pages[1]);
            True(pages[2].StartsWith("Page 2 of 2, ") && pages[2].Contains(" rows 32 to 33 of 33, "), pages[2]);
            // The frames are there, and what they show is where the text says.
            var page = PageContent.Of(run.Open("layout.pdf").Pages[1]);
            True(page.Texts.Any(text => text.Value == "Table, rows 32 to 33 of 33"), "the name of the table");
        },
        ["MarkdownAnswer"] = run =>
        {
            Equal("", run.Printed["MarkdownAnswer"], "warnings");
            string tags = TagTree.Of(run.Open("monthly-report.pdf"));
            Assert.StartsWith("Document[H1[\"Monthly report\"] H2[\"Bicycle hire in June\"] P[", tags);
            Assert.Contains("] H3[\"What to do next\"] L[LI[Lbl[\"1.\"] LBody[P[\"Order ten more bicycles:\"] L[LI[Lbl[\"•\"] LBody[P[\"six for the old town\"]]] LI[", tags);
            True(PageContent.Of(run.Open("monthly-report.pdf").Pages.Single()).Lines is { Count: > 2 } lines && lines.TrueForAll(line => line.Y1 == line.Y2), "lines beneath the rows alone");
        },
        ["MarkdownFromACustomer"] = run =>
        {
            Equal(2, run.Printed["MarkdownFromACustomer"].Split('\n', StringSplitOptions.RemoveEmptyEntries).Count(line => line.StartsWith("MarkdownLeftOut: ")), "warnings");
            var pdf = run.Open("delivery-note.pdf");
            string tags = TagTree.Of(pdf);
            True(!tags.Contains("alert") && tags.Contains("P[\"Our plan of the site: plan\"]"), tags);
            Equal(1, pdf.Pages.Single().Dictionary.GetArray("Annots")!.Count, "links");
        },
        ["MarkdownWithSigns"] = run => Equal("Document[H1[\"Order 1042\"] L[LI[Lbl[\"•\"] LBody[P[\"✓ The invoice is paid\"]]] LI[Lbl[\"•\"] LBody[P[\"⚠ The address is new → ask the customer\"]]] LI[Lbl[\"•\"] LBody[P[\"✓ The parts are in the shop\"]]] LI[Lbl[\"•\"] LBody[P[\"✓ The van is free on Friday\"]]]]]",
            TagTree.Of(run.Open("checked.pdf")), "the tags"),
        ["MarkdownWithALook"] = run =>
        {
            string tags = TagTree.Of(run.Open("manual.pdf"));
            True(tags.StartsWith("Document[Figure[") && tags.Contains("BlockQuote[P[\"Call us before"), tags);
            var texts = PageContent.Of(run.Open("manual.pdf").Pages.Single()).Texts;
            Near(72 + 24, texts.Single(text => text.Value.StartsWith("Call us")).X, "the indent of the style Quote");
            Near(8, texts.Single(text => text.Value.StartsWith("retries")).Size, "the size of the style Code");
        },
        ["LayoutBoxes"] = run => True(run.Printed["LayoutBoxes"].StartsWith("The table goes from page 1 to page 2, "), run.Printed["LayoutBoxes"]),
        ["HeadingsAndParagraphs"] = run => Pages(run, "text.pdf", 1),
        ["MarkedText"] = run =>
        {
            var page = PageContent.Of(run.Open("offer.pdf").Pages[0]);
            Near(page.Texts.Single(text => text.Value == "£1,290.00").X, page.Lines.Single().X1, "the line starts with the old price");
            Near(page.Texts.Single(text => text.Value.StartsWith("on 30")).Right, page.Fills.Single().Area.Right, "the color ends with the marked words");
            Near(page.Texts[0].Starts[1] + 2, new PdfFont(PdfFontFamily.Arimo.Regular, 9).MeasureWidth("D") + page.Texts[0].X + 4, "space after the first letter");
        },
        ["ShortenedText"] = run =>
        {
            var texts = PageContent.Of(run.Open("shortened.pdf").Pages[0]).Texts;
            Equal(2, texts.Count(text => text.Value == "…"), "texts that were shortened, the description and the name in the table:");
            True(texts.Exists(text => text.ActualText?.EndsWith("room you want it in.") == true), "all of the description is in the file");
        },
        ["Hyphenation"] = run =>
        {
            var pdf = run.Open("hyphenation.pdf");
            var lines = PageContent.Of(pdf.Pages[0]).Texts.GroupBy(text => Math.Round(text.Y, 1)).Select(line => string.Concat(line.Select(text => text.Value)).TrimEnd()).ToList();
            True(lines.Contains("this agreement, and for the documenta-"), "a word is divided: " + string.Join(" | ", lines));
            True(lines.Contains("Sample Maintenance Limited"), "the name is whole");
            Equal("de", string.Join(",", ((PdfDictionary)pdf.Catalog.GetDict("StructTreeRoot")!.GetArray("K")![0].Resolve()).GetArray("K")!.Items
                .Select(kid => ((PdfDictionary)kid.Resolve()).Get("Lang")?.Resolve()).OfType<PdfString>().Select(language => language.ToText())), "the paragraphs with a language of their own;");
        },
        ["ParagraphFormatting"] = run =>
        {
            var pdf = run.Open("paragraphs.pdf");
            Equal(2, pdf.Pages.Count);
            var lines = TextStarts(pdf.Pages[0]).GroupBy(start => Math.Round(start.Y, 1)).OrderBy(line => line.Key)
                .Select(line => line.OrderBy(start => start.X).ToList()).ToList();
            // Letter paper is 612 points wide. Kerning moves the middle of the line by less than a point.
            Close(306, lines[0][0].X + WidthOf("Centered, with space above and below.") / 2, 1.5, "the middle of the centered line");
            // The justified paragraph is indented 36 points on both sides and its first line 18 more. A justified line
            // is one run of text with wider spaces, and it ends at the right indent.
            Close(72 + 36 + 18, lines[1][0].X, 0.01, "where the first justified line starts");
            Close(72 + 36, lines[2][0].X, 0.01, "where the second justified line starts");
            Equal(1, lines[1].Count, "runs of text in a justified line");
            Close(612 - 72 - 36, EndOfLine(pdf.Pages[0], lines[1][0].Y), 0.01, "where the first justified line ends");
            Close(1.5 * BodyFont.LineHeight, lines[2][0].Y - lines[1][0].Y, 0.01, "lines one and a half line heights apart");
        },
        ["ParagraphBorders"] = run =>
        {
            var page = run.Open("borders.pdf").Pages.Single();
            string content = ContentOf(page);
            var text = TextStarts(page);
            Equal(2, text.Count, "the notice is one line of text, and so is the signature");
            // How far the baseline of a line of text is beneath the top of the line.
            double baseline = (BodyFont.LineHeight - BodyFont.Ascent - BodyFont.Descent) / 2 + BodyFont.Ascent;

            // The box is as wide as the text area: 468 points from x = 72. Its line is 0.75 wide and lies inside the
            // box, so the middle of the line is 0.375 in from each edge.
            var box = Regex.Matches(content, @"([\d.]+) ([\d.]+) ([\d.]+) ([\d.]+) re S").Single();
            Close(72 + 0.375, Number(box.Groups[1]), 0.01, "the left side of the box");
            Close(72 + 0.375, Number(box.Groups[2]), 0.01, "the top of the box");
            Close(468 - 0.75, Number(box.Groups[3]), 0.01, "the width of the box");
            Close(2 * (0.75 + 6) + BodyFont.LineHeight - 0.75, Number(box.Groups[4]), 0.01, "the height of the box");
            Close(72 + 0.75 + 6, text[0].X, 0.01, "the text is 6 points from the left line");
            Close(72 + 0.75 + 6 + baseline, text[0].Y, 0.01, "the text is 6 points beneath the top line");

            // The rule is 48 points beneath the box, 3 inches long and 1 point wide. The text is 2 points beneath it
            // and starts where the rule does: the left side has no line, and so no padding.
            double boxBottom = 72 + 2 * (0.75 + 6) + BodyFont.LineHeight;
            var rule = Regex.Matches(content, @"([\d.]+) w \[\] 0 d ([\d.]+) ([\d.]+) m ([\d.]+) ([\d.]+) l S").Single();
            Close(1, Number(rule.Groups[1]), 0.0001, "the width of the rule");
            Close(72, Number(rule.Groups[2]), 0.01, "where the rule starts");
            Close(72 + PdfUnit.Inch(3), Number(rule.Groups[4]), 0.01, "where the rule ends");
            Close(boxBottom + 48 + 0.5, Number(rule.Groups[3]), 0.01, "the rule is 48 points beneath the box");
            Close(Number(rule.Groups[3]), Number(rule.Groups[5]), 0.0001, "the rule is level");
            Close(72, text[1].X, 0.01, "the signature starts where the rule does");
            Close(boxBottom + 48 + 1 + 2 + baseline, text[1].Y, 0.01, "the signature is 2 points beneath the rule");
            Equal(2, Regex.Matches(content, "/Artifact BMC").Count, "the box and the rule are marked as decoration");
        },
        ["ListsAndLinks"] = run =>
        {
            var pdf = run.Open("lists-and-links.pdf");
            Equal(2, pdf.Pages.Count);
            Equal(3, Annotations(pdf.Pages[0]), "the link to the website, the link to the appendix and its page number, which is a link too");
        },
        ["LongNumberedList"] = run =>
        {
            var texts = run.Open("references.pdf").Pages.Select(PageContent.Of).SelectMany(page => page.Texts).ToList();
            Equal(240, texts.Count, "a number and a text for each entry");
            foreach (var text in texts.Where(t => t.Value.StartsWith("Harbour"))) Close(72 + 26, text.X, 0.01, "the text of every entry starts at the indent");
            foreach (var number in texts.Where(t => t.Value.EndsWith('.') && !t.Value.StartsWith("Harbour"))) Close(72 + 26 - 4.4, number.Right, 0.01, "every number ends a gap before it");
        },
        ["Footnotes"] = run =>
        {
            var page = PageContent.Of(run.Open("footnotes.pdf").Pages.Single());
            var notes = page.Texts.Where(text => text.Size < 9.5 && text.Y > page.Height / 2).ToList();
            Equal("1Without the boats taken back under the guarantee.2See Leases at example.com3Work began in March.", string.Concat(notes.Select(text => text.Shown == "See" || text.Shown.EndsWith("Leases") || text.Shown.Trim() == "at" ? text.Shown.Trim() + " " : text.Shown.Trim())), "the notes at the foot");
            Equal(1, page.Lines.Count(line => line.IsHorizontal && Math.Abs(line.Length - 72) < 0.01), "the short line above them");
        },
        ["AStraightColumnWithFootnotes"] = run =>
        {
            var page = PageContent.Of(run.Open("straight-column.pdf").Pages.Single());
            double[] edges = [.. new[] { "Boats", "1,204", "986", "2,310" }.Select(figure => page.Texts.First(text => text.Value.Trim('\u2007') == figure).Right)];
            foreach (double edge in edges) Close(edges[0], edge, 0.01, "the right edge of a figure");
            Assert.Contains(page.Texts, text => text.Value == "1" && Math.Abs(text.X - edges[0]) < 0.01);
        },
        ["TabStops"] = run => Pages(run, "tab-stops.pdf", 1),
        ["LinesToWriteOn"] = run =>
        {
            var page = PageContent.Of(run.Open("lines.pdf").Pages.Single());
            var lines = page.Lines.OrderBy(line => line.Y1).ThenBy(line => line.X1).ToList();
            Equal(3, lines.Count, "lines to write on");
            // The first starts where "Name: " ends and ends at the stop, 300 points from the left margin of 72.
            Close(page.Texts.Single(text => text.Value.StartsWith("Name")).Right, lines[0].X1, 0.01, "where the line after the name starts");
            Close(72 + 300, lines[0].X2, 0.01, "where the line after the name ends");
            // The two beneath it: from the margin to 200 points, a gap of 40, and on to the right margin.
            Close(lines[1].Y1, lines[2].Y1, 0.0001, "the two lines side by side are level");
            Equal("72, 272, 312, 540", string.Join(", ", new[] { lines[1].X1, lines[1].X2, lines[2].X1, lines[2].X2 }.Select(x => Math.Round(x, 2))), "the two lines side by side");
            True(lines.All(line => line.IsHorizontal && line.Artifact == "" && line.Width == Math.Round(11 / 18.0, 4)), "each is the underline of 11-point text, and decoration");
        },
        ["NamedStyles"] = run =>
        {
            var page = run.Open("styles.pdf").Pages.Single();
            var lines = TextStarts(page).GroupBy(start => Math.Round(start.Y, 1)).OrderBy(line => line.Key)
                .Select(line => line.OrderBy(start => start.X).ToList()).ToList();
            // A heading, two paragraphs of two lines in the style Body, a note of two lines, a heading and one line.
            Equal(13, lines.Count, "lines of text, four of them in the last part");
            double lineHeight = new PdfFont(PdfFontFamily.Arimo.Regular, 10).LineHeight;

            // Both headings are in the style Heading1, which the sample made 18 points and blue.
            Equal("18, 18", string.Join(", ", new[] { lines[0][0].Size, lines[7][0].Size }), "the size of the headings");
            Equal(3, Regex.Matches(ContentOf(page), @"0 0\.2745 0\.549 rg BT /\S+ 18 Tf").Count, "headings in the colour of their style");
            // All other text is 10 points, from the style Normal.
            True(lines.Where((_, index) => index is not (0 or 7 or 9)).All(line => line.All(start => start.Size == 10)), "the text beneath the headings is 10 points");

            // Body: justified, the first line indented by 18 points, and no space after the paragraph.
            Close(72 + 18, lines[1][0].X, 0.01, "where the first Body paragraph starts");
            Close(540, EndOfLine(page, lines[1][0].Y), 0.01, "where the first line of the first Body paragraph ends: it is justified");
            Close(72, lines[2][0].X, 0.01, "where its second line starts");
            // The second paragraph names the style, and looks the same.
            Close(72 + 18, lines[3][0].X, 0.01, "where the paragraph that names the style starts");
            Close(540, EndOfLine(page, lines[3][0].Y), 0.01, "where the paragraph that names the style ends its first line: it is justified");
            Close(lineHeight, lines[3][0].Y - lines[2][0].Y, 0.01, "no space between two Body paragraphs");

            // Note: its own left indent and space before; justified and the first-line indent from Body. Its
            // italic is a third font on the page, after the bold of the headings and the regular of the text.
            Close(72 + 36 + 18, lines[5][0].X, 0.01, "where the note starts");
            Close(540, EndOfLine(page, lines[5][0].Y), 0.01, "where the first line of the note ends: it is justified, which it takes from Body");
            Close(72 + 36, lines[6][0].X, 0.01, "where the second line of the note starts");
            Close(lineHeight + 6, lines[5][0].Y - lines[4][0].Y, 0.01, "6 points above the note");
            Equal(3, Count(page, "Font"), "fonts on the page");

            // The last paragraph set its own first-line indent over that of its style.
            Close(72, lines[8][0].X, 0.01, "where the last paragraph starts");
        },
        ["HeadingStyles"] = run =>
        {
            var pdf = run.Open("heading-styles.pdf");
            var page = pdf.Pages.Single();
            var lines = TextStarts(page).GroupBy(start => Math.Round(start.Y, 1)).OrderBy(line => line.Key).Select(line => line.First()).ToList();
            // The title, three headings with a line of text beneath each, and the banner.
            Equal("28, 16, 11, 16, 11, 16, 11, 16", string.Join(", ", lines.Select(line => line.Size.ToString(CultureInfo.InvariantCulture))), "the sizes of the lines");
            // One heading was given a TextStyle that says italic: it kept the size and the bold of its style.
            var fonts = page.Dictionary.GetDict("Resources")!.GetDict("Font")!.Entries
                .Select(entry => ((PdfDictionary)entry.Value.Resolve()!).GetName("BaseFont")!).ToList();
            Equal(3, fonts.Count, "bold for the headings and the banner, bold italic for one heading, regular for the text");
            Equal(1, fonts.Count(font => font.EndsWith("-BoldItalic")), "the bold italic font, among " + string.Join(", ", fonts));
            Equal(0, fonts.Count(font => font.EndsWith("-Italic")), "no italic font that is not bold, among " + string.Join(", ", fonts));
            // "Contact" has 10 points more above it than "Visitors", which has the 14 of the style.
            Close(10, (lines[3].Y - lines[2].Y) - (lines[5].Y - lines[4].Y), 0.01, "the space that one heading added to that of its style");

            // The four headings are bookmarks and headings for a screen reader, the one added by the name of
            // its style too. The banner has the look and is neither.
            var bookmarks = new List<string>();
            for (var item = pdf.Catalog.GetDict("Outlines")?.GetDict("First"); item != null; item = item.GetDict("Next")) bookmarks.Add(item.GetText("Title") ?? "");
            Equal("Handbook, Opening hours, Contact, Visitors", string.Join(", ", bookmarks), "the bookmarks");
            string content = ContentOf(page);
            Equal(4, Regex.Matches(content, @"/H1 <</MCID").Count, "headings in the page content");
            Equal(4, Regex.Matches(content, @"/P <</MCID").Count, "paragraphs in the page content: three lines of text and the banner");
        },
        ["TableBasics"] = run => Pages(run, "table.pdf", 1),
        ["TableFromObjects"] = run =>
        {
            var texts = PageContent.OfAll(run.Bytes("order-lines.pdf")).Single().Texts;
            Equal("Order 2027-118|Item|Description|Quantity|Price|Delivery|Amount|BN-120|Park bench, oak|4|389.50|9 Mar 2027|1,558.00|PL-004|Hedge plants, |hornbeam|250|1.35|337.50|Total|254|1,895.50",
                string.Join("|", texts.Select(text => text.Value)), "the texts, with an empty cell where the date is null");
            // The amounts end at the right margin of A4, 523.28, less the padding of 4. "Total" is at the left of the table.
            foreach (var text in texts.Where(text => text.Value is "Amount" or "1,558.00" or "337.50" or "1,895.50")) Close(519.28, text.Right, 0.01, text.Value);
            Close(76, texts.Single(text => text.Value == "Total").X, 0.01, "Total");
        },
        ["TableFromADatabase"] = run =>
        {
            var texts = PageContent.OfAll(run.Bytes("stock-from-a-database.pdf")).Single().Texts;
            Equal("Stock|Article|Pieces|Worth|Counted|Park bench, oak|4|1,558.00|1 Mar 2027|Hedge plants, hornbeam|250|337.50|Total|1,895.50",
                string.Join("|", texts.Select(text => text.Value)), "the texts, with an empty cell where the database has no date");
            // The margin at the right is at 523; the column of the dates is 75 wide, and the padding 4.
            foreach (var text in texts.Where(text => text.Value is "Worth" or "1,558.00" or "337.50" or "1,895.50")) Close(523 - 75 - 4, text.Right, 0.01, text.Value);
        },
        ["TableGroupsFromObjects"] = run =>
        {
            var pdf = run.Open("deals.pdf");
            var page = PageContent.Of(pdf.Pages.Single());
            Equal("Deals by region|Customer|E-mail|Revenue|Margin|North|Quillworth Boats|Second year|office@quillworth.example|18,200|4,100|Pebblecove Tours|9,400|-350|Total North|27,600|3,750|" +
                "South|Larkmoor Farm|info@larkmoor.example|12,750|2,980|Total South|12,750|2,980", string.Join("|", page.Texts.Select(text => text.Value)));
            Equal("-350", string.Join(", ", page.Texts.Where(text => text.Color.R > 0.6).Select(text => text.Value)), "in red");
            Equal(8.0, page.Texts.Single(text => text.Value == "Second year").Size, "the smaller line");
            // The links are underlined.
            Equal(7, page.Lines.Where(line => line.Width == 0.5).Select(line => Math.Round(line.Y1, 2)).Distinct().Count(), "a line beneath each of the seven rows under the header");
            True(page.Lines.All(line => line.IsHorizontal), "and no other");
        },
        ["TableBordersAndColors"] = run =>
        {
            var lines = PageContent.OfAll(run.Bytes("table-styled.pdf")).Single().Lines;
            Equal("0.5, 0.5, 0.5, 0.5, 0.5, 0.5, 0.5, 0.5, 1, 1", string.Join(", ", lines.Select(line => line.Width.ToString(CultureInfo.InvariantCulture))), "thin lines beneath four rows of two cells, and one above the total");
        },
        ["TableSpans"] = run =>
        {
            var page = PageContent.OfAll(run.Bytes("table-spans.pdf")).Single();
            PageContent.Text Of(string text, int which = 0) => page.Texts.Where(found => found.Value == text).ElementAt(which);
            var title = Of("Week of 11 January 2027");
            Close(306, (title.X + title.Right) / 2, 0.05, "the title is centered across the four columns");
            Close((Of("English, room 4").Y + Of("Music, hall").Y) / 2, Of("Morning").Y, 0.05, "Morning is in the middle of the two rows it covers");
            Close(Of("Monday").X, Of("Biology, lab 3").X, 0.01, "Biology is under Monday, not under Morning");
            var project = page.Fills.Single(fill => Math.Abs(fill.Color.G - 0xF1 / 255.0) < 0.002).Area;
            Close(540, project.Right, 0.6, "the project days reach to the right margin");
            Close(Of("Tuesday").X, Of("Project days in the workshop").X, 0.01, "and begin on Tuesday");
        },
        ["TableCellContent"] = run =>
        {
            var pdf = run.Open("table-cells.pdf");
            Equal(1, pdf.Pages.Count);
            Equal(1, Count(pdf.Pages[0], "XObject"), "the photo");
        },
        ["SideBySide"] = run =>
        {
            var pdf = run.Open("side-by-side.pdf");
            var page = PageContent.Of(Assert.Single(pdf.Pages));
            True(!TagTree.Of(pdf).Contains("Table"), "no table to a screen reader");
            Equal(5, System.Text.RegularExpressions.Regex.Count(TagTree.Of(pdf), "Div"), "boxes");
            Near(190, Assert.Single(page.Fills).Area.Width, "the shaded box");
            Equal(1, page.Texts.Where(text => text.Shown is "Payment" or "Delivery" or "Questions").Select(text => text.Y).Distinct().Count(), "the cards are beside each other");
        },
        ["RoundCorners"] = run =>
        {
            var page = PageContent.WithoutCircles(Assert.Single(run.Open("round-corners.pdf").Pages));
            var band = Assert.Single(page.Gradients);
            True(band.Round && band.Area.Width == 468, "the band has round corners and the whole width");
            Equal((PdfColor.FromHex("#12355B"), PdfColor.FromHex("#1F7A8C")), (band.From, band.To), "its colors");
            Equal(2, page.Fills.Count(fill => fill.Round), "cells of the header row that are cut off at the corners");
            Equal(5, page.Shapes.Count, "badges");
            foreach (var badge in page.Shapes) Near(badge.Area.Height / 2, badge.Points[0].X - badge.Area.X, "the ends are half circles");
        },
        ["LongTable"] = run => True(run.Open("long-table.pdf").Pages.Count > 3, "200 rows take several pages"),
        ["TableGroups"] = run =>
        {
            var pages = PageContent.OfAll(run.Bytes("groups.pdf"));
            var rows = pages.Select(page => page.Texts.Where(text => !double.TryParse(text.Value, System.Globalization.CultureInfo.InvariantCulture, out _)).Select(text => text.Value).ToList()).ToList();
            True(rows.Count > 2, "the three groups take several pages");
            Equal(26 + 28 + 10 + 3 * 2, rows.Sum(page => page.Count - 3), "rows beneath the three texts of the header rows");
            foreach (var page in rows)
            {
                Equal("Orders by region, Customer, Amount", string.Join(", ", page.Take(3)), "both header rows are on every page");
                True(!page[3].StartsWith("Total"), $"{page[3]} is the first row of a page");
                True(page[^1].Contains(' '), $"{page[^1]}, the name of a group, is the last row of a page");
            }
        },
        ["TableRowHeight"] = run =>
        {
            string content = ContentOf(run.Open("sign-in.pdf").Pages.Single());
            // The lines of each cell are a rectangle. Beneath the header row, each of the 21 rows is 24 points
            // beneath the one before, also the one whose text does not fit.
            var cells = Regex.Matches(content, @"([\d.]+) ([\d.]+) ([\d.]+) ([\d.]+) re S");
            Equal(22 * 3, cells.Count, "cells that have their lines");
            double top = Number(cells[0].Groups[2]) + Number(cells[0].Groups[4]);
            for (int row = 0; row < 21; row++)
            {
                Close(top + row * 24, Number(cells[row * 3 + 3].Groups[2]), 0.01, $"the top of row {row + 1}");
                Close(24, Number(cells[row * 3 + 3].Groups[4]), 0.01, $"the height of row {row + 1}");
            }
            Close(top + 504, Number(cells[^1].Groups[2]) + Number(cells[^1].Groups[4]), 0.01, "where the 21 rows end");
            // The text of two lines is in the second cell of the third row: 30 points from the left margin, and
            // as wide as the 30 and the 150 points of the other columns leave. It is cut off at that cell.
            var clip = Regex.Matches(content, @"(?m)^q\n([\d.]+) ([\d.]+) ([\d.]+) ([\d.]+) re W n$").Single();
            Close(72 + 30, Number(clip.Groups[1]), 0.01, "the left side of the cell the text is cut off at");
            Close(top + 2 * 24, Number(clip.Groups[2]), 0.01, "its top");
            Close(468 - 30 - 150, Number(clip.Groups[3]), 0.01, "its width");
            Close(24, Number(clip.Groups[4]), 0.01, "its height");
            Equal("Row 4 (header rows counted) of a table in the text of a section on page 1, the row that begins \"3 Eva Lindgren Friends of the...\", " +
                "has an exact height of 24 points and the content in column 2 is taller, so it was cut off at the bottom edge of its cell: " +
                "a row height of 33.3 points shows all of it.\n", run.Printed["TableRowHeight"]);
        },
        ["PageSizeAndMargins"] = run =>
        {
            var page = run.Open("a4-landscape.pdf").Pages.Single();
            Near(PageSize.A4.Height, page.Width, "width");
            Near(PageSize.A4.Width, page.Height, "height");
            var text = TextStarts(page)[0];
            Close(PdfUnit.Mm(20), text.X, 0.01, "the left margin");
            True(text.Y > PdfUnit.Mm(20) && text.Y < PdfUnit.Mm(20) + 12, "the first line is just beneath the top margin");
        },
        ["HeaderAndFooter"] = run => True(run.Open("header-footer.pdf").Pages.Count >= 2, "80 paragraphs take more than a page"),
        ["LetterheadAndTerms"] = run =>
        {
            var pages = run.Open("quotation.pdf").Pages.Select(page => string.Concat(PageContent.Of(page).Texts.Select(text => text.Value))).ToList();
            Equal(2, pages.Count);
            Assert.StartsWith("Tillerby Traders12 Harbour Road, SpringfieldPage 1 of 2Cabin 1: new", pages[0]);
            Assert.StartsWith("Tillerby Traders, quotation 2027-0113", pages[1]);
            Assert.EndsWith("after delivery.Page 2 of 2", pages[1]);
            Assert.DoesNotContain("Terms", pages[0]);
        },
        ["LetterForAWindowEnvelope"] = run =>
        {
            var page = run.Open("window-letter.pdf").Pages.Single();
            Close(841.89, page.Height, 0.01, "A4");
            var texts = PageContent.Of(page).Texts;
            var address = texts.Where(text => text.Value.TrimEnd() is "Ada Winter" or "1 Quay Street" or "Littleport" or "CB6 1AA").ToList();
            Equal(4, address.Count, "the lines of the address");
            foreach (var line in address)
            {
                Close(PdfUnit.Mm(25), line.X, 0.01, line.Value);
                True(line.Y > PdfUnit.Mm(50) && line.Y < PdfUnit.Mm(80), $"{line.Value} is in the window: {line.Y}");
            }
            var date = texts.Single(text => text.Value == "1 March 2027");
            True(date.Y > PdfUnit.Mm(95) && date.Y < PdfUnit.Mm(95) + 12, $"the text starts 95 mm beneath the edge: {date.Y}");
            Equal("", run.Printed["LetterForAWindowEnvelope"], "no warning");
        },
        ["LeftAndRightPages"] = run =>
        {
            var pages = run.Open("both-sides.pdf").Pages.Select(page => PageContent.Of(page).Texts).ToList();
            Equal("Annual report", string.Concat(pages[0].Select(text => text.Value)), "the title page");
            True(pages.Count >= 3, "there is a page 3");
            Near(72, pages[1].Single(text => text.Value == "2").X, "the number of page 2 is on the left:");
            Near(612 - 72, pages[2].Single(text => text.Value == "3").Right, "that of page 3 on the right:");
            True(pages[1].Exists(text => text.Value.StartsWith("Annual")), "page 2 has the header");
        },
        ["PageNumbersThatStartAgain"] = run =>
        {
            var pdf = run.Open("delivery-notes.pdf");
            Assert.Equal(["Page 1 of 2", "Page 2 of 2", "Page 1 of 1"], pdf.Pages.Select(page => string.Concat(PageContent.Of(page).Texts.Where(text => text.Artifact == "Footer").Select(text => text.Value))));
            Equal(4, pdf.Catalog.GetDict("PageLabels")!.GetArray("Nums")!.Items.Count, "a range of page labels for each note, each with where it starts:");
        },
        ["RomanNumbersAndAPrefix"] = run =>
        {
            var pdf = run.Open("water-report.pdf");
            var pages = pdf.Pages.Select(page => string.Concat(PageContent.Of(page).Texts.Select(text => text.Value))).ToList();
            Equal(3, pages.Count);
            Assert.Contains("Page i", pages[0]);
            Assert.Matches(@"Results[ .]*1Clear water[ .]*1After rain[ .]*1Next year[ .]*1Appendix A: Measurements[ .]*A-1", pages[0]);
            Assert.Contains("Page 1", pages[1]);
            Assert.Contains("Page A-1", pages[2]);
            Assert.Contains("This is page 3 of 3 in the file.", pages[2]);
        },
        ["BlocksThatStayTogether"] = run =>
        {
            var pages = PageContent.OfAll(run.Bytes("hire-agreement.pdf"));
            int PageOf(string text) => pages.FindIndex(page => page.Texts.Exists(one => one.Shown.StartsWith(text)));
            Equal(2, pages.Count);
            Equal("24.", pages[0].Texts[^1].Shown[..3], "the last text of the first page, where the heading would have had room");
            Equal("What is hired", pages[1].Texts[0].Shown);
            Equal(PageOf("Both sides"), PageOf("The hirer"), "the page of the signatures");
        },
        ["TextInColumns"] = run =>
        {
            var page = Assert.Single(PageContent.OfAll(run.Bytes("garden-letter.pdf")));
            PageContent.Text At(string start) => page.Texts.First(text => text.Shown.StartsWith(start));
            Near(At("A greenhouse").Y, At("Tools").Y, "both columns start at the same height");
            True(At("Tools").X > At("A greenhouse").X + 200, "the text after the break is in the second column");
            True(At("Dates").Y > page.Texts.Where(text => text.Shown.StartsWith("The large")).Max(text => text.Y) && At("Dates").X == At("A greenhouse").X, "the heading beneath has the full width");
            var dates = new[] { At("12 June:"), At("3 July:"), At("21 August:") };
            True(dates[0].Y == dates[1].Y && dates[1].Y == dates[2].Y && dates[0].X < dates[1].X && dates[1].X < dates[2].X, "the dates are beside each other");
            Equal(1, page.Lines.Count(line => line.IsVertical), "the line between the columns");
        },
        ["SectionsWithTheirOwnPageSetup"] = run =>
        {
            var pdf = run.Open("sections.pdf");
            Equal(2, pdf.Pages.Count);
            True(!IsLandscape(pdf.Pages[0]) && IsLandscape(pdf.Pages[1]), "the first section is portrait and the second landscape");
            Near(PageSize.A4.Height, pdf.Pages[1].Width, "the landscape section has the document's paper, A4: its width");
        },
        ["ImagesInADocument"] = run =>
        {
            var pdf = run.Open("images.pdf");
            Equal(1, pdf.Pages.Count);
            Equal(2, Count(pdf.Pages[0], "XObject"), "the logo and the photo");
        },
        ["ImagesFromBytes"] = run =>
        {
            var pdf = run.Open("letter.pdf");
            Equal(1, pdf.Pages.Count);
            Equal(1, Count(pdf.Pages[0], "XObject"), "one image, shown twice");
        },
        ["SmallerPhotos"] = run =>
        {
            Equal("", run.Printed["SmallerPhotos"], "warnings");
            var pictures = run.Open("site-visit.pdf").Pages.Single().Dictionary.GetDict("Resources")!.GetDict("XObject")!;
            // 220 points at 200 to the inch are 611 pixels.
            Equal(611.0, ((NuxPdf.Objects.PdfStream)pictures.Entries.Values.Single().Resolve()).Dictionary.GetNumber("Width"));
        },
        ["AnSvgImage"] = run =>
        {
            var page = run.Open("office.pdf").Pages.Single();
            Equal(2, Count(page, "XObject"), "the logo and the plan");
            var plan = page.Dictionary.GetDict("Resources")!.GetDict("XObject")!.Entries.Values.Select(entry => (PdfStream)entry.Resolve()).Single(form => form.Dictionary.GetDict("Resources")!.GetDict("Font") is not null);
            Assert.All(plan.Dictionary.GetDict("Resources")!.GetDict("Font")!.Entries.Values, font => Assert.EndsWith("DejaVuSans", ((PdfDictionary)font.Resolve()).GetName("BaseFont")));
            Equal("", run.Printed["AnSvgImage"], "nothing is left out;");
        },
        ["AnImageYouDoNotTrust"] = run =>
        {
            Equal("The image claims to be 30,000 by 30,000 pixels, 900,000,000 in all. Images of more than 8,000,000 pixels are not loaded. " +
                "Raise PdfImageOptions.MaxPixels if this image is one you trust.\n", run.Printed["AnImageYouDoNotTrust"]);
            True(run.Bytes("upload.png").Length < 200, "the file that claims 900 million pixels is a hundred bytes or so");
        },
        ["AFontFileYouDoNotTrust"] = run => Equal(
            "'the font of customer 12' is not a font that can be used: The font's 'GPOS' table is cut short or damaged: " +
            "it points at byte 100,281 of itself, and it is 34,870 bytes long.\n", run.Printed["AFontFileYouDoNotTrust"]),
        ["BuiltInFonts"] = run => Equal(3, Count(run.Open("fonts.pdf").Pages.Single(), "Font"), "Tinos, Arimo and Cousine"),
        ["AFontOfYourOwn"] = run =>
        {
            var page = run.Open("own-font.pdf").Pages.Single();
            Equal(2, Count(page, "Font"), "the regular and the bold file");
            Equal(2, FontPrograms(run.Bytes("own-font.pdf")).Count, "both are embedded");
            True(ContentOf(page).Contains("0.2126"), "italic is the regular face, slanted");
        },
        ["FontsInsideTheApplication"] = run =>
        {
            var page = run.Open("embedded-font.pdf").Pages.Single();
            Equal(2, Count(page, "Font"), "the regular and the bold resource");
            Equal(2, FontPrograms(run.Bytes("embedded-font.pdf")).Count, "both are embedded");
        },
        ["AFontNameThatIsNotThere"] = run => Equal(
            "The font family \"Deja Vu Sans\" is not in this font collection. Did you mean \"DejaVu Sans\"?\n" +
            "Registered families: Arimo, Courier, Cousine, DejaVu Sans, Helvetica, Times, Tinos.\n" +
            "Register the font's .ttf, .otf or .ttc file with AddFile, AddFolder, AddResources, AddBytes or AddStream before asking for it. " +
            "NuxPdf does not look for the fonts that are installed on the computer.\n",
            run.Printed["AFontNameThatIsNotThere"]),
        ["DrawWithAFontOfYourOwn"] = run =>
        {
            var page = run.Open("own-font-drawn.pdf").Pages.Single();
            Equal(2, Count(page, "Font"), "the bold file, and the regular one for italic");
            True(ContentOf(page).Contains("0.2126"), "italic is the regular face, slanted");
        },
        ["AFontFromItsFiles"] = run => Equal(2, Count(run.Open("font-files.pdf").Pages.Single(), "Font"), "the regular and the bold file"),
        ["SepaCode"] = run =>
        {
            Equal("", run.Printed["SepaCode"], "warnings;");
            var code = WhiteSquares(run.Open("invoice-with-code.pdf").Pages.Single()).Single();
            Close(PdfUnit.Mm(38), code.Width, 0.01, "the width of the code");
            Equal("BCD\n002\n1\nSCT\n\nExample Cycles GmbH\nDE89370400440532013000\nEUR1249.50\n\n\nInvoice 2027-0042", TextsOfCodes(run, "invoice-with-code.pdf", code));
        },
        ["PaymentReference"] = run => Equal("RF3920270042\nThe check digits of the IBAN \"DE89370400440532013001\" do not match the rest, so a letter or a digit in it is wrong. Copy it again from the bank. (Parameter 'iban')\n",
            run.Printed["PaymentReference"]),
        ["BarcodesInATable"] = run =>
        {
            Equal("", run.Printed["BarcodesInATable"], "warnings;");
            var codes = WhiteSquares(run.Open("stock.pdf").Pages.Single());
            Equal(12, codes.Count, "two codes in each row");
            Close(113 * 3 * 72 / 203.0, codes[0].Width, 0.01, "a barcode has its usual width in its column");
            Close(29 * 1.92, codes[1].Width, 0.01, "a QR code has its usual width too");
            Equal("9521234000013|SHELF:A-07|9521234000020|SHELF:C-12|9521234000037|SHELF:A-02|9521234000044|SHELF:D-01|9521234000051|SHELF:B-05|9521234000068|SHELF:B-11", TextsOfCodes(run, "stock.pdf", [.. codes]));
        },
        ["ALabelForAPallet"] = run =>
        {
            Equal("", run.Printed["ALabelForAPallet"], "warnings;");
            var codes = WhiteSquares(run.Open("pallet-label.pdf").Pages.Single());
            Equal(2, codes.Count, "barcodes;");
            // With 0.5 mm for the narrowest bar, which is what GS1 asks for, and 88 mm for the number of the pallet, as the page says.
            Close(new NuxPdf.Layout.BarcodeBlock("(00)395212340000004173", BarcodeType.Gs1_128).Bars.Width * 4 * 72 / 203.0, codes[1].Width, 0.01, "the usual width");
            Close(PdfUnit.Mm(88), codes[1].Width, PdfUnit.Mm(0.5), "88 mm");
            Equal("02095212340001291527123137" + "40|00395212340000004173", TextsOfCodes(run, "pallet-label.pdf", [.. codes]));
        },
        ["AMedicineBoxAndAPart"] = run =>
        {
            Equal("", run.Printed["AMedicineBoxAndAPart"], "warnings;");
            var codes = WhiteSquares(run.Open("small-labels.pdf").Pages.Single());
            Equal(3, codes.Count, "codes;");
            Equal("\u001D010952123400345821K7M2Q9X4T1\u001D1727123110B2217|BRG-6204-2RS/0815|BRG-6204-2RS/0815", TextsOfCodes(run, "small-labels.pdf", [.. codes]));
        },
        ["MonthlySalesAsBars"] = run =>
        {
            Equal("", run.Printed["MonthlySalesAsBars"], "warnings;");
            var page = PageContent.Of(run.Open("sales-chart.pdf").Pages.Single());
            Equal(12, page.Fills.Count, "a bar for each month");
            Equal("Sales in 2027|Sales by month, in dollars|41,200|38,900", string.Join("|", page.Texts.Take(4).Select(text => text.Value)));
            Equal("Jan|2027|Feb|Mar|Apr|May|Jun|Jul|Aug|Sep|Oct|Nov|Dec", string.Join("|", page.Texts.TakeLast(13).Select(text => text.Value)));
        },
        ["LinesAndGroupedBars"] = run =>
        {
            Equal("", run.Printed["LinesAndGroupedBars"], "warnings;");
            var pages = run.Open("visitors-and-orders.pdf").Pages.Select(PageContent.Of).ToList();
            True(pages.SelectMany(page => page.Texts).Count(text => text.Value == "North") == 2 && pages.SelectMany(page => page.Texts).Any(text => text.Value == "Website"), "the legends");
            Equal(2 * (2 + 8), pages.Sum(page => page.Fills.Count), "the bars, and two squares in each of two legends");
        },
        ["PlanTargetAreasAndRing"] = run =>
        {
            Equal("", run.Printed["PlanTargetAreasAndRing"], "warnings;");
            var pages = run.Open("year-in-charts.pdf").Pages.Select(PageContent.Of).ToList();
            var texts = pages.SelectMany(page => page.Texts).Select(text => text.Value).ToList();
            foreach (string text in new[] { "Sales", "Plan", "Break-even: 50,000", "Shop", "Website", "100", "61%" }) True(texts.Contains(text), $"{text} in {string.Join("|", texts)}");
            Equal(1, pages.Sum(page => page.Lines.Count(line => line.Dashed && line.Length > 100)), "the target");
            Equal(2, pages.Sum(page => page.Shapes.Count(shape => shape.Area.Width > 200)), "the areas");
        },
        ["StepsAndTotals"] = run =>
        {
            Equal("", run.Printed["StepsAndTotals"], "warnings;");
            var page = PageContent.Of(run.Open("cash-and-profit.pdf").Pages.Single());
            foreach (string text in new[] { "+31,500", "59,000", "Total", "Gross profit", "343", "-74", "281" }) True(page.Texts.Exists(one => one.Value == text), $"{text} in {string.Join("|", page.Texts.Select(one => one.Value))}");
            Equal(6 + 7, page.Fills.Count, "the bars");
        },
        ["APlanAndItsMilestones"] = run =>
        {
            Equal("", run.Printed["APlanAndItsMilestones"], "warnings;");
            var page = PageContent.Of(run.Open("plan-for-the-shop.pdf").Pages.Single());
            foreach (string text in new[] { "Design approved", "Jan", "Jun", "Mar 15", "Jun 28", "Apr 14" }) True(page.Texts.Exists(one => one.Value == text), $"{text} in {string.Join("|", page.Texts.Select(one => one.Value))}");
            Equal(3, page.Shapes.Count, "two milestones and an open end");
        },
        ["APatternInManyValues"] = run =>
        {
            Equal("", run.Printed["APatternInManyValues"], "warnings;");
            var page = PageContent.Of(run.Open("visitors-by-hour.pdf").Pages.Single());
            Equal(55, page.Fills.Count, "the cells");
            Equal(1 + 11 + 5 + 55, page.Texts.Count, "a number in each, as all have room");
        },
        ["GoalsWithProgress"] = run =>
        {
            Equal("", run.Printed["GoalsWithProgress"], "warnings;");
            var page = PageContent.Of(run.Open("goals.pdf").Pages.Single());
            foreach (string text in new[] { "86%", "131%", "0%", "\u2013" }) True(page.Texts.Exists(one => one.Shown == text), $"{text} in {string.Join("|", page.Texts.Select(one => one.Value))}");
            Equal(1, page.Shapes.Count, "one is beyond its goal");
        },
        ["AChartInEachRow"] = run =>
        {
            Equal("", run.Printed["AChartInEachRow"], "warnings;");
            var bars = PageContent.Of(run.Open("products-with-charts.pdf").Pages.Single()).Fills.Where(fill => fill.Color.B > 0.7 && fill.Color.R < 0.2).ToList();
            Equal(6 * 7, bars.Count);
            True(Math.Abs(bars[11].Area.Height / bars[0].Area.Height - 134.0 / 42) < 0.02, "a bar of one row can be compared with that of another");
        },
        ["ChartsInBlackAndWhite"] = run =>
        {
            Equal("", run.Printed["ChartsInBlackAndWhite"], "warnings;");
            var page = PageContent.Of(run.Open("new-members.pdf").Pages.Single());
            True(page.Fills.Concat(page.Shapes.Select(shape => new PageContent.Fill(shape.Area, shape.Color, null))).All(one => one.Color.R == one.Color.G && one.Color.G == one.Color.B), "all gray");
            Equal(5, page.Shapes.Select(shape => shape.Color).Distinct().Count(), "a gray of its own for each slice;");
            var bars = page.Fills.Where(fill => fill.Area.Width > 20).ToList();
            Equal(20, bars.Count, "bars");
            True(Math.Abs(bars[16].Area.Height / bars[0].Area.Height - 5.0 / 18) < 0.01, "Gymnastics and Football are on one scale");
            True(page.Texts.Count(text => text.Value == "18") == 3, "the values stand on the bars, and one in the legend");
        },
        ["APieInADocumentAndOnAPage"] = run =>
        {
            Equal("", run.Printed["APieInADocumentAndOnAPage"], "warnings;");
            foreach (var (file, salaries) in new[] { ("costs.pdf", "$412,000"), ("costs-at-a-fixed-place.pdf", "412,000") })
            {
                var page = PageContent.Of(run.Open(file).Pages.Single());
                Equal(6, page.Shapes.Count, "slices");
                True(page.Texts.Any(text => text.Value == salaries) && page.Texts.Any(text => text.Value == "Other (3)"), string.Join("|", page.Texts.Select(text => text.Value)));
            }
        },
        ["CodesAtAFixedPlace"] = run =>
        {
            var pdf = run.Open("parcel.pdf");
            Equal(0, pdf.Warnings.Count);
            var codes = WhiteSquares(pdf.Pages.Single());
            Equal(new PdfRect(18, 60, 100, 100), codes[0]);
            Equal(new PdfRect(150, 60, 120, 120), codes[1]);
            Equal(new PdfRect(18, 200, 252, 90), codes[2]);
            Equal("https://example.com/track/4711|https://example.com/track/4711|PARCEL-4711", TextsOfCodes(run, "parcel.pdf", [.. codes]));
        },
        ["LabelSheet"] = run =>
        {
            var pdf = run.Open("labels.pdf");
            Equal(1, pdf.Pages.Count, "thirty labels are one sheet");
            True(!pdf.PrintScaling, "the viewer is asked not to scale");
            var starts = TextStarts(pdf.Pages[0]);
            var names = starts.Where(start => start.Size == 11).ToList();
            Equal(30, names.Count, "one name on each label");
            // The sheet's left edge is 0.1875 inch and the padding 0.125 inch. A label is 2.625 inches wide
            // and the gap 0.125 inch, so the columns are 198 points apart.
            Equal("22.5, 220.5, 418.5", string.Join(", ", names.Select(name => Math.Round(name.X, 2)).Distinct().Order()
                .Select(x => x.ToString(CultureInfo.InvariantCulture))), "where the three columns of labels start");
            var rows = names.Select(name => Math.Round(name.Y, 2)).Distinct().Order().ToList();
            Equal(10, rows.Count, "ten rows of labels");
            for (int i = 1; i < rows.Count; i++) Close(72, rows[i] - rows[i - 1], 0.01, "a row of labels is one inch high");
            // The first label is between 0.5 and 1.5 inches from the top of the sheet.
            var first = starts.Where(start => start.X < 100 && start.Y < 108).Select(start => start.Y).Order().ToList();
            Equal(3, first.Count, "a name and two lines of address");
            Close(12, first[2] - first[1], 0.01, "the exact line height of the address");
            True(first[0] > 36 && first[2] < 108, "the text of the first label is inside the label");
        },
        ["BoxesAtFixedPositions"] = run => Pages(run, "frames.pdf", 1),
        ["DrawOnAPage"] = run =>
        {
            var pdf = run.Open("drawing.pdf");
            Equal(1, pdf.Pages.Count);
            Equal("Drawing", pdf.Info.Title);
            Equal(1, Count(pdf.Pages[0], "XObject"), "the photo");
        },
        ["MeasureAndPlaceText"] = run =>
        {
            var page = run.Open("measured.pdf").Pages.Single();
            Near(PageSize.A4.Width, page.Width);
            Equal(1, Annotations(page), "the link");
        },
        ["MergeFiles"] = run => Pages(run, "merged.pdf", 5),
        ["MergeDocumentsYouJustMade"] = run =>
        {
            var pdf = run.Open("advising-forms.pdf");
            Equal(3, pdf.Pages.Count);
            Equal("Advising forms", pdf.Info.Title);
            True(pdf.Catalog.GetDict("StructTreeRoot") is not null, "the page says imported pages keep their tags. When that changes, change the page.");
        },
        ["BuildInParallelAndMerge"] = run =>
        {
            var pdf = run.Open("letters.pdf");
            Equal(4, pdf.Pages.Count);
            Equal("Membership letters", pdf.Info.Title);
            if (IndependentReader.Name is not null)
                Equal("Letter to Ada Letter to Grace Letter to Linus Letter to Mary", IndependentReader.TextOf(run.Bytes("letters.pdf")).Trim(), "the letters are in the order of the list");
        },
        ["TakePagesOut"] = run =>
        {
            Pages(run, "pages-2-and-3.pdf", 2);
            for (int i = 1; i <= 3; i++) Pages(run, $"page-{i}.pdf", 1);
            True(!File.Exists(run.Path("page-4.pdf")), "a.pdf has three pages");
        },
        ["RemoveAndMovePages"] = run => Pages(run, "rearranged.pdf", 2),
        ["AddComments"] = run => Equal("Highlight Note Stamp", string.Join(' ', run.Open("offer-with-comments.pdf").Pages[0].Comments.Select(comment => comment.Kind))),
        ["AnswerComments"] = run => True(run.Open("offer-answered.pdf").Pages[0].Comments[0] is { Status: PdfCommentStatus.Completed, Replies: [{ Text: "Yes, it fits." }] }, "answered"),
        ["CommentAParagraph"] = run => True(run.Open("report-with-question.pdf").Pages[0].Comments is [{ Kind: PdfCommentKind.Rectangle, Areas: [{ Width: > 100 }] }], "a frame around the paragraph"),
        ["ListComments"] = run => Equal(4, run.Printed["ListComments"].Split('\n', StringSplitOptions.RemoveEmptyEntries).Length),
        // The first is on two lines and is one comment all the same.
        ["HighlightFoundWords"] = run => Equal("2, 1", string.Join(", ", run.Open("lease-with-questions.pdf").Pages.Select(page => page.Comments.Single(comment => comment.Kind == PdfCommentKind.Highlight).Areas.Count))),
        ["RemoveComments"] = run => True(run.Open("offer-without-comments.pdf").Pages[0].Comments.Count == 0 && !Encoding.Latin1.GetString(run.Bytes("offer-without-comments.pdf")).Contains("/Popup"), "no comment is left"),
        ["BeforeYouPassAFileOn"] = run =>
        {
            Equal("", string.Join(" ", SecretsIn(run.Bytes("to-pass-on.pdf"))), "still in the file:");
            Equal(19, SecretsIn(run.Bytes("received.pdf")).Count, "what there was to find: " + string.Join(" ", SecretsIn(run.Bytes("received.pdf"))));
            Equal("", run.Printed["BeforeYouPassAFileOn"], "the file has no layers;");
            var pdf = run.Open("to-pass-on.pdf");
            Equal("Application", pdf.Info.Title);
            True(pdf.Info.Author is null && pdf.Form.Fields.Count == 0, "no author and no field");
            Equal(1, Annotations(pdf.Pages[0]), "the link stays, and nothing else");
            if (IndependentReader.Name is not null) Assert.Contains("Eva Lindgren", IndependentReader.TextOf(run.Bytes("to-pass-on.pdf")));
        },
        ["OpenChangeAndMerge"] = run =>
        {
            // a.pdf without its first page, and the two pages of b.pdf.
            Pages(run, "draft-and-b.pdf", 4);
            string first = IndependentReader.Name is null ? "" : IndependentReader.TextOf(run.Bytes("draft-and-b.pdf"), page: 1);
            True(IndependentReader.Name is null || first.Contains("DRAFT") && first.Contains("Harbour report, page 2"), "the stamp is on what was the second page: " + first);
        },
        ["MergeWithAttachedFiles"] = run =>
        {
            var pdf = run.Open("both-regions.pdf");
            Equal(2, pdf.Pages.Count);
            var files = pdf.Catalog.GetDict("Names")!.GetDict("EmbeddedFiles")!.GetArray("Names")!;
            Equal("sales.csv, sales_2.csv", string.Join(", ", files.Items.Select(file => file.Resolve()).OfType<NuxPdf.Objects.PdfDictionary>().Select(file => file.GetText("UF"))));
            Equal("region;north region;south", string.Join(" ", files.Items.Select(file => file.Resolve()).OfType<NuxPdf.Objects.PdfDictionary>().Select(file => Encoding.UTF8.GetString(((NuxPdf.Objects.PdfStream)file.GetDict("EF")!.Get("F")!).Decode()))));
        },
        ["ABookmarkForEachFile"] = run =>
        {
            var pdf = run.Open("merged-with-bookmarks.pdf");
            Equal(2 + 3, pdf.Pages.Count, "the two pages of chapters.pdf and the three of a.pdf");
            Equal("chapters [Chapter 1, Chapter 2], a [Harbour report 2026, Visitors and income, What comes next]", string.Join(", ", pdf.Outline.Items.Select(item => $"{item.Title} [{string.Join(", ", item.Children.Select(child => child.Title))}]")));
            True(ReferenceEquals(pdf.Pages[0], pdf.Outline.Items[0].Page) && ReferenceEquals(pdf.Pages[1], pdf.Outline.Items[0].Children[1].Page) && ReferenceEquals(pdf.Pages[2], pdf.Outline.Items[1].Page), "each leads to the copy of its page");
        },
        ["AddANewPage"] = run =>
        {
            var pdf = run.Open("chapters-and-changes.pdf");
            Equal(3, pdf.Pages.Count);
            Equal("Chapter 1 [Section 1.1], Chapter 2, Changes", string.Join(", ", pdf.Outline.Items.Select(item => item.Title + (item.Children.Count > 0 ? $" [{item.Children.Single().Title}]" : ""))));
            True(ReferenceEquals(pdf.Pages[2], pdf.Outline.Items[2].Page), "the new bookmark leads to the new page");
        },
        ["AddBookmarks"] = run =>
        {
            var pdf = run.Open("more-bookmarks.pdf");
            Equal("Chapter 1, Chapter 2, Notes", string.Join(", ", pdf.Outline.Items.Select(item => item.Title)));
            True(ReferenceEquals(pdf.Pages[^1], pdf.Outline.Items[2].Page), "the new bookmark leads to the last page");
            var beneath = pdf.Outline.Items[1].Children.Single();
            Equal("Section 2.1", beneath.Title);
            True(ReferenceEquals(pdf.Pages[^1], beneath.Page), "so does the one beneath Chapter 2");
            True(Math.Abs(beneath.Top - 200) < 0.01, $"200 points down, and not {beneath.Top}");
        },
        ["ListTheBookmarks"] = run => Equal("Chapter 1: page 1\n    Section 1.1: page 1\nChapter 2: page 2\n", run.Printed["ListTheBookmarks"]),
        ["IsItTagged"] = run =>
        {
            Equal("The file is tagged.\n", run.Printed["IsItTagged"]);
            True(run.Open("measured.pdf").Catalog.GetDict("StructTreeRoot") is null, "a file that is only drawn is not tagged");
        },
        ["StampACorner"] = run =>
        {
            var pdf = run.Open("stamped-corner.pdf");
            Equal(3, pdf.Pages.Count);
            var font = new PdfFont(PdfFontFamily.Arimo.Bold, 12);
            foreach (var page in pdf.Pages)
            {
                var stamp = PageContent.Of(page).Texts.Where(text => text.Y < 72).ToList();
                True(stamp.Count > 0, "the stamp is above the text of the page");
                Close(page.Width - PdfUnit.Mm(10), stamp.Max(text => text.ShownRight), 0.05, "the stamp ends 10 mm from the right edge");
                Close(PdfUnit.Mm(10) + font.Ascent, stamp[0].Y, 1, "the top of the stamp is 10 mm from the top edge");
            }
        },
        ["WhereAFieldStands"] = run =>
        {
            Equal(string.Concat(Places.Select((place, i) => FormattableString.Invariant($"page {i + 1}: {place.X} from the left, {place.Y} from the top, {place.Width} wide, {place.Height} high\n"))),
                run.Printed["WhereAFieldStands"]);
            var pdf = run.Open("two-places-filled.pdf");
            var field = pdf.Form["reference"];
            Equal("2027-0001-A", field.Value);
            Equal(20, field.MaxLength);
            Equal(0, pdf.Warnings.Count);
            foreach (var place in field.Dictionary.GetArray("Kids")!.Select(kid => (PdfDictionary)kid.Resolve()))
            {
                string drawn = Encoding.Latin1.GetString(((PdfStream)place.GetDict("AP")!.Get("N")!).Decode());
                Assert.Matches(@"/\S+ 8 Tf", drawn);
            }
        },
        ["APageOnAPage"] = run =>
        {
            var letter = run.Open("on-letterhead.pdf");
            Equal(2, letter.Pages.Count, "the letterhead is not a page of the letter;");
            True(letter.Catalog.GetDict("StructTreeRoot") is not null, "the page says that the letter keeps its tags");
            Pages(run, "two-to-a-sheet.pdf", 2);
            foreach (string file in new[] { "on-letterhead.pdf", "two-to-a-sheet.pdf" }) Equal(0, run.Open(file).Warnings.Count, file);
            if (IndependentReader.Name is not null) Assert.Contains("How we would go about it", IndependentReader.TextOf(run.Bytes("on-letterhead.pdf"), page: 2));
        },
        // The sample checks what it makes itself, and throws when something is not as it says.
        ["TestYourPdf"] = _ => { },
        ["TestTheTextOfYourPdf"] = _ => { },
        ["SearchFiles"] = run =>
        {
            var lines = run.Printed["SearchFiles"].TrimEnd('\n').Replace('\\', '/').Split('\n');
            Equal(4, lines.Length, run.Printed["SearchFiles"]);
            Equal("contracts/lease.pdf, page 1: notice period|contracts/lease.pdf, page 2: Notice Period|contracts/scan.pdf, page 1: a picture, not searched", string.Join('|', lines.Take(3)));
            True(lines[3].StartsWith("contracts/sealed.pdf: not searched. This document is protected", StringComparison.Ordinal), lines[3]);
        },
        ["MarkWhatWasFound"] = run =>
        {
            var pdf = run.Open("marked.pdf");
            // The first is on two lines, so it has two frames.
            Equal("2, 1", string.Join(", ", pdf.Pages.Select(page => Regex.Matches(ContentOf(page), @" re\b[^\n]*\n?\s*S\b").Count)));
        },
        ["ReadAKnownLayout"] = run => Equal("To pay: 1248.00\n", run.Printed["ReadAKnownLayout"]),
        ["ACertificate"] = run =>
        {
            var pdf = run.Open("attendance.pdf");
            Equal(2, pdf.Pages.Count, "a page for each name;");
            foreach (var page in pdf.Pages)
            {
                Close(PageSize.A4.Height, page.Width, 0.01, "A4 across");
                var lines = PageContent.Of(page).Texts.GroupBy(text => Math.Round(text.Y, 1)).OrderBy(line => line.Key).ToList();
                Equal(5, lines.Count, "the lines of the certificate: the long name takes one;");
                foreach (var line in lines) Close(page.Width / 2, (line.Min(text => text.X) + line.Max(text => text.ShownRight)) / 2, 1, "the middle of a line");
                Close(page.Height / 2, (lines[0].Key + lines[4].Key) / 2, 25, "the lines are in the middle of the page");
                double wide = (lines[1].Max(text => text.ShownRight) - lines[1].Min(text => text.X)) / (page.Width - PdfUnit.Mm(40));
                if (page == pdf.Pages[0]) Close(60, TextStarts(page).Max(start => start.Size), 0.01, "the size of a short name");
                else True(wide is > 0.93 and < 0.97, "the long name is nearly as wide as the frame");
            }
        },
        ["StampEveryPage"] = run =>
        {
            var pdf = run.Open("stamped.pdf");
            Equal(3, pdf.Pages.Count);
            foreach (var page in pdf.Pages)
                True(page.Dictionary.Get("Contents") is PdfArray { Count: > 1 }, "the stamp is content added to the page");
        },
        ["OpenAFileYouDoNotTrust"] = run =>
        {
            Equal("The file is damaged, or it is not a PDF.\n", run.Printed["OpenAFileYouDoNotTrust"]);
            Throws<PdfFormatException>(() => run.Open("upload.pdf"));
        },
        ["OpenAsynchronously"] = run => Equal("The file has 3 pages.\n", run.Printed["OpenAsynchronously"]),
        ["DamagedFiles"] = run =>
        {
            string[] lines = run.Printed["DamagedFiles"].Split('\n', StringSplitOptions.RemoveEmptyEntries);
            Equal(4, lines.Length, "lines printed:");
            // Strict mode refuses the file with the message of the first warning, and says what to do.
            Assert.StartsWith("Refused: The cross-reference table of the file, which says where each object is, could not be used: ", lines[0]);
            Assert.EndsWith(" Open it without Strict to let NuxPdf repair it, and read PdfDocument.Warnings to see what was repaired.", lines[0]);
            True(!File.Exists(run.Path("accepted.pdf")), "strict mode did not save the file");
            Equal("2 pages, 2 repairs.", lines[1]);
            Assert.StartsWith("Repair, CrossReferenceRebuilt: The cross-reference table of the file", lines[2]);
            Assert.StartsWith("Repair, TrailerRepaired: The file has no trailer that could be read", lines[3]);
            True(lines[0].StartsWith("Refused: " + lines[2]["Repair, CrossReferenceRebuilt: ".Length..], StringComparison.Ordinal), "the refusal has the message of the first warning");

            // What was saved is whole again, and needs no repair.
            var repaired = PdfDocument.Open(run.Bytes("repaired.pdf"), new PdfOpenOptions { Strict = true });
            Equal(2, repaired.Pages.Count);
            True(ContentOf(repaired.Pages[1]).Length > 0, "the pages have their content");
            repaired.ToArray();
        },
        ["MergeUploads"] = run =>
        {
            Equal("cut-off.pdf is damaged, is not a PDF, or unpacks to too much data.\nprotected.pdf needs a password.\n", run.Printed["MergeUploads"]);
            True(!File.Exists(run.Path("package.pdf")), "an upload that cannot be used leaves no file");
        },
        ["ListTheFields"] = run => Equal(
            "name (Text) = \"\"\n    100 characters at most\n" +
            "agree (CheckBox) = \"Off\"\n    can be: Yes\n" +
            "color (RadioGroup) = \"\"\n    can be: red, blue\n",
            run.Printed["ListTheFields"]),
        ["AFormToFillIn"] = run =>
        {
            var form = run.Open("application.pdf").Form;
            Equal("name, address, country, kind, from, paid-by, rules", string.Join(", ", form.Fields.Select(field => field.Name)));
            Equal(", , Ireland, single, , , Off", string.Join(", ", form.Fields.Select(field => field.Value)));
            Equal("|France|Ireland|Spain", string.Join("|", form["country"].Options), "the empty entry is the first");
            Equal("", run.Printed["AFormToFillIn"], "no warning");
            PdfRect Place(string name, int which = 0) => FieldPlace(form[name], which);
            foreach (string name in new[] { "name", "address", "country" }) { Near(72, Place(name).X, name + " starts with the text"); Near(468, Place(name).Width, name + " is as wide as the text"); }
            True(Place("address").Height > 2 * Place("name").Height, "three lines");
            Equal("name, rules", string.Join(", ", form.Fields.Where(field => (field.Dictionary.GetInt("Ff") & 2) != 0).Select(field => field.Name)));
            Equal("Name | Address | Country | Membership | From, as day.month.year | Paid by | I have read the rules of the club.", string.Join(" | ", form.Fields.Select(field => field.Dictionary.GetText("TU"))));
            Near(Place("kind").Y, Place("kind", 1).Y, "the buttons are in one line");
            True(Place("paid-by").X > Place("from").X + 80 && Math.Abs(Place("paid-by").Y - Place("from").Y) < 1, "and so are these fields");
            Near(80, Place("from").Width);
            Near(540, Place("paid-by").X + Place("paid-by").Width, "it takes what is left of the line");
        },
        ["FieldsInATable"] = run =>
        {
            var form = run.Open("questions.pdf").Form;
            Equal(16, form.Fields.Count);
            Equal("yes, no", string.Join(", ", form["swim.answer"].States));
            Equal(40, form["drive.remark"].MaxLength);
            Equal("Can you swim? Yes, Can you swim? No", string.Join(", ", form["swim.answer"].Dictionary.GetArray("Kids")!.Items.Select(kid => ((PdfDictionary)kid.Resolve()).GetText("TU"))));
            Equal("Can you swim? Remark", form["swim.remark"].Dictionary.GetText("TU"));
            PdfRect yes = FieldPlace(form["swim.answer"], 0), no = FieldPlace(form["swim.answer"], 1), remark = FieldPlace(form["swim.remark"], 0);
            // The columns are 60, 60 and 160 wide, up to the right margin.
            Near(290, yes.X + yes.Width / 2, "in the middle of its column"); Near(350, no.X + no.Width / 2);
            True(remark.X > 380 && remark.X < 392 && remark.X + remark.Width < 540 && remark.Width > 140, $"as wide as the cell: {remark}");
        },
        ["AFieldOnAPageOfAFile"] = run =>
        {
            var pdf = run.Open("contract-to-fill-in.pdf");
            Equal("2027-0113", pdf.Form["customer.number"].Value);
            Equal(PdfFieldType.CheckBox, pdf.Form["customer.agrees"].Type);
            Equal(12, pdf.Form["customer.number"].MaxLength);
            Equal("Customer number, The customer agrees", string.Join(", ", pdf.Form.Fields.Select(field => field.Dictionary.GetText("TU"))));
            double high = pdf.Pages[1].Height;
            Equal(new PdfRect(72, high - 620, 200, 20), FieldPlace(pdf.Form["customer.number"], 0), "its place, from the bottom of the page");
            Equal(new PdfRect(72, high - 644, 14, 14), FieldPlace(pdf.Form["customer.agrees"], 0));
            True(!pdf.Pages[0].Dictionary.ContainsKey("Annots") && pdf.Pages[1].Dictionary.GetArray("Annots")!.Count == 2, "both are on the last page");
        },
        ["FillInAForm"] = run =>
        {
            var form = run.Open("filled.pdf").Form;
            Equal("Rosa Winter", form["name"].Value);
            True(form["agree"].IsChecked, "the box is checked");
            Equal("blue", form["color"].Value);
        },
        ["FillInALockedForm"] = run =>
        {
            Equal("Opened with the owner's rights: False.\nThe file permits: Print, FillForms.\nWith another title it is not saved.\n", run.Printed["FillInALockedForm"]);
            True(!File.Exists(Path.Combine(run.Folder, "changed.pdf")), "the changed document was not saved");
            foreach (string password in new[] { "", "the-publisher" })
            {
                var filled = run.Open("filled-locked.pdf", password);
                Equal(password.Length > 0, filled.Security.HasOwnerAccess, "the owner's rights with the publisher's password only");
                Equal(PdfPermissions.Print | PdfPermissions.FillForms, filled.Security.Permissions, "the publisher's permissions");
                Equal("Rosa Winter", filled.Form["name"].Value);
                True(filled.Form["agree"].IsChecked, "the box is checked");
            }
        },
        ["FillInALockedFormForMany"] = run =>
        {
            foreach (string person in new[] { "Ada", "Grace", "Linus" })
            {
                var filled = run.Open($"locked-{person}.pdf");
                Equal(person, filled.Form["name"].Value);
                True(!filled.Security.HasOwnerAccess, "the copy is locked as the form was");
            }
        },
        ["FillInForManyInOneFile"] = run =>
        {
            var pdf = run.Open("all-forms.pdf");
            Equal("", run.Printed["FillInForManyInOneFile"], "no name is cut off;");
            True(pdf.Form.Fields.Count == 0, "no field is left");
            Equal(3 * run.Open("form.pdf").Pages.Count, pdf.Pages.Count, "the pages of three forms");
            string text = IndependentReader.Name is null ? "Ada Grace Linus" : IndependentReader.TextOf(run.Bytes("all-forms.pdf"));
            int[] at = [text.IndexOf("Ada", StringComparison.Ordinal), text.IndexOf("Grace", StringComparison.Ordinal), text.IndexOf("Linus", StringComparison.Ordinal)];
            True(at[0] >= 0 && at[0] < at[1] && at[1] < at[2], "each value is on the page of its own form, in order: " + text);
        },
        ["FlattenAForm"] = run => True(run.Open("flattened.pdf").Form.Fields.Count == 0, "no field is left"),
        ["FillInWithAFontOfYourOwn"] = run =>
        {
            Equal("", run.Printed["FillInWithAFontOfYourOwn"], "no warning:");
            var pdf = run.Open("filled-in.pdf");
            Equal("田中太郎", pdf.Form["name"].Value);
            // The reader reads pages and no fields, so the value is made part of the page first.
            pdf.Form.Flatten();
            if (IndependentReader.Name is not null) Assert.Contains("田中太郎", IndependentReader.TextOf(pdf.ToArray()));
        },
        ["CheckForCutValues"] = run =>
        {
            Equal("", run.Printed["CheckForCutValues"]);
            var flattened = run.Open("flattened.pdf");
            True(flattened.Form.Fields.Count == 0, "the shorter value shows in full, so the form is flattened");
            Assert.Contains("Rosa Winter", IndependentReader.TextOf(flattened.ToArray()));
            Assert.DoesNotContain("Lighthouse", IndependentReader.TextOf(flattened.ToArray()));
        },
        ["ProtectWithAPassword"] = run =>
        {
            Throws<PdfPasswordException>(() => run.Open("protected.pdf"));
            True(!run.Open("protected.pdf", "open-me").Security.HasOwnerAccess, "the user password opens it, without the owner's rights");
            True(run.Open("protected.pdf", "change-me").Security.HasOwnerAccess, "the owner password gives the owner's rights");
            Equal(PdfPermissions.Print | PdfPermissions.PrintHighQuality | PdfPermissions.ExtractForAccessibility, run.Open("protected.pdf", "open-me").Security.Permissions);
        },
        ["OpenAProtectedFile"] = run =>
        {
            Equal("1 page(s), Aes256, 256 bit.\n", run.Printed["OpenAProtectedFile"]);
            Throws<PdfPasswordException>(() => run.Open("still-protected.pdf"));
            var user = run.Open("still-protected.pdf", "open-me");
            True(!user.Security.HasOwnerAccess && user.Security.Permissions == PdfPermissions.Print, "the copy opens with the user password, with the permissions of the file");
            True(run.Open("still-protected.pdf", "change-me").Security.HasOwnerAccess, "the owner password of the file still gives the owner's rights");
            var anyone = run.Open("protected-again.pdf");
            True(anyone.Security.WasEncrypted && !anyone.Security.HasOwnerAccess, "anyone can open it, without the owner's rights");
            True(run.Open("protected-again.pdf", "a-new-owner-password").Security.HasOwnerAccess, "the new owner password works");
        },
        ["SignADocument"] = run =>
        {
            Equal("valid whole", SignedAs(run, "agreement.pdf", "Anna Example"));
            // The box is where the comment says: 72 points from the left and 200 from the top.
            var area = run.Open("agreement.pdf").Pages[0].Dictionary.GetArray("Annots")!.Items.Select(item => (PdfDictionary)item.Resolve()).Single(one => one.GetName("FT") == "Sig").GetArray("Rect")!;
            Near(72, area.Number(0), "the left edge of the box");
            Near(run.Open("agreement.pdf").Pages[0].Height - 200, area.Number(3), "its top edge");
        },
        ["SignAboveALine"] = run =>
        {
            Equal("valid whole", SignedAs(run, "contract-with-a-line.pdf", "Anna Example"));
            // The frame with the line starts 640 points from the top edge, and the box ends 4 points above it.
            var page = run.Open("contract-with-a-line.pdf").Pages[0];
            var area = page.Dictionary.GetArray("Annots")!.Items.Select(item => (PdfDictionary)item.Resolve()).Single().GetArray("Rect")!;
            Near(72, area.Number(0), "the left edge of the box");
            Near(292, area.Number(2), "its right edge");
            Near(page.Height - 636, area.Number(1), "its bottom edge");
        },
        ["SignAFileThatCameIn"] = run =>
        {
            Equal("Signed.\n", run.Printed["SignAFileThatCameIn"]);
            Equal("valid whole", SignedAs(run, "contract-signed.pdf", "Carla Example"));
        },
        ["CheckASignedFile"] = run =>
        {
            Equal("Signed by Anna Example\n", run.Printed["CheckASignedFile"]);
            Equal("Not signed by Anna alone, but by Anna Example, Ben Example\n", run.Printed["CheckASignedFile, signed by two"]);
        },
        ["SignWithAKeyElsewhere"] = run =>
        {
            True(run.Bytes("agreement-signed-by-both.pdf").AsSpan().StartsWith(run.Bytes("agreement.pdf")), "the file that was signed is not changed");
            Equal("valid part, valid whole", SignedAs(run, "agreement-signed-by-both.pdf", "Anna Example, Ben Example"));
        },
        ["SignInFieldsWithATimestamp"] = run =>
        {
            Equal("valid part, valid whole", SignedAs(run, "lease-2.pdf", "Anna Example, Ben Example"));
            var before = run.Open("lease.pdf").Form;
            Equal("start Text, landlord Signature, tenant Signature", string.Join(", ", before.Fields.Select(field => field.Name + " " + field.Type)));
            Equal((false, false, true), (before["start"].IsReadOnly, run.Open("lease-1.pdf").Form["start"].IsReadOnly, run.Open("lease-2.pdf").Form["start"].IsReadOnly), "the start can be changed until Ben has signed");
            Equal(2, TimeStampTests.StampsIn(run.Bytes("lease-2.pdf")), "time stamps");
        },
        ["AWrongPassword"] = run => Equal("That is not the password.\n", run.Printed["AWrongPassword"]),
        ["MergeAProtectedFile"] = run =>
        {
            Equal("Nothing was saved: call Encrypt or RemoveEncryption first.\n", run.Printed["MergeAProtectedFile"]);
            True(!File.Exists(run.Path("joined.pdf")), "the file that was refused was not written");
            foreach (string password in new[] { "", "open-me", "change-me" })
                Throws<PdfPasswordException>(() => run.Open("joined-protected.pdf", password));
            var user = run.Open("joined-protected.pdf", "open-joined");
            True(user.Pages.Count == 4 && !user.Security.HasOwnerAccess && user.Security.Permissions == PdfPermissions.Print, "the merged file opens with its new user password, with its permissions");
            True(run.Open("joined-protected.pdf", "change-joined").Security.HasOwnerAccess, "the new owner password gives the owner's rights");
        },
        ["AnAccessibleDocument"] = run =>
        {
            var pdf = run.Open("accessible.pdf");
            Equal("Enrollment report", pdf.Info.Title);
            Equal("en-US", pdf.Language);
            True(pdf.Catalog.GetDict("StructTreeRoot") is not null, "the file is tagged");
            Assert.Contains("<pdfuaid:part>1</pdfuaid:part>", Encoding.UTF8.GetString(((PdfStream)pdf.Catalog.Get("Metadata")!).Decode()));
        },
        ["TagWhatYouDraw"] = run =>
        {
            var pdf = run.Open("certificate.pdf");
            Equal("Certificate", pdf.Info.Title);
            Equal("en-US", pdf.Language);
            // Beneath the root of the tags is one element, the document, and in it what the sample adds.
            string saved = string.Join(" ", Elements(pdf.Catalog.GetDict("StructTreeRoot")!));
            True(saved.EndsWith("H1 Figure:Seal of the association", StringComparison.Ordinal), "the elements in the order they are read: " + saved);

            static IEnumerable<string> Elements(PdfDictionary above) =>
                (above.Get("K")?.Resolve() is PdfArray many ? many.Items : above.Get("K") is { } one ? [one] : [])
                .Select(item => item.Resolve()).OfType<PdfDictionary>().Where(item => item.GetName("S") is not null)
                .SelectMany(item => Elements(item).Prepend(item.GetName("S") + (item.GetText("Alt") is { } alt ? ":" + alt : "")));
        },
        // What it prints is on the page, and ThePagesShowTheSamplesAsTheyAre holds the page to it.
        ["OptionsAndGreatestLength"] = run =>
        {
            Equal("country takes one of: DE, FR\nsize takes one of: Small, Large\naddress.postcode takes 5 characters at most\n", run.Printed["OptionsAndGreatestLength"]);
            var filled = run.Open("order.pdf");
            Equal("DE", filled.Form["country"].Value);
            Equal("10115", filled.Form["address.postcode"].Value);
            filled.Form.Flatten();
            string text = IndependentReader.TextOf(filled.ToArray());
            Assert.Contains("Germany", text);
            Assert.Contains("10115", text);
        },
        ["SaveAsPdfA"] = run =>
        {
            var pdf = run.Open("annual-report-kept.pdf");
            var xmp = System.Xml.Linq.XDocument.Parse(Encoding.UTF8.GetString(((PdfStream)pdf.Catalog.Get("Metadata")!).Decode()));
            Equal("2", xmp.Descendants(System.Xml.Linq.XName.Get("part", "http://www.aiim.org/pdfa/ns/id/")).Single().Value);
            True(pdf.Catalog.GetArray("OutputIntents") is not null, "the colors are described");
        },
        // What it prints is on the page, and ThePagesShowTheSamplesAsTheyAre holds the page to it.
        ["WhatIsInTheWay"] = run => Assert.Contains("2 things are in the way", run.Printed["WhatIsInTheWay"]),
        ["AttachAFile"] = run =>
        {
            Equal(0, AttachedTo(run.Open("report.pdf")).Count);
            var (name, relationship, holds) = AttachedTo(run.Open("report-with-numbers.pdf")).Single();
            Equal(("sales.csv", "Data", "month;total\n2027-01;1200\n2027-02;1350\n"), (name, relationship, holds));
        },
        ["ElectronicInvoice"] = run =>
        {
            var pdf = run.Open("electronic-invoice.pdf");
            var (name, relationship, holds) = AttachedTo(pdf).Single();
            Equal(("factur-x.xml", "Alternative"), (name, relationship));
            var xmp = System.Xml.Linq.XDocument.Parse(Encoding.UTF8.GetString(((PdfStream)pdf.Catalog.Get("Metadata")!).Decode()));
            Equal("3", xmp.Descendants(System.Xml.Linq.XName.Get("part", "http://www.aiim.org/pdfa/ns/id/")).Single().Value);
            Equal("INVOICE|factur-x.xml|1.0|EN 16931", string.Join("|", xmp.Descendants().Where(e => e.Name.NamespaceName.StartsWith("urn:factur-x:", StringComparison.Ordinal)).Select(e => e.Value)));
            // The page and the XML say the same, and the sums are right.
            var xml = System.Xml.Linq.XDocument.Parse(holds);
            string Of(string element) => string.Join("|", xml.Descendants().Where(e => e.Name.LocalName == element).Select(e => e.Value));
            Equal("125.00|160.00|285.00", Of("LineTotalAmount"));
            Equal("54.15|54.15|285.00|339.15|339.15", $"{Of("CalculatedAmount")}|{Of("TaxTotalAmount")}|{Of("TaxBasisTotalAmount")}|{Of("GrandTotalAmount")}|{Of("DuePayableAmount")}");
            string page = string.Join("\n", Lines(pdf.Pages.Single()));
            foreach (string line in new[] { "Bicycle bell, brass|10|12.50 €|125.00 €", "Net|285.00 €", "VAT 19 %|54.15 €", "Total|339.15 €" }) Assert.Contains(line, page);
        },
        ["AttachInvoiceDataFromAFile"] = run =>
        {
            var pdf = run.Open("invoice-with-data.pdf");
            Equal(("factur-x.xml", "Alternative", Encoding.UTF8.GetString(InvoiceData)), AttachedTo(pdf).Single());
            var attached = (PdfStream)((PdfDictionary)pdf.Catalog.GetArray("AF")!.Items[0].Resolve()).GetDict("EF")!.Get("F")!;
            Assert.Equal(InvoiceData, attached.Decode());
            // The time of the file, in whatever zone the computer is.
            string changed = attached.Dictionary.GetDict("Params")!.GetText("ModDate")!;
            Equal(InvoiceDataChanged, PdfDocumentInfo.ParseDate(changed)!.Value.UtcDateTime);
        },
        ["SayThatItIsPdfUa"] = run =>
        {
            static string Xmp(PdfDocument pdf) => Encoding.UTF8.GetString(((PdfStream)pdf.Catalog.Get("Metadata")!).Decode());
            True(!Xmp(run.Open("certificate.pdf")).Contains("pdfuaid", StringComparison.Ordinal), "the file did not say it before");
            var pdf = run.Open("certificate-ua.pdf");
            var xmp = System.Xml.Linq.XDocument.Parse(Xmp(pdf));
            Equal("1", xmp.Descendants(System.Xml.Linq.XName.Get("part", "http://www.aiim.org/pdfua/ns/id/")).Single().Value);
            Equal("Certificate", pdf.Info.Title);
            True(xmp.ToString().Contains("Certificate", StringComparison.Ordinal), "the metadata keeps the rest");
            True(pdf.Catalog.GetDict("StructTreeRoot") is not null, "the file is still tagged");
        },
        ["ASideBarUnderATable"] = run =>
        {
            var pdf = run.Open("side-bar.pdf");
            Equal(2, pdf.Pages.Count, "sixty rows go on to a second page");
            foreach (var page in pdf.Pages)
            {
                var texts = PageContent.Of(page).Texts;
                Equal("PRICES", texts[0].Value, "the bar and its word are drawn first, beneath the text");
                int artifact = ContentOf(page).IndexOf("/Artifact <</Type /Layout", StringComparison.Ordinal);
                True(artifact >= 0 && artifact < ContentOf(page).IndexOf(" re", StringComparison.Ordinal), "the bar is marked as decoration: " + ContentOf(page)[..200]);
                Equal("Item|Price", Lines(page).First(line => !line.Contains("PRICES", StringComparison.Ordinal)), "the header row is on each page");
                True(texts.Skip(1).All(text => text.X >= PdfUnit.Mm(55)), "the text keeps clear of the bar");
            }
        },
        ["CarriedForward"] = run =>
        {
            foreach (var (count, total) in new[] { (0, "0.00"), (1, "22.25"), (500, "23,338.25") })
            {
                var pdf = run.Open($"statement-{count}.pdf");
                True(count < 500 ? pdf.Pages.Count == 1 : pdf.Pages.Count > 10, $"the statement with {count} payments has {pdf.Pages.Count} pages");
                string? carried = null;
                int payments = 0;
                for (int page = 0; page < pdf.Pages.Count; page++)
                {
                    // The first line is the header of the page and the second that of the table.
                    var lines = Lines(pdf.Pages[page]);
                    if (page > 0) Equal("Brought forward|" + carried, lines[2], $"the first row of page {page + 1}");
                    payments += lines.Count(line => line.StartsWith("Payment ", StringComparison.Ordinal));
                    string[] last = lines[^1].Split('|');
                    Equal(page < pdf.Pages.Count - 1 ? "Carried forward" : "Total", last[0], $"the last row of page {page + 1}");
                    carried = last[1];
                    Equal(Enumerable.Range(1, payments).Sum(n => 10m + n % 7 * 12.25m).ToString("N2", CultureInfo.GetCultureInfo("en-US")), carried, $"the sum at the end of page {page + 1}");
                }
                Equal(count, payments, "payments");
                Equal(total, carried, "the total");
            }
        },
        ["CarriedForwardOverSeveralColumns"] = run =>
        {
            var pdf = run.Open("journal.pdf");
            True(pdf.Pages.Count > 1, "more than one page");
            for (int page = 0; page < pdf.Pages.Count; page++)
            {
                var lines = Lines(pdf.Pages[page]);
                var texts = PageContent.Of(pdf.Pages[page]).Texts;
                string last = lines.Last(line => line.Contains(" March|", StringComparison.Ordinal));
                decimal[] amounts = [12.5m, 30, 45, 18.75m];
                string sum = Enumerable.Range(1, int.Parse(last.Split('|')[1], CultureInfo.InvariantCulture)).Sum(number => amounts[number % 4]).ToString("N2", CultureInfo.GetCultureInfo("en-US"));
                if (page < pdf.Pages.Count - 1)
                {
                    Equal("Carried forward|" + sum, lines[^1]);
                    Equal("Brought forward|" + sum, Lines(pdf.Pages[page + 1])[1]);
                    // On one line, wider than the first column, and the sum beneath the amounts.
                    var label = texts.Where(text => text.Y == texts[^1].Y).ToList();
                    True(label[^2].Right - label[0].X > 70, "over the first column");
                    Near(texts.First(text => text.Value == "12.50").Right, label[^1].Right, "the sum");
                }
            }
        },
        ["FitTextIntoABox"] = run =>
        {
            var page = run.Open("fitted.pdf").Pages.Single();
            var texts = PageContent.Of(page).Texts;
            var boxes = Enumerable.Range(0, 3).Select(i => texts.Where(text => text.Y > 72 + i * 60 && text.Y < 72 + i * 60 + 40).ToList()).ToList();
            Equal(texts.Count, boxes.Sum(box => box.Count), "every line stands in a box");
            True(texts.All(text => text.X >= 71.9 && text.ShownRight <= 72 + 150.1), "no line is wider than its box");
            string Text(int box) => string.Join(" ", boxes[box].OrderBy(text => text.Y).Select(text => text.Value.Trim()));
            Equal(14, boxes[0].Single().Size, "the short name has the largest size");
            Equal("The Honourable Society of Example Valley Residents", Text(1), "the long one is whole");
            True(boxes[1].Count > 1 && boxes[1][0].Size is > 7 and < 14, "it is wrapped, and smaller");
            True(boxes[2][0].Size == 7 && Text(2).EndsWith("...", StringComparison.Ordinal), "the longest has the smallest size and is shortened: " + Text(2));
        },
        ["TextFromRightToLeft"] = run =>
        {
            Equal("", run.Printed.GetValueOrDefault("TextFromRightToLeft") ?? "", "no warning");
            var texts = PageContent.Of(run.Open("quote.pdf").Pages.Single()).Texts;
            string Line(string part) => string.Concat(texts.Where(text => Math.Abs(text.Y - texts.First(one => one.Value.Contains(part, StringComparison.Ordinal)).Y) < 0.01).OrderBy(text => text.X).Select(text => text.Value)).Trim();
            // As it is seen, from the left: each Hebrew word from its last letter to its first.
            Equal("1042 ריחמ תעצה", Line("1042"));
            Equal("1,480.00" + "2" + "(Example 200) הדובע ןחלוש", Line("1,480.00").Replace("  ", " "));
            Equal("1 ךותמ 1 דומע", Line("דומע"));
            True(texts.Where(text => text.Value.Contains("ריחמ", StringComparison.Ordinal)).All(text => text.Right > 0), "the words are there");
        },
        ["AFontThatHasTheCharacters"] = run =>
        {
            string[] printed = run.Printed["AFontThatHasTheCharacters"].TrimEnd('\n').Split('\n');
            Equal(2, printed.Length, "a warning for each character of the Japanese name");
            True(printed.All(line => line.StartsWith("The font Arimo-Regular has no glyph for", StringComparison.Ordinal) && line.Contains("neither has its fallback font DejaVuSans.")), "both name the two fonts");
            var texts = PageContent.Of(run.Open("guests.pdf").Pages.Single()).Texts;
            Equal("✓|Գրիգոր|✓", string.Join("|", texts.Where(text => text.Font == "DejaVuSans").Select(text => text.Value)));
        },
        ["FontsOfThreeLanguages"] = run =>
        {
            var texts = PageContent.Of(run.Open("invoices-in-three-languages.pdf").Pages.Single()).Texts;
            Equal("NotoSansGeorgian-Regular:ინვოისი|NotoSansArmenian-Regular:Հաշիվ|NotoSansEthiopic-Regular:ደረሰኝ",
                string.Join("|", texts.Where(text => text.Font.StartsWith("Noto", StringComparison.Ordinal)).Select(text => text.Font + ":" + text.Value)));
        },
        ["ASignThatTheBoldFaceLacks"] = run =>
        {
            var texts = PageContent.Of(run.Open("equations.pdf").Pages.Single()).Texts;
            var heading = texts.Where(text => text.Y == texts[0].Y).ToList();
            Equal("Arimo-Bold:The matrix|DejaVuSans:𝖠|DejaVuSans-Bold:✓", string.Join("|", heading.Where(text => text.Value.Trim().Length > 0).Select(text => text.Font + ":" + text.Value.Trim())));
        },
        ["ANameInAnyScript"] = run =>
        {
            var pages = run.Open("badges.pdf").Pages.Select(PageContent.Of).ToList();
            Equal("Arimo-Bold:Ada Winter|DejaVuSans-Bold:Գրիգոր ✓", string.Join("|", pages.SelectMany(page => page.Texts).Select(text => text.Font + ":" + text.Value)));
            foreach (var page in pages) Near(page.Width / 2, (page.Texts[0].X + page.Texts[^1].Right) / 2, "the name is in the middle");
        },
        ["ALetterInPolish"] = run =>
        {
            var pdf = run.Open("faktura.pdf");
            Equal("pl-PL", ((PdfString)pdf.Catalog.Get("Lang")!).ToText());
            string text = string.Concat(PageContent.Of(pdf.Pages.Single()).Texts.Select(one => one.Value));
            // A no-break space and a space are one glyph in the font, so the file has the one that was drawn first for both.
            Assert.Contains("Prosimy o zapłatę kwoty 1 250,00 zł do 31 marca 2027.", text.Replace('\u00A0', ' '));
        },
        ["AnInvoiceInGeorgian"] = run =>
        {
            Equal("", run.Printed["AnInvoiceInGeorgian"], "no warning");
            var pdf = run.Open("georgian.pdf");
            Equal("ka-GE", ((PdfString)pdf.Catalog.Get("Lang")!).ToText());
            Assert.Contains("სულ: 1 250,00 ₾", string.Concat(PageContent.Of(pdf.Pages.Single()).Texts.Select(one => one.Value)).Replace('\u00A0', ' '));
        },
        ["NamesFromManyCountries"] = run =>
        {
            Equal("", run.Printed["NamesFromManyCountries"], "no warning");
            var texts = PageContent.Of(run.Open("guests-from-everywhere.pdf").Pages.Single()).Texts;
            Equal("გიორგი ბერიძე|田中 太郎", string.Join("|", texts.Where(text => text.Font == "DejaVuSans" || text.Font == "NotoSansGeorgian-Regular").Select(text => text.Value)), "only what Arimo lacks comes from the others");
            Assert.Contains("Zoë Müller", string.Join("|", texts.Where(text => text.Font.StartsWith("Arimo", StringComparison.Ordinal)).Select(text => text.Value)));
        },
        ["WithoutTags"] = run => True(run.Open("untagged.pdf").Catalog.GetDict("StructTreeRoot") is null, "the file is not tagged"),

        // The five programs of ai-assistants.md.
        ["ReportWithATable"] = run =>
        {
            var pdf = run.Open("report.pdf");
            Equal(5, pdf.Pages.Count, "the comment in the sample says \"Page 2 of 5\"");
            Equal("Staff directory", pdf.Info.Title);
            Equal("en-US", pdf.Language);
            True(pdf.Catalog.GetDict("StructTreeRoot") is not null, "the file is tagged");
            double left = PdfUnit.Mm(20), right = PageSize.A4.Width - PdfUnit.Mm(20);
            for (int i = 0; i < pdf.Pages.Count; i++)
            {
                var page = pdf.Pages[i];
                Near(PageSize.A4.Width, page.Width, "width");
                Near(PageSize.A4.Height, page.Height, "height");
                // In the order they are drawn: the header, the two parts of the footer, then the text of the page.
                var text = TextStarts(page);
                Close(right, text[0].X + WidthOf("Example Valley Residents' Association"), 1.5, "the header ends at the right margin");
                Close(left, text[1].X, 0.01, "the footer starts at the left margin");
                Close(right, text[2].X + WidthOf($"Page {i + 1} of 5"), 0.01, "the page number ends at the right margin");
                Close(text[1].Y, text[2].Y, 0.001, "the two parts of the footer are one line");
                // The three columns, from the colored head of the table on each page: 40 points, what is left, and 60.
                var content = PageContent.Of(page);
                Equal(3, content.Fills.Count, $"page {i + 1} has the head of the table, and no other color");
                Close(left, content.Fills[0].Area.X, 0.01, "the table starts at the left margin");
                Equal("40, 381.89, 60", string.Join(", ", content.Fills.Select(fill => Math.Round(fill.Area.Width, 2).ToString(CultureInfo.InvariantCulture))), "the widths of the columns");
                True(content.Lines.Count > 0 && content.Lines.All(line => line.IsHorizontal && line.Width == 0.5), "thin lines across, and no boxes");
            }
        },
        ["MailingLabels"] = run =>
        {
            var pdf = run.Open("mailing-labels.pdf");
            Equal(1, pdf.Pages.Count, "thirty labels are one sheet");
            True(!pdf.PrintScaling, "the viewer is asked not to scale");
            var page = pdf.Pages[0];
            Near(PageSize.Letter.Width, page.Width, "width");
            var starts = TextStarts(page);
            Equal(90, starts.Count, "three lines on each of thirty labels");
            True(starts.All(start => start.Size == 11), "the text is 11 points");
            // The sheet's left edge is 0.1875 inch and the padding 0.125 inch. A label is 2.625 inches wide and the gap
            // 0.125 inch, so the columns are 198 points apart.
            Equal("22.5, 220.5, 418.5", string.Join(", ", starts.Select(start => Math.Round(start.X, 2)).Distinct().Order()
                .Select(x => x.ToString(CultureInfo.InvariantCulture))), "where the three columns of labels start");
            var lines = starts.Where(start => start.X < 100).Select(start => start.Y).Order().ToList();
            Equal(30, lines.Count, "three lines on each of the ten labels of a column");
            for (int label = 0; label < 10; label++)
            {
                // The first label is between 0.5 and 1.5 inches from the top of the sheet, and so on down.
                double top = PdfUnit.Inch(0.5) + label * PdfUnit.Inch(1);
                True(lines[label * 3] > top + 9 && lines[label * 3 + 2] < top + 72 - 9, $"the text of label {label + 1} is inside its padding");
                Close(12, lines[label * 3 + 1] - lines[label * 3], 0.01, "the exact line height");
                if (label > 0) Close(72, lines[label * 3] - lines[label * 3 - 3], 0.01, "a row of labels is exactly one inch high");
            }
            True(!ContentOf(page).Contains(" re W n"), "nothing is cut off: the three lines fit their label");
            True(!ContentOf(page).Contains(" re S"), "no lines are drawn around the cells");
        },
        ["TextAtFixedPositions"] = run =>
        {
            var pdf = run.Open("pass.pdf");
            Equal("Visitor pass", pdf.Info.Title);
            True(!pdf.PrintScaling, "the viewer is asked not to scale");
            True(pdf.Catalog.GetDict("StructTreeRoot") is null, "the page says that what is drawn is not tagged. When that changes, change the page.");
            var page = pdf.Pages.Single();
            Near(264, page.Height, "height");
            string content = ContentOf(page);
            var text = TextStarts(page);
            Equal(5, text.Count, "three lines that are drawn, and two lines of wrapped text");
            Equal((9d, 72d, 100d), text[0], "VISITOR");
            Equal((11d, 72d, 116d), text[1], "the name: x, and y of the line it stands on");
            Close(540, text[2].X + WidthOf("Valid until 17:00"), 0.01, "where the time ends");
            Close(116, text[2].Y, 0.001, "the time is on the line of the name");
            True(content.Contains("0.5 w [] 0 d 72 120 m 300 120 l S"), "the line under the name");
            True(content.Contains("0.75 w [] 0 d 72 150 468 48 re S"), "the box: x, y, width and height, with y its top");
            // How far the baseline of a line of text is beneath the top of the line.
            double baseline = (BodyFont.LineHeight - BodyFont.Ascent - BodyFont.Descent) / 2 + BodyFont.Ascent;
            Close(78, text[3].X, 0.001, "the wrapped text starts at the left of its box");
            Close(156 + baseline, text[3].Y, 0.01, "its first line is at the top of its box");
            Close(BodyFont.LineHeight, text[4].Y - text[3].Y, 0.01, "its second line is one line beneath");
            True(text[4].Y + BodyFont.Descent < 150 + 48, "the text is inside the outline");
        },
        ["MergeIntoOneFile"] = run =>
        {
            var pdf = run.Open("board-papers.pdf");
            Equal(1 + 3 + 1, pdf.Pages.Count, "the cover, the three pages of a.pdf and the first of b.pdf");
            Equal("Board papers", pdf.Info.Title);
            Equal("en-US", pdf.Language);
            Equal("Board papers, March 2027, Harbour report 2026, Visitors and income, What comes next, Open day on 12 June 2027", string.Join(", ", pdf.Outline.Items.Select(item => item.Title)), "the bookmarks come along:");
            True(pdf.Catalog.GetDict("StructTreeRoot") is not null, "the page says imported pages keep their tags. When that changes, change the page.");
        },
        ["APictureAndAFontOfYourOwn"] = run =>
        {
            var pdf = run.Open("welcome.pdf");
            Equal("Welcome letter", pdf.Info.Title);
            var page = pdf.Pages.Single();
            Equal(1, Count(page, "XObject"), "the logo");
            // The logo is twice as wide as it is high, and is drawn 120 points wide at the top margin.
            True(ContentOf(page).Contains("q 120 0 0 -60 72 132 cm"), "the logo is 120 points wide, and its height follows");
            var fonts = page.Dictionary.GetDict("Resources")!.GetDict("Font")!;
            Equal("Cousine-Regular, DejaVuSans, DejaVuSans-Bold", string.Join(", ", fonts.Entries.Keys.Select(key => fonts.GetDict(key)!.GetName("BaseFont")!.Split('+')[^1])
                .Order(StringComparer.Ordinal)), "the fonts of the page: the regular and the bold file of the folder, and Cousine;");
            True(Elements(pdf.Catalog.Get("StructTreeRoot")).Any(element => element.GetName("S") == "Figure" && element.GetText("Alt") == "Logo of the residents' association"),
                "the logo has the description a screen reader says");
            Equal(3, FontPrograms(run.Bytes("welcome.pdf")).Count, "all three are embedded");
            Equal("20, 11, 11, 11, 11, 11", string.Join(", ", TextStarts(page).Select(start => start.Size)), "the heading, three parts of a paragraph and two of another");
        },
        // The three looks of good-documents.md.
        ["ACleanBusinessLook"] = run =>
        {
            Equal("", run.Printed["ACleanBusinessLook"], "the warnings;");
            var page = Look(run, "clean.pdf", "Repair order R-1042", "en-GB", PageSize.A4, PdfUnit.Mm(20));
            double left = PdfUnit.Mm(20), right = PageSize.A4.Width - left;
            var logo = page.Pictures.Single();
            Close(left, logo.Area.X, 0.01, "the logo starts at the left margin");
            Close(90, logo.Area.Width, 0.01, "the width of the logo");
            Close(right, page.Texts.Where(text => text.Value.Contains("Springfield")).Max(text => text.ShownRight), 0.05, "the address ends at the right margin");
            // Each label stands above its value.
            foreach (var (label, value) in new[] { ("Number", "R-1042"), ("Customer", "Jules Fairhaven"), ("Ready on", "12 March 2027") })
            {
                var above = page.Texts.First(text => text.Value == label);
                True(page.Texts.Any(text => text.Value == value && Math.Abs(text.X - above.X) < 0.01 && text.Y > above.Y && text.Y < above.Y + 20), $"{value} stands beneath {label}");
            }
            // No boxes: a line of half a point beneath each of the three rows, and none upright.
            True(page.Lines.All(line => line.IsHorizontal && line.Width == 0.5), "the table has thin lines across only");
            Equal(3, page.Lines.Select(line => Math.Round(line.Y1, 1)).Distinct().Count(), "a line beneath each row");
            Equal("Bold", page.Texts.Single(text => text.Value == "£126.00").Font.Split('-')[^1], "the total is bold");
        },
        ["ABoldReportLook"] = run =>
        {
            Equal("", run.Printed["ABoldReportLook"], "the warnings;");
            var page = Look(run, "bold.pdf", "The library in spring", "en-US", PageSize.Letter, 54);
            Close(28, page.Texts.Single(text => text.Value == "The library in spring" && text.Color == PdfColor.White).Size, 0.01, "the title in the band");
            // The band is as high as its text needs: with a title of one line, and with one of two.
            var longer = Look(run, "bold-long.pdf", "Sales and service report for the northern region, November 2026", "en-US", PageSize.Letter, 54);
            Equal(2, longer.Texts.Where(text => text.Size == 28).Select(text => Math.Round(text.Y, 1)).Distinct().Count(), "the lines of the long title;");
            foreach (var look in new[] { page, longer })
            {
                var band = look.Fills[0].Area;
                Equal((0.0, 0.0, 612.0), (Math.Round(band.X, 2), Math.Round(band.Y, 2), Math.Round(band.Width, 2)), "the band goes from edge to edge;");
                var last = look.Texts.Where(text => text.Color == PdfColor.White && text.Value.StartsWith("Visits and")).Single();
                Close(band.Height - 54, last.Y + last.Descent, 5, "the last line in the band stands as far from its end as the first from its start");
                Close(band.Height + 22, look.Fills[1].Area.Y, 6, "the cards start a gap beneath the band");
            }
            Equal(2, longer.Texts.Count(text => text.Value.StartsWith("No visits were counted")), "without figures the text and the table say so;");
            Equal("29,635, 16,085, 3", string.Join(", ", page.Texts.Where(text => text.Size == 22).Select(text => text.Value)), "the figures on the cards");
            // Three cards and the second row of the table are pale.
            var pale = page.Fills.Where(fill => fill.Color.R > 0.9).ToList();
            Equal(3, pale.Count(fill => fill.Area.Height > 40), "the cards;");
            Equal(1, pale.Where(fill => fill.Area.Height < 40).Select(fill => Math.Round(fill.Area.Y, 1)).Distinct().Count(), "the pale rows;");
            Equal("The library in spring", run.Open("bold.pdf").Outline.Items.First().Title, "the title in the band is a bookmark;");
        },
        ["AClassicLook"] = run =>
        {
            Equal("", run.Printed["AClassicLook"], "the warnings;");
            var empty = Look(run, "classic-empty.pdf", "An evening of chamber music", "en-GB", PageSize.A5, PdfUnit.Mm(20));
            True(empty.Texts.Any(text => text.Value == "The program is not known yet."), "without pieces the page says so");
            var page = Look(run, "classic.pdf", "An evening of chamber music", "en-GB", PageSize.A5, PdfUnit.Mm(20));
            True(page.Texts.All(text => text.Font.Contains("Tinos")), "all of the text is in the serif family");
            // The frame is 10 mm from the edges of the paper: two upright lines and two across.
            double edge = PdfUnit.Mm(10);
            Equal(2, page.Lines.Count(line => line.IsVertical && (Math.Abs(line.X1 - edge) < 0.01 || Math.Abs(line.X1 - (PageSize.A5.Width - edge)) < 0.01)), "the sides of the frame");
            var title = page.Texts.Single(text => text.Value == "An evening of chamber music");
            Close(PageSize.A5.Width / 2, (title.X + title.ShownRight) / 2, 0.05, "the title is one line in the middle");
            foreach (string time in new[] { "19:30", "20:05", "20:50", "21:25" })
            {
                var at = page.Texts.Single(text => text.Value.EndsWith(time));
                Close(PageSize.A5.Width - PdfUnit.Mm(20), at.ShownRight, 0.05, time + " ends at the right margin");
                True(page.Dots.Count(dot => Math.Abs(dot.Y - at.Y) < 0.05) > 10, "dots lead to " + time);
            }
        },
        ["InvoiceFromYourClasses"] = run =>
        {
            Equal("", run.Printed["InvoiceFromYourClasses"], "the warnings of the two invoices;");
            var pdf = run.Open("invoice-2027-014.pdf");
            Equal("Invoice 2027-014", pdf.Info.Title);
            Equal("en-GB", pdf.Language);
            Equal(2, pdf.Pages.Count, "the comment says that the first invoice has two pages;");
            foreach (var page in pdf.Pages)
            {
                Close(PageSize.A4.Width, page.Width, 0.01, "A4");
                Close(PdfUnit.Mm(20), TextStarts(page).Min(start => start.X), 0.01, "the left margin");
                // "Page 1 of 2" ends at the right margin, on the lowest line of the page.
                Close(PageSize.A4.Width - PdfUnit.Mm(20), EndOfLine(page, TextStarts(page).Max(start => start.Y)), 0.05, "the right end of the footer");
            }
            // The amounts end above each other, at the padding of the last column: those of the lines and the totals.
            var ends = PageContent.Of(pdf.Pages[1]).Texts.GroupBy(text => Math.Round(text.Y, 1)).OrderBy(line => line.Key)
                .Select(line => line.Max(text => text.ShownRight)).SkipLast(1).ToList();
            True(ends.Count(end => Math.Abs(end - (PageSize.A4.Width - PdfUnit.Mm(20) - 4)) < 0.05) >= 5, "the header, the last lines and the three totals end at the same place");
            Pages(run, "invoice-2027-015.pdf", 1);
        },
        ["LettersFromJson"] = run =>
        {
            Equal("", run.Printed["LettersFromJson"]);
            Pages(run, "member-letters.pdf", 2);
            Equal("Letters to members", run.Open("member-letters.pdf").Info.Title);
            Assert.Contains("```json\n" + Members.ReplaceLineEndings("\n") + "\n```", File.ReadAllText(Path.Combine(GuideSamples.PagesFolder, "describe-your-pdf.md")).ReplaceLineEndings("\n"));
        },
        ["FormFromAnObject"] = run =>
        {
            Equal("", run.Printed["FormFromAnObject"]);
            var form = run.Open("registration-17.pdf").Form;
            Equal("Rosa Winter", form["name"].Value);
            True(form["agree"].IsChecked, "the check box is checked");
            Equal("blue", form["color"].Value);
        },
    };

    [Fact]
    public static void EverySampleRunsAndMakesWhatItSays()
    {
        var run = Samples.Value;
        var names = SampleMethods().Select(method => method.Name).ToList();
        Equal(string.Join(", ", GuideSamples.All().Keys), string.Join(", ", names.Order(StringComparer.Ordinal)),
            "each sample is a method of its own name, and each method holds the sample of its name");

        var wrong = new List<string>();
        foreach (string name in names)
        {
            if (run.Failed.TryGetValue(name, out var failure)) wrong.Add($"{name} threw {failure.GetType().Name}: {failure.Message}");
            else if (!Checks.TryGetValue(name, out var check)) wrong.Add($"{name} has no check in GuideTests.Checks.");
            else
            {
                try { check(run); }
                catch (Exception e) { wrong.Add($"{name}: {e.Message}"); }
            }
        }
        foreach (string name in Checks.Keys.Except(names)) wrong.Add($"GuideTests.Checks names {name}, which is not a sample.");
        True(wrong.Count == 0, string.Join("\n", wrong));
    }

    /// <summary>
    /// The PDFs of the samples in one ZIP file, which the website shows beside them (<see cref="GuideExamples"/>). Every run makes
    /// it and reads it back; with the environment variable NUXPDF_EXAMPLES it is also written to the file that this names.
    /// </summary>
    [Fact]
    public static void ThePdfsOfTheSamplesGoIntoOneFileForTheWebsite()
    {
        var run = Samples.Value;
        True(run.Failed.Count == 0, "These samples threw: " + string.Join(", ", run.Failed.Keys));
        byte[] zip = GuideExamples.Zip(run.Made);

        using var archive = new ZipArchive(new MemoryStream(zip));
        byte[] Read(string name)
        {
            using var from = archive.GetEntry(name)!.Open();
            using var to = new MemoryStream();
            from.CopyTo(to);
            return to.ToArray();
        }
        using var list = JsonDocument.Parse(Read(GuideExamples.ListName));
        Equal(GuideExamples.Version, list.RootElement.GetProperty("version").GetString());
        var listed = new List<string> { GuideExamples.ListName };
        var noted = new List<string>();
        foreach (var sample in list.RootElement.GetProperty("samples").EnumerateObject())
            foreach (var file in sample.Value.EnumerateArray())
            {
                string name = sample.Name + "/" + file.GetProperty("file").GetString();
                listed.Add(name);
                if (file.TryGetProperty("note", out _)) noted.Add(name);
                byte[] pdf = Read(name);
                Equal(Convert.ToHexStringLower(SHA256.HashData(pdf)), file.GetProperty("sha256").GetString(), name);
                string? password = file.TryGetProperty("password", out var given) ? given.GetString() : null;
                True(PdfDocument.Open(pdf, password ?? "").Pages.Count > 0, name + " opens as the list says");
                // A password that the list does not name would leave a reader of the website before a closed file.
                if (password is not null) Throws<PdfPasswordException>(() => PdfDocument.Open(pdf));
            }
        Equal(string.Join("\n", listed), string.Join("\n", archive.Entries.Select(entry => entry.FullName)), "the list names every file of the archive");

        // Every PDF that the archive leaves out is in the list of those without a link, and that list names nothing else.
        var made = run.Made.SelectMany(sample => sample.Value.Select(file => sample.Key + "/" + file.File)).ToList();
        foreach (string left in GuideExamples.WithoutLink.Keys)
            True(made.RemoveAll(name => name == left || name.StartsWith(left + "/", StringComparison.Ordinal)) > 0, left + " is in the list of samples without a link, and there is no such PDF");
        Equal(string.Join("\n", made.Order(StringComparer.Ordinal)), string.Join("\n", listed.Skip(1).Order(StringComparer.Ordinal)), "the PDFs with a link");
        // Those that are signed, and no others, say why a viewer does not trust them.
        Equal("SignADocument/agreement.pdf, SignAFileThatCameIn/contract-signed.pdf, SignAboveALine/contract-with-a-line.pdf, SignInFieldsWithATimestamp/lease-1.pdf, SignInFieldsWithATimestamp/lease-2.pdf, SignWithAKeyElsewhere/agreement-signed-by-both.pdf",
            string.Join(", ", noted.Order(StringComparer.Ordinal)));

        // What a sample wrote is its own, also when it is a file that was there before or that another one writes too.
        Equal("table.pdf", string.Join(", ", run.Made["TableBasics"].Select(made => made.File)));
        True(!run.Made.ContainsKey("AWrongPassword"), "a sample that only reads makes no PDF");

        if (Environment.GetEnvironmentVariable(GuideExamples.Variable) is { Length: > 0 } path) File.WriteAllBytes(path, zip);
    }

    /// <summary>Text that a reader that is not NuxPdf must find in what the samples made.</summary>
    [Theory]
    [InlineData("hello.pdf", null, "Hello, PDF", "Made with NuxPdf.", "Visitors this week", "Sat 340")]
    [InlineData("borders.pdf", null, "Ask us about anything that is not clear.", "Signature")]
    [InlineData("lists-and-links.pdf", 1, "which is on page 2.")]
    [InlineData("footnotes.pdf", null, "Net revenue rose to 59.8 million", "Work began in March.")]
    [InlineData("tab-stops.pdf", null, "Coffee", "3.50", "Centered on 300")]
    [InlineData("styles.pdf", null, "The ridge trail", "Return the way you came.")]
    [InlineData("heading-styles.pdf", null, "Handbook", "Visitors", "Welcome!")]
    [InlineData("table-spans.pdf", null, "Week of 11 January 2027", "Algebra, room 12", "Project days in the workshop")]
    [InlineData("long-table.pdf", 2, "Order Customer Amount")]
    // The second of these lines is beneath the edge of its cell and is not shown. It is text of the file all the same.
    [InlineData("sign-in.pdf", null, "Eva Lindgren Friends of the Old Lighthouse")]
    [InlineData("header-footer.pdf", 2, "Annual report", "Tillerby Traders Page 2 of ")]
    [InlineData("sections.pdf", 2, "Appendix", "This section is landscape")]
    [InlineData("own-font.pdf", null, "Regular and bold come from the two files.")]
    [InlineData("own-font-drawn.pdf", null, "Drawn in bold", "Drawn in italic")]
    [InlineData("embedded-font.pdf", null, "Regular and bold come from two resources.")]
    [InlineData("labels.pdf", null, "Ada Birch ", "Rosa Winter", "Springfield, PA 16000")]
    [InlineData("frames.pdf", null, "Office use only", "Registration", "return it by 1 March.", "Signature:")]
    [InlineData("drawing.pdf", null, "Hello", "wrapped to its width")]
    [InlineData("merged.pdf", 4, "Open day, page 1")]
    [InlineData("advising-forms.pdf", 3, "Advising form for Linus")]
    [InlineData("pages-2-and-3.pdf", 1, "Harbour report, page 2")]
    [InlineData("page-3.pdf", null, "Harbour report, page 3")]
    [InlineData("rearranged.pdf", 1, "Harbour report, page 3")]
    [InlineData("rearranged.pdf", 2, "Harbour report, page 2")]
    [InlineData("flattened.pdf", 1, "Rosa Winter")]
    [InlineData("accessible.pdf", null, "Enrollment report", "Engineering 412")]
    [InlineData("report.pdf", 1, "Example Valley Residents' Association", "Staff directory Page 1 of 5", "No. Name Ext. 1 Ada Abbott 2001")]
    [InlineData("report.pdf", 5, "Example Valley Residents' Association", "Staff directory Page 5 of 5", "No. Name Ext.", "120 Tom Okafor 2120")]
    [InlineData("side-bar.pdf", 2, "PRICES", "Item Price", "Anchor chain, 60 m 570.00")]
    [InlineData("guests.pdf", null, "Ada Winter", "Գրիգոր")]
    [InlineData("stamped-corner.pdf", 3, "Copy for the archive", "Harbour report, page 3")]
    [InlineData("attendance.pdf", 1, "This certifies that Ada Winter took part in the course Safety on the Water on 12 June 2027.")]
    [InlineData("attendance.pdf", 2, "This certifies that Dr. Maximiliane Featherstonehaugh-Winterbottom took part in the course Safety on the Water on 12 June 2027.", "Eva Lindgren, head of the harbour school")]
    [InlineData("mailing-labels.pdf", null, "To the tenants of flat 1 Mill House, 7 High Street Springfield", "To the tenants of flat 30 Mill House, 7 High Street Springfield")]
    [InlineData("pass.pdf", null, "VISITOR", "Rosa Winter", "Valid until 17:00", "Wear this pass", "hand it back when you leave.")]
    [InlineData("board-papers.pdf", 1, "Board papers, March 2027")]
    [InlineData("board-papers.pdf", 4, "Harbour report, page 3")]
    [InlineData("board-papers.pdf", 5, "Open day, page 1")]
    [InlineData("welcome.pdf", null, "Welcome", "Regular and bold are your font.", "Member number EV-0042")]
    // Money and dates by British rules, 45 x 720.00 + 1,310.45 and 20% of it, and the long description whole.
    [InlineData("invoice-2027-014.pdf", 1, "Tillerby Traders 12 Harbour Road Springfield", "Date: 5 March 2027 Please pay by 4 April 2027", "Description Quantity Unit price Amount Workshop, day 1 1.5 £480.00 £720.00", "Invoice 2027-014 Page 1 of 2")]
    [InlineData("invoice-2027-014.pdf", 2, "Description Quantity Unit price Amount", "£1,310.45", "seat reservations", "Net £33,710.45", "VAT 20% £6,742.09", "Total £40,452.54", "Invoice 2027-014 Page 2 of 2")]
    [InlineData("invoice-2027-015.pdf", 1, "Ada Winter Date: 5 March 2027 Due on receipt", "Nothing to invoice", "Total £0.00", "Page 1 of 1")]
    [InlineData("clean.pdf", null, "Repair order", "Jules Fairhaven", "Brakes", "1.5 £42.00 £63.00", "Total £126.00", "Page 1 of 1")]
    [InlineData("bold.pdf", null, "The library in spring", "29,635", "Central was the busiest branch, with 62% of all visits.", "Mill Lane 3,980 2,655")]
    [InlineData("classic.pdf", null, "An evening of chamber music", "Before the interval", "19:30", "Arranged for the whole ensemble")]
    [InlineData("member-letters.pdf", 1, "Ada Winter 1 Mill Lane Springfield Dear Ada Winter,", "since April 2019.", "Please pay $45.50 by March 31, 2027.")]
    [InlineData("member-letters.pdf", 2, "Ben Okafor 7 High Street Dear Ben Okafor,", "since November 2024.", "Your membership is paid for this year.")]
    public static void AnIndependentReaderFindsTheTextOfWhatTheSamplesMade(string file, int? page, params string[] expected)
    {
        string text = IndependentReader.TextOf(Samples.Value.Bytes(file), page: page);
        foreach (string part in expected) Assert.Contains(part, text);
    }

    /// <summary>
    /// The stamp is drawn at a slant, and a reader may put a space inside a slanted word: PDFBox reads "DR AFT".
    /// So the letters are looked for with the spaces taken out.
    /// </summary>
    [Fact]
    public static void AnIndependentReaderFindsTheStampOnEveryPage()
    {
        for (int page = 1; page <= 3; page++)
        {
            string text = IndependentReader.TextOf(Samples.Value.Bytes("stamped.pdf"), page: page);
            Assert.Contains($"Harbour report, page {page}", text);
            Assert.Contains("DRAFT", string.Concat(text.Where(c => !char.IsWhiteSpace(c))));
        }
    }

    /// <summary>
    /// Read with the owner password. The sample forbids copying, and a reader that obeys that gives no text to
    /// someone who has only the user password.
    /// </summary>
    [Fact]
    public static void TheTextOfAProtectedSampleIsFoundWithItsOwnerPassword() =>
        Assert.Contains("For your eyes only.", IndependentReader.TextOf(Samples.Value.Bytes("protected.pdf"), password: "change-me"));

    /// <summary>
    /// A page placed on another is upright, whole and as large as it is meant to be, and shows nothing of what its own
    /// crop box hides, whichever way it is turned.
    /// </summary>
    [Fact]
    public static void APagePlacedOnAPageIsDrawnUprightAndCropped()
    {
        var sheets = IndependentReader.RenderAll(Samples.Value.Bytes(Path.Combine("corners", "two-to-a-sheet.pdf")));
        Equal(2, sheets.Count);
        for (int i = 0; i < 4; i++)
        {
            var (across, down) = i % 2 == 0 ? (300.0, 200.0) : (200.0, 300.0);
            double half = PageSize.A4.Height / 2, edge = PdfUnit.Mm(10);
            double scale = Math.Min((PageSize.A4.Width - 2 * edge) / across, (half - 2 * edge) / down);
            Shown(sheets[i / 2], (PageSize.A4.Width - across * scale) / 2, i % 2 * half + (half - down * scale) / 2, across * scale, down * scale, 40 * scale, $"slide {i + 1}");
        }
        // The letterhead is turned by 90 degrees: 200 by 300 points, and is drawn as high as the page, 792 points, in the middle.
        foreach (var page in IndependentReader.RenderAll(Samples.Value.Bytes(Path.Combine("corners", "on-letterhead.pdf")))) Shown(page, 42, 0, 528, 792, 40 * 2.64, "the letterhead");

        static void Shown(RenderedPage page, double x, double y, double width, double height, double corner, string what)
        {
            for (int i = 0; i < 4; i++)
            {
                double inX = i % 2 == 0 ? 3 : width - 3, inY = i / 2 == 0 ? 3 : height - 3;
                Equal(Rgb(Corners[i]), page.Pixel((int)(x + inX), (int)(y + inY)), $"{what}, corner {i};");
                // The square ends where its size says, and nothing is drawn beside the page.
                double pastX = i % 2 == 0 ? corner + 3 : width - corner - 3;
                Equal((200, 200, 200), page.Pixel((int)(x + pastX), (int)(y + inY)), $"{what}, beside corner {i};");
                double outX = x + (i % 2 == 0 ? -3 : width + 3);
                if (outX > 0) Equal((255, 255, 255), page.Pixel((int)outX, (int)(y + inY)), $"{what}, outside corner {i};");
            }
        }
        static (byte, byte, byte) Rgb(PdfColor color) => ((byte)Math.Round(color.R * 255), (byte)Math.Round(color.G * 255), (byte)Math.Round(color.B * 255));
    }

    private static List<(string Path, GuidePage Page)> ReadPages() =>
        Directory.GetFiles(GuideSamples.PagesFolder, "*.md").Order(StringComparer.Ordinal)
            .Select(path => (path, new GuidePage(Path.GetFileName(path), File.ReadAllText(path)))).ToList();

    /// <summary>The README, which shows samples as a page of the guide does. It has no front matter, so the rest of what a page needs is not asked of it.</summary>
    private static (string Path, GuidePage Page) ReadReadme()
    {
        string path = Path.Combine(GuideSamples.RepositoryRoot, "README.md");
        return (path, new GuidePage("README.md", File.ReadAllText(path)));
    }

    [Fact]
    public static void EveryProgramInTheReadmeIsASample()
    {
        var page = ReadReadme().Page;
        True(page.Shown.Count >= 2, "the README shows how to make a document, and how to change one");
        var wrong = page.Problems.Where(problem => Regex.IsMatch(problem, @"^line \d+:")).ToList();
        True(wrong.Count == 0, "README.md: " + string.Join("\n", wrong));
    }

    [Fact]
    public static void ThePagesShowTheSamplesAsTheyAre()
    {
        var samples = GuideSamples.All();
        var code = samples.ToDictionary(sample => sample.Key, sample => sample.Value.Code);
        // What each sample printed when it ran, without the line end after its last line.
        var printed = Samples.Value.Printed.Where(output => output.Value.Length > 0)
            .ToDictionary(output => output.Key, output => output.Value.TrimEnd('\n'));
        bool update = Environment.GetEnvironmentVariable(UpdateVariable)?.Trim() is "1" or "true";
        // What a sample printed before it threw is not what it prints, so nothing is written into the pages then.
        True(!update || Samples.Value.Failed.Count == 0,
            "No page was rewritten, because these samples threw: " + string.Join(", ", Samples.Value.Failed.Keys));
        var wrong = new List<string>();
        var shown = new HashSet<string>();

        foreach (var (path, page) in ReadPages().Append(ReadReadme()))
        {
            foreach (var (sample, onPage) in page.Shown)
            {
                shown.Add(sample);
                if (!code.TryGetValue(sample, out string? inCode)) wrong.Add($"{page.File} shows the sample \"{sample}\", which samples/Docs does not have.");
                else if (onPage != inCode && !update) wrong.Add($"{page.File}: the sample \"{sample}\" differs from samples/Docs/{samples[sample].File}.");
            }
            foreach (var (sample, onPage) in page.Printed)
            {
                if (!printed.TryGetValue(sample, out string? asPrinted)) wrong.Add($"{page.File} shows what \"{sample}\" prints, but no sample of that name prints anything.");
                else if (onPage != asPrinted && !update) wrong.Add($"{page.File}: what the page says \"{sample}\" prints differs from what it prints.");
            }
            if (update)
            {
                string text = File.ReadAllText(path);
                string updated = page.With(code, printed, text.Contains("\r\n") ? "\r\n" : "\n");
                if (updated != text) File.WriteAllText(path, updated, new UTF8Encoding(false));
            }
        }
        foreach (string orphan in samples.Keys.Where(name => !shown.Contains(name)))
            wrong.Add($"samples/Docs/{samples[orphan].File}: the sample \"{orphan}\" is not shown on any page.");
        True(wrong.Count == 0,
            string.Join("\n", wrong) + $"\nTo write the samples into the pages, run the tests once with {UpdateVariable}=1.");
    }

    [Fact]
    public static void EveryPageHasWhatTheWebsiteNeeds()
    {
        var wrong = new List<string>();
        var orders = new Dictionary<int, string>();
        var pages = ReadPages();
        True(pages.Count > 0, "docs/guide holds no pages");
        foreach (var (_, page) in pages)
        {
            wrong.AddRange(page.Problems.Select(problem => $"{page.File}: {problem}"));
            foreach (string key in new[] { "title", "description", "order" })
                if (!page.FrontMatter.TryGetValue(key, out string? value) || value.Length == 0) wrong.Add($"{page.File}: the front matter needs \"{key}\".");
            if (page.FrontMatter.TryGetValue("order", out string? order))
            {
                if (!int.TryParse(order, out int number)) wrong.Add($"{page.File}: \"order\" must be a whole number.");
                else if (!orders.TryAdd(number, page.File)) wrong.Add($"{page.File}: {orders[number]} has the same \"order\".");
            }
            if (page.FrontMatter.TryGetValue("description", out string? description) && description.Length > 160)
                wrong.Add($"{page.File}: the description is {description.Length} characters. Keep it to 160.");
            var top = page.Headings.Where(heading => heading.Level == 1).ToList();
            if (top.Count != 1 || page.Headings[0].Level != 1 || top[0].Text != page.FrontMatter.GetValueOrDefault("title"))
                wrong.Add($"{page.File}: the page must start with one level-1 heading that is its title, and have no other.");
        }
        True(wrong.Count == 0, string.Join("\n", wrong));
    }

    [Fact]
    public static void ASampleIsTheCodeOfItsRegionUnderTheUsingLinesOfItsFile()
    {
        const string source = """
            using NuxPdf;
            using NuxPdf.Layout;

            public static class Samples
            {
                public static void First()
                {
                    string notShown = "before";
                    #region Sample: First
                    var doc = new Document();

                    if (doc.Tagged)
                    {
                        doc.Save("first.pdf");
                    }
                    #endregion
                }

                #region Helpers
                private static void Helper() { }
                #endregion

                public static void Second()
                {
                    #region Sample: Second

                    Console.WriteLine("second");   

                    #endregion
                }
            }
            """;
        var samples = GuideSamples.Extract("Samples.cs", source);
        Equal(2, samples.Count);
        Equal("First", samples[0].Name);
        Equal("using NuxPdf;\nusing NuxPdf.Layout;\n\nvar doc = new Document();\n\nif (doc.Tagged)\n{\n    doc.Save(\"first.pdf\");\n}", samples[0].Code);
        Equal("using NuxPdf;\nusing NuxPdf.Layout;\n\nConsole.WriteLine(\"second\");", samples[1].Code);

        // The types of a program are in the class, after the method, and stand beneath its statements on the page.
        const string withTypes = "using NuxPdf;\nclass C\n{\n    void One()\n    {\n        #region Sample: One\n        var a = new A();\n        #endregion\n    }\n\n    #region Types: One\n    record A;\n    #endregion\n}";
        Equal("using NuxPdf;\n\nvar a = new A();\n\nrecord A;", GuideSamples.Extract("x.cs", withTypes).Single().Code);
        Throws<FormatException>(() => GuideSamples.Extract("x.cs", withTypes.Replace("Types: One", "Types: Two")));
        Throws<FormatException>(() => GuideSamples.Extract("x.cs", withTypes.Replace("Types: One", "Types of One")));

        Throws<FormatException>(() => GuideSamples.Extract("x.cs", "#region Sample: Open\nvar a = 1;"));
        Throws<FormatException>(() => GuideSamples.Extract("x.cs", "#region Sample: Empty\n\n#endregion"));
        Throws<FormatException>(() => GuideSamples.Extract("x.cs", "#region Sample: One\n#region Inner\n#endregion\n#endregion"));
        Throws<FormatException>(() => GuideSamples.Extract("x.cs", "#region Sample one\nvar a = 1;\n#endregion"));
        Throws<FormatException>(() => GuideSamples.Extract("x.cs", "var a = 1;\n#endregion"));
        Throws<FormatException>(() => GuideSamples.Extract("x.cs", "#region Sample: Tabs\n\tvar a = 1;\n#endregion"));
    }

    [Fact]
    public static void APageIsReadForItsSamplesAndItsFaults()
    {
        const string source =
            "---\ntitle: Tables\ndescription: \"How to make a table.\"\norder: 30\n---\n\n# Tables\n\nText.\n\n" +
            "```csharp sample=TableBasics\nold code\n```\n\n## Install\n\n```text\ndotnet add package NuxPdf\n```\n\n" +
            "````csharp sample=Other\n```\n````\n\n```text output=Other\nold output\n```\n";
        var page = new GuidePage("tables.md", source);
        Equal(0, page.Problems.Count, string.Join("; ", page.Problems));
        Equal("Tables", page.FrontMatter["title"]);
        Equal("How to make a table.", page.FrontMatter["description"]);
        Equal("TableBasics=old code; Other=```", string.Join("; ", page.Shown.Select(shown => shown.Sample + "=" + shown.Code)));
        Equal("Other=old output", string.Join("; ", page.Printed.Select(shown => shown.Sample + "=" + shown.Text)));
        Equal("1 Tables; 2 Install", string.Join("; ", page.Headings.Select(heading => heading.Level + " " + heading.Text)));
        string updated = page.With(new Dictionary<string, string> { ["TableBasics"] = "new\ncode" },
            new Dictionary<string, string> { ["Other"] = "new output", ["TableBasics"] = "not used: the page does not show it" }, "\n");
        Equal(source.Replace("old code", "new\ncode").Replace("old output", "new output"), updated);

        string[] faults =
        [
            "# No front matter\n",
            "---\ntitle: Open\n",
            "---\ntitle: T\n---\n\n# T\n\n```csharp\nvar untested = 1;\n```\n",
            "---\ntitle: T\n---\n\n# T\n\n```text sample=Hello\nx\n```\n",
            "---\ntitle: T\n---\n\n# T\n\n```csharp title=x\nx\n```\n",
            "---\ntitle: T\n---\n\n# T\n\n```csharp output=Hello\nx\n```\n",
            "---\ntitle: T\n---\n\n# T\n\n```csharp sample=Hello\nnever closed\n",
        ];
        foreach (string fault in faults) True(new GuidePage("page.md", fault).Problems.Count == 1, "one fault expected in: " + fault);

        // Code that Markdown shows but that the checks above would not see.
        string[] unseen =
        [
            "---\ntitle: T\n---\n\n# T\n\n~~~csharp\nvar untested = 1;\n~~~\n",
            "---\ntitle: T\n---\n\n# T\n\n    var untested = 1;\n",
            "---\ntitle: T\n---\n\n# T\n\n- A point\n\n    ```csharp\n    var untested = 1;\n    ```\n",
            "---\ntitle: T\n---\n\n# T\n\n\tvar untested = 1;\n",
        ];
        foreach (string fault in unseen) True(new GuidePage("page.md", fault).Problems.Count > 0, "code the checks cannot see is refused in: " + fault);
        True(new GuidePage("Bad Name.md", source).Problems.Count == 1, "the file name is refused");
    }
}
