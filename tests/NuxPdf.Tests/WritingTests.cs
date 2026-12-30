using System.Text;
using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

public static class WritingTests
{
    [Fact]
    public static void NewDocumentRoundTrips()
    {
        var doc = new PdfDocument();
        doc.Info.Title = "Tïtle ✓";
        doc.Info.Author = "Someone";
        var p = doc.AddPage(PageSize.A4);
        p.Graphics.DrawString("Hello (world) \\ test", new PdfFont(PdfFontFace.Helvetica, 12), PdfColor.Black, 50, 50);
        doc.AddPage(PageSize.Letter.Landscape());
        var back = RoundTrip(doc);
        Equal(2, back.Pages.Count);
        Equal("Tïtle ✓", back.Info.Title);
        Near(595.28, back.Pages[0].Width);
        Near(792, back.Pages[1].Width);
        True(ContentOf(back.Pages[0]).Contains(@"(Hello \(world\) \\ test) Tj"), "escaped text operand");
        True(back.Info.CreationDate is not null, "creation date parsed");
    }

    [Fact]
    public static void PrintScalingPreference()
    {
        var doc = new Document { PrintScaling = false };
        doc.AddSection().AddParagraph("Labels");
        var pdf = RoundTrip(doc.Render());
        Equal("None", pdf.Catalog.GetDict("ViewerPreferences")!.GetName("PrintScaling"));
        True(!pdf.PrintScaling, "read back from the file");
        pdf.PrintScaling = true;
        True(RoundTrip(pdf).PrintScaling, "can be turned back on");
        True(new PdfDocument().PrintScaling, "on by default");
    }

    [Fact]
    public static void OutputDoesNotDependOnTheCurrentCulture()
    {
        static string Produce()
        {
            var doc = new Document { FontSize = 10.5, Tagged = false };
            var s = doc.AddSection();
            s.PageSetup = new PageSetup { Margins = new Margins(36.25) };
            s.AddParagraph("Istanbul İi é 1,5 2.5").TextStyle.FontSize = 9.75;
            s.AddTable().AddRow("a", "b");
            var pdf = doc.Render();
            pdf.Pages[0].Graphics.DrawLine(new PdfPen(PdfColor.FromHex("#3366cc"), 0.75) { DashPattern = new[] { 1.5, 2.25 } }, 10.125, 20.5, 30.875, 40.0625);
            var back = RoundTrip(pdf);
            return ContentOf(back.Pages[0]) + back.Pages[0].Width.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        var saved = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
            string expected = Produce();
            True(expected.Contains("10.125 20.5"), "sanity: decimals are written with a point");
            foreach (var name in new[] { "de-DE", "tr-TR", "fr-FR", "ar-SA", "de" })   // decimal commas, dotted I, other digits, a neutral culture
            {
                System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo(name);
                Equal(expected, Produce(), "culture " + name);
            }
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = saved; }
    }

    // ---- from the code review; a test with a KnownDefect trait starts to fail when its ticket is fixed ----

    /// <summary>The first and second file identifier in the trailer of a saved file, as hexadecimal text.</summary>
    private static (string First, string Second) FileIdentifier(byte[] pdf)
    {
        var id = Regex.Match(Encoding.Latin1.GetString(pdf), @"/ID\s*\[\s*<([0-9A-Fa-f]+)>\s*<([0-9A-Fa-f]+)>\s*\]");
        True(id.Success, "the trailer has a file identifier");
        return (id.Groups[1].Value, id.Groups[2].Value);
    }

    [Fact]
    public static void SavingAnOpenedFileKeepsItsFirstIdentifier()
    {
        var doc = new PdfDocument();
        doc.AddPage();
        byte[] original = doc.ToArray();
        byte[] savedAgain = PdfDocument.Open(original).ToArray();

        // The first identifier names the document for its whole life (NUXPDF-20); only the second changes with each save.
        Assert.Equal(FileIdentifier(original).First, FileIdentifier(savedAgain).First);
        Assert.NotEqual(FileIdentifier(original).Second, FileIdentifier(savedAgain).Second);
    }

