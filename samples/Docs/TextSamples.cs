using NuxPdf;
using NuxPdf.Layout;

public static class TextSamples
{
    public static void HeadingsAndParagraphs()
    {
        #region Sample: HeadingsAndParagraphs
        var doc = new Document { Title = "Field guide" };
        doc.PageSetup.Size = new PageSize(612, 396);    // half a Letter sheet
        var section = doc.AddSection();

        // Level 1 is the largest. Levels go down to 6.
        section.AddHeading("Field guide");
        section.AddHeading("Before you leave", level: 2);
        section.AddParagraph("Check the weather and tell someone where you are going.");
        section.AddHeading("On the way", level: 2);
        section.AddParagraph("Keep to the marked path. The birds on the cliff breed until July.");

        var paragraph = section.AddParagraph();
        paragraph.AddText("Mix ").AddBold("bold").AddText(", ").AddItalic("italic");
        paragraph.AddText(" and ");
        var styled = new TextStyle { Color = PdfColor.Red, Underline = true, FontSize = 14 };
        paragraph.AddText("styled", styled);
        paragraph.AddText(" text in one paragraph. Water is H");
        paragraph.AddText("2", new TextStyle { Subscript = true }).AddText("O.");

        doc.Save("text.pdf");
        #endregion
    }

    public static void MarkedText()
    {
        #region Sample: MarkedText
        var doc = new Document { Title = "Offer" };
        var kicker = doc.Styles.Add("Kicker");
        kicker.FontSize = 9;
        kicker.LetterSpacing = 2;           // points added after each letter
        doc.PageSetup.Size = new PageSize(612, 264);    // a third of a Letter sheet
        var section = doc.AddSection();

        section.AddParagraph("DRAFT 3", kicker);
        section.AddHeading("Offer 1042");

        // An old price. Say it in words too: a screen reader does not say that text is struck through.
        section.AddParagraph("Oak table, was ")
            .AddText("£1,290.00", new TextStyle { Strikethrough = true })
            .AddText(", now ").AddBold("£990.00");

        // As with a marker pen: the color is behind these words alone.
        var changed = new TextStyle { Highlight = PdfColor.FromHex("#FFF1A6") };
        section.AddParagraph("The pieces are stored until they are collected, ")
            .AddText("on 30 June 2027 at the latest", changed).AddText(".");

        doc.Save("offer.pdf");
        #endregion
    }

    public static void ShortenedText()
    {
        #region Sample: ShortenedText
        var products = new[]
        {
            (Name: "Solid oak table with rounded corners and turned legs", Text: "Oiled twice by hand. Seats eight people, or ten with the leaf that is stored beneath the top. The legs come apart, so that it goes through every door. Made in our own workshop in ten weeks, and delivered to the room you want it in."),
            (Name: "Bench", Text: "Oak, as long as the table."),
        };

        var doc = new Document { Title = "Autumn list" };
        doc.PageSetup.Size = new PageSize(612, 396);    // half a Letter sheet
        var section = doc.AddSection();
        foreach (var product in products)
        {
            section.AddHeading(product.Name, 2).MaxLines = 1;
            // Two lines at most: a longer text ends with "…".
            section.AddParagraph(product.Text).MaxLines = 2;
        }

        // In a table, for every cell of a column.
        var table = section.AddTable();
        table.AddColumn(150).MaxLines = 1;
        table.AddColumn();
        table.AddHeaderRow("Name", "Price");
        foreach (var product in products) table.AddRow(product.Name, "on request");

        doc.Save("shortened.pdf");
        // A warning for each text that was shortened. The whole text is still in the file.
        foreach (var warning in doc.Warnings.Where(one => one.Kind == LayoutWarningKind.TextShortened)) Console.WriteLine(warning.Message);
        #endregion
    }

