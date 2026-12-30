// Generates sample PDFs that exercise each part of the library.
// Usage: dotnet run --project samples/Demo -- <assets dir> <output dir>
using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Signing;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

string assets = args.Length > 0 ? args[0] : "tests/assets";
string output = args.Length > 1 ? args[1] : "out";
Directory.CreateDirectory(output);

// 1. Direct drawing ---------------------------------------------------------------------------
{
    var doc = new PdfDocument();
    doc.Info.Title = "Drawing sample";
    var page = doc.AddPage(PageSize.Letter);
    var g = page.Graphics;

    var title = new PdfFont(PdfFontFace.HelveticaBold, 24);
    var body = new PdfFont(PdfFontFace.TimesRoman, 12);
    g.DrawString("Direct drawing", title, PdfColor.Black, 72, 90);
    g.DrawLine(new PdfPen(PdfColor.Blue, 2), 72, 100, 540, 100);

    g.DrawRectangle(PdfPen.Black(), PdfColor.FromHex("#FFE08A"), 72, 130, 120, 70);
    g.DrawRoundedRectangle(new PdfPen(PdfColor.Red, 1.5) { DashPattern = new[] { 4.0, 2.0 } }, null, 210, 130, 120, 70, 12);
    g.DrawEllipse(null, PdfColor.Green, 350, 130, 120, 70);
    g.DrawPolygon(PdfPen.Black(0.5), PdfColor.LightGray, (490, 200), (515, 130), (540, 200));

    g.DrawText("This paragraph is wrapped inside a rectangle by DrawText. It uses one of the standard fonts, " +
               "so nothing is embedded: “curly quotes”, an em dash — and the € sign all come from Windows-1252.",
        body, PdfColor.Black, new PdfRect(72, 230, 300, 100), TextAlignment.Justify);

    var unicode = new PdfFont(PdfFontFace.FromFile(Path.Combine(assets, "DejaVuSans.ttf")), 12);
    g.DrawString("Embedded TrueType: Ünïcödé, Ελληνικά, Кириллица, ≤ ≥ ✓", unicode, PdfColor.DarkGray, 72, 360);

    var logo = PdfImage.FromFile(Path.Combine(assets, "logo.png"));
    g.DrawRectangle(null, PdfColor.FromGray(0.9), 72, 390, 240, 120);
    g.DrawImage(logo, 72, 390, 240);
    g.DrawImage(PdfImage.FromFile(Path.Combine(assets, "photo.jpg")), 340, 390, 200, 100);
    g.DrawImage(PdfImage.FromFile(Path.Combine(assets, "logo-palette.png")), 72, 530, 120);
    g.DrawImage(PdfImage.FromFile(Path.Combine(assets, "logo-gray.png")), 210, 530, 120);

    g.Save();
    g.Rotate(-20, 440, 600);
    g.SetOpacity(0.4);
    g.DrawString("Rotated, 40% opaque", title, PdfColor.Red, 330, 610);
    g.Restore();

    doc.Save(Path.Combine(output, "1-drawing.pdf"));
}

// 2. Flow layout ------------------------------------------------------------------------------
{
    var doc = new Document { Title = "Enrollment report", Author = "NuxPdf demo" };
    var s = doc.AddSection();
    s.Header.AddParagraph("Enrollment report").TextStyle = new TextStyle { Color = PdfColor.Gray, FontSize = 9 };
    s.Header.AddHorizontalLine();
    var footer = s.Footer.AddParagraph();
    footer.Alignment = TextAlignment.Right;
    footer.TextStyle.FontSize = 9;
    footer.AddText("Page ").AddPageNumber().AddText(" of ").AddPageCount();

    s.AddHeading("Enrollment report");
    s.AddParagraph().AddText("This document was produced by the ").AddBold("layout engine").AddText(": paragraphs are ")
        .AddItalic("wrapped, justified and paginated").AddText(" automatically. See ")
        .AddLink("example.org", "https://example.org/").AddText(" for nothing in particular.").Alignment = TextAlignment.Justify;
    s.AddBullet("Bulleted items hang their text to the right of the marker, even when the item is long enough that it has to wrap onto a second line of text.");
    s.AddBullet("Second item");
    s.AddNumbered(1, "Numbered items work the same way");
    s.AddImage(PdfImage.FromFile(Path.Combine(assets, "logo.png")), 120).Alignment = TextAlignment.Center;

    s.AddHeading("Students by program", 2);
    var t = s.AddTable();
    t.AddColumn(50, TextAlignment.Right);
    t.AddColumn();
    t.AddColumn(90);
    t.AddColumn(70, TextAlignment.Right);
    t.AddHeaderRow("#", "Program", "College", "Students");
    for (int i = 1; i <= 70; i++)
    {
        var row = t.AddRow(i.ToString(), i % 9 == 0 ? "A program with a deliberately long name that wraps inside its cell to show rows growing" : "Program " + i,
            i % 2 == 0 ? "Science" : "Education", (i * 37 % 400).ToString("N0"));
        if (i % 2 == 0) row.Background = PdfColor.FromGray(0.97);
    }
    var totals = t.AddRow();
    totals.AddCell("Total", columnSpan: 3).Alignment = TextAlignment.Right;
    totals.AddCell("12,345");
    totals.TextStyle.Bold = true;

    s.AddHeading("Closing section", 2);
    for (int i = 0; i < 3; i++)
        s.AddParagraph("Lorem ipsum dolor sit amet, consectetur adipiscing elit, sed do eiusmod tempor incididunt ut labore et dolore magna aliqua. " +
                       "Ut enim ad minim veniam, quis nostrud exercitation ullamco laboris nisi ut aliquip ex ea commodo consequat.").Alignment = TextAlignment.Justify;

    var landscape = doc.AddSection();
    landscape.PageSetup = new PageSetup { Landscape = true, Margins = new Margins(54) };
    landscape.AddHeading("A landscape section");
    landscape.AddParagraph("Each section can have its own page setup, header and footer.");
    doc.Save(Path.Combine(output, "2-report.pdf"));
}

