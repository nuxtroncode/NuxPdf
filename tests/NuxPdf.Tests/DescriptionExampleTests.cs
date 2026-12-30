using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using NuxPdf;
using Xunit;
using static TestSupport;

/// <summary>
/// The descriptions of NuxPdf's public classes and methods, as they ship beside the assembly in NuxPdf.xml. The
/// build refuses a public member without one (CS1591). These tests check the examples in them, which the compiler
/// does not read, and the members that it passes over.
/// </summary>
[Collection(GuideCollection.Name)]
public static class DescriptionExampleTests
{
    private static readonly Lazy<XDocument> Descriptions = new(() => XDocument.Load(Path.ChangeExtension(typeof(PdfDocument).Assembly.Location, ".xml")));

    /// <summary>The lines of a piece of code without the indent they share and without blank lines at either end.</summary>
    private static string Plain(string code)
    {
        var lines = code.ReplaceLineEndings("\n").Split('\n').Select(line => line.TrimEnd()).ToList();
        int indent = lines.Where(line => line.Length > 0).Min(line => line.Length - line.TrimStart().Length);
        return string.Join('\n', lines.Select(line => line.Length == 0 ? "" : line[indent..])).Trim('\n');
    }

    private static Dictionary<string, string> Compiled([CallerFilePath] string thisFile = "") =>
        Regex.Matches(File.ReadAllText(Path.Combine(Path.GetDirectoryName(thisFile)!, "DescriptionExamples.cs")),
                @"public static void (\w+)\(\)(?:(?!public static).)*?#region Example\r?\n(.*?)\r?\n\s*#endregion", RegexOptions.Singleline)
            .ToDictionary(match => match.Groups[1].Value, match => Plain(match.Groups[2].Value));

