using System.Globalization;
using System.Text;
using NuxPdf;
using NuxPdf.Layout;

/// <summary>
/// The examples in the descriptions of NuxPdf's public classes and methods, compiled. Each method holds, between
/// <c>#region Example</c> and <c>#endregion</c>, the text of one <c>&lt;example&gt;</c> in src/NuxPdf.
/// <see cref="DescriptionExampleTests"/> compares the two and runs every one, so an example is changed in both places.
/// </summary>
public static class DescriptionExamples
{
    public static void NewPdfDocument()
    {
        #region Example
        // using NuxPdf;
        var pdf = new PdfDocument();
        var page = pdf.AddPage(PageSize.A4);
        var font = new PdfFont(PdfFontFamily.Arimo.Regular, 12);
        page.Graphics.DrawString("Hello", font, PdfColor.Black, 72, 72);
        pdf.Save("hello.pdf");
        #endregion
    }

    public static void CatchPdfException()
    {
        #region Example
        // using NuxPdf;
        try
        {
            var pdf = PdfDocument.Open("a.pdf");
            pdf.Save("copy.pdf");
        }
        catch (PdfException e)
        {
            Console.WriteLine("The file cannot be used: " + e.Message);
        }
        #endregion
    }

    public static void MovePage()
    {
        #region Example
        // using NuxPdf;
        var pdf = PdfDocument.Open("a.pdf");
        // The last page becomes the first.
        pdf.MovePage(pdf.Pages.Count - 1, 0);
        pdf.Save("reordered.pdf");
        #endregion
    }

    public static void ImportPages()
    {
        #region Example
        // using NuxPdf;
        var merged = PdfDocument.Open("a.pdf");
        merged.ImportPages(PdfDocument.Open("b.pdf"));
        merged.Save("merged.pdf");
        #endregion
    }

    public static void ImportPagesWithOptions()
    {
        #region Example
        // using NuxPdf;
        var merged = new PdfDocument();
        merged.ImportPages(PdfDocument.Open("a.pdf"), new PdfImportOptions { BookmarkTitle = "Contract" });
        merged.ImportPages(PdfDocument.Open("b.pdf"), new PdfImportOptions { BookmarkTitle = "Terms" });
        merged.Save("merged.pdf");
        #endregion
    }

    public static void Encrypt()
    {
        #region Example
        // using NuxPdf;
        var pdf = PdfDocument.Open("a.pdf");
        pdf.Security.Encrypt("open-me", "change-me", PdfPermissions.Print | PdfPermissions.ExtractForAccessibility);
        pdf.Save("protected.pdf");
        #endregion
    }

    public static void FindField()
    {
        #region Example
        // using NuxPdf;
        var pdf = PdfDocument.Open("form.pdf");
        // Form is null when the file has no form.
        if (pdf.Form?.FindField("name") is { } field) field.SetValue("Ada Lovelace");
        pdf.Save("filled.pdf");
        #endregion
    }

    public static void SaveAndRestore()
    {
        #region Example
        // using NuxPdf;
        var pdf = PdfDocument.Open("a.pdf");
        var g = pdf.Pages[0].Graphics;
        var font = new PdfFont(PdfFontFamily.Arimo.Bold, 60);

        g.Save();
        g.SetOpacity(0.3);
        g.Rotate(-45, 306, 396);
        g.DrawString("DRAFT", font, PdfColor.Red, 200, 416);
        g.Restore();
        // Upright and opaque again.
        g.DrawLine(PdfPen.Black(), 72, 740, 540, 740);

        pdf.Save("draft.pdf");
        #endregion
    }

    public static void MeasureString()
    {
        #region Example
        // using NuxPdf;
        var pdf = new PdfDocument();
        var g = pdf.AddPage().Graphics;
        var font = new PdfFont(PdfFontFamily.Arimo.Regular, 12);
        double y = 100;
        foreach (string amount in new[] { "1,200.00", "80.00" })
        {
            // Each amount ends at 540 points from the left, one line beneath the other.
            PdfSize size = g.MeasureString(amount, font);
            g.DrawString(amount, font, PdfColor.Black, 540 - size.Width, y);
            y += size.Height;
        }
        pdf.Save("amounts.pdf");
        #endregion
    }