// 3. Merge and stamp existing PDFs ------------------------------------------------------------
{
    var merged = PdfDocument.Merge(
        PdfDocument.Open(Path.Combine(output, "1-drawing.pdf")),
        PdfDocument.Open(Path.Combine(output, "2-report.pdf")),
        PdfDocument.Open(Path.Combine(assets, "form-objstm.pdf")));
    var stamp = new PdfFont(PdfFontFace.HelveticaBold, 60);
    foreach (var page in merged.Pages)
    {
        using var g = page.CreateGraphics(PdfContentLayer.Over);
        g.SetOpacity(0.15);
        g.Rotate(-45, page.Width / 2, page.Height / 2);
        g.DrawString("DRAFT", stamp, PdfColor.Red, page.Width / 2 - stamp.MeasureWidth("DRAFT") / 2, page.Height / 2 + 20);
    }
    merged.RemovePage(1);
    merged.Save(Path.Combine(output, "3-merged.pdf"));
}

// 4. Fill a form created by another tool ------------------------------------------------------
foreach (var name in new[] { "form.pdf", "form-objstm.pdf" })
{
    var doc = PdfDocument.Open(Path.Combine(assets, name));
    var form = doc.Form;
    foreach (var f in form.Fields) Console.WriteLine($"{name}: field {f.Name} ({f.Type}) states=[{string.Join(",", f.States)}] value={f.Value}");
    form["name"].SetValue("Zoe Fairhaven");
    form["agree"].SetChecked(true);
    form["color"].SetValue("blue");
    doc.Save(Path.Combine(output, "4-filled-" + name));
}

