using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Objects;
using NuxPdf.Signing;
using Xunit;
using static TestSupport;

/// <summary>
/// What the tickets of one preview do together: merged files with their bookmarks, tags, page labels and attached files (NUXPDF-253) that hold empty signature fields and are signed (NUXPDF-254),
/// on the paper of their languages (NUXPDF-292), with charts whose descriptions are marked as English (NUXPDF-276), a font with all weights in one file (NUXPDF-272), lines of Chinese (NUXPDF-274)
/// and scripts that do not come out right yet (NUXPDF-273).
/// </summary>
public static class MergedThenSignedTests
{
    private sealed record Row(string Name, double Value);
    private static readonly string[] People = ["landlord", "tenant"];

    /// <summary>A contract that is accessible, with a chart, a table, columns and two signatures.</summary>
    private static PdfDocument Contract(string language, string title, bool locks = true, PdfFontFamily? font = null)
    {
        var doc = new Document { Title = title, Language = language, PdfUA = PdfUALevel.UA1 };
        if (font is not null) doc.Font = font;
        var section = doc.AddSection();
        section.PageNumberFormat = "i";
        section.Footer.AddParagraph("- ").AddPageNumber().AddText(" -");
        section.AddHeading(title);
        var columns = section.AddColumns(2);
        for (int i = 0; i < 6; i++) columns.AddParagraph("Le prix : 12 ₽ ! Il dit « oui » ? Non.").AddFootnote("Note : " + i);
        section.AddHeading("Rent", 2);
        section.AddBarChart("Rent", [new Row("2026", 900), new Row("2027", 950)], row => row.Name, row => row.Value);
        section.AddTextField("start", "Start of the lease");
        foreach (string who in People) section.AddSignatureField(who, "Signature of the " + who).LocksForm = locks;
        var pdf = doc.Render();
        Equal("", string.Join("; ", doc.Warnings.Select(one => one.Message)));
        pdf.AttachFile(language + ".csv", "a;b"u8.ToArray());
        return pdf;
    }

    private static byte[] SignedBy(byte[] file, string field) => new PdfSigner(TestCertificates.Of("Anna Example")) { FieldName = field }.Sign(file);

