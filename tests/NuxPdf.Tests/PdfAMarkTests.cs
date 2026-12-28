using System.Text;
using System.Xml.Linq;
using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>NUXPDF-229 and 231. What a file that was opened and says that it is PDF/A or PDF/UA says after it was saved.</summary>
public static class PdfAMarkTests
{
    private const string SaidUa = """<rdf:Description rdf:about="" xmlns:pdfuaid="http://www.aiim.org/pdfua/ns/id/" pdfuaid:part="1"/>""";
    private const string Said = """<rdf:Description rdf:about="" xmlns:pdfaid="http://www.aiim.org/pdfa/ns/id/"><pdfaid:part>2</pdfaid:part><pdfaid:conformance>B</pdfaid:conformance></rdf:Description>""";

    /// <summary>A file with a packet of its own, as another program writes it. Null writes a file that NuxPdf saves as PDF/A-3u.</summary>
    private static byte[] FileThatSays(string? said = null, Action<PdfDocument>? then = null)
    {
        var doc = new Document { Title = "Kept", PdfA = said is null ? PdfALevel.A3u : PdfALevel.None };
        doc.AddSection().AddParagraph("To be kept");
        var pdf = doc.Render();
        pdf.Outline.Add("Start", pdf.Pages[0]);
        if (said is not null)
        {
            string packet = "<?xpacket begin=\"\"?><x:xmpmeta xmlns:x=\"adobe:ns:meta/\"><rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\">"
                + "<rdf:Description rdf:about=\"\" xmlns:dc=\"http://purl.org/dc/elements/1.1/\"><dc:format>application/pdf</dc:format><dc:title><rdf:Alt><rdf:li xml:lang=\"x-default\">Kept</rdf:li></rdf:Alt></dc:title></rdf:Description>" + said + "</rdf:RDF></x:xmpmeta><?xpacket end=\"w\"?>";
            var about = new PdfDictionary();
            about.Set("Type", "Metadata");
            about.Set("Subtype", "XML");
            pdf.Catalog["Metadata"] = new PdfRef(PdfStream.Create(Encoding.UTF8.GetBytes(packet), compress: false, about));
        }
        then?.Invoke(pdf);
        return pdf.ToArray();
    }

    private static string Packet(byte[] file, string password = "") => Encoding.UTF8.GetString(((PdfStream)PdfDocument.Open(file, password).Catalog.Get("Metadata")!).Decode());

    private static bool SaysPdfA(byte[] file, string password = "") => Packet(file, password).Contains("http://www.aiim.org/pdfa/ns/id/", StringComparison.Ordinal)
        && XDocument.Parse(Packet(file, password)) is var xmp && xmp.Descendants().Any(e => e.Name.NamespaceName.EndsWith("pdfa/ns/id/", StringComparison.Ordinal) || e.Attributes().Any(a => a.Name.NamespaceName.EndsWith("pdfa/ns/id/", StringComparison.Ordinal)));

    private static List<string> Warned(PdfDocument pdf) => [.. pdf.Warnings.Where(w => w.Kind == PdfWarningKind.ConformanceMarkRemoved).Select(w => w.Message)];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void AFileThatIsOnlySavedOrHasAnotherTitleKeepsSayingIt(bool reproducible)
    {
        foreach (string? said in new[] { null, Said })
        {
            var pdf = PdfDocument.Open(FileThatSays(said), new PdfOpenOptions { Strict = true });
            pdf.Reproducible = reproducible;
            True(SaysPdfA(pdf.ToArray()), "opened and saved");
            _ = (pdf.Pages[0].Size, pdf.Language, pdf.Info.Author, pdf.Security.WasEncrypted);
            pdf.Info.Title = "Another title";
            True(SaysPdfA(pdf.ToArray()), "with another title");
            pdf.CompressObjects = false;
            True(SaysPdfA(pdf.ToArray()), "with its objects apart");
            Equal(0, pdf.Warnings.Count);
        }
    }