// 5. Structured report: contents, bookmarks, tabs, spans, splitting rows, accessibility --------
{
    var doc = new Document { Title = "Annual summary", Author = "NuxPdf demo", Language = "en-US" };
    doc.Font = PdfFontFamily.FromFiles(Path.Combine(assets, "DejaVuSans.ttf"), bold: Path.Combine(assets, "DejaVuSans-Bold.ttf"));
    doc.FontSize = 10;
    var s = doc.AddSection();
    var foot = s.Footer.AddParagraph();
    foot.TabStops.Add(TabStop.RightEdge());
    foot.TextStyle.FontSize = 8;
    foot.AddText("Annual summary").AddTab().AddText("Page ").AddPageNumber().AddText(" of ").AddPageCount();

    s.AddHeading("Annual summary");
    s.AddParagraph("Contents").TextStyle.Bold = true;
    s.AddTableOfContents();

    s.AddHeading("Tabs and references", 2);
    var tabs = s.AddParagraph();
    tabs.TabStops.Add(new TabStop(150));
    tabs.TabStops.Add(new TabStop(300, TabAlignment.Center));
    tabs.TabStops.Add(TabStop.RightEdge(TabLeader.Dots));
    tabs.AddText("Left").AddTab().AddText("At 150pt").AddTab().AddText("Centred at 300").AddTab().AddText("Right edge");
    s.AddParagraph().AddText("The fee schedule is on page ").AddPageReference("fees").AddText(" (").AddInternalLink("jump there", "fees")
        .AddText("). Kerning check: AVATAR, To, Wave, Yo.");
    s.AddImage(PdfImage.FromFile(Path.Combine(assets, "logo.png")), 100, altText: "Blue oval logo with a yellow square");
    s.AddQrCode("https://www.nuxpdf.com", altText: "QR code that opens the website of NuxPdf");
    s.AddBarcode("NUXPDF-2027-001", altText: "Barcode of the number of this summary");

    s.AddHeading("Spans and borders", 2);
    var t = s.AddTable();
    t.Border = null;
    t.AddColumn(110); t.AddColumn(); t.AddColumn(80, TextAlignment.Right); t.AddColumn(80, TextAlignment.Right);
    var line = new PdfPen(PdfColor.DarkGray, 0.75);
    var head = t.AddHeaderRow("College", "Program", "Fall", "Spring");
    foreach (var c in head.Cells) c.Borders = new Borders { Bottom = new PdfPen(PdfColor.Black, 1.5) };
    string[][] data = { new[] { "Science", "Biology", "412", "398" }, new[] { "", "Chemistry", "187", "175" }, new[] { "", "Physics", "96", "101" },
                        new[] { "Education", "Elementary", "530", "512" }, new[] { "", "Secondary", "244", "239" } };
    for (int i = 0; i < data.Length; i++)
    {
        var row = t.AddRow();
        if (data[i][0].Length > 0)
        {
            var group = row.AddCell(data[i][0], rowSpan: i == 0 ? 3 : 2);
            group.VerticalAlignment = VerticalAlignment.Center;
            group.TextStyle.Bold = true;
            group.Background = PdfColor.FromGray(0.94);
            group.Borders = Borders.Horizontal(line);
        }
        for (int c = 1; c < 4; c++) row.AddCell(data[i][c]).Borders = new Borders { Bottom = new PdfPen(PdfColor.LightGray, 0.5) };
    }

    s.AddHeading("Rows that continue on the next page", 2);
    var notes = s.AddTable();
    notes.AllowRowsToSplit = true;
    notes.AddColumn(90); notes.AddColumn();
    notes.AddHeaderRow("Topic", "Notes");
    for (int i = 1; i <= 4; i++)
    {
        var row = notes.AddRow("Topic " + i);
        var cell = row.AddCell();
        for (int k = 1; k <= 6; k++)
            cell.AddParagraph($"Note {i}.{k}: Lorem ipsum dolor sit amet, consectetur adipiscing elit, sed do eiusmod tempor incididunt ut labore et dolore magna aliqua. Ut enim ad minim veniam, quis nostrud exercitation ullamco laboris.").SpaceAfter = 4;
    }

    var fees = s.AddHeading("Fee schedule", 2);
    fees.Anchor = "fees";
    var serif = new PdfFontFamily(PdfFontFace.FromFile(Path.Combine(assets, "lmroman10-regular.otf")));
    s.AddParagraph("This paragraph is set in an OpenType font with CFF outlines (Latin Modern Roman). AVATAR, To, Wave.").TextStyle = new TextStyle { Font = serif, FontSize = 12 };
    s.AddHeading("Details", 3);
    for (int i = 0; i < 9; i++)
        s.AddParagraph("Widow and orphan control keeps at least two lines of a paragraph together on either side of a page break. " +
                       "Lorem ipsum dolor sit amet, consectetur adipiscing elit, sed do eiusmod tempor incididunt ut labore et dolore magna aliqua. " +
                       "Ut enim ad minim veniam, quis nostrud exercitation ullamco laboris nisi ut aliquip ex ea commodo consequat.").Alignment = TextAlignment.Justify;

    s.AddHeading("Borders around a paragraph", 3);
    var boxed = s.AddParagraph("A paragraph can have a line on any of its sides, each with a pen of its own. This one has the same pen on all four " +
                               "and six points of padding, so its text is wrapped inside the box.");
    boxed.Borders = Borders.All(new PdfPen(PdfColor.DarkGray, 0.75)); boxed.Padding = 6; boxed.SpaceAfter = 12;
    // A long paragraph with a bar on its left: where it continues on the next page, the bar is on both pages.
    var barred = s.AddParagraph(string.Join(" ", Enumerable.Repeat("A bar beside the text marks all of this paragraph, on every page it is on.", 60)));
    barred.Borders = new Borders { Left = new PdfPen(PdfColor.FromRgb(0, 104, 71), 3) }; barred.Padding = 8; barred.SpaceAfter = 36;
    var signature = s.AddParagraph("Signature");
    signature.Borders = new Borders { Top = PdfPen.Black(0.75) }; signature.Padding = 2; signature.RightIndent = 250;

    doc.Save(Path.Combine(output, "5-structured.pdf"));
    doc.SaveRtf(Path.Combine(output, "5-structured.rtf"));

    var locked = doc.Render();
    locked.Security.Encrypt(userPassword: "", ownerPassword: "owner", PdfPermissions.Print | PdfPermissions.ExtractForAccessibility);
    locked.Save(Path.Combine(output, "6-protected.pdf"));
}

