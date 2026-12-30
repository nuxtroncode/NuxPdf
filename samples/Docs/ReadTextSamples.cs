using System.Globalization;
using NuxPdf;
using NuxPdf.Layout;

public static class ReadTextSamples
{
    public static void SearchFiles()
    {
        #region Sample: SearchFiles
        foreach (string path in Directory.GetFiles("contracts", "*.pdf").Order(StringComparer.Ordinal))
        {
            try
            {
                var pdf = PdfDocument.Open(path);
                for (int i = 0; i < pdf.Pages.Count; i++)
                {
                    var text = pdf.Pages[i].ReadText();
                    if (text.LooksScanned) Console.WriteLine($"{path}, page {i + 1}: a picture, not searched");
                    foreach (var found in text.Find("notice period"))
                        Console.WriteLine($"{path}, page {i + 1}: {found.Text}");
                }
            }
            catch (PdfException e)
            {
                // Damaged, protected with a password, or its author forbids copying.
                Console.WriteLine($"{path}: not searched. {e.Message}");
            }
        }
        #endregion
    }

    public static void MarkWhatWasFound()
    {
        #region Sample: MarkWhatWasFound
        var pdf = PdfDocument.Open("contracts/lease.pdf");
        foreach (var page in pdf.Pages)
        {
            // Read first, then draw: a page that was drawn on is not read.
            var places = page.ReadText().Find("notice period").SelectMany(found => found.Areas).ToList();
            foreach (var area in places)
                page.Graphics.DrawRectangle(new PdfPen(PdfColor.Red), null, area);
        }
        pdf.Save("marked.pdf");
        #endregion
    }

    public static void TestTheTextOfYourPdf()
    {
        #region Sample: TestTheTextOfYourPdf
        var doc = new Document { Title = "Receipt", Language = "en-GB" };
        var section = doc.AddSection();
        section.AddHeading("Receipt");
        var table = section.AddTable();
        table.AddHeaderRow("Item", "Price");
        table.AddRow("Repair of a bicycle", "£42.50");

        var pdf = PdfDocument.Open(doc.Render().ToArray());
        string text = pdf.Pages[0].ReadText().Text;

        // In a test project, an assertion of your test framework.
        if (text != "Receipt\nItem Price\nRepair of a bicycle £42.50") throw new Exception("The page says: " + text);
        #endregion
    }

    public static void ReadAKnownLayout()
    {
        #region Sample: ReadAKnownLayout
        // Bills of one supplier, which all look alike. Another layout needs another program.
        var pages = PdfDocument.Open("bill.pdf").Pages.Select(page => page.ReadText()).ToList();
        if (pages.Any(page => page.LooksScanned)) throw new InvalidDataException("A page is a picture.");
        var lines = pages.SelectMany(page => page.Lines).ToList();

        decimal net = Amount("Net"), vat = Amount("VAT 20%"), total = Amount("Total");
        if (net + vat != total) throw new InvalidDataException($"{net} and {vat} are not {total}.");
        Console.WriteLine($"To pay: {total}");

        // The last word of the one line that begins with the label.
        decimal Amount(string label)
        {
            var found = lines.Where(line => line.Text.StartsWith(label + " ", StringComparison.Ordinal)).ToList();
            if (found.Count != 1) throw new InvalidDataException($"\"{label}\" begins {found.Count} lines, not one.");
            string amount = found[0].Words[^1].Text;
            if (!decimal.TryParse(amount, NumberStyles.Number, CultureInfo.GetCultureInfo("en-GB"), out decimal value))
                throw new InvalidDataException($"Behind \"{label}\" stands \"{amount}\", which is no amount.");
            return value;
        }
        #endregion
    }
}