    [Fact]
    public static void SavingTwiceWritesTheSameContent()
    {
        // The review saved one document twice: the bytes differ (new identifier and time, see NUXPDF-20),
        // but the size, the page content and the structure tree must not, for example by being built twice.
        var d = new Document { Title = "Old title" };
        var s = d.AddSection();
        s.AddHeading("Heading");
        s.AddParagraph().AddText("Text with a ").AddLink("link", "https://example.org/").AddText(".");
        var t = s.AddTable(); t.AddHeaderRow("A", "B"); t.AddRow("1", "2");
        var pdf = d.Render();
        // A save writes its time into the file, and a file with another time compresses to another size, 2 or 3
        // bytes apart. So the time is set here, and is not the clock's, which may tick between the two saves. The
        // saves then differ only in their identifier, which is not compressed.
        pdf.Info.ModificationDate = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.FromHours(1));
        byte[] a = pdf.ToArray();
        Thread.Sleep(1100);
        byte[] b = pdf.ToArray();

        static int StructureElements(PdfDocument x)
        {
            int n = 0;
            void Walk(PdfDictionary e)
            {
                n++;
                if (e.Get("K") is PdfArray kids)
                    foreach (var kid in kids.Items)
                        if (kid.Resolve() is PdfDictionary k && k.ContainsKey("S") && k.GetName("Type") is not ("MCR" or "OBJR")) Walk(k);
            }
            if (x.Catalog.GetDict("StructTreeRoot")?.GetArray("K") is { Count: > 0 } top && top[0] is PdfDictionary root) Walk(root);
            return n;
        }
        PdfDocument first = PdfDocument.Open(a), second = PdfDocument.Open(b);
        Equal(a.Length, b.Length, "size of the two saves");
        Equal(ContentOf(first.Pages[0]), ContentOf(second.Pages[0]), "page content of the two saves");
        int elements = StructureElements(first);
        True(elements >= 8, $"the first save has its structure tree, found {elements} elements");
        Equal(elements, StructureElements(second), "structure elements of the two saves");
    }

    [Fact]
    public static void XmpFollowsATitleChangedOnAnOpenedFile()
    {
        var d = new Document { Title = "Old title" };
        d.AddSection().AddParagraph("Text");
        var opened = RoundTrip(d.Render());
        opened.Info.Title = "New title";
        var saved = RoundTrip(opened);
        Equal("New title", saved.Info.Title);
        string xmp = saved.Catalog.Get("Metadata") is PdfStream metadata ? Encoding.UTF8.GetString(metadata.Decode()) : "";

        // The packet is updated, not removed. MetadataTests has the forms a packet from another producer takes.
        Assert.DoesNotContain("Old title", xmp);
        Assert.Contains("<rdf:li xml:lang=\"x-default\">New title</rdf:li>", xmp);
    }

    [Fact]
    public static void ANullStreamIsNotReportedAsADamagedSourcePdf()
    {
        var opened = PdfDocument.Open(Asset("form.pdf"));
        // The caller's mistake, not the file's. Until NUXPDF-27 the NullReferenceException inside the writer was
        // caught with the other "data errors" and came out as "A source PDF is damaged and could not be written".
        Equal("stream", Assert.Throws<ArgumentNullException>(() => opened.Save((Stream)null!)).ParamName);
        // A document that was made here took the same path and must give the same answer.
        Equal("stream", Assert.Throws<ArgumentNullException>(() => new PdfDocument().Save((Stream)null!)).ParamName);
    }

    [Fact]
    public static void ASaveThatIsRefusedLeavesTheExistingFileUntouched()
    {
        // The part of "a failed save must not damage the target" that already holds: the document is written
        // to memory first. A failure while the bytes go to disk (NUXPDF-29) cannot be provoked in a unit test.
        var doc = PdfDocument.Open(Asset("enc-aes128.pdf"), "user");   // the user password does not allow saving
        doc.Info.Title = "Changed";                                     // anything but the values of form fields
        string path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        File.WriteAllText(path, "previous contents");
        try
        {
            Throws<PdfPasswordException>(() => doc.Save(path));
            Equal("previous contents", File.ReadAllText(path));
        }
        finally { File.Delete(path); }
    }
}