// 7. Flatten a filled form ---------------------------------------------------------------------
{
    var doc = PdfDocument.Open(Path.Combine(assets, "form.pdf"));
    doc.Form["name"].SetValue("Flattened value");
    doc.Form["agree"].SetChecked(true);
    doc.Form["color"].SetValue("red");
    doc.Form.Flatten();
    doc.Save(Path.Combine(output, "7-flattened.pdf"));
}
// 8. Positioned frames, exact line spacing, superscripts, exact-size printing --------------------
{
    var doc = new Document { Title = "Frames and labels", PrintScaling = false, PageSetup = new PageSetup { Margins = new Margins(36) } };
    var green = PdfColor.FromRgb(0, 104, 71);
    var s = doc.AddSection();

    // A form header assembled from boxes at fixed positions, the way pre-printed forms are laid out.
    var title = s.AddTextFrame(162, 108, 225);
    title.VerticalReference = FrameReference.Page;
    var tt = title.AddTable();
    tt.Border = null;
    foreach (var text in new[] { "Registration Form", "Fall 2027" })
    {
        var para = tt.AddRow()[0].AddParagraph(text);
        para.Alignment = TextAlignment.Center; para.SpaceAfter = 0;
        para.TextStyle = new TextStyle { Bold = true, FontSize = 14, Color = green };
    }
    var box = s.AddTextFrame(36, 72, 135);
    box.VerticalReference = FrameReference.Page;
    box.Border = new PdfPen(PdfColor.Gray, 0.75); box.Background = PdfColor.FromGray(0.95); box.Padding = 6;
    box.AddParagraph("Office use only").TextStyle.Bold = true;
    box.AddParagraph("Received: ________").SpaceAfter = 0;
    var corner = s.AddTextFrame(430, 36, 110);
    corner.HorizontalReference = FrameReference.Page; corner.VerticalReference = FrameReference.Page;
    corner.AddParagraph("Page corner, measured from the page edges").TextStyle = new TextStyle { FontSize = 8, Italic = true };

    s.AddSpacer(130);
    var body = s.AddParagraph("The frames above take no room in the flow, so this paragraph is placed by a spacer. Due on the 1");
    body.AddText("st", new TextStyle { Superscript = true }).AddText(" and 22").AddText("nd", new TextStyle { Superscript = true })
        .AddText(" of the month. Water is H").AddText("2", new TextStyle { Subscript = true }).AddText("O; area is in m").AddText("2", new TextStyle { Superscript = true }).AddText(".");

    // Address labels: three across, every line on an exact pitch so nothing drifts down the sheet.
    s.AddHeading("Labels with exact line pitch", 3);
    var labels = s.AddTable();
    labels.Border = new PdfPen(PdfColor.FromGray(0.8), 0.25); labels.CellPadding = 6;
    for (int c = 0; c < 3; c++) labels.AddColumn(180);
    for (int r = 0; r < 4; r++)
    {
        var row = labels.AddRow();
        row.MinHeight = 72;
        for (int c = 0; c < 3; c++)
        {
            var cell = row[c];
            var name = cell.AddParagraph($"Recipient {r * 3 + c + 1}");
            name.TextStyle = new TextStyle { Bold = true, FontSize = 11 }; name.LineHeight = 14; name.SpaceAfter = 0;
            var addr = cell.AddParagraph("100 Example Street\nSpringfield, PA 16000");
            addr.TextStyle.FontSize = 10; addr.LineHeight = 12; addr.SpaceAfter = 0;
        }
    }

    // A grid to fill in by hand: every row is exactly 20 points high, so its lines are in the same place whatever
    // is in the cells. The second name has two lines; it is cut off at its cell, and the document says so.
    s.AddHeading("A grid with rows of an exact height", 3);
    var grid = s.AddTable();
    grid.AddColumn(30, TextAlignment.Right); grid.AddColumn(); grid.AddColumn(160);
    grid.AddHeaderRow("#", "Name", "Signature").Height = 20;
    string[] names = { "Ada Lovelace", "Grace Hopper\nUnited States Navy", "", "", "" };
    for (int r = 0; r < names.Length; r++) grid.AddRow((r + 1).ToString(), names[r]).Height = 20;

    doc.Save(Path.Combine(output, "8-frames-labels.pdf"));
    foreach (var warning in doc.Warnings) Console.WriteLine("8-frames-labels.pdf: " + warning.Message);
    doc.SaveRtf(Path.Combine(output, "8-frames-labels.rtf"));
}

// 9 to 13. Reference documents ----------------------------------------------------------------
// Documents of the kinds that applications make: sheets of labels, a report, a page to sign, a fixed-width
// listing and a filled-in form. Their builders are the files of samples/Reference, which this project compiles
// as they are. The tests build the same documents and check where everything is on the paper.
{
    var references = new (string File, Document Doc)[]
    {
        ("9-mailing-labels.pdf", MailingLabels.Build()),
        ("10-directory-report.pdf", DirectoryReport.Build(Path.Combine(assets, "logo.png"))),
        ("11-signature-page.pdf", SignaturePage.Build()),
        ("12-score-listing.pdf", ScoreListing.Build()),
        ("13-filled-form.pdf", FilledForm.Build()),
    };
    foreach (var (file, doc) in references)
    {
        doc.Save(Path.Combine(output, file));
        // One address of the labels is too long for its label on purpose, and the document says so.
        foreach (var warning in doc.Warnings) Console.WriteLine(file + ": " + warning.Message);
    }
}