    public static void Hyphenation()
    {
        #region Sample: Hyphenation
        var doc = new Document { Title = "Maintenance agreement", Language = "en-GB" };
        doc.PageSetup = new PageSetup { Size = new PageSize(315, 298), Margins = new Margins(36, 60, 36, 60) };
        // From the package NuxPdf.Hyphenation, for each language of the document.
        doc.Hyphenation.Add(LanguagePatterns.For("en-GB"));
        doc.Hyphenation.Add(LanguagePatterns.For("de"));
        doc.Styles.Normal.Alignment = TextAlignment.Justify;

        var section = doc.AddSection();
        section.AddHeading("Maintenance");
        section.AddParagraph("The workshop is responsible for the maintenance of the bicycles named in this agreement, and for the documentation of every replacement.");
        // A name that is to stay whole.
        section.AddParagraph("Sample Maintenance Limited").Hyphenate = false;
        // A paragraph in another language: a screen reader says it in that one, and it is divided by the patterns for German.
        section.AddParagraph("Verbindlich ist die englische Fassung.").Language = "de";
        // Some words in another language: only they are said and divided in German.
        section.AddParagraph("The contract calls this ").AddText("Treu und Glauben", new TextStyle { Language = "de" }).AddText(", which is good faith.");

        doc.Save("hyphenation.pdf");
        foreach (var warning in doc.Warnings) Console.WriteLine(warning.Message);
        #endregion
    }

    public static void ParagraphFormatting()
    {
        #region Sample: ParagraphFormatting
        var doc = new Document { Title = "Paragraph formatting" };
        doc.PageSetup.Size = new PageSize(612, 396);    // half a Letter sheet
        var section = doc.AddSection();

        // Sizes are in points: 72 to the inch.
        var centered = section.AddParagraph("Centered, with space above and below.");
        centered.Alignment = TextAlignment.Center;
        centered.SpaceBefore = 12;
        centered.SpaceAfter = 12;

        var justified = section.AddParagraph(
            "Justified text is stretched so that both of its edges are straight. " +
            "It takes a few lines to show, so this paragraph goes on for a little " +
            "longer than the others on the page do.");
        justified.Alignment = TextAlignment.Justify;
        justified.LeftIndent = 36;
        justified.RightIndent = 36;
        justified.FirstLineIndent = 18;
        // One and a half times the font's own line height.
        justified.LineSpacing = 1.5;

        var small = section.AddParagraph("Small grey text for a whole paragraph.");
        small.TextStyle = new TextStyle { FontSize = 9, Color = PdfColor.Gray };

        section.AddPageBreak();
        section.AddParagraph("This paragraph starts the second page.");

        doc.Save("paragraphs.pdf");
        #endregion
    }

    public static void ParagraphBorders()
    {
        #region Sample: ParagraphBorders
        var doc = new Document { Title = "Consent form" };
        doc.PageSetup.Size = new PageSize(612, 264);    // a third of a Letter sheet
        var section = doc.AddSection();

        // A box: the same pen on all four sides, and 6 points between the lines and the text.
        var notice = section.AddParagraph(
            "Read this form before you sign it. Ask us about anything that is not clear.");
        notice.Borders = Borders.All(new PdfPen(PdfColor.Gray, 0.75));
        notice.Padding = 6;
        // The space after the paragraph is outside the box.
        notice.SpaceAfter = 48;

        // A rule to sign on: a line above the text only. The text area of this page is
        // 6.5 inches wide, so a right indent of 3.5 inches leaves a rule of 3 inches.
        var signature = section.AddParagraph("Signature");
        signature.Borders = new Borders { Top = new PdfPen(PdfColor.Black, 1) };
        signature.Padding = 2;
        signature.RightIndent = PdfUnit.Inch(3.5);

        doc.Save("borders.pdf");
        #endregion
    }

    public static void ListsAndLinks()
    {
        #region Sample: ListsAndLinks
        var doc = new Document { Title = "Lists and links" };
        doc.PageSetup.Size = new PageSize(612, 396);    // half a Letter sheet
        var section = doc.AddSection();
        section.AddHeading("Rowing day");

        section.AddBullet("Bring clothes that may get wet");
        section.AddBullet("and dry ones for the way home", level: 1);
        section.AddNumbered(1, "Sign in at the boathouse");
        section.AddNumbered(2, "Choose a life jacket");

        section.AddParagraph()
            .AddText("Read more at ")
            .AddLink("nuxpdf.com", "https://www.nuxpdf.com")
            .AddText(".");

        // A link inside the document leads to the paragraph that has the bookmark.
        section.AddParagraph()
            .AddInternalLink("Jump to the appendix", "appendix")
            .AddText(", which is on page ")
            .AddPageReference("appendix")
            .AddText(".");

        section.AddPageBreak();
        section.AddHeading("Appendix", level: 2).Bookmark = "appendix";
        foreach (string rule in new[] { "Keep to the right.", "Keep clear of the ferry.", "Nobody rows alone." }) section.AddBullet(rule);

        doc.Save("lists-and-links.pdf");
        #endregion
    }

