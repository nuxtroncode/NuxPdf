// A form field cannot be made with the methods of NuxPdf, so the form is put together from the objects of the file.
#pragma warning disable NUXPDF001
using System.Globalization;
using System.Text;
using System.Text.Json;
using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Objects;

/// <summary>The task "existing-update": the file it starts from, and what is to be made of it.</summary>
static class ExistingUpdateAnswer
{
    static readonly PdfFont Heading = new(PdfFontFamily.Arimo.Bold, 20), Text = new(PdfFontFamily.Arimo.Regular, 11);

    /// <summary>Six pages, the fifth in landscape, with bookmarks on two levels, links, a picture and a form on the second.</summary>
    public static void Input(string path, string picture)
    {
        var pdf = new PdfDocument();
        pdf.Info.Title = "Membership of the Harbour Rowing Club";
        pdf.Info.Author = "Harbour Rowing Club";
        pdf.Language = "en-GB";
        (string Heading, string Text)[] texts =
        [
            ("Welcome", "This file has everything a new member needs. The fees are on page 3 and the rules of the boathouse on page 5."),
            ("Application form", "Fill in the form and send it back to the office, by post or by mail."),
            ("Fees 2027", "Single 14.00 a month. Family 24.50 a month. The fee is due on the first of the month."),
            ("Fees 2026", "Single 13.00 a month. Family 22.50 a month. These were the fees of last year."),
            ("Boathouse rules", "Boats are cleaned before they go back to their racks. The last to leave locks the gate. In winter nobody rows alone."),
            ("Contact", "The office is open on Tuesday and Thursday from 17:00 to 19:00."),
        ];
        for (int n = 0; n < texts.Length; n++)
        {
            var g = pdf.AddPage(n == 4 ? PageSize.A4.Landscape() : PageSize.A4).Graphics;
            g.DrawString(texts[n].Heading, Heading, PdfColor.FromHex("#1F3A5F"), 60, 100);
            g.DrawText(texts[n].Text, Text, PdfColor.Black, new PdfRect(60, 120, 400, 80));
            g.DrawString($"Harbour Rowing Club, sheet {(char)('A' + n)}", Text, PdfColor.Gray, 60, pdf.Pages[n].Height - 40);
        }
        pdf.Pages[5].Graphics.DrawImage(PdfImage.FromFile(picture), 60, 220, 120);
        pdf.Pages[0].AddLink(new PdfRect(60, 118, 400, 14), pdf.Pages[2]);
        pdf.Pages[0].AddLink(new PdfRect(60, 134, 400, 14), pdf.Pages[4]);
        pdf.Pages[5].AddLink(new PdfRect(60, 118, 400, 14), "https://example.com/club");

        pdf.Outline.Add("Welcome", pdf.Pages[0]);
        var application = pdf.Outline.Add("Application form", pdf.Pages[1]);
        application.Add("Payment", pdf.Pages[1], 380);
        pdf.Outline.Add("Fees 2027", pdf.Pages[2]);
        pdf.Outline.Add("Fees 2026", pdf.Pages[3]);
        pdf.Outline.Add("Boathouse rules", pdf.Pages[4]).Add("In winter", pdf.Pages[4], 140);
        pdf.Outline.Add("Contact", pdf.Pages[5]);
        Form(pdf, pdf.Pages[1]);
        pdf.Save(path);
    }