// 14 and 15. Merged files ---------------------------------------------------------------------
// The two ways applications merge: their own output, built in parallel, and files that people uploaded. Their
// builders are in samples/Reference too.
{
    BulkForms.Build(File.ReadAllBytes(Path.Combine(assets, "form.pdf"))).Save(Path.Combine(output, "14-bulk-forms.pdf"));

    // The files are of three versions of PDF, and the last is protected.
    UploadPackage.Upload Upload(string file, string password = "") => new(file, File.ReadAllBytes(Path.Combine(assets, file)), password);
    UploadPackage.Save(
        new[] { Upload("form.pdf"), Upload("form-objstm.pdf"), Upload("enc-aes256.pdf", "owner") },
        Path.Combine(output, "15-upload-package.pdf"));
    // Without its password the last one stops the package, and the error names it.
    try { UploadPackage.Save(new[] { Upload("form.pdf"), Upload("enc-aes256.pdf") }, Path.Combine(output, "not-written.pdf")); }
    catch (UploadPackage.UploadException e) { Console.WriteLine("Refused as it should be: " + e.Message); }
}

// 16. A form to fill in on screen -------------------------------------------------------------
{
    var doc = new Document { Title = "Application for membership", Language = "en-US" };
    var section = doc.AddSection();
    // One object on every page is one field that shows on each.
    section.Header.AddParagraph("Member number: ").AddField(new TextField("number") { Width = 80, MaxLength = 8 });
    section.AddHeading("Application for membership");
    section.AddTextField("name", "Name *").IsRequired = true;
    section.AddTextField("address", "Address").Lines = 3;
    section.AddDropDown("country", ["France", "Ireland", "Spain"], "Country").Value = "Ireland";
    section.AddParagraph("Membership:  ")
        .AddRadioButton("kind", "single", isChecked: true).AddText("Single   ")
        .AddRadioButton("kind", "family").AddText("Family");
    var table = section.AddTable();
    table.AddColumn();
    table.AddColumn(160);
    table.AddHeaderRow("Question", "Answer");
    table.AddRow("Can you swim?").AddCell().Add(new TextField("swim") { Description = "Can you swim?" });
    section.AddPageBreak();
    section.AddCheckBox("rules", "I have read the rules of the club. *").IsRequired = true;
    doc.Save(Path.Combine(output, "16-form-to-fill-in.pdf"));
    doc.SaveRtf(Path.Combine(output, "16-form-to-fill-in.rtf"));
    foreach (var warning in doc.Warnings) Console.WriteLine("16-form-to-fill-in.pdf: " + warning.Message);
}