    public static void LongNumberedList()
    {
        #region Sample: LongNumberedList
        var doc = new Document { Title = "References" };
        var section = doc.AddSection();

        for (int i = 1; i <= 120; i++)
        {
            var entry = section.AddNumbered(i, $"Harbour log, volume {i}, {140 + i * 37 % 90} pages.");
            // Room for a number of three digits and the gap after it, for every entry of the list.
            entry.LeftIndent = 26;
        }

        doc.Save("references.pdf");
        #endregion
    }

    public static void Footnotes()
    {
        #region Sample: Footnotes
        var doc = new Document { Title = "Annual report" };
        doc.PageSetup.Size = new PageSize(612, 396);    // half a Letter sheet
        var section = doc.AddSection();
        section.AddHeading("Annual report");

        section.AddParagraph("Net revenue rose to 59.8 million")
            .AddFootnote("Without the boats taken back under the guarantee.")
            .AddText(", and repairs grew for the third year.");

        // A note with formatting and a link: a paragraph of its own.
        var note = new Paragraph("See ").AddItalic("Leases")
            .AddText(" at ").AddLink("example.com", "https://example.com/leases");
        section.AddParagraph("The lease ends in 2034").AddFootnote(note).AddText(".");

        var table = section.AddTable();
        table.AddColumn();
        table.AddColumn();
        table.AddHeaderRow("Yard", "Boats");
        // A note in a cell belongs to the paragraph in the cell.
        var row = table.AddRow("", "26");
        row[0].AddParagraph("Kiel").AddFootnote("Work began in March.");

        doc.Save("footnotes.pdf");
        #endregion
    }

    public static void AStraightColumnWithFootnotes()
    {
        #region Sample: AStraightColumnWithFootnotes
        var doc = new Document { Title = "Boats by yard" };
        doc.PageSetup.Size = new PageSize(612, 396);    // half a Letter sheet
        var section = doc.AddSection();
        section.AddHeading("Boats by yard");
        var table = section.AddTable();
        table.AddColumn(200);
        table.AddColumn(100, TextAlignment.Right);

        // As wide as the number of a note, and nothing to see: a blank of the width of a digit, raised as the number is.
        const string blank = "\u2007";
        var raised = new TextStyle { Superscript = true };

        (string Yard, string Boats, string? Note)[] yards =
            [("Kiel", "1,204", null), ("Oslo", "986", "Without the boats on loan."), ("Riga", "2,310", null), ("Cork", "745", null), ("Porto", "1,068", null)];
        var header = table.AddHeaderRow("Yard");
        header.AddCell().AddParagraph("Boats").AddText(blank, raised);
        foreach (var (yard, boats, note) in yards)
        {
            var paragraph = table.AddRow(yard).AddCell().AddParagraph(boats);
            if (note is null) paragraph.AddText(blank, raised);
            else paragraph.AddFootnote(note);
        }

        doc.Save("straight-column.pdf");
        #endregion
    }