    static void Form(PdfDocument pdf, PdfPage page)
    {
        PdfArray fields = [], widgets = [];
        var ink = PdfString.FromText("/Helv 11 Tf 0 g");
        PdfDictionary Widget(double left, double top, double width) => new()
        {
            ["Type"] = new PdfName("Annot"), ["Subtype"] = new PdfName("Widget"), ["F"] = new PdfNumber(4),
            ["Rect"] = new PdfArray(left, page.Height - top - 18, left + width, page.Height - top),
        };
        void Label(string label, double x, double top) => page.Graphics.DrawString(label, Text, PdfColor.Black, x, top + 13);
        void Box(double left, double top, double width) => page.Graphics.DrawRectangle(new PdfPen(PdfColor.Gray, 0.5), null, left, top, width, 18);

        (string Name, string Label, string? Value)[] texts =
        [
            ("applicant.full_name", "Full name", null), ("applicant.birth", "Date of birth", null), ("applicant.street", "Street and number", null),
            ("applicant.town", "Town", null), ("contact.email", "E-mail", null), ("membership.no", "Membership no.", null),
            ("membership.fee", "Fee a month", null), ("office.remarks", "For the office", "Desk 3, received by post"),
        ];
        double top = 200;
        var above = new Dictionary<string, PdfRef>();
        foreach (var (name, label, value) in texts)
        {
            Label(label, 60, top);
            Box(200, top, 260);
            string[] parts = name.Split('.');
            if (!above.TryGetValue(parts[0], out var parent))
            {
                above[parts[0]] = parent = new PdfRef(new PdfDictionary { ["T"] = PdfString.FromText(parts[0]), ["Kids"] = new PdfArray() });
                fields.Add(parent);
            }
            var widget = Widget(200, top, 260);
            (widget["FT"], widget["T"], widget["DA"], widget["Parent"]) = (new PdfName("Tx"), PdfString.FromText(parts[1]), ink, parent);
            var field = new PdfRef(widget);
            ((PdfDictionary)parent.Value).GetArray("Kids")!.Add(field);
            widgets.Add(field);
            top += 26;
        }

        // The marks: a cross for a button that is on, nothing for one that is off.
        PdfRef Mark(string operators)
        {
            var look = PdfStream.Create(Encoding.ASCII.GetBytes(operators));
            (look.Dictionary["Type"], look.Dictionary["Subtype"], look.Dictionary["BBox"]) = (new PdfName("XObject"), new PdfName("Form"), new PdfArray(0, 0, 18, 18));
            return new PdfRef(look);
        }
        PdfRef on = Mark("3 w 3 3 m 15 15 l 3 15 m 15 3 l S"), off = Mark("q Q");
        PdfDictionary Button(double left, string state)
        {
            Box(left, top, 18);
            var button = Widget(left, top, 18);
            button["AS"] = new PdfName("Off");
            button["AP"] = new PdfDictionary { ["N"] = new PdfDictionary { [state] = on, ["Off"] = off } };
            return button;
        }
        Label("Plan", 60, top);
        var kids = new PdfArray();
        var plan = new PdfRef(new PdfDictionary { ["FT"] = new PdfName("Btn"), ["Ff"] = new PdfNumber(1 << 15 | 1 << 14), ["T"] = PdfString.FromText("plan"), ["V"] = new PdfName("Off"), ["Kids"] = kids });
        foreach (var (state, left) in new[] { ("single", 200.0), ("family", 300.0) })
        {
            var button = Button(left, state);
            button["Parent"] = plan;
            Label(state == "single" ? "Single" : "Family", left + 24, top);
            kids.Add(new PdfRef(button));
            widgets.Add(kids.Items[^1]);
        }
        fields.Add(plan);
        top += 26;
        Label("Send me the newsletter", 60, top);
        var news = Button(200, "Yes");
        (news["FT"], news["T"], news["V"]) = (new PdfName("Btn"), PdfString.FromText("newsletter"), new PdfName("Off"));
        fields.Add(new PdfRef(news));
        widgets.Add(fields.Items[^1]);

        page.Dictionary["Annots"] = widgets;
        var font = new PdfRef(new PdfDictionary { ["Type"] = new PdfName("Font"), ["Subtype"] = new PdfName("Type1"), ["BaseFont"] = new PdfName("Helvetica"), ["Encoding"] = new PdfName("WinAnsiEncoding") });
        pdf.Catalog["AcroForm"] = new PdfRef(new PdfDictionary { ["Fields"] = fields, ["DA"] = ink, ["DR"] = new PdfDictionary { ["Font"] = new PdfDictionary { ["Helv"] = font } } });
        pdf.Form!["office.remarks"].SetValue(texts[^1].Value!);
    }