// 17 and 18. PDF/UA ---------------------------------------------------------------------------
// Saved as PDF/UA-1 and PDF/A-2u at once: CI has veraPDF hold it to both, here and in the folder for PDF/A. And signed, with a box and in a field that was made for it.
{
    var doc = new Document { Title = "Annual report", Language = "en-GB", PdfUA = PdfUALevel.UA1, PdfA = PdfALevel.A2u };
    var section = doc.AddSection();
    section.Header.AddParagraph("Annual report, ").AddLink("example.org", "https://example.org/");
    section.Footer.AddParagraph("Page ").AddPageNumber().AddText(" of ").AddPageCount();
    section.AddHeading("Annual report");
    section.AddTableOfContents();
    section.AddHeading("Members", level: 2);
    section.AddParagraph("The club has ").AddBold("412 members").AddText(".").AddFootnote("On the last day of the year.")
        .AddText(" More is on ").AddLink("the website", "https://example.org/").AddText(".");
    section.AddBullet("Adults");
    section.AddBullet("Children and young people");
    section.AddImage(PdfImage.FromFile(Path.Combine(assets, "photo.jpg")), 120, altText: "Colors that run from green to red and purple");
    section.AddImage(PdfImage.FromFile(Path.Combine(assets, "logo.png")), 60, altText: "");   // decoration
    section.AddBarChart("Members by year", new[] { (Year: 2025, Count: 390), (Year: 2026, Count: 412) }, one => one.Year, one => one.Count);
    section.AddQrCode("https://example.org/", 80);
    var side = section.AddSideBySide();
    foreach (string who in new[] { "Office", "Workshop" })
    {
        var box = side.AddBox();
        (box.Padding, box.Border, box.Background) = (8, PdfPen.Black(0.5), PdfColor.FromGray(0.95));
        if (who == "Office") (box.CornerRadius, box.BackgroundEnd) = (12, PdfColor.FromRgb(200, 220, 240));
        box.AddHeading(who, level: 3);
        for (int i = 1; i <= (who == "Office" ? 45 : 4); i++) box.AddParagraph($"{who}, line {i}, from the first box to the next");
    }
    var table = section.AddTable();
    table.AddColumn();
    table.AddColumn(80, TextAlignment.Right);
    table.AddHeaderRow("Month", "Income");
    for (int i = 1; i <= 60; i++) table.AddRow($"Month {i}", $"{i * 10}.00");
    table.AddRow().AddCell("Joined over both columns").ColumnSpan = 2;
    section.AddHeading("Order the printed report", level: 2);
    section.AddTextField("name", "Name");
    section.AddCheckBox("post", "By post");
    section.AddDropDown("country", ["France", "Ireland"], "Country");
    section.AddParagraph("Copies:  ").AddRadioButton("copies", "one").AddText("One   ").AddRadioButton("copies", "two").AddText("Two");
    foreach (string who in new[] { "member", "office" })
    {
        var place = section.AddSignatureField(who, "Signature of the " + who);
        (place.Width, place.LocksForm) = (240, true);
    }
    byte[] file = doc.ToArray();
    File.WriteAllBytes(Path.Combine(output, "17-accessible.pdf"), file);
    Directory.CreateDirectory(Path.Combine(output, "pdfa"));
    File.WriteAllBytes(Path.Combine(output, "pdfa", "accessible-2u.pdf"), file);

    using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    using var certificate = new CertificateRequest("CN=Anna Example", key, HashAlgorithmName.SHA256).CreateSelfSigned(DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddDays(30));
    byte[] once = new PdfSigner(certificate) { Box = new PdfSignatureBox(0, new PdfRect(330, 738, 210, 40)) }.Sign(file);
    File.WriteAllBytes(Path.Combine(output, "18-accessible-signed.pdf"), new PdfSigner(certificate) { FieldName = "office", Reason = "Received" }.Sign(once));
}

// PDF/A ---------------------------------------------------------------------------------------
// In a folder of their own: CI has veraPDF hold each to the level of PDF/A that the file says it has.
{
    string kept = Path.Combine(output, "pdfa");
    Directory.CreateDirectory(kept);

    // What a flowing document can hold.
    var doc = new Document { Title = "Annual report", Author = "NuxPdf demo", PdfA = PdfALevel.A2u };
    var section = doc.AddSection();
    section.Header.AddParagraph("Annual report").TextStyle = new TextStyle { Color = PdfColor.Gray, FontSize = 9 };
    section.Footer.AddParagraph("Page ").AddPageNumber().AddText(" of ").AddPageCount();
    section.AddHeading("Annual report");
    section.AddParagraph("To be kept for ten years. ").AddBold("Bold, ").AddItalic("italic").AddText(" and a ")
        .AddLink("link", "https://example.org/").AddText(".").AddFootnote("A footnote.");
    section.AddBullet("Ünïcödé, Ελληνικά, Кириллица, €");
    section.AddImage(PdfImage.FromFile(Path.Combine(assets, "logo.png")), 120).AltText = "Logo with a transparent background";
    section.AddImage(PdfImage.FromFile(Path.Combine(assets, "photo.jpg")), 120).AltText = "Photo";
    section.AddQrCode("https://example.org/", 80).AltText = "The address example.org";
    var table = section.AddTable();
    table.AddColumn();
    table.AddColumn(80, TextAlignment.Right);
    table.AddHeaderRow("Item", "Amount");
    for (int i = 1; i <= 60; i++) table.AddRow($"Item {i}", $"{i * 10}.00");
    section.AddTextField("name", "Name").Value = "Ann";
    section.AddCheckBox("agreed", "Agreed").IsChecked = true;
    section.AddDropDown("country", ["France", "Ireland"], "Country").Value = "Ireland";
    section.AddRadioButton("kind", "single", "Single").IsChecked = true;
    doc.Save(Path.Combine(kept, "report-2u.pdf"));

    // What is drawn, with every kind of picture and of font file, a page of another document on a page, attached files and metadata of its own.
    var pdf = new PdfDocument { PdfA = PdfALevel.A3u };
    pdf.Info.Title = "Drawn";
    var g = pdf.AddPage(PageSize.A4).Graphics;
    double y = 40;
    foreach (string font in new[] { "DejaVuSans.ttf", "DejaVuSubset.ttc", "lmroman10-regular.otf" })
        g.DrawString("Drawn text", new PdfFont(PdfFontFace.FromFile(Path.Combine(assets, font)), 12), PdfColor.Black, 40, y += 20);
    foreach (var face in new[] { PdfFontFamily.Tinos.Italic!, PdfFontFamily.Cousine.BoldItalic! })
        g.DrawString("Drawn text", new PdfFont(face, 12), PdfColor.Black, 40, y += 20);
    foreach (string picture in new[] { "logo.png", "logo-palette.png", "logo-gray.png", "photo.jpg", "rgb16-13x9.png", "rgba8-33x17.png", "graykey-13x9.png" })
        g.DrawImage(PdfImage.FromFile(Path.Combine(assets, picture)), 40, y += 60, 50, 50);
    g.SetOpacity(0.3);
    g.DrawEllipse(null, PdfColor.Blue, 60, 60, 300, 500);
    var second = pdf.AddPage(PageSize.A4);
    second.Graphics.DrawPage(doc.Render().Pages[0], 50, 50, 300, 424);
    second.Graphics.DrawBarcode("9521234000013", BarcodeType.Ean13, 380, 60, 120, 60);
    pdf.Pages[0].AddLink(new PdfRect(300, 700, 100, 20), second);
    pdf.Outline.Add("The second page", second);
    pdf.AttachFile("numbers.csv", "item;amount\n1;10\n"u8.ToArray(), "text/csv", PdfAttachmentRelationship.Data, "Numbers", new DateTimeOffset(2027, 1, 13, 9, 30, 0, TimeSpan.Zero));
    pdf.AttachFile("Übersicht.bin", [1, 2, 3]);
    pdf.AddMetadata("urn:example:demo#", "demo", new Dictionary<string, string> { ["Kind"] = "Demo", ["Files"] = "2" });
    pdf.Save(Path.Combine(kept, "drawn-3u.pdf"));

    // An electronic invoice. Its XML is only as much as names the profile, which is all that PDF/A and NuxPdf look at.
    var invoice = new Document { Title = "Invoice 2027-0042", Author = "NuxPdf demo" };
    invoice.AddSection().AddHeading("Invoice 2027-0042");
    var withXml = invoice.Render();
    withXml.AttachInvoice("""
        <rsm:CrossIndustryInvoice xmlns:rsm="urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100" xmlns:ram="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100">
          <rsm:ExchangedDocumentContext><ram:GuidelineSpecifiedDocumentContextParameter><ram:ID>urn:cen.eu:en16931:2017</ram:ID></ram:GuidelineSpecifiedDocumentContextParameter></rsm:ExchangedDocumentContext>
        </rsm:CrossIndustryInvoice>
        """u8.ToArray(), modified: new DateTimeOffset(2027, 1, 13, 9, 30, 0, TimeSpan.Zero));
    withXml.Save(Path.Combine(kept, "invoice-3u.pdf"));
}

