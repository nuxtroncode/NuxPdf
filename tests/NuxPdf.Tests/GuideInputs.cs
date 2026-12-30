using System.Text;
using NuxPdf;
using NuxPdf.Layout;
using static TestSupport;

/// <summary>
/// The files that the samples of the guide open. What the samples make of them is shown on the website, so they look
/// like papers of a small company: an invented one, with invented people and places. The pictures in tests/assets/guide
/// are drawn and computed for this: logo.png is svg/logo.svg, harbour.jpg is no photo of a place, and chart.png is a chart of NuxPdf.
/// </summary>
internal static class GuideInputs
{
    private static readonly PdfColor Blue = PdfColor.FromHex("#0B3C5D"), Teal = PdfColor.FromHex("#0A7D8C"), Pale = PdfColor.FromHex("#E6F1F2");

    public static string Picture(string name) => Asset(Path.Combine("guide", name));

    private static Document Paper(string title, string language = "en-US")
    {
        var doc = new Document { Title = title, Language = language, Author = "Tillerby Traders" };
        doc.Styles.Heading1.Color = Blue;
        doc.Styles.Heading2.Color = Teal;
        return doc;
    }

    /// <summary>Beneath each page: its name and number, by which the tests know it again.</summary>
    private static void Footer(Section section, string name)
    {
        var line = section.Footer.AddParagraph($"{name}, page ").AddPageNumber();
        line.TextStyle = new TextStyle { FontSize = 8, Color = PdfColor.Gray };
        line.Alignment = TextAlignment.Center;
    }

    private static Table Lines(Section section, params string[] header)
    {
        var table = section.AddTable();
        table.Border = null;
        table.RowBorder = new PdfPen(PdfColor.LightGray, 0.5);
        table.CellPadding = 5;
        for (int i = 0; i < header.Length; i++) table.AddColumn(i == 0 ? null : 90, i == 0 ? TextAlignment.Left : TextAlignment.Right);
        var row = table.AddHeaderRow(header);
        row.Background = Blue;
        row.TextStyle = new TextStyle { Bold = true, Color = PdfColor.White };
        return table;
    }

    /// <summary>a.pdf: a report of three pages.</summary>
    public static PdfDocument Report()
    {
        var doc = Paper("Harbour report 2026");
        var section = doc.AddSection();
        Footer(section, "Harbour report");
        section.AddHeading("Harbour report 2026");
        section.AddParagraph("The year was a good one. More boats called than in any year before, the new pontoon was ready in May, and the shop sold more than it had planned. This report says what was done, what it cost, and what comes next.");
        section.AddImage(PdfImage.FromFile(Picture("harbour.jpg")), width: 468, altText: "The harbour at sunrise");
        section.AddHeading("In short", level: 2);
        foreach (string point in new[] { "4,812 boats called, 9% more than the year before.", "The new pontoon has room for 24 boats.", "The shop is open on Sundays too, from April to October." }) section.AddBullet(point);

        section.AddPageBreak();
        section.AddHeading("Visitors and income");
        section.AddParagraph("Most visitors come between May and September. The warm autumn brought some of them back in October.");
        section.AddBarChart("Boats in each month", new[] { ("Jan", 96), ("Feb", 104), ("Mar", 188), ("Apr", 342), ("May", 561), ("Jun", 688), ("Jul", 802), ("Aug", 779), ("Sep", 604), ("Oct", 397), ("Nov", 148), ("Dec", 103) }, month => month.Item1, month => month.Item2);
        var income = Lines(section, "Income, in dollars", "2025", "2026");
        income.AddRow("Berths", "182,400", "201,900");
        income.AddRow("Shop", "64,150", "71,820");
        income.AddRow("Boat hire", "38,700", "42,300");
        income.AddRow("Total", "285,250", "316,020").TextStyle = new TextStyle { Bold = true };

        section.AddPageBreak();
        section.AddHeading("What comes next");
        section.AddParagraph("Three pieces of work are planned for 2027. The board has agreed to the first two; the third waits for an offer.");
        var plan = Lines(section, "Work", "Start", "Cost");
        plan.AddRow("New lamps along the pier", "February", "18,500");
        plan.AddRow("A ramp for wheelchairs at the shop", "April", "9,200");
        plan.AddRow("Repair of the north wall", "open", "about 64,000");
        section.AddHeading("Thanks", level: 2);
        section.AddParagraph("To the volunteers who painted the boathouse in one weekend, and to everybody who brought cake.");
        return doc.Render();
    }