    public static void DrawPage()
    {
        #region Example
        // using NuxPdf;
        var letter = PdfDocument.Open("a.pdf");
        var paper = PdfDocument.Open("letterhead.pdf").Pages[0];
        foreach (var page in letter.Pages)
        {
            using var g = page.CreateGraphics(PdfContentLayer.Under);
            // As large as fits, in its own shape: a letterhead of another size is not stretched, and nothing of it is cut off.
            double width = Math.Min(page.Width, paper.Width * page.Height / paper.Height);
            g.DrawPage(paper, (page.Width - width) / 2, 0, width);
        }
        letter.Save("on-letterhead.pdf");
        #endregion
    }

    public static void DrawPolygon()
    {
        #region Example
        // using NuxPdf;
        var pdf = new PdfDocument();
        var g = pdf.AddPage().Graphics;
        // A triangle with a black outline.
        g.DrawPolygon(PdfPen.Black(), PdfColor.LightGray, (100, 200), (150, 100), (200, 200));
        pdf.Save("triangle.pdf");
        #endregion
    }

    public static void DrawPath()
    {
        #region Example
        // using NuxPdf;
        var pdf = new PdfDocument();
        var g = pdf.AddPage().Graphics;
        g.DrawPath(PdfPen.Black(2), null, path => path
            .MoveTo(72, 200)
            .LineTo(144, 200)
            .CurveTo(200, 200, 200, 100, 256, 100));
        pdf.Save("path.pdf");
        #endregion
    }

    public static void FontFromFiles()
    {
        #region Example
        // using NuxPdf; using NuxPdf.Layout;
        var family = PdfFontFamily.FromFiles("fonts/DejaVuSans.ttf", bold: "fonts/DejaVuSans-Bold.ttf");
        var doc = new Document { Font = family };
        doc.AddSection().AddParagraph("Regular and ").AddBold("bold");
        doc.Save("own-font.pdf");
        #endregion
    }

    public static void FamilyWithFallback()
    {
        #region Example
        // using NuxPdf; using NuxPdf.Layout;
        var dejaVu = PdfFontFamily.FromFiles("fonts/DejaVuSans.ttf", bold: "fonts/DejaVuSans-Bold.ttf");
        var doc = new Document { Font = PdfFontFamily.Tinos.WithFallback(dejaVu) };
        doc.AddSection().AddParagraph("Paid \u2713");   // the check mark is from DejaVu Sans
        doc.Save("paid.pdf");
        #endregion
    }

    public static void FontWithFallback()
    {
        #region Example
        // using NuxPdf;
        var pdf = new PdfDocument();
        var g = pdf.AddPage().Graphics;
        var font = new PdfFont(PdfFontFamily.Arimo.Bold, 28).WithFallback(PdfFontFace.FromFile("fonts/DejaVuSans-Bold.ttf"));
        g.DrawString("Ben Okafor \u2713", font, PdfColor.Black, 72, 72);
        pdf.Save("badge.pdf");
        #endregion
    }

    public static void PageSetup()
    {
        #region Example
        // using NuxPdf; using NuxPdf.Layout;
        var doc = new Document();
        doc.PageSetup = new PageSetup { Size = PageSize.A4, Landscape = true, Margins = new Margins(PdfUnit.Mm(20)) };
        doc.AddSection().AddParagraph("A4, landscape, with margins of 20 mm.");
        doc.Save("landscape.pdf");
        #endregion
    }

    public static void AddSection()
    {
        #region Example
        // using NuxPdf.Layout;
        var doc = new Document { Title = "Report" };
        var section = doc.AddSection();
        section.AddHeading("Summary");
        section.AddParagraph("Text is broken into lines and pages by itself.");
        doc.Save("report.pdf");
        #endregion
    }