// A text in Markdown, with lists in one another, a quotation, code, a table and a picture, as PDF/UA-1.
{
    var doc = new Document { Title = "Handbook of the workshop", Language = "en-GB", PdfUA = PdfUALevel.UA1 };
    var section = doc.AddSection();
    section.AddHeading("Handbook of the workshop");
    section.AddMarkdown("""
        Read this **before your first day**. More is on [the website](https://example.org/) or from <office@example.org>.

        ![Colors that run from green to red and purple](photo)

        # Opening the workshop

        1. Fetch the key from the office.

           It is in the *second* drawer.
        2. Look at the machines:
           - the saw
             1. blade
             2. guard
           - the drill
        3. Write the time into `opened.txt`:

           ```
           08:15  Ann Example
           ```

        - [x] The first-aid box is ~~empty~~ full
        - [ ] The lamp at the door

        > Never work alone.
        >
        > - Two people for the saw
        > - One for everything else

        ### Who is there

        | Day    | Name        | Hours |
        |:-------|:-----------:|------:|
        | Monday | Ann Example |     8 |
        | Friday | Ben Sample  |   6.5 |

        ---

        The end.
        """, headingLevel: 2, images: name => name == "photo" ? PdfImage.FromFile(Path.Combine(assets, "photo.jpg")) : null)
        .OfType<ImageBlock>().Single().Width = 120;
    doc.Save(Path.Combine(output, "19-markdown.pdf"));
    if (doc.Warnings.Count > 0) throw new InvalidOperationException(doc.Warnings[0].Message);
}