    private static readonly Dictionary<string, Action<PdfDocument>> Changes = new()
    {
        ["drawn on"] = pdf => pdf.Pages[0].Graphics.DrawString("PAID", new PdfFont(PdfFontFace.Helvetica, 40), PdfColor.Red, 100, 700),
        ["page added"] = pdf => pdf.AddPage(),
        ["page turned"] = pdf => pdf.Pages[0].Rotation = 90,
        ["link"] = pdf => pdf.Pages[0].AddLink(new PdfRect(1, 1, 9, 9), "https://example.org/"),
        ["pages imported"] = pdf => pdf.ImportPages(PdfDocument.Open(FileThatSays())),
        ["language"] = pdf => pdf.Language = "fr",
        ["bookmark"] = pdf => pdf.Outline.Add("Here", pdf.Pages[0]),
        ["low level"] = pdf => pdf.Catalog.Set("Requirements", 1L),
        ["trailer"] = pdf => pdf.Trailer.Set("Own", 1L),
        ["page dictionary"] = pdf => pdf.Pages[0].Dictionary.Set("Own", 1L),
        ["bookmark dictionary"] = pdf => pdf.Outline.Items[0].Dictionary.Set("Own", 1L),
        ["bookmark renamed"] = pdf => pdf.Outline.Items[0].Title = "Other",
        ["field added"] = pdf => pdf.Pages[0].AddField(new PdfRect(100, 600, 200, 20), new TextField("name")),
        ["file attached"] = pdf => pdf.AttachFile("a.txt", []),
        ["metadata"] = pdf => pdf.AddMetadata("urn:own", "own", new Dictionary<string, string> { ["A"] = "1" }),
    };

    public static TheoryData<string> ChangeNames => new(Changes.Keys);

    [Theory]
    [MemberData(nameof(ChangeNames))]
    public static void AFileThatWasChangedSaysItNoLongerAndAWarningTells(string change)
    {
        foreach (bool reproducible in new[] { false, true })
            foreach (var (said, level) in new[] { (null, "3U"), (Said, "2B") })
            {
                var pdf = PdfDocument.Open(FileThatSays(said), new PdfOpenOptions { Strict = true });
                pdf.Reproducible = reproducible;
                // A save of its own is no change.
                True(SaysPdfA(pdf.ToArray()) && Warned(pdf).Count == 0, "before the change");
                Changes[change](pdf);
                for (int save = 0; save < 2; save++)
                {
                    byte[] saved = TestOutput.Record(pdf.ToArray());
                    True(!SaysPdfA(saved), "after the change, in save " + save);
                    Assert.Contains(">Kept<", Packet(saved));
                }
                Assert.StartsWith($"The file that was opened says that it is PDF/A-{level}, and the saved one does not say so any more: " + (change == "metadata" ? "properties were added to its metadata" : "the document was changed, or something was asked for"), Assert.Single(Warned(pdf)));
            }
    }

    [Theory]
    [InlineData("""<rdf:Description rdf:about="" xmlns:a="http://www.aiim.org/pdfa/ns/id/" a:part="2" a:conformance="B" a:amd="2011"/>""")]
    [InlineData("""<rdf:Description rdf:about="" xmlns:a="http://www.aiim.org/pdfa/ns/id/" a:part="2"/><rdf:Description rdf:about="" xmlns:b="http://www.aiim.org/pdfa/ns/id/"><b:conformance>B</b:conformance><b:corr>1</b:corr><b:rev>2020</b:rev></rdf:Description>""")]
    public static void HoweverItIsWrittenAllOfItGoes(string said)
    {
        var pdf = PdfDocument.Open(FileThatSays(said));
        True(SaysPdfA(pdf.ToArray()), "control");
        pdf.AddPage();
        byte[] saved = pdf.ToArray();
        True(!SaysPdfA(saved), Packet(saved));
        Assert.Contains("PDF/A-2B", Assert.Single(Warned(pdf)));
    }