    private static IEnumerable<PdfDictionary> Tags(PdfDictionary tag)
    {
        yield return tag;
        var kids = tag["K"]?.Resolve() switch { PdfArray all => all.Items.Select(kid => kid.Resolve()), { } one => [one], _ => [] };
        foreach (var kid in kids.OfType<PdfDictionary>()) if (kid.ContainsKey("S")) foreach (var below in Tags(kid)) yield return below;
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public static void AMergedFileIsSignedByEverybody(bool fromFiles, bool locks)
    {
        PdfDocument[] parts = [Contract("de-DE", "Mietvertrag", locks), Contract("en-US", "Lease", locks)];
        if (fromFiles) parts = [.. parts.Select(part => PdfDocument.Open(part.ToArray(), new PdfOpenOptions { Strict = true }))];
        var merged = new PdfDocument();
        merged.Info.Title = "Both";
        for (int i = 0; i < 2; i++) merged.ImportPages(parts[i], new PdfImportOptions { BookmarkTitle = $"Part {i + 1}", AttachedFiles = true });
        merged.Language = "de-DE";
        if (!fromFiles) (merged.PdfUA, merged.PdfA) = (PdfUALevel.UA1, PdfALevel.A3u);
        byte[] file = TestOutput.Record(merged.ToArray());
        Equal("", string.Join("; ", merged.Warnings.Select(one => one.Message)));

        string[] order = locks ? ["tenant_2", "landlord", "landlord_2", "tenant"] : ["landlord", "tenant", "landlord_2", "tenant_2"];
        byte[] signed = file;
        foreach (string field in order)
        {
            byte[] next = SignedBy(signed, field);
            True(next.AsSpan().StartsWith(signed), "the bytes before stay");
            signed = next;
        }
        TestOutput.Record(signed);
        var said = SignatureReader.Read((signed, ""))[0].Split(", ");
        Equal(4, said.Length);
        True(said.All(one => one.StartsWith("valid", StringComparison.Ordinal)), string.Join(", ", said));

        var doc = PdfDocument.Open(signed, new PdfOpenOptions { Strict = true });
        Equal((locks, locks), (doc.Form!["start"].IsReadOnly, doc.Form["start_2"].IsReadOnly));
        Equal("Part 1: Mietvertrag; Part 2: Lease", string.Join("; ", doc.Outline.Items.Select(one => one.Title + ": " + string.Join(", ", one.Children.Select(child => child.Title)))));
        Equal("de-DE.csv, en-US.csv", string.Join(", ", doc.Catalog.GetDict("Names")!.GetDict("EmbeddedFiles")!.GetArray("Names")!.Items.Where((_, i) => i % 2 == 0).Select(name => ((PdfString)name.Resolve()).ToText())));
        // Each part has the paper of its language.
        Equal((PageSize.A4.Width, PageSize.Letter.Width), (doc.Pages[0].Width, doc.Pages[^1].Width));
        // The English description of the chart is marked where its document is German, and the part that is English says so itself.
        var tags = Tags((PdfDictionary)(doc.Catalog.GetDict("StructTreeRoot")!["K"]!.Resolve() is PdfArray top ? top[0].Resolve() : doc.Catalog.GetDict("StructTreeRoot")!["K"]!.Resolve())).ToList();
        Equal(2, tags.Count(tag => tag.GetText("Alt")?.StartsWith("Bar chart: Rent", StringComparison.Ordinal) == true));
    }

    private const string Chinese = "编号 INV-42 已经开具。金额（含税）为 ₽12,000，请于「三十天」内付款、谢谢！「甲方」与（乙方）同意。";

    /// <summary>
    /// One font file with all weights that has the Chinese characters, and Cousine for the sign of money: normal text and bold text have their own weight, and no line begins or ends with a
    /// mark that may not stand there, in columns, cells, boxes, a shortened text and the names of a chart, before and after a merge.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void ChineseInAFontWithAllWeightsBreaksWhereReadersExpectItAlsoAfterAMerge(bool fromFile)
    {
        var face = PdfFontFace.FromBytes(TestFonts.WithCharacters(VariableFont.File(VariableFont.Tables(ascii: true)), "Rod Han", Chinese.Replace("₽", "") + "发票AVabcdefghijklmnopqrstuvwxyz.:0123456789"));
        PdfDocument Made(int part)
        {
            var doc = new Document { Title = "发票", Language = "zh-CN", PdfUA = PdfUALevel.UA1, PdfA = PdfALevel.A2u, Font = new PdfFontFamily(face).WithFallback(PdfFontFamily.Cousine) };
            var section = doc.AddSection();
            section.AddHeading("发票");
            var columns = section.AddColumns(3);
            for (int i = 0; i < 6; i++) columns.AddParagraph(string.Concat(Enumerable.Repeat(Chinese, 1 + (i + part) % 3))).AddBold(Chinese);
            var table = section.AddTable();
            for (int i = 0; i < 5; i++) table.AddColumn(70 + 4 * i);
            table.AddHeaderRow("编号", "金额", "三十天", "甲方", "乙方");
            for (int i = 0; i < 3; i++) table.AddRow(Enumerable.Repeat(Chinese, 5).ToArray());
            section.AddParagraph(Chinese + Chinese + Chinese).MaxLines = 2;
            section.AddBarChart("金额", [new Row("甲方（含税）、三十天。", 900), new Row("乙方（含税）、三十天。", 950)], row => row.Name, row => row.Value);
            var pdf = doc.Render();
            Equal("", string.Join("; ", doc.Warnings.Select(one => one.Message)));
            return pdf;
        }
        PdfDocument[] parts = [Made(1), Made(2)];
        if (fromFile) parts = [.. parts.Select(RoundTrip)];
        var merged = PdfDocument.Merge(parts);
        merged.Info.Title = "Both";
        byte[] file = TestOutput.Record(merged.ToArray());
        Equal((fromFile ? PdfUALevel.None : PdfUALevel.UA1, "zh-CN"), (merged.PdfUA, merged.Language));

        int lines = 0;
        var names = new HashSet<string>();
        foreach (var page in PageContent.OfAll(file))
        {
            names.UnionWith(page.Texts.Select(text => text.Font[(text.Font.IndexOf('+') + 1)..]));
            foreach (var row in page.Texts.Where(text => text.Value.Trim().Length > 0).GroupBy(text => Math.Round(text.Y, 1)))
            {
                string line = "";
                double end = double.NaN;
                foreach (var run in row.OrderBy(text => text.X))
                {
                    if (run.X - end > 6) Look();
                    line += run.Value;
                    end = run.ShownRight;
                }
                Look();
                void Look()
                {
                    if (line.Trim().Length > 0) lines++;
                    True(line.Trim().Length == 0 || !"。，、）」！".Contains(line.Trim()[0]) && !"（「₽".Contains(line.Trim()[^1]), $"a line is \"{line}\"");
                    line = "";
                }
            }
        }
        True(lines > 200, $"{lines} lines");
        Equal("Cousine-Bold, Cousine-Regular, RodHan-Regular-wght400, RodHan-Regular-wght700", string.Join(", ", names.Order(StringComparer.Ordinal)));
    }

    /// <summary>A script that does not come out right is told where it is drawn, also in a picture, and not once more where the pages go.</summary>
    [Fact]
    public static void AScriptIsToldInTheDocumentThatDrawsIt()
    {
        var fonts = new PdfFontCollection().AddFile(Asset("DejaVuSans.ttf"));
        const string shalom = "\u05E9\u05DC\u05D5\u05DD";
        var doc = new Document { Title = "Greeting", Language = "he-IL", Font = fonts.GetFamily("DejaVu Sans") };
        var section = doc.AddSection();
        section.AddColumns(2).AddParagraph(shalom);
        var svg = System.Text.Encoding.UTF8.GetBytes($"<svg xmlns='http://www.w3.org/2000/svg' width='200' height='40'><text x='5' y='20' font-family='DejaVu Sans'>{shalom}</text></svg>");
        section.AddImage(PdfImage.FromBytes(svg, new PdfImageOptions { Fonts = fonts }), 200, "Greeting");
        var pdf = doc.Render();
        Equal(LayoutWarningKind.ScriptNotSupported, Assert.Single(doc.Warnings).Kind);
        Equal(PdfWarningKind.ScriptNotSupported, Assert.Single(pdf.Warnings).Kind);
        var merged = PdfDocument.Merge(pdf, pdf);
        TestOutput.Record(merged.ToArray());
        Assert.Empty(merged.Warnings);
    }
}