    public static void TabStops()
    {
        #region Sample: TabStops
        var doc = new Document { Title = "Price list" };
        doc.PageSetup.Size = new PageSize(612, 396);    // half a Letter sheet
        var section = doc.AddSection();
        section.AddHeading("Price list");

        foreach (var (item, price) in new[] { ("Coffee", "3.50"), ("Tea with lemon", "3.20"), ("Hot chocolate", "4.10"), ("Sandwich", "8.25"), ("Soup of the day", "6.75"), ("Apple cake", "4.80") })
        {
            var line = section.AddParagraph();
            // A stop at the right margin: the price ends there, led up to by dots.
            line.TabStops.Add(TabStop.RightEdge(TabLeader.Dots));
            line.AddText(item).AddTab().AddText(price);
        }

        var columns = section.AddParagraph();
        // 150 points from the left margin.
        columns.TabStops.Add(new TabStop(150));
        columns.TabStops.Add(new TabStop(300, TabAlignment.Center));
        columns.AddText("Left").AddTab().AddText("At 150").AddTab();
        columns.AddText("Centered on 300");

        doc.Save("tab-stops.pdf");
        #endregion
    }

    public static void LinesToWriteOn()
    {
        #region Sample: LinesToWriteOn
        var doc = new Document { Title = "Sign-up sheet" };
        doc.PageSetup.Size = new PageSize(612, 264);    // a third of a Letter sheet
        var section = doc.AddSection();
        section.AddHeading("Sign-up sheet");
        section.AddParagraph("I would like to come along on 19 June.");
        var underlined = new TextStyle { Underline = true };

        // The underline of a tab runs as far as the tab does: here from
        // the end of "Name: " to the stop, 300 points from the left margin.
        var name = section.AddParagraph();
        name.TabStops.Add(new TabStop(300));
        name.AddText("Name: ").AddText("\t", underlined);

        // Two lines side by side. The tab between them is not underlined,
        // so it leaves a gap, and the second line ends at the right margin.
        var signed = section.AddParagraph();
        signed.SpaceBefore = 24;
        signed.TabStops.Add(new TabStop(200));
        signed.TabStops.Add(new TabStop(240));
        signed.TabStops.Add(TabStop.RightEdge());
        signed.AddText("\t", underlined).AddTab().AddText("\t", underlined);

        doc.Save("lines.pdf");
        #endregion
    }

    public static void NamedStyles()
    {
        #region Sample: NamedStyles
        var doc = new Document { Title = "Trail notes" };

        // Every document has the styles Normal and Heading1 to Heading6. Normal
        // is the base style: what it sets holds for the whole document.
        doc.Styles.Normal.FontSize = 10;
        doc.Styles.Heading1.FontSize = 18;
        doc.Styles.Heading1.Color = PdfColor.FromRgb(0, 70, 140);

        // A style of your own, for the text beneath the headings.
        var body = doc.Styles.Add("Body");
        body.Alignment = TextAlignment.Justify;
        body.FirstLineIndent = 18;
        body.SpaceAfter = 0;

        // This one takes everything it does not set from the style Body.
        var note = doc.Styles.Add("Note", basedOn: body);
        note.Italic = true;
        note.LeftIndent = 36;
        note.SpaceBefore = 6;

        var section = doc.AddSection();
        section.AddHeading("The ridge trail");
        section.AddParagraph(
            "The trail leaves the car park at its north end and climbs through " +
            "the wood for the first hour. It is steep in places and wet after " +
            "rain, so wear boots.",
            body);
        // A paragraph takes a style as an object, or by its name.
        section.AddParagraph(
            "Past the second gate the path divides. Keep to the left, along the " +
            "wall, until the ridge comes into view above the trees.",
            "Body");
        section.AddParagraph(
            "The gate is locked from November to March. Ask for the key at the " +
            "farm before you set out, and bring it back the same day.",
            note);

        section.AddHeading("The way back");
        // What is set on a paragraph wins over its style.
        var last = section.AddParagraph("Return the way you came.", body);
        last.FirstLineIndent = 0;

        section.AddHeading("What to bring");
        section.AddParagraph("Water, something to eat, and a map on paper. There is no signal on the north side of the ridge.", body);
        section.AddParagraph("Dogs are welcome on a lead. In May and June the ewes have their lambs on the upper meadow.", note);
        
        doc.Save("styles.pdf");
        #endregion
    }