    [Fact]
    public static void Part1NeedsObjectsThatAreNotPackedTogetherAndPart4IsNotWritten()
    {
        byte[] first = FileThatSays(Said.Replace(">2<", ">1<"));
        var pdf = PdfDocument.Open(first);
        True(!SaysPdfA(pdf.ToArray()), "packed");
        Assert.Contains("unless CompressObjects is false", Assert.Single(Warned(pdf)));
        pdf = PdfDocument.Open(first);
        pdf.CompressObjects = false;
        True(SaysPdfA(pdf.ToArray()) && Warned(pdf).Count == 0, "not packed");

        // A save that failed while it wrote tells nothing. The one after it has the statement and no warning, or a warning and no statement.
        foreach (bool reproducible in new[] { false, true })
        {
            pdf = PdfDocument.Open(first);
            pdf.Reproducible = reproducible;
            Assert.Throws<NotSupportedException>(() => pdf.Save(new Full()));
            Equal(0, Warned(pdf).Count);
            pdf.CompressObjects = false;
            Equal(SaysPdfA(pdf.ToArray()) ? 0 : 1, Warned(pdf).Count, "after a save that failed, reproducible " + reproducible);
        }

        pdf = PdfDocument.Open(FileThatSays(Said.Replace(">2<", ">4<").Replace("<pdfaid:conformance>B</pdfaid:conformance>", "")));
        True(!SaysPdfA(pdf.ToArray()), "part 4");
        Assert.Contains("PDF/A-4, and the saved one does not say so any more: NuxPdf does not write this part of PDF/A.", Assert.Single(Warned(pdf)));
    }

    /// <summary>A stream that cannot grow, as a disk that is full.</summary>
    private sealed class Full() : MemoryStream(new byte[100]);

    [Fact]
    public static void WhatAFileMakesUpIsNotRepeated()
    {
        var pdf = PdfDocument.Open(FileThatSays(Said.Replace(">2<", ">" + new string('x', 5000) + "<")));
        True(!SaysPdfA(pdf.ToArray()), "no part at all");
        Assert.StartsWith("The file that was opened says that it is PDF/A, and", Assert.Single(Warned(pdf)));
        Assert.DoesNotContain("xx", Warned(pdf)[0]);
    }

    [Fact]
    public static void AProtectedFileIsNotPdfA()
    {
        var pdf = PdfDocument.Open(FileThatSays());
        pdf.Security.Encrypt("", "change-me");
        True(!SaysPdfA(pdf.ToArray()), "protected now");
        Assert.Contains("password", Assert.Single(Warned(pdf)));

        // One that another program protected and left the statement in, opened without its owner password: filling in its form is all that is allowed.
        byte[] locked = FileThatSays(Said, p =>
        {
            p.Pages[0].AddField(new PdfRect(100, 600, 200, 20), new TextField("name"));
            p.Security.Encrypt("", "change-me", PdfPermissions.FillForms);
        });
        True(SaysPdfA(locked), "control");
        pdf = PdfDocument.Open(locked);
        pdf.Form!["name"].SetValue("Ann");
        byte[] filled = pdf.ToArray();
        Equal("Ann", PdfDocument.Open(filled).Form!["name"].Value);
        True(!SaysPdfA(filled), "filled in");
        pdf = PdfDocument.Open(locked, "change-me");
        pdf.Security.RemoveEncryption();
        True(!SaysPdfA(pdf.ToArray()), "its protection taken off");
    }

    [Fact]
    public static void ADamagedFileIsNotPdfA()
    {
        byte[] file = FileThatSays(Said, p => p.CompressObjects = false);
        string text = Encoding.Latin1.GetString(file);
        byte[] damaged = Encoding.Latin1.GetBytes(text.Replace("\nstartxref\n", "\nstartxxxx\n"));
        var pdf = PdfDocument.Open(damaged);
        True(pdf.Warnings.Any(w => w.IsRepair), "control: it was repaired");
        True(!SaysPdfA(pdf.ToArray()), "repaired");
        Assert.Contains("damaged", Assert.Single(Warned(pdf)));
    }