    public static void KeepWithNext()
    {
        #region Example
        // using NuxPdf.Layout;
        var doc = new Document();
        var table = doc.AddSection().AddTable();
        table.AddHeaderRow("Item", "Amount");
        for (int i = 1; i <= 30; i++) table.AddRow("Item " + i, "10.00");
        // The last item is on the same page as the total.
        table.Rows[^1].KeepWithNext = true;
        table.AddRow("Total", "300.00");
        doc.Save("item-total.pdf");
        #endregion
    }

    public static void HeaderAndFooter()
    {
        #region Example
        // using NuxPdf.Layout;
        var doc = new Document();
        var section = doc.AddSection();
        section.Header.AddParagraph("Annual report");
        section.Footer.AddParagraph("Page ").AddPageNumber().AddText(" of ").AddPageCount();
        section.AddParagraph("The text of the report.");
        doc.Save("numbered.pdf");
        #endregion
    }

    public static void AddText()
    {
        #region Example
        // using NuxPdf; using NuxPdf.Layout;
        var doc = new Document();
        doc.AddSection().AddParagraph()
            .AddText("Total: ")
            .AddBold("1,200.00")
            .AddText(" (overdue)", new TextStyle { Color = PdfColor.Red });
        doc.Save("total.pdf");
        #endregion
    }

    public static void AddNumbered()
    {
        #region Example
        // using NuxPdf.Layout;
        var doc = new Document();
        var section = doc.AddSection();
        string[] steps = ["Open the file.", "Fill in the form.", "Save it."];
        for (int i = 0; i < steps.Length; i++) section.AddNumbered(i + 1, steps[i]);
        doc.Save("steps.pdf");
        #endregion
    }

    public static void TableOfT()
    {
        #region Example
        // using System.Globalization; using NuxPdf.Layout;
        var works = new[] { (What: "Consulting", Hours: 12.5m, Amount: 1500m), (What: "Travel", Hours: 3m, Amount: 210m) };
        var doc = new Document();
        var table = doc.AddSection().AddTable<(string What, decimal Hours, decimal Amount)>(CultureInfo.GetCultureInfo("en-GB"));
        table.AddColumn("Item", work => work.What);
        table.AddColumn("Hours", work => work.Hours, "0.0", width: 60);
        table.AddColumn("Amount", work => work.Amount, "N2", width: 80);
        table.AddRows(works, "No work this month");
        table.AddTotalRow("Total", works.Sum(work => work.Amount));
        doc.Save("work.pdf");
        #endregion
    }

    public static void AddTable()
    {
        #region Example
        // using NuxPdf; using NuxPdf.Layout;
        var doc = new Document();
        var table = doc.AddSection().AddTable();
        // One column takes the width that is left, the other is 80 points wide.
        table.AddColumn();
        table.AddColumn(80, TextAlignment.Right);
        // No boxes, a colored head, and a thin line beneath each row.
        table.Border = null;
        table.RowBorder = new PdfPen(PdfColor.LightGray, 0.5);
        table.CellPadding = 6;
        var head = table.AddHeaderRow("Item", "Amount");
        head.Background = PdfColor.FromHex("#5B3A8C");
        head.TextStyle = new TextStyle { Bold = true, Color = PdfColor.White };
        table.AddRow("Consulting", "1,200.00");
        doc.Save("table.pdf");
        #endregion
    }

    public static void AddImage()
    {
        #region Example
        // using NuxPdf; using NuxPdf.Layout;
        var doc = new Document();
        var logo = PdfImage.FromFile("logo.png");
        doc.AddSection().AddImage(logo, width: 120, altText: "Northwind Traders");
        doc.Save("logo.pdf");
        #endregion
    }
    public static void AddQrCode()
    {
        #region Example
        // using NuxPdf; using NuxPdf.Layout;
        var doc = new Document();
        var section = doc.AddSection();
        section.AddParagraph("Track your parcel:");
        section.AddQrCode("https://example.com/track/4711");
        doc.Save("parcel.pdf");
        #endregion
    }
    public static void AddDataMatrix()
    {
        #region Example
        // using NuxPdf; using NuxPdf.Layout;
        var doc = new Document();
        var section = doc.AddSection();
        section.AddParagraph("Bearing 6204");
        section.AddDataMatrix("BRG-6204-2RS/0815", altText: "Code of the part");
        doc.Save("part.pdf");
        #endregion
    }
    public static void AddBarcode()
    {
        #region Example
        // using NuxPdf; using NuxPdf.Layout;
        var doc = new Document();
        var section = doc.AddSection();
        section.AddHeading("Delivery note DN-2027-00410");
        section.AddBarcode("DN-2027-00410");
        section.AddBarcode("9521234000013", BarcodeType.Ean13);
        doc.Save("delivery-note.pdf");
        #endregion
    }