    /// <summary>b.pdf: the plan for an open day, on two pages.</summary>
    public static PdfDocument Plan()
    {
        var doc = Paper("Open day");
        var section = doc.AddSection();
        Footer(section, "Open day");
        section.AddHeading("Open day on 12 June 2027");
        section.AddParagraph("The harbour is open to everybody from ten in the morning. There is no entrance fee.");
        var day = Lines(section, "What", "Where", "From");
        foreach (var (what, where, from) in new[] { ("Welcome and coffee", "Boathouse", "10:00"), ("Tour of the lighthouse", "Pier", "10:30"), ("Knots for children", "Shop", "11:00"), ("Soup and bread", "Boathouse", "12:30"), ("Race of the small boats", "North wall", "14:00"), ("Music", "Pier", "16:00") })
            day.AddRow(what, where, from);
        section.AddPageBreak();
        section.AddHeading("Who does what");
        var team = Lines(section, "Task", "Person", "Phone");
        foreach (var (task, person, phone) in new[] { ("Tents and tables", "Ben Okafor", "ext. 14"), ("Coffee and soup", "Rosa Winter", "ext. 21"), ("Tours", "Jules Fairhaven", "ext. 17"), ("First aid", "Eva Lindgren", "ext. 30") })
            team.AddRow(task, person, phone);
        section.AddParagraph("In heavy rain the race is moved to the Sunday.");
        return doc.Render();
    }

    /// <summary>our-letter.pdf: a letter of two pages that leaves the top and the bottom of the paper free.</summary>
    public static PdfDocument Letter()
    {
        var doc = Paper("Offer for the pier");
        doc.PageSetup.Margins = new Margins(130, 72, 100, 72);
        var section = doc.AddSection();
        section.AddParagraph("Quillworth Boats\nJules Fairhaven\n7 High Street\nSpringfield");
        section.AddParagraph("March 5, 2027").Alignment = TextAlignment.Right;
        section.AddHeading("Offer 1042: new lamps along the pier");
        section.AddParagraph("Dear Jules Fairhaven,");
        section.AddParagraph("Thank you for showing us the pier last week. We are glad to offer you what we talked about: twelve lamps that light the way and not the sky, with their cables and posts, put up by our own people.");
        var table = Lines(section, "What", "Pieces", "Dollars");
        table.AddRow("Lamps with posts", "12", "9,840.00");
        table.AddRow("Cable, laid beneath the boards", "180 m", "3,960.00");
        table.AddRow("Work, four days", "2 people", "4,700.00");
        table.AddRow("Total", "", "18,500.00").TextStyle = new TextStyle { Bold = true };
        section.AddPageBreak();
        section.AddHeading("How we would go about it", level: 2);
        string[] steps = ["We mark the places of the lamps together with you.", "The cable goes in first. The pier stays open, one side at a time.", "The posts are put up and the lamps connected.", "We come back after dark and set the light."];
        for (int i = 0; i < steps.Length; i++) section.AddNumbered(i + 1, steps[i]);
        section.AddParagraph("The offer is good until the end of April. We could begin two weeks after you say yes.");
        section.AddParagraph("Kind regards,");
        section.AddParagraph("Rosa Winter\nTillerby Traders");
        return doc.Render();
    }

    /// <summary>letterhead.pdf: paper with a logo at the top and an address at the bottom.</summary>
    public static PdfDocument Letterhead()
    {
        var pdf = new PdfDocument();
        pdf.Info.Title = "Letterhead";
        var page = pdf.AddPage(PageSize.Letter);
        var g = page.Graphics;
        g.DrawRectangle(null, Teal, 0, 0, page.Width, 8);
        g.DrawImage(PdfImage.FromFile(Picture("logo.png")), 72, 36, 108, 54);
        g.DrawText("Tillerby Traders", new PdfFont(PdfFontFamily.Arimo.Bold, 16), Blue, new PdfRect(300, 44, 240, 20), TextAlignment.Right);
        g.DrawText("Everything for harbours and boats", new PdfFont(PdfFontFamily.Arimo.Regular, 9), PdfColor.Gray, new PdfRect(300, 66, 240, 14), TextAlignment.Right);
        g.DrawRectangle(null, Pale, 0, page.Height - 60, page.Width, 60);
        g.DrawText("12 Harbour Road, Springfield   |   office@example.com   |   www.example.com", new PdfFont(PdfFontFamily.Arimo.Regular, 9), Blue, new PdfRect(72, page.Height - 36, page.Width - 144, 14), TextAlignment.Center);
        return pdf;
    }