    [Fact]
    public static void EveryExampleIsOneThatIsCompiled()
    {
        var compiled = Compiled();
        var written = Descriptions.Value.Descendants("member").SelectMany(member => member.Descendants("example")
            .Select(example => (Member: (string)member.Attribute("name")!, Code: Plain(example.Element("code")!.Value)))).ToList();
        True(written.Count > 0, "NuxPdf.xml has no example");
        foreach (var (member, code) in written)
            True(compiled.ContainsValue(code), $"The example of {member} is not a region of DescriptionExamples.cs, word for word:\n{code}");
        foreach (var (name, code) in compiled)
            True(written.Any(example => example.Code == code), $"The example {name} of DescriptionExamples.cs is in no description.");
        Equal(typeof(DescriptionExamples).GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly).Length, compiled.Count, "examples with a region");
    }

    /// <summary>What each example saves, and what has to be true of the file.</summary>
    private static readonly Dictionary<string, (string File, string Password, Func<PdfDocument, bool> Holds)> Made = new()
    {
        [nameof(DescriptionExamples.NewPdfDocument)] = ("hello.pdf", "", pdf => pdf.Pages.Single().Size == PageSize.A4
            && Texts(pdf) is [{ Value: "Hello", X: 72, Y: 72 }]),
        // The pages of a.pdf are 100, 200 and 300 points wide, the one of b.pdf 400.
        [nameof(DescriptionExamples.PdfA)] = ("report.pdf", "", pdf => pdf.Catalog.GetArray("OutputIntents") is { Count: 1 }),
        [nameof(DescriptionExamples.PdfUA)] = ("report.pdf", "", pdf =>
            Encoding.UTF8.GetString(((NuxPdf.Objects.PdfStream)pdf.Catalog.Get("Metadata")!).Decode()).Contains("<pdfuaid:part>1</pdfuaid:part>")),
        // 400 and 300 points at 200 pixels to the inch.
        [nameof(DescriptionExamples.MaxImageResolution)] = ("report.pdf", "", pdf => PictureWidth(pdf) == 1111),
        [nameof(DescriptionExamples.MaxImageResolutionOfAPdfDocument)] = ("report.pdf", "", pdf => PictureWidth(pdf) == 833),
        [nameof(DescriptionExamples.AttachFile)] = ("sales.pdf", "", pdf => pdf.Catalog.GetArray("AF") is { Count: 1 }),
        [nameof(DescriptionExamples.AttachInvoice)] = ("invoice.pdf", "", pdf => pdf.PdfA == PdfALevel.None && pdf.Catalog.GetArray("AF")!.Items.Single().Resolve() is NuxPdf.Objects.PdfDictionary file
            && file.GetText("UF") == "factur-x.xml"),
        [nameof(DescriptionExamples.AddMetadata)] = ("letter-for-the-archive.pdf", "", pdf =>
            Encoding.UTF8.GetString(((NuxPdf.Objects.PdfStream)pdf.Catalog.Get("Metadata")!).Decode()).Contains(">2037-12-31</archive:KeepUntil>")),
        [nameof(DescriptionExamples.CatchPdfException)] = ("copy.pdf", "", pdf => Widths(pdf) is [100, 200, 300]),
        [nameof(DescriptionExamples.MovePage)] = ("reordered.pdf", "", pdf => Widths(pdf) is [300, 100, 200]),
        [nameof(DescriptionExamples.ImportPagesWithOptions)] = ("merged.pdf", "", pdf => string.Join(", ", pdf.Outline.Items.Select(item => $"{item.Title} {pdf.Pages.ToList().IndexOf(item.Page!)}")) == "Contract 0, Terms 3"),
        [nameof(DescriptionExamples.ImportPages)] = ("merged.pdf", "", pdf => Widths(pdf) is [100, 200, 300, 400]),
        [nameof(DescriptionExamples.Encrypt)] = ("protected.pdf", "open-me", pdf => !pdf.Security.HasOwnerAccess
            && pdf.Security.Permissions == (PdfPermissions.Print | PdfPermissions.ExtractForAccessibility)),
        [nameof(DescriptionExamples.FindField)] = ("filled.pdf", "", pdf => pdf.Form!["name"].Value == "Ada Lovelace"),
        [nameof(DescriptionExamples.SaveAndRestore)] = ("draft.pdf", "", pdf => !ContentOf(pdf.Pages[1]).Contains(" gs\n")
            // The line is drawn after the Q that ends the opacity and the turn.
            && Regex.IsMatch(ContentOf(pdf.Pages[0]), @"\nq\n/\S+ gs\n[^Q]* Tj ET\nQ\n[^Q]*72 740 m 540 740 l S\n")),
        [nameof(DescriptionExamples.MeasureString)] = ("amounts.pdf", "", pdf => Texts(pdf) is [{ Value: "1,200.00", Y: 100 } first, { Value: "80.00" } second]
            && Math.Abs(first.Right - 540) < 0.01 && Math.Abs(second.Right - 540) < 0.01 && Math.Abs(second.Y - 113.8) < 0.01),
        [nameof(DescriptionExamples.DrawPage)] = ("on-letterhead.pdf", "", pdf => pdf.Pages.All(page =>
            // The letterhead is wider than each page: as wide as the page, and as much less high.
            Regex.Match(ContentOf(page), @"q (\S+) 0 0 -(\S+) 0 (\S+) cm /UbP1 Do Q") is { Success: true } drawn
            && double.Parse(drawn.Groups[1].Value, CultureInfo.InvariantCulture) == page.Width
            && Math.Abs(double.Parse(drawn.Groups[2].Value, CultureInfo.InvariantCulture) - page.Width * 500 / 595) < 0.01
            && drawn.Groups[2].Value == drawn.Groups[3].Value)),
        [nameof(DescriptionExamples.DrawPolygon)] = ("triangle.pdf", "", pdf => ContentOf(pdf.Pages[0]).Contains("100 200 m 150 100 l 200 200 l h B")),
        [nameof(DescriptionExamples.DrawPath)] = ("path.pdf", "", pdf => ContentOf(pdf.Pages[0]).Contains("72 200 m 144 200 l 200 200 200 100 256 100 c S")),
        [nameof(DescriptionExamples.FontFromFiles)] = ("own-font.pdf", "", pdf => FontPrograms(pdf.ToArray()).Count == 2),
        [nameof(DescriptionExamples.FamilyWithFallback)] = ("paid.pdf", "", pdf => string.Join("|", Texts(pdf).Select(text => text.Font + ":" + text.Value)) == "Tinos-Regular:Paid |DejaVuSans:\u2713"),
        [nameof(DescriptionExamples.FontWithFallback)] = ("badge.pdf", "", pdf => string.Join("|", Texts(pdf).Select(text => text.Font + ":" + text.Value)) == "Arimo-Bold:Ben Okafor |DejaVuSans-Bold:\u2713"),
        [nameof(DescriptionExamples.PageSetup)] = ("landscape.pdf", "", pdf => pdf.Pages.Single().Size == PageSize.A4.Landscape()
            && Math.Abs(Texts(pdf).Single().X - PdfUnit.Mm(20)) < 0.001),
        [nameof(DescriptionExamples.FormField)] = ("application.pdf", "", pdf => pdf.Form!["name"].Value == "" && pdf.Form["country"].Value == "Ireland" && pdf.Form["country"].Options.SequenceEqual(["", "France", "Ireland", "Spain"])
            && pdf.Form["kind"].Value == "single" && pdf.Form["kind"].States.SequenceEqual(["single", "family"]) && !pdf.Form["rules"].IsChecked),
        [nameof(DescriptionExamples.AddFootnote)] = ("revenue.pdf", "", pdf => PageContent.Of(pdf.Pages.Single()).AllText.EndsWith("Without the boats taken back under the guarantee.", StringComparison.Ordinal)),
        [nameof(DescriptionExamples.AddCarriedForwardRow)] = ("payments.pdf", "", pdf => PageContent.OfAll(pdf.ToArray()) is [var first, var second]
            && first.Texts[^2].Value == "Carried forward" && first.Texts[^1].Value == first.Texts[^3].Value
            && second.Texts[3].Value == "Brought forward" && second.Texts[4].Value == first.Texts[^1].Value),
        [nameof(DescriptionExamples.AddFieldInALine)] = ("born.pdf", "", pdf => pdf.Form!["born"].MaxLength == 10 && pdf.Form["birthplace"].Type == PdfFieldType.Text),
        [nameof(DescriptionExamples.AddFieldOnAPage)] = ("letter-with-field.pdf", "", pdf => pdf.Form!["reference"] is { Value: "2027-0113", MaxLength: 12 }),
        [nameof(DescriptionExamples.AddSection)] = ("report.pdf", "", pdf => pdf.Info.Title == "Report" && pdf.Outline.Items.Single().Title == "Summary"),
        [nameof(DescriptionExamples.HeaderAndFooter)] = ("numbered.pdf", "", pdf => Texts(pdf).Any(text => text is { Value: "Annual report", Artifact: "Header" })
            && Texts(pdf).Any(text => text is { Value: "Page 1 of 1", Artifact: "Footer" })),
        [nameof(DescriptionExamples.KeepWithNext)] = ("item-total.pdf", "", pdf => PageContent.OfAll(pdf.ToArray())[^1].Texts.Select(text => text.Value)
            .SequenceEqual(["Item", "Amount", "Item 30", "10.00", "Total", "300.00"])),
        [nameof(DescriptionExamples.AddText)] = ("total.pdf", "", pdf => ContentOf(pdf.Pages.Single()).Contains("0.8 0 0 rg") && FontPrograms(pdf.ToArray()).Count == 2),
        [nameof(DescriptionExamples.AddNumbered)] = ("steps.pdf", "", pdf => Regex.Matches(ContentOf(pdf.Pages.Single()), "/Lbl ").Count == 3),
        [nameof(DescriptionExamples.TableOfT)] = ("work.pdf", "", pdf => Texts(pdf).Select(text => text.Value)
            .SequenceEqual(["Item", "Hours", "Amount", "Consulting", "12.5", "1,500.00", "Travel", "3.0", "210.00", "Total", "1,710.00"])),
        [nameof(DescriptionExamples.AddTable)] = ("table.pdf", "", pdf => Texts(pdf).Select(text => text.Tag).Order().SequenceEqual(["TD", "TD", "TH", "TH"])
            // The second column ends at the right margin, 540, less the 6 points of padding.
            && Texts(pdf).Where(text => text.Value is "Amount" or "1,200.00").All(text => Math.Abs(text.Right - 534) < 0.001)
            && PageContent.Of(pdf.Pages.Single()).Fills.Select(fill => fill.Area.Width) is var widths && widths.SequenceEqual([388, 80])
            && PageContent.Of(pdf.Pages.Single()).Lines is [{ IsHorizontal: true }, { IsHorizontal: true }]),
        [nameof(DescriptionExamples.AddImage)] = ("logo.pdf", "", pdf => ContentOf(pdf.Pages.Single()).Contains("q 120 0 0 -60 72 ")),
        // 29 squares and the border of 4 at each side, 1.92 points each.
        [nameof(DescriptionExamples.AddQrCode)] = ("parcel.pdf", "", pdf => ContentOf(pdf.Pages.Single()).Contains(" 71.04 71.04 re f 0 g 1.92 0 0 1.92 79.68 ")),
        // 18 squares and the border of one at each side, 0.5 mm each.
        [nameof(DescriptionExamples.AddDataMatrix)] = ("part.pdf", "", pdf => PageContent.Of(pdf.Pages.Single()).Fills.Any(fill => fill.Color == PdfColor.White && Math.Abs(fill.Area.Width - 20 * 4 * 72 / 203.0) < 0.001)),
        [nameof(DescriptionExamples.AddBarcode)] = ("delivery-note.pdf", "", pdf => Texts(pdf).Skip(1).Select(text => text.Value).SequenceEqual(["DN-2027-00410", "9", "521234", "000013"])),
        [nameof(DescriptionExamples.AddBarChart)] = ("sales.pdf", "", pdf => Texts(pdf).Select(text => text.Value).SequenceEqual(["Sales in 2027, in euros", "41,200", "38,900", "45,100", "January", "February", "March"])),
        [nameof(DescriptionExamples.AddGanttChart)] = ("plan.pdf", "", pdf => string.Join("|", Texts(pdf).Select(text => text.Value).Order(StringComparer.Ordinal)) == "2027|Apr|Build|Design|Feb|Jan|Mar|Plan" && PageContent.Of(pdf.Pages.Single()).Fills.Count == 2),
        [nameof(DescriptionExamples.NewSideBySide)] = ("side-by-side.pdf", "", pdf => TagTree.Of(pdf) == "Document[Div[P[\"Ann Example 1 Mill Lane Springfield\"]] Div[P[\"Invoice 42 13 January 2027\"]]]"),
        [nameof(DescriptionExamples.AddHeatMap)] = ("visitors.pdf", "", pdf => Texts(pdf).Select(text => text.Value).SequenceEqual(["Visitors by hour", "9", "10", "Monday", "12", "31", "Tuesday", "8"])),
        [nameof(DescriptionExamples.NewTextColumns)] = ("news.pdf", "", pdf => Texts(pdf) is [_, var first, var second] && first.Shown == "The new hall opens in May." && second.Shown == "The old one is for rent."
            && Math.Abs(first.Y - second.Y) < 0.01 && Math.Abs(second.X - first.X - (468 - 18) / 2.0 - 18) < 0.01),
        [nameof(DescriptionExamples.AddKeepTogether)] = ("agreement.pdf", "", pdf => Texts(pdf).Select(text => text.Value).SequenceEqual(["Both sides have read this agreement.", "Place, date and signature"])),
        [nameof(DescriptionExamples.NewPdfComment)] = ("offer-with-comments.pdf", "", pdf => pdf.Pages.Single().Comments is [{ Kind: PdfCommentKind.Highlight, Replies: [{ Text: "With tax.", Author: "Jon Birch" }] }]),
        [nameof(DescriptionExamples.AnswerComments)] = ("offer-answered.pdf", "", pdf => pdf.Pages.Single().Comments.All(comment => comment is { Status: PdfCommentStatus.Accepted, Replies.Count: 1 } or { Replies: [{ Text: "With tax." }] })),
        [nameof(DescriptionExamples.RemoveComments)] = ("offer-without-comments.pdf", "", pdf => pdf.Pages.Single().Comments.Count == 0),
        [nameof(DescriptionExamples.ReadComments)] = ("offer-with-comments.pdf", "", pdf => pdf.Pages.Single().Comments.Count == 1),
        [nameof(DescriptionExamples.AddCommentToAPage)] = ("offer-approved.pdf", "", pdf => pdf.Pages.Single().Comments is [{ Kind: PdfCommentKind.Stamp, Text: "Approved", Author: "Jon Birch" }]),
        [nameof(DescriptionExamples.AddMarkdown)] = ("summary.pdf", "", pdf => TagTree.Of(pdf) == "Document[H1[\"Summary\"] P[\"Sales grew in all three regions:\"] "
            + "Table[TR[TH[\"Region\"] TH[\"Sales\"]] TR[TD[\"North\"] TD[\"1,200\"]] TR[TD[\"South\"] TD[\"950\"]]]]"),
        [nameof(DescriptionExamples.AddWaterfallChart)] = ("cash.pdf", "", pdf => Texts(pdf).Select(text => text.Value).Order(StringComparer.Ordinal).SequenceEqual(["+31,500", "-6,200", "48,200", "73,500", "Cash in March, in dollars", "Opening balance", "Rent", "Sales", "Total"])),
    };

    private static List<PageContent.Text> Texts(PdfDocument pdf) => PageContent.Of(pdf.Pages.Single()).Texts;

    private static double? PictureWidth(PdfDocument pdf) =>
        ((NuxPdf.Objects.PdfStream)pdf.Pages.Single().Dictionary.GetDict("Resources")!.GetDict("XObject")!.Entries.Values.Single().Resolve()).Dictionary.GetNumber("Width");

    private static double[] Widths(PdfDocument pdf) => pdf.Pages.Select(page => page.Width).ToArray();

    [Fact]
    public static void EveryExampleMakesWhatItSays()
    {
        string folder = Directory.CreateTempSubdirectory("nuxpdf-examples-").FullName;
        string before = Directory.GetCurrentDirectory();
        try
        {
            Directory.SetCurrentDirectory(folder);
            Directory.CreateDirectory("fonts");
            foreach (string font in new[] { "DejaVuSans.ttf", "DejaVuSans-Bold.ttf" }) File.Copy(Asset(font), Path.Combine("fonts", font));
            foreach (string file in new[] { "form.pdf", "logo.png" }) File.Copy(Asset(file), file);
            foreach (var (file, widths) in new[] { ("a.pdf", new[] { 100, 200, 300 }), ("b.pdf", new[] { 400 }), ("letterhead.pdf", new[] { 595 }) })
            {
                var pdf = new PdfDocument();
                foreach (int width in widths) pdf.AddPage(new PageSize(width, 500));
                pdf.Save(file);
            }
            var letter = new PdfDocument();
            letter.AddPage(PageSize.A4);
            letter.Save("letter.pdf");
            letter.Save("offer.pdf");
            letter.Pages[0].AddComment(new PdfRect(72, 140, 180, 14), new PdfComment(PdfCommentKind.Note, "Late?") { Author = "Eva Lindgren" });
            letter.Save("offer-with-comments.pdf");
            File.WriteAllBytes("photo.jpg", new TestJpeg { Width = 2400, Height = 1800, Of = JpegMadeSmallerTests.Scene, Step = 1 }.ToFile());
            File.WriteAllBytes("invoice-data.xml", InvoiceTests.Xml("urn:cen.eu:en16931:2017"));
            foreach (var example in typeof(DescriptionExamples).GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                True(Made.TryGetValue(example.Name, out var made), $"The example {example.Name} has no check.");
                example.Invoke(null, null);
                True(made.Holds(PdfDocument.Open(made.File, made.Password)), $"The example {example.Name} did not make in {made.File} what it says.");
            }
        }
        finally
        {
            Directory.SetCurrentDirectory(before);
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>
    /// The compiler makes the properties of a record from its parameters and gives no warning when they have no
    /// description: each needs a <c>param</c> beside the summary of the record.
    /// </summary>
    [Fact]
    public static void EveryPropertyAndValueHasADescription()
    {
        var described = Descriptions.Value.Descendants("member").Where(member => !string.IsNullOrWhiteSpace(member.Value))
            .Select(member => ((string)member.Attribute("name")!).Split('(')[0]).ToHashSet();
        const BindingFlags Own = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        var missing = typeof(PdfDocument).Assembly.GetExportedTypes().SelectMany(type => type.GetProperties(Own).Select(property => "P:" + type.FullName + "." + property.Name)
                .Concat(type.GetFields(Own).Where(field => !field.IsSpecialName).Select(field => "F:" + type.FullName + "." + field.Name)))
            .Where(name => !described.Contains(name.Replace('+', '.'))).ToList();
        True(missing.Count == 0, "Without a description: " + string.Join(", ", missing));
    }
}