    public static void FormField()
    {
        #region Example
        // using NuxPdf.Layout;
        var doc = new Document { Title = "Application" };
        var section = doc.AddSection();
        section.AddTextField("name", "Name").Required = true;
        section.AddDropDown("country", ["France", "Ireland", "Spain"], "Country").Value = "Ireland";
        section.AddParagraph("Membership: ")
            .AddRadioButton("kind", "single", isChecked: true).AddText("Single   ")
            .AddRadioButton("kind", "family").AddText("Family");
        section.AddCheckBox("rules", "I have read the rules of the club.");
        doc.Save("application.pdf");
        #endregion
    }

    public static void PdfA()
    {
        #region Example
        // using NuxPdf; using NuxPdf.Layout;
        var doc = new Document { Title = "Annual report", PdfA = PdfALevel.A2u };
        doc.AddSection().AddParagraph("To be kept for ten years.");
        doc.Save("report.pdf");
        #endregion
    }

    public static void PdfUA()
    {
        #region Example
        // using NuxPdf; using NuxPdf.Layout;
        var doc = new Document { Title = "Annual report", Language = "en-GB", PdfUA = PdfUALevel.UA1 };
        doc.AddSection().AddHeading("Annual report");
        doc.Save("report.pdf");
        #endregion
    }

    public static void MaxImageResolution()
    {
        #region Example
        // using NuxPdf; using NuxPdf.Layout;
        var doc = new Document { Title = "Site visit", MaxImageResolution = 200 };
        doc.AddSection().AddImage(PdfImage.FromFile("photo.jpg"), width: 400, altText: "The north wall");
        doc.Save("report.pdf");
        #endregion
    }

    public static void MaxImageResolutionOfAPdfDocument()
    {
        #region Example
        // using NuxPdf;
        var pdf = new PdfDocument { MaxImageResolution = 200 };
        pdf.AddPage().Graphics.DrawImage(PdfImage.FromFile("photo.jpg"), 50, 50, 300);
        pdf.Save("report.pdf");
        #endregion
    }

    public static void AttachFile()
    {
        #region Example
        // using System.Text; using NuxPdf; using NuxPdf.Layout;
        var doc = new Document { Title = "Sales" };
        doc.AddSection().AddParagraph("The numbers are in the attached file.");
        PdfDocument pdf = doc.Render();
        pdf.AttachFile("sales.csv", Encoding.UTF8.GetBytes("month;total\n1;120\n"), "text/csv", PdfAttachmentRelationship.Data);
        pdf.Save("sales.pdf");
        #endregion
    }

    public static void AttachInvoice()
    {
        #region Example
        // using NuxPdf; using NuxPdf.Layout;
        var doc = new Document { Title = "Invoice 2027-0042" };
        doc.AddSection().AddHeading("Invoice 2027-0042");
        PdfDocument pdf = doc.Render();
        pdf.AttachInvoice(File.ReadAllBytes("invoice-data.xml"));
        pdf.Save("invoice.pdf");
        #endregion
    }

    public static void AddMetadata()
    {
        #region Example
        // using NuxPdf;
        using var pdf = PdfDocument.Open("letter.pdf");
        pdf.AddMetadata("https://example.org/archive/", "archive", new Dictionary<string, string>
        {
            ["Department"] = "Sales",
            ["KeepUntil"] = "2037-12-31",
        });
        pdf.Save("letter-for-the-archive.pdf");
        #endregion
    }