    /// <summary>slides.pdf: four slides.</summary>
    public static PdfDocument Slides()
    {
        var pdf = new PdfDocument();
        pdf.Info.Title = "The new pontoon";
        (string Title, string[] Points)[] slides =
        [
            ("The new pontoon", ["What we built, what it cost, and what we learned", "Rosa Winter, June 2027"]),
            ("What we built", ["24 berths for boats of up to 12 metres", "Water and power at every berth", "A ramp that wheelchairs can use"]),
            ("What it cost", ["Planned: 210,000 dollars", "Spent: 204,300 dollars", "The ramp was dearer, the wood was cheaper"]),
            ("What we learned", ["Order the wood in autumn", "Ask the fishermen first", "Leave a week for the wind"]),
        ];
        for (int i = 0; i < slides.Length; i++)
        {
            var page = pdf.AddPage(new PageSize(720, 405));
            var g = page.Graphics;
            bool first = i == 0;
            g.DrawRectangle(null, first ? Blue : PdfColor.White, 0, 0, page.Width, page.Height);
            if (first) g.DrawImage(PdfImage.FromFile(Picture("logo.png")), 60, 50, 144, 72);
            else g.DrawRectangle(null, Teal, 0, 0, 16, page.Height);
            var ink = first ? PdfColor.White : Blue;
            g.DrawString(slides[i].Title, new PdfFont(PdfFontFamily.Arimo.Bold, 36), ink, 60, first ? 210 : 90);
            for (int line = 0; line < slides[i].Points.Length; line++)
                g.DrawString((first ? "" : "\u2022  ") + slides[i].Points[line], new PdfFont(PdfFontFamily.Arimo.Regular, 20), ink, 60, (first ? 255 : 150) + line * 40);
            if (!first) g.DrawString($"{i + 1}", new PdfFont(PdfFontFamily.Arimo.Regular, 12), PdfColor.Gray, 680, 385);
        }
        return pdf;
    }

    /// <summary>contract.pdf: two pages. The lower part of the second is free, for a field or a signature.</summary>
    public static PdfDocument Contract()
    {
        var doc = Paper("Contract for boat hire", "en-GB");
        doc.PageSetup.Size = PageSize.Letter;
        var section = doc.AddSection();
        Footer(section, "Contract");
        section.AddHeading("Contract for boat hire");
        section.AddParagraph("between Tillerby Traders, 12 Harbour Road, Springfield, called the owner, and the customer who signs on page 2.");
        foreach (var (title, text) in new[]
        {
            ("1. The boat", "The owner lends the customer the rowing boat Seagull, with two oars and four life jackets, from 1 May to 30 September 2027."),
            ("2. The price", "The hire is 95.00 pounds a month. It is paid on the first day of each month."),
            ("3. Care", "The customer keeps the boat clean and dry, and ties it up at berth 14 when it is not used. Damage is reported on the same day."),
            ("4. Safety", "Everybody on board wears a life jacket. The boat does not leave the bay, and stays in the harbour when the red flag is up."),
            ("5. Insurance", "The owner has insured the boat. The customer pays the first 100.00 pounds of any damage."),
        })
        {
            section.AddHeading(title, level: 2);
            section.AddParagraph(text);
        }
        section.AddPageBreak();
        foreach (var (title, text) in new[]
        {
            ("6. The end of the hire", "The hire ends on 30 September 2027 without notice. The customer brings the boat back to berth 14 by noon, clean and with everything that belongs to it."),
            ("7. If something changes", "A change of this contract is made in writing. If one part of it is not valid, the others stay as they are."),
        })
        {
            section.AddHeading(title, level: 2);
            section.AddParagraph(text);
        }
        section.AddHeading("The customer", level: 2);
        section.AddParagraph("The customer has read the contract and agrees to it.");
        var pdf = doc.Render();
        // The captions of two places to fill in, which are on the paper and are no fields.
        using (var g = pdf.Pages[1].CreateGraphics(PdfContentLayer.Over))
        {
            var font = new PdfFont(PdfFontFamily.Arimo.Regular, 10);
            g.DrawString("Customer number", font, PdfColor.Black, 72, 594);
            g.DrawString("The customer agrees to this contract", font, PdfColor.Black, 94, 641);
        }
        return pdf;
    }

    /// <summary>contracts/lease.pdf: "notice period" stands over the end of a line on the first page, and in capitals on the second.</summary>
    public static PdfDocument Lease()
    {
        var doc = Paper("Lease of a garden shed", "en-GB");
        doc.PageSetup.Size = PageSize.Letter;
        var section = doc.AddSection();
        Footer(section, "Lease");
        section.AddHeading("Lease of a garden shed");
        section.AddParagraph("Anna Example lets the shed behind 7 High Street, Springfield, to Ben Example. The shed has 14 square metres, a door with a lock, a window and light.");
        section.AddHeading("Rent", level: 2);
        section.AddParagraph("The rent is 39 pounds a month, with light. It is paid by the third day of the month.");
        section.AddHeading("How long", level: 2);
        section.AddParagraph("The lease begins on 1 April 2027 and has no fixed end. Each side can end it. The notice\nperiod is three months, to the end of a month, and the notice is given in writing.");
        section.AddHeading("Use", level: 2);
        section.AddParagraph("The shed is for tools, bicycles and garden furniture. Nothing that burns easily is kept in it.");
        section.AddPageBreak();
        section.AddHeading("Changes", level: 2);
        section.AddParagraph("A shorter Notice Period needs both signatures. So does any other change of this lease.");
        section.AddHeading("Keys", level: 2);
        section.AddParagraph("Ben Example gets two keys, and gives both back on the last day.");
        return doc.Render();
    }