    [Fact]
    public static void ASaveThatIsRefusedTellsNothing()
    {
        var pdf = PdfDocument.Open(FileThatSays());
        pdf.AddPage();
        pdf.PdfA = PdfALevel.A3u;
        Assert.Throws<InvalidOperationException>(() => pdf.ToArray());
        Equal(0, Warned(pdf).Count);
        pdf.PdfA = PdfALevel.None;
        True(!SaysPdfA(pdf.ToArray()), "the next save");
        Equal(1, Warned(pdf).Count);

        // Nor is what a refused save did itself a change.
        pdf = PdfDocument.Open(FileThatSays());
        pdf.PdfA = PdfALevel.A3u;
        Assert.Throws<InvalidOperationException>(() => pdf.ToArray());
        pdf.PdfA = PdfALevel.None;
        True(SaysPdfA(pdf.ToArray()) && Warned(pdf).Count == 0, "refused, and then saved unchanged");
    }

    [Fact]
    public static async Task EveryWayToSaveTells()
    {
        var token = TestContext.Current.CancellationToken;
        string folder = Directory.CreateTempSubdirectory("nuxpdf-mark-").FullName;
        try
        {
            string path = Path.Combine(folder, "a.pdf");
            foreach (var save in new Func<PdfDocument, Task>[]
            {
                pdf => { pdf.Save(path); return Task.CompletedTask; },
                pdf => { using var stream = File.Create(path); pdf.Save(stream); return Task.CompletedTask; },
                pdf => pdf.SaveAsync(path, token),
                async pdf => { await using var stream = File.Create(path); await pdf.SaveAsync(stream, token); },
            })
            {
                var pdf = PdfDocument.Open(FileThatSays());
                pdf.AddPage();
                await save(pdf);
                True(!SaysPdfA(File.ReadAllBytes(path)), "saved");
                Equal(1, Warned(pdf).Count);
            }
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    /// <summary>A packet that NuxPdf leaves alone goes on saying it. The warning about the packet says that then.</summary>
    [Theory]
    [InlineData("deep")]
    [InlineData("another encoding")]
    [InlineData("UTF-16, cut off")]
    public static void APacketThatIsLeftAloneIsToldOf(string how)
    {
        string deep = "<rdf:Description rdf:about=\"\" xmlns:o=\"urn:o\">" + string.Concat(Enumerable.Repeat("<o:a>", 150)) + string.Concat(Enumerable.Repeat("</o:a>", 150)) + "</rdf:Description>";
        byte[] file = FileThatSays((how == "deep" ? Said + deep : Said) + SaidUa, made =>
        {
            var stream = (PdfStream)made.Catalog.Get("Metadata")!;
            string packet = Encoding.UTF8.GetString(stream.Decode());
            if (how == "another encoding") made.Catalog["Metadata"] = new PdfRef(PdfStream.Create(Encoding.Latin1.GetBytes("<?xml version=\"1.0\" encoding=\"ISO-8859-1\"?>" + packet[(packet.IndexOf("?>") + 2)..]), compress: true, new PdfDictionary(stream.Dictionary)));
            if (how.StartsWith("UTF-16")) made.Catalog["Metadata"] = new PdfRef(PdfStream.Create(Encoding.Unicode.GetBytes(packet[..^40]), compress: true, new PdfDictionary(stream.Dictionary)));
        });
        const string Still = "It still says that the file is PDF/A, which may no longer be true: the document was changed";
        var pdf = PdfDocument.Open(file);
        pdf.ToArray();
        var warning = Assert.Single(pdf.Warnings);
        Equal(PdfWarningKind.MetadataNotUpdated, warning.Kind);
        Assert.DoesNotContain("PDF/", warning.Message);

        pdf = PdfDocument.Open(file);
        pdf.Pages[0].Graphics.DrawLine(PdfPen.Black(), 0, 0, 9, 9);
        pdf.ToArray();
        warning = Assert.Single(pdf.Warnings);
        Equal(PdfWarningKind.MetadataNotUpdated, warning.Kind);
        Assert.Contains(Still, warning.Message);
        Assert.Contains("It still says that the file is PDF/UA, which may no longer be true: the document was changed", warning.Message);
    }

    private static bool SaysPdfUa(byte[] file, string password = "") => XDocument.Parse(Packet(file, password)).Descendants()
        .Any(e => e.Name.NamespaceName == "http://www.aiim.org/pdfua/ns/id/" || e.Attributes().Any(a => a.Name.NamespaceName == "http://www.aiim.org/pdfua/ns/id/"));

    private static void SayPdfUa(PdfDocument pdf) => pdf.AddMetadata("http://www.aiim.org/pdfua/ns/id/", "pdfuaid", new Dictionary<string, string> { ["part"] = "1" });

    [Fact]
    public static void PdfUaGoesByItselfWithAWarningOfItsOwn()
    {
        byte[] file = FileThatSays(SaidUa.Replace("/>", " pdfuaid:amd=\"2016\" pdfuaid:corr=\"1\"/>"));
        foreach (bool reproducible in new[] { false, true })
        {
            var pdf = PdfDocument.Open(file, new PdfOpenOptions { Strict = true });
            pdf.Reproducible = reproducible;
            pdf.Info.Title = "Another title";
            True(SaysPdfUa(pdf.ToArray()) && pdf.Warnings.Count == 0, "another title");
            pdf.Pages[0].Graphics.DrawLine(PdfPen.Black(), 0, 0, 9, 9);
            for (int save = 0; save < 2; save++) True(!SaysPdfUa(TestOutput.Record(pdf.ToArray())), "changed");
            string message = Assert.Single(Warned(pdf));
            Assert.StartsWith("The file that was opened says that it is PDF/UA-1, and the saved one does not say so any more: the document was changed, or", message);
            Assert.Contains("say it again with AddMetadata.", message);
            // Checked, and said again.
            SayPdfUa(pdf);
            True(SaysPdfUa(pdf.ToArray()), "said again");
        }
    }

    [Fact]
    public static void WhatTheProgramSaysItselfStays()
    {
        foreach (string said in new[] { "", SaidUa })
        {
            var pdf = PdfDocument.Open(FileThatSays(said));
            SayPdfUa(pdf);
            pdf.AddPage();
            for (int save = 0; save < 2; save++) True(SaysPdfUa(pdf.ToArray()), "said by the program");
            Equal(0, pdf.Warnings.Count);
        }
    }

    [Fact]
    public static void PdfUaNeedsATitleAndASoundFileAndAllowsProtection()
    {
        var pdf = PdfDocument.Open(FileThatSays(SaidUa));
        pdf.Info.Title = null;
        for (int save = 0; save < 2; save++) True(!SaysPdfUa(pdf.ToArray()), "no title");
        Assert.Contains("any more: its title was cleared", Assert.Single(Warned(pdf)));

        pdf = PdfDocument.Open(FileThatSays(SaidUa));
        pdf.CompressObjects = false;
        pdf.Security.Encrypt("", "change-me");
        True(SaysPdfUa(pdf.ToArray(), "change-me") && Warned(pdf).Count == 0, "protected");

        string text = Encoding.Latin1.GetString(FileThatSays(SaidUa, p => p.CompressObjects = false));
        pdf = PdfDocument.Open(Encoding.Latin1.GetBytes(text.Replace("\nstartxref\n", "\nstartxxxx\n")));
        True(!SaysPdfUa(pdf.ToArray()), "repaired");
        Assert.Contains("damaged", Assert.Single(Warned(pdf)));
    }

    [Theory]
    [InlineData(PdfPermissions.All, true)]
    [InlineData(PdfPermissions.ExtractForAccessibility, true)]
    [InlineData(PdfPermissions.All & ~PdfPermissions.ExtractForAccessibility, false)]
    [InlineData(PdfPermissions.Print, false)]
    public static void PdfUaNeedsThePermissionForAssistiveSoftware(PdfPermissions permissions, bool keeps)
    {
        var pdf = PdfDocument.Open(FileThatSays(SaidUa));
        pdf.Security.Encrypt("", "change-me", permissions);
        for (int save = 0; save < 2; save++) Equal(keeps, SaysPdfUa(pdf.ToArray(), "change-me"), "save " + save);
        if (keeps) Equal(0, Warned(pdf).Count);
        else Assert.Contains("any more: it is protected without PdfPermissions.ExtractForAccessibility", Assert.Single(Warned(pdf)));
    }

    [Theory]
    [InlineData("a", 32767, true)]
    [InlineData("a", 32768, false)]
    // Two bytes each, after two that say so.
    [InlineData("\u4E2D", 16382, true)]
    [InlineData("\u4E2D", 16383, false)]
    public static void PdfAHasNoLongerTexts(string letter, int count, bool keeps)
    {
        string text = string.Concat(Enumerable.Repeat(letter, count));
        foreach (var set in new Action<PdfDocument>[] { p => p.Info.Title = text, p => p.Info.Keywords = text })
        {
            var pdf = PdfDocument.Open(FileThatSays(Said + SaidUa));
            set(pdf);
            for (int save = 0; save < 2; save++)
            {
                byte[] saved = pdf.ToArray();
                Equal(keeps, SaysPdfA(saved), "save " + save);
                True(SaysPdfUa(saved), "PDF/UA has no such limit");
            }
            if (keeps) Equal(0, Warned(pdf).Count);
            else Assert.Contains(" bytes was set in Info, and PDF/A does not allow a text that long", Assert.Single(Warned(pdf)));
        }
        // PDF/A-1 allows twice as many.
        var first = PdfDocument.Open(FileThatSays(Said.Replace(">2<", ">1<")));
        first.CompressObjects = false;
        first.Info.Title = text;
        True(SaysPdfA(first.ToArray()), "PDF/A-1");
        first.Info.Title = new string('a', 65536);
        True(!SaysPdfA(first.ToArray()), "PDF/A-1, longer");
    }

    [Fact]
    public static void StructureOfAFileWithoutTagsIsAChange()
    {
        var plain = new PdfDocument { PdfA = PdfALevel.A3u };
        plain.AddPage();
        var pdf = PdfDocument.Open(plain.ToArray());
        True(SaysPdfA(pdf.ToArray()), "control");
        _ = pdf.Structure;
        True(!SaysPdfA(pdf.ToArray()), "tags");
        Equal(1, Warned(pdf).Count);
    }

    /// <summary>The stream that a document is saved to is a class of the program, which can use the document while it is written to.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void AChangeWhileTheFileIsWrittenCountsForTheNextSave(bool thenFails)
    {
        var pdf = PdfDocument.Open(FileThatSays());
        True(SaysPdfA(pdf.ToArray()), "control");
        var stream = new Calls(() => { _ = pdf.Catalog; if (thenFails) throw new IOException("full"); });
        if (thenFails) Assert.Throws<IOException>(() => pdf.Save(stream));
        else pdf.Save(stream);
        for (int save = 0; save < 2; save++) True(!SaysPdfA(pdf.ToArray()), "save " + save);
        Equal(1, Warned(pdf).Count);
    }

    private sealed class Calls(Action call) : MemoryStream
    {
        public override void Write(byte[] buffer, int offset, int count) { call(); base.Write(buffer, offset, count); }
        public override void Write(ReadOnlySpan<byte> buffer) { call(); base.Write(buffer); }
    }

    /// <summary>A file that is opened without its owner password is compared with a second reading of it, which has to decide the same.</summary>
    [Fact]
    public static void ALockedFormThatIsFilledInSaysItNoLonger()
    {
        byte[] locked = FileThatSays(SaidUa, p =>
        {
            p.Pages[0].AddField(new PdfRect(100, 600, 200, 20), new TextField("name"));
            p.Security.Encrypt("", "change-me", PdfPermissions.FillForms);
        });
        var pdf = PdfDocument.Open(locked);
        for (int save = 0; save < 3; save++) True(SaysPdfUa(pdf.ToArray()), "only saved");
        Equal(0, Warned(pdf).Count);
        foreach (string value in new[] { "Ann", "Bob" })
        {
            pdf.Form!["name"].SetValue(value);
            for (int save = 0; save < 2; save++)
            {
                byte[] filled = pdf.ToArray();
                Equal(value, PdfDocument.Open(filled).Form!["name"].Value);
                True(!SaysPdfUa(filled), "filled in");
            }
        }
        Equal(1, Warned(pdf).Count);
    }

    [Fact]
    public static void AFileThatDoesNotSayItGivesNoWarning()
    {
        var pdf = PdfDocument.Open(FileThatSays(""));
        pdf.AddPage();
        pdf.ToArray();
        Equal(0, pdf.Warnings.Count);
    }
}