    public static void AddFootnote()
    {
        #region Example
        // using NuxPdf.Layout;
        var doc = new Document();
        doc.AddSection().AddParagraph("Net revenue rose to 59.8 million")
            .AddFootnote("Without the boats taken back under the guarantee.")
            .AddText(", and repairs grew for the third year.");
        doc.Save("revenue.pdf");
        #endregion
    }

    public static void AddCarriedForwardRow()
    {
        #region Example
        // using System.Globalization; using NuxPdf.Layout;
        var doc = new Document();
        var table = doc.AddSection().AddTable();
        table.AddHeaderRow("Payment", "Amount", "Balance");
        table.AddCarriedForwardRow("Carried forward", "").AddCell().AddParagraph().AddCarriedValue();
        table.AddBroughtForwardRow("Brought forward", "").AddCell().AddParagraph().AddCarriedValue();
        decimal balance = 0;
        for (int i = 1; i <= 50; i++)
        {
            balance += 12.5m;
            string shown = balance.ToString("N2", CultureInfo.InvariantCulture);
            table.AddRow("Payment " + i, "12.50", shown).CarriedValues.Add(shown);
        }
        doc.Save("payments.pdf");
        #endregion
    }

    public static void AddFieldInALine()
    {
        #region Example
        // using NuxPdf.Layout;
        var doc = new Document();
        doc.AddSection().AddParagraph("Born on ")
            .AddField(new TextField("born") { Width = 80, MaxLength = 10, Description = "Date of birth" })
            .AddText(" in ")
            .AddTextField("birthplace");
        doc.Save("born.pdf");
        #endregion
    }

    public static void AddFieldOnAPage()
    {
        #region Example
        // using NuxPdf; using NuxPdf.Layout;
        using var pdf = PdfDocument.Open("letter.pdf");
        pdf.Pages[0].AddField(new PdfRect(100, 600, 200, 20), new TextField("reference") { MaxLength = 12 });
        pdf.Form!["reference"].SetValue("2027-0113");
        pdf.Save("letter-with-field.pdf");
        #endregion
    }

    public static void AddBarChart()
    {
        #region Example
        // using NuxPdf; using NuxPdf.Layout;
        var sales = new[] { (Month: "January", Amount: 41200m), (Month: "February", Amount: 38900m), (Month: "March", Amount: 45100m) };
        var doc = new Document();
        var section = doc.AddSection();
        section.AddBarChart("Sales in 2027, in euros", sales, s => s.Month, s => s.Amount);
        doc.Save("sales.pdf");
        #endregion
    }

    public static void AddWaterfallChart()
    {
        #region Example
        // using NuxPdf; using NuxPdf.Layout;
        var moves = new[] { (Name: "Opening balance", Amount: 48200m), (Name: "Sales", Amount: 31500m), (Name: "Rent", Amount: -6200m) };
        var doc = new Document();
        var section = doc.AddSection();
        section.AddWaterfallChart("Cash in March, in dollars", moves, m => m.Name, m => m.Amount);
        doc.Save("cash.pdf");
        #endregion
    }

    public static void AddGanttChart()
    {
        #region Example
        // using NuxPdf; using NuxPdf.Layout;
        var tasks = new[]
        {
            (Name: "Design", From: new DateOnly(2027, 1, 11), To: new DateOnly(2027, 2, 5)),
            (Name: "Build", From: new DateOnly(2027, 2, 1), To: new DateOnly(2027, 4, 16)),
        };
        var doc = new Document();
        var section = doc.AddSection();
        section.AddGanttChart("Plan", tasks, t => t.Name, t => t.From, t => t.To);
        doc.Save("plan.pdf");
        #endregion
    }

    public static void NewSideBySide()
    {
        #region Example
        // using NuxPdf.Layout;
        var doc = new Document { Title = "Invoice 42" };
        var top = doc.AddSection().AddSideBySide();
        top.AddBox().AddParagraph("Ann Example\n1 Mill Lane\nSpringfield");
        top.AddBox(width: 160).AddParagraph("Invoice 42\n13 January 2027");
        doc.Save("side-by-side.pdf");
        #endregion
    }