    /// <param name="is">Whether to make the mistake of this name.</param>
    public static void Write(string input, string json, string path, Func<string, bool> @is)
    {
        var member = JsonDocument.Parse(File.ReadAllText(json)).RootElement;
        string Of(params string[] names) => names.Aggregate(member, (at, name) => at.GetProperty(name)).ToString();
        decimal fee = decimal.Parse(Of("subscription", "perMonth"), CultureInfo.InvariantCulture);
        string Money(decimal amount) => amount.ToString("0.00", CultureInfo.InvariantCulture);

        var pdf = PdfDocument.Open(input);
        var form = pdf.Form!;
        form["applicant.full_name"].SetValue(@is("first-name-only") ? Of("person", "first") : $"{Of("person", "first")} {Of("person", "last")}");
        var born = DateOnly.Parse(Of("person", "birthday"), CultureInfo.InvariantCulture);
        form["applicant.birth"].SetValue(@is("date-as-in-the-json") ? Of("person", "birthday") : born.ToString("d MMMM yyyy", CultureInfo.InvariantCulture));
        form["applicant.street"].SetValue(Of("address", "line1"));
        form["applicant.town"].SetValue($"{Of("address", "zip")} {Of("address", "city")}");
        form["contact.email"].SetValue(Of("mail"));
        form["membership.no"].SetValue(Of("id"));
        form["membership.fee"].SetValue(Money(fee));
        if (!@is("plan-not-chosen")) form["plan"].SetValue(Of("subscription", "kind").ToLowerInvariant());
        if (!@is("newsletter-not-ticked")) form["newsletter"].SetChecked(member.GetProperty("newsletter").GetBoolean());
        if (@is("remarks-emptied")) form["office.remarks"].SetValue("");
        if (@is("fields-read-only")) foreach (var widget in pdf.Pages[1].Dictionary.GetArray("Annots")!) ((PdfDictionary)widget.Resolve()).Set("Ff", 1L);
        if (@is("value-not-shown"))
        {
            // The field holds the name, and the page goes on showing another.
            var field = pdf.Pages[1].Dictionary.GetArray("Annots")!.Select(one => (PdfDictionary)one.Resolve()).First(one => one.GetText("T") == "full_name");
            string name = form["applicant.full_name"].Value!;
            form["applicant.full_name"].SetValue("Name");
            var look = field["AP"];
            form["applicant.full_name"].SetValue(name);
            field["AP"] = look;
        }
        if (@is("tick-not-shown")) pdf.Pages[1].Dictionary.GetArray("Annots")!.Select(one => (PdfDictionary)one.Resolve()).First(one => one.GetText("T") == "newsletter").Set("AS", "Off");
        if (@is("no-longer-a-form")) form.Flatten();

        if (@is("counted-after-the-removal")) pdf.RemovePage(3);
        const string text = "Approved 24 March 2027";
        foreach (int n in @is("one-stamp-missing") ? new[] { 0, 2 } : @is("stamped-everywhere") ? [0, 1, 2, 4] : [0, 2, 4])
        {
            using var layer = pdf.Pages[n].CreateGraphics(PdfContentLayer.Over);
            double right = (@is("one-width-for-all") ? 595 : pdf.Pages[n].Width) - 36;
            if (@is("right-in-another-way"))
            {
                layer.DrawText(text, new PdfFont(PdfFontFamily.Tinos.Bold, 15), PdfColor.FromHex("#117733"), new PdfRect(right - 250, 36, 250, 30), TextAlignment.Right);
                continue;
            }
            layer.DrawString(text, Text, PdfColor.Red, right - layer.MeasureString(text, Text).Width, @is("stamped-too-low") ? 90 : 46);
        }
        if (@is("drawn-over")) pdf.Pages[2].Graphics.DrawRectangle(null, PdfColor.White, 60, 126, 400, 3);
        if (@is("another-page-removed")) pdf.RemovePage(4);
        else if (!@is("page-not-removed") && !@is("counted-after-the-removal")) pdf.RemovePage(3);
        if (@is("a-page-widened")) pdf.Pages[3].Size = new PageSize(900, 595);
        if (@is("a-page-made-anew"))
        {
            pdf.RemovePage(4);
            var g = pdf.AddPage(PageSize.A4).Graphics;
            g.DrawString("Contact", Heading, PdfColor.FromHex("#1F3A5F"), 60, 100);
            g.DrawString("The office is open on Tuesday and Thursday from 17:00 to 19:00.", Text, PdfColor.Black, 60, 150);
        }
        if (@is("language-lost")) pdf.Language = "de";
        if (@is("title-lost")) pdf.Info.Title = "Summary";
        if (@is("links-lost")) pdf.Pages[0].Dictionary.Remove("Annots");

        var doc = new Document { Title = "Summary", PageSetup = new PageSetup { Size = @is("letter") ? PageSize.Letter : PageSize.A4 } };
        var section = doc.AddSection();
        section.AddHeading(@is("other-heading") ? "Overview" : "Summary");
        var table = section.AddTable();
        table.AddColumn();
        table.AddColumn();
        table.AddHeaderRow("Item", @is("column-not-named") ? "" : "Value");
        if (@is("rows-in-another-order")) table.AddRow("Plan", Of("subscription", "kind"));
        table.AddRow("Member number", Of("id"));
        if (!@is("rows-in-another-order")) table.AddRow("Plan", Of("subscription", "kind"));
        if (@is("values-in-no-column")) foreach (var row in table.Rows) ((Paragraph)row[1].Blocks[0]).LeftIndent = table.Rows.IndexOf(row) * 9;
        table.AddRow("Monthly fee", Money(fee));
        table.AddRow("Yearly fee", @is("yearly-fee-wrong") ? Money(fee * 10) : Money(fee * 12));
        if (@is("no-new-page")) { pdf.Save(path); return; }
        PdfPage added;
        if (@is("right-in-another-way"))
        {
            // Drawn on an empty page, with the values at the right.
            added = pdf.AddPage(PageSize.A4);
            added.Graphics.DrawString("Summary", Heading, PdfColor.Black, 200, 90);
            string[][] rows = [["Item", "Value"], ["Member number", Of("id")], ["Plan", Of("subscription", "kind")], ["Monthly fee", Money(fee)], ["Yearly fee", Money(fee * 12)]];
            for (int n = 0; n < rows.Length; n++)
            {
                added.Graphics.DrawString(rows[n][0], Text, PdfColor.Black, 60, 130 + n * 16);
                added.Graphics.DrawString(rows[n][1], Text, PdfColor.Black, 400 - added.Graphics.MeasureString(rows[n][1], Text).Width, 130 + n * 16);
                added.Graphics.DrawLine(new PdfPen(PdfColor.Gray, 0.5), 60, 134 + n * 16, 400, 134 + n * 16);
            }
        }
        else added = pdf.ImportPages(doc.Render())[0];
        if (!@is("no-new-bookmark")) pdf.Outline.Add("Summary", @is("bookmark-to-page-1") ? pdf.Pages[0] : added);
        if (@is("new-page-first")) pdf.MovePage(pdf.Pages.Count - 1, 0);
        if (@is("pages-made-anew"))
        {
            var copy = PdfDocument.Merge(pdf);
            copy.Info.Title = pdf.Info.Title;
            copy.Info.Author = pdf.Info.Author;
            pdf = copy;
        }
        pdf.Save(path);
    }
}