    /// <summary>chapters.pdf: two pages, whose headings are bookmarks.</summary>
    public static PdfDocument Handbook()
    {
        var doc = Paper("Handbook");
        var section = doc.AddSection();
        Footer(section, "Handbook");
        section.AddHeading("Chapter 1");
        section.AddParagraph("How the harbour works. The office is in the boathouse and is open from eight to five. In the evening, the watch on the pier has the keys.");
        section.AddImage(PdfImage.FromFile(Picture("harbour.jpg")), width: 300, altText: "The harbour at sunrise");
        section.AddHeading("Section 1.1", level: 2);
        section.AddParagraph("Who calls when. A boat that comes in calls the office on channel 12 and is told its berth. After five, it takes any berth with a green sign.");
        section.AddPageBreak();
        section.AddHeading("Chapter 2");
        section.AddParagraph("When the weather turns. The red flag goes up at a wind of force 7. From then on no boat that belongs to the harbour leaves it.");
        section.AddParagraph("Lines are doubled, the ramp is closed, and the tables in front of the shop are brought in.");
        section.AddParagraph().AddBold("2.1 After a storm");
        section.AddParagraph("Two people walk along the pier and write down what they find. The list goes to the office on the same day.");
        return doc.Render();
    }

    /// <summary>north.pdf and south.pdf: one page each, with its numbers attached as sales.csv.</summary>
    public static PdfDocument Region(string region)
    {
        var doc = Paper(region);
        var section = doc.AddSection();
        string name = char.ToUpperInvariant(region[0]) + region[1..];
        section.AddHeading($"Sales in the {region}");
        section.AddParagraph("The numbers are attached to this file as sales.csv.");
        int factor = region == "north" ? 3 : 2;
        section.AddBarChart($"{name}: sales in each quarter, in dollars", new[] { ("Q1", 4100 * factor), ("Q2", 5200 * factor), ("Q3", 6900 * factor), ("Q4", 4700 * factor) }, quarter => quarter.Item1, quarter => quarter.Item2);
        var made = doc.Render();
        made.AttachFile("sales.csv", Encoding.UTF8.GetBytes("region;" + region), "text/csv", PdfAttachmentRelationship.Data);
        return made;
    }

    /// <summary>protected.pdf, before its password.</summary>
    public static PdfDocument Confidential()
    {
        var doc = Paper("Salaries");
        var section = doc.AddSection();
        section.AddHeading("Salaries from 1 July 2027");
        section.AddParagraph("Confidential: for the board only.");
        var table = Lines(section, "Position", "Now", "From July");
        table.AddRow("Harbour master", "4,900", "5,050");
        table.AddRow("Shop, full time", "3,200", "3,310");
        table.AddRow("Watch on the pier", "3,050", "3,160");
        return doc.Render();
    }

    /// <summary>form.pdf: a text field, a check box and a group of radio buttons.</summary>
    public static PdfDocument Form()
    {
        var doc = Paper("Registration for the rowing day", "en");
        doc.PageSetup.Size = PageSize.Letter;
        var section = doc.AddSection();
        section.AddImage(PdfImage.FromFile(Picture("logo.png")), width: 90, altText: "Tillerby Traders logo");
        section.AddHeading("Registration for the rowing day");
        section.AddParagraph("Saturday, 19 June 2027, from ten o'clock at the boathouse. Please fill in the form and bring it with you.");
        section.AddParagraph("Your name:  ").AddField(new TextField("name") { Width = 220, MaxLength = 100, Description = "Your name" });
        section.AddCheckBox("agree", "I can swim, and I keep to the rules of the harbour.");
        section.AddParagraph("Your team:  ").AddRadioButton("color", "red").AddText(" Red     ").AddRadioButton("color", "blue").AddText(" Blue");
        section.AddHeading("What to bring", level: 2);
        foreach (string thing in new[] { "clothes that may get wet", "a towel", "something for the picnic" }) section.AddBullet(thing);
        return doc.Render();
    }
}