    public static void AddHeatMap()
    {
        #region Example
        // using NuxPdf; using NuxPdf.Layout;
        var visits = new[] { (Day: "Monday", Hour: 9, Count: 12), (Day: "Monday", Hour: 10, Count: 31), (Day: "Tuesday", Hour: 9, Count: 8) };
        var doc = new Document();
        var section = doc.AddSection();
        section.AddHeatMap("Visitors by hour", visits, v => v.Hour, v => v.Day, v => v.Count);
        doc.Save("visitors.pdf");
        #endregion
    }

    public static void AddKeepTogether()
    {
        #region Example
        // using NuxPdf; using NuxPdf.Layout;
        var doc = new Document();
        var section = doc.AddSection();
        var signature = section.AddKeepTogether();
        signature.AddParagraph("Both sides have read this agreement.");
        signature.AddSpacer(40);
        signature.AddParagraph("Place, date and signature");
        doc.Save("agreement.pdf");
        #endregion
    }

    public static void AddMarkdown()
    {
        #region Example
        // using NuxPdf.Layout;
        var doc = new Document();
        var section = doc.AddSection();
        section.AddHeading("Summary");
        section.AddMarkdown("""
            Sales grew in **all three** regions:

            | Region | Sales |
            |--------|------:|
            | North  | 1,200 |
            | South  |   950 |
            """, headingLevel: 2);
        doc.Save("summary.pdf");
        #endregion
    }

    public static void NewTextColumns()
    {
        #region Example
        // using NuxPdf.Layout;
        var doc = new Document { Title = "News" };
        var section = doc.AddSection();
        section.AddHeading("News from the workshop");
        var columns = section.AddColumns(2);
        columns.AddParagraph("The new hall opens in May.");
        columns.AddColumnBreak();
        columns.AddParagraph("The old one is for rent.");
        doc.Save("news.pdf");
        #endregion
    }

    public static void NewPdfComment()
    {
        #region Example
        // using NuxPdf;
        using var pdf = PdfDocument.Open("offer.pdf");
        var page = pdf.Pages[0];
        var price = page.AddComment(new PdfRect(72, 140, 180, 14),
            new PdfComment(PdfCommentKind.Highlight, "With or without tax?") { Author = "Eva Lindgren" });
        price.Reply("With tax.", "Jon Birch");
        pdf.Save("offer-with-comments.pdf");
        #endregion
    }

    public static void AnswerComments()
    {
        #region Example
        // using NuxPdf;
        using var pdf = PdfDocument.Open("offer-with-comments.pdf");
        foreach (var comment in pdf.Pages[0].Comments)
            if (comment.Replies.Count == 0) comment.Reply("Thank you, we changed it.", "Jon Birch", PdfCommentStatus.Accepted);
        pdf.Save("offer-answered.pdf");
        #endregion
    }

    public static void RemoveComments()
    {
        #region Example
        // using NuxPdf;
        using var pdf = PdfDocument.Open("offer-with-comments.pdf");
        foreach (var page in pdf.Pages)
            foreach (var comment in page.Comments) comment.Remove();
        pdf.Save("offer-without-comments.pdf");
        #endregion
    }

    public static void ReadComments()
    {
        #region Example
        // using NuxPdf;
        using var pdf = PdfDocument.Open("offer-with-comments.pdf");
        foreach (var page in pdf.Pages)
            foreach (var comment in page.Comments) Console.WriteLine($"{comment.Author}: {comment.Text} ({comment.Status})");
        #endregion
    }

    public static void AddCommentToAPage()
    {
        #region Example
        // using NuxPdf;
        using var pdf = PdfDocument.Open("offer.pdf");
        pdf.Pages[0].AddComment(new PdfRect(380, 60, 150, 44), new PdfComment(PdfCommentKind.Stamp, "Approved") { Author = "Jon Birch" });
        pdf.Save("offer-approved.pdf");
        #endregion
    }
}
