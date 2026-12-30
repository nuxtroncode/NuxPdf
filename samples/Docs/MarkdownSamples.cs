using NuxPdf;
using NuxPdf.Layout;

public static class MarkdownSamples
{
    public static void MarkdownAnswer()
    {
        #region Sample: MarkdownAnswer
        // What an AI assistant answered, or what is in your database.
        string answer = """
            # Bicycle hire in June

            Hire grew in **both** shops. The *old town* did best, as the
            [figures](https://example.com/figures) show:

            | Shop     | Hires | Change |
            |----------|------:|-------:|
            | Old town |   412 |  +18 % |
            | Harbour  |   275 |   +4 % |

            ## What to do next

            1. Order ten more bicycles:
               - six for the old town
               - four for the harbour
            2. Open an hour earlier on Saturdays.
            """;

        var doc = new Document { Title = "Monthly report", Language = "en-GB" };
        var section = doc.AddSection();
        section.AddHeading("Monthly report");

        // The heading above has level 1, so the highest of the answer get level 2.
        var added = section.AddMarkdown(answer, headingLevel: 2);

        // The blocks come back, to give them the look of your document.
        foreach (var table in added.OfType<Table>())
        {
            table.Border = null;
            table.RowBorder = new PdfPen(PdfColor.LightGray, 0.5);
        }

        doc.Save("monthly-report.pdf");
        foreach (var warning in doc.Warnings) Console.WriteLine(warning);
        #endregion
    }

    public static void MarkdownFromACustomer()
    {
        #region Sample: MarkdownFromACustomer
        // What a customer typed into a form of your website.
        string typed = """
            Please deliver to the **back door**, and ring twice.
            <script>alert('hello')</script>

            - Our plan of the site: [plan](file:///C:/plan.pdf)
            - Questions: <orders@example.com>
            """;

        // NuxPdf sets no limit: 5,000 characters are enough for a note.
        const int most = 5000;
        if (typed.Length > most)
        {
            Console.WriteLine($"The note has {typed.Length} characters, and {most} are allowed.");
            return;
        }

        var doc = new Document { Title = "Delivery note 118", Language = "en-GB" };
        doc.PageSetup.Size = new PageSize(595, 281);    // a third of an A4 sheet
        var section = doc.AddSection();
        section.AddHeading("Delivery note 118");
        section.AddParagraph("Note of the customer:");

        // In a box with a line around it, so that nobody takes it for your own text.
        var box = section.AddSideBySide().AddBox();
        box.Border = new PdfPen(PdfColor.Gray, 0.5);
        box.Padding = 8;
        box.AddMarkdown(typed, headingLevel: 2);

        doc.Save("delivery-note.pdf");
        foreach (var warning in doc.Warnings) Console.WriteLine($"{warning.Kind}: {warning}");
        #endregion
    }

    public static void MarkdownWithSigns()
    {
        #region Sample: MarkdownWithSigns
        string answer = """
            ## Order 1042

            - ✅ The invoice is paid
            - ⚠ The address is new → ask the customer
            - ✅ The parts are in the shop
            - ✅ The van is free on Friday
            """;

        // Text in Arimo, and what Arimo lacks from DejaVu Sans. That has ⚠ and ✓, but not ✅.
        var fonts = new PdfFontCollection().AddFolder("fonts");
        var text = PdfFontFamily.Arimo.WithFallback(fonts.GetFamily("DejaVu Sans"));

        var doc = new Document { Title = "Checked", Language = "en-GB", Font = text, PdfUA = PdfUALevel.UA1 };
        doc.PageSetup.Size = new PageSize(595, 281);    // a third of an A4 sheet
        doc.AddSection().AddMarkdown(answer.Replace("✅", "✓"));
        doc.Save("checked.pdf");
        #endregion
    }

    public static void MarkdownWithALook()
    {
        #region Sample: MarkdownWithALook
        string text = """
            ![Our logo](logo)

            > Call us before you open the housing.

            Set `timeout` in the file of settings:

                timeout = 30
                retries = 2
            """;

        var doc = new Document { Title = "Manual", Language = "en-GB" };

        // Before the text is added: the styles that quotations and code take when they are there.
        var quote = doc.Styles.Add("Quote");
        quote.Italic = true;
        quote.LeftIndent = 24;
        var code = doc.Styles.Add("Code");
        code.Font = PdfFontFamily.Cousine;
        code.FontSize = 8;

        // The pictures you allow, by the names that the text uses for them.
        var pictures = new Dictionary<string, PdfImage> { ["logo"] = PdfImage.FromFile("logo.png") };

        var section = doc.AddSection();
        section.AddMarkdown(text, images: name => pictures.GetValueOrDefault(name));
        doc.Save("manual.pdf");
        #endregion
    }
}