// 21. Text in columns, saved as PDF/UA -----------------------------------------------------------
{
    var doc = new Document { Title = "The Garden Letter", Language = "en-GB", PdfUA = PdfUALevel.UA1 };
    var section = doc.AddSection();
    section.Header.AddParagraph("The Garden Letter").Alignment = TextAlignment.Right;
    section.Footer.AddParagraph("Page ").AddPageNumber().AddText(" of ").AddPageCount();
    section.AddHeading("The Garden Letter");
    section.AddTableOfContents();
    var columns = section.AddColumns(2);
    (columns.Gap, columns.Line) = (24, new PdfPen(PdfColor.LightGray, 0.75));
    for (int i = 1; i <= 8; i++)
    {
        columns.AddHeading($"Bed {i}", 2);
        var text = columns.AddParagraph("The bed along the wall has been dug over twice. Members water their own rows and leave the hose rolled up by the door. " +
            "The compost needs turning every second week, so please write your name on the list in the shed. This is on page ").AddPageNumber().AddText(".");
        if (i % 3 == 0) text.AddFootnote("Measured on the first of June.");
    }
    columns.AddImage(PdfImage.FromFile(Path.Combine(assets, "logo.png")), 120, "The logo of the garden");
    columns.AddColumnBreak();
    columns.AddBullet("Turn off the pump.");
    columns.AddBullet("Lock the gate.");
    section.AddHeading("Plants for sale");
    var plants = section.AddColumns(3).AddTable();
    plants.AddColumn();
    plants.AddColumn(50);
    plants.AddHeaderRow("Plant", "Euros");
    for (int i = 1; i <= 100; i++) plants.AddRow($"Plant {i}", $"{1 + i % 7}.50");
    doc.Save(Path.Combine(output, "21-text-in-columns.pdf"));
}

// 22. An invoice that a banking app can pay, saved as PDF/UA --------------------------------------
{
    var doc = new Document { Title = "Invoice 2027-0042", Language = "en-GB", PdfUA = PdfUALevel.UA1, PageSetup = new PageSetup { Size = PageSize.A4 } };
    var section = doc.AddSection();
    section.AddHeading("Invoice 2027-0042");
    var pay = section.AddSideBySide();
    pay.AddBox(120).AddQrCode(PaymentCode.Sepa("Example Räder GmbH", "DE89370400440532013000", 1249.50m, reference: PaymentCode.CreditorReference("20270042")), altText: "QR code for the bank transfer");
    pay.AddBox().AddParagraph("To: Example Räder GmbH\nIBAN: DE89 3704 0044 0532 0130 00\nAmount: EUR 1,249.50\nReference: RF39 2027 0042");
    doc.Save(Path.Combine(output, "22-payment-code.pdf"));
    if (doc.Warnings.Count > 0) throw new InvalidOperationException(doc.Warnings[0].Message);
}

// 23. Labels for goods in trade, with GS1 content, saved as PDF/UA and PDF/A -------------------------
{
    // Invented numbers, of the range that GS1 keeps for examples.
    var doc = new Document { Title = "Labels for goods", Language = "en-GB", PdfUA = PdfUALevel.UA1, PdfA = PdfALevel.A2u, PrintScaling = false };
    var pallet = doc.AddSection();
    pallet.PageSetup = new PageSetup { Size = new PageSize(PdfUnit.Mm(148), PdfUnit.Mm(210)), Margins = new Margins(PdfUnit.Mm(6)) };
    pallet.AddHeading("Example Foods Ltd");
    pallet.AddParagraph("40 cartons of oat biscuits, best before 31 December 2027");
    pallet.AddBarcode("(02)09521234000129(15)271231(37)40", BarcodeType.Gs1_128, altText: "Barcode of the product, its date and the number of cartons");
    pallet.AddBarcode("(00)395212340000004173", BarcodeType.Gs1_128, altText: "Barcode of the number of the pallet");
    pallet.AddQrCode("(01)09521234000129(17)271231(10)A1234", altText: "QR code of the product, its date and its lot", gs1: true);

    var medicine = doc.AddSection();
    medicine.PageSetup = new PageSetup { Size = new PageSize(PdfUnit.Mm(105), PdfUnit.Mm(60)), Margins = new Margins(PdfUnit.Mm(6)) };
    medicine.AddHeading("Exampril 10 mg");
    var facts = medicine.AddTable();
    facts.Border = null;
    facts.AddColumn(PdfUnit.Mm(20));
    facts.AddColumn();
    var row = facts.AddRow();
    row[0].AddDataMatrix("(01)09521234003458(21)K7M2Q9X4T1(17)271231(10)B2217", altText: "Code with the product, serial number, expiry date and lot", gs1: true);
    row[1].AddParagraph("PC 09521234003458\nSN K7M2Q9X4T1\nEXP 12.2027\nLOT B2217");

    var part = doc.AddSection();
    part.PageSetup = new PageSetup { Size = new PageSize(PdfUnit.Mm(70), PdfUnit.Mm(45)), Margins = new Margins(PdfUnit.Mm(4)) };
    part.AddHeading("Bearing 6204");
    part.AddDataMatrix("BRG-6204-2RS/0815", altText: "Code of the bearing");
    part.AddDataMatrix("BRG-6204-2RS/0815", altText: "Code of the bearing, low and wide", rectangular: true);
    byte[] labels = doc.ToArray();
    File.WriteAllBytes(Path.Combine(output, "23-trade-labels.pdf"), labels);
    File.WriteAllBytes(Path.Combine(output, "pdfa", "trade-labels-2u.pdf"), labels);
}
Console.WriteLine("done");