    public static void HeadingStyles()
    {
        #region Sample: HeadingStyles
        var doc = new Document { Title = "Handbook" };

        // The look of all headings of a level is in the style of that level.
        doc.Styles.Heading1.FontSize = 16;

        doc.PageSetup.Size = PageSize.A5;
        var section = doc.AddSection();
        // One heading larger than the rest: set the size on that heading.
        // It stays bold, as its style says. The size of the others is
        // read from their style. A heading's own TextStyle holds only what
        // was set on that heading: title.TextStyle.FontSize is null before this.
        var title = section.AddHeading("Handbook");
        title.TextStyle.FontSize = doc.Styles.Heading1.FontSize + 12;

        // What is set on a heading adds to its style, a whole TextStyle
        // too: this heading is italic, and still bold and 16 points.
        var hours = section.AddHeading("Opening hours");
        hours.TextStyle = new TextStyle { Italic = true };
        section.AddParagraph("Monday to Friday, 9 to 17.");

        // A property reads what the heading is laid out with. Here that is
        // the 14 points of its style, so the heading gets 24.
        var contact = section.AddHeading("Contact");
        contact.SpaceBefore += 10;
        section.AddParagraph("Ask at the front desk.");

        // A paragraph in a heading style is a heading, as with AddHeading.
        section.AddParagraph("Visitors", "Heading1");
        section.AddParagraph("Sign in when you arrive.");

        // The look of a heading on a paragraph that is none: a style that
        // is based on the heading style and has the outline level 0.
        var banner = doc.Styles.Add("Banner", basedOn: doc.Styles.Heading1);
        banner.OutlineLevel = 0;
        section.AddParagraph("Welcome!", banner);

        doc.Save("heading-styles.pdf");
        #endregion
    }

    public static void TextInColumns()
    {
        #region Sample: TextInColumns
        var doc = new Document { Title = "The Garden Letter" };
        var section = doc.AddSection();
        section.AddHeading("The Garden Letter");

        // What is added to it runs down the first column, and on in the next.
        var columns = section.AddColumns(2);
        columns.Gap = 24;
        columns.Line = new PdfPen(PdfColor.LightGray, 0.75);
        columns.AddHeading("A greenhouse for the winter", 2);
        columns.AddParagraph("The new greenhouse opens on 12 June. It has room for 40 trays, and a bench for those who only want to look.");
        columns.AddHeading("Water", 2);
        columns.AddParagraph("The pump by the gate is repaired. Please turn it off when you leave.");
        // What follows starts the next column.
        columns.AddColumnBreak();
        columns.AddHeading("Tools", 2);
        columns.AddBullet("Bring borrowed tools back by Friday.");
        columns.AddBullet("The large ladder stays in the shed.");

        // Over the full width again, beneath the columns.
        section.AddHeading("Dates for the summer", 2);
        var dates = section.AddColumns(3);
        foreach (string date in new[] { "12 June: the greenhouse opens", "3 July: summer party", "21 August: seed swap" })
        {
            dates.AddParagraph(date);
        }

        doc.Save("garden-letter.pdf");
        #endregion
    }

    public static void TextFromRightToLeft()
    {
        #region Sample: TextFromRightToLeft
        // The language says the direction: the text, the list and the columns of the table begin at the right.
        var doc = new Document { Title = "הצעת מחיר", Language = "he" };
        var section = doc.AddSection();
        section.AddHeading("הצעת מחיר 1042");
        section.AddParagraph("שלום רב, תודה על פנייתך. המחירים בשקלים וכוללים מע״מ.");

        var table = section.AddTable();
        table.AddColumn(200);
        table.AddColumn(60, TextAlignment.Right);
        table.AddColumn(80, TextAlignment.Right);
        table.AddHeaderRow("פריט", "כמות", "מחיר");
        table.AddRow("שולחן עבודה (Example 200)", "2", "1,480.00");
        table.AddRow("כיסא משרדי", "4", "1,960.00");
        table.AddRow("סה״כ", "", "3,440.00");

        section.AddBullet("ההצעה בתוקף עד 31.3.2027.");
        section.AddBullet("לשאלות: office@example.com או 03-555-0142.");
        section.Footer.AddParagraph("עמוד ").AddPageNumber().AddText(" מתוך ").AddPageCount();

        doc.Save("quote.pdf");
        foreach (var warning in doc.Warnings) Console.WriteLine(warning.Message);
        #endregion
    }
}
