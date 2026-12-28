using System.Globalization;
using NuxPdf;
using NuxPdf.Layout;

public static class BarcodeSamples
{
    public static void QrCodeForAPayment()
    {
        #region Sample: QrCodeForAPayment
        decimal total = 1249.50m;

        // What a European bank transfer needs, a line for each part (EPC069-12). NuxPdf does not check it.
        string payment = string.Join("\n",
            "BCD", "002", "1", "SCT",
            "",                                      // the BIC, which is not needed in Europe
            "Example Cycles GmbH", "DE89370400440532013000",
            "EUR" + total.ToString("0.00", CultureInfo.InvariantCulture),
            "", "",                                  // a purpose, and a reference in place of the next line
            "Invoice 2027-0042");

        var doc = new Document { Title = "Invoice 2027-0042", Language = "en-GB" };
        doc.PageSetup = new PageSetup { Size = PageSize.A4 };
        var section = doc.AddSection();
        section.AddHeading("Invoice 2027-0042");

        // The code and the text beside it: a table of one row, without lines.
        var pay = section.AddTable();
        pay.Border = null;
        pay.AddColumn(PdfUnit.Mm(42));
        pay.AddColumn();
        var row = pay.AddRow();
        // Say what the code is for, not what it holds.
        row[0].AddQrCode(payment, width: PdfUnit.Mm(38), altText: "QR code for the bank transfer");
        row[1].VerticalAlignment = VerticalAlignment.Center;
        row[1].AddParagraph("Pay with your banking app: scan the code.");

        doc.Save("invoice-with-code.pdf");
        // Empty when every code is large enough to be scanned.
        foreach (var warning in doc.Warnings) Console.WriteLine(warning);
        #endregion
    }

    public static void QrCodesInATable()
    {
        #region Sample: QrCodesInATable
        var parts = new List<Part> { new("Brake cable", "A-07", 120), new("Saddle, black", "C-12", 8) };

        var doc = new Document { Title = "Stock", Language = "en-GB" };
        var table = doc.AddSection().AddTable<Part>(CultureInfo.GetCultureInfo("en-GB"));
        table.AddColumn("Part", part => part.Name);
        table.AddColumn("In stock", part => part.Count, "N0", width: 70);
        // A column that is drawn. The code has its usual width, 56 points: the column has room for 62 without the padding.
        table.AddColumn("Shelf", (cell, part) => cell.AddQrCode($"SHELF:{part.Shelf}", altText: $"Shelf {part.Shelf}"), width: 70);
        table.AddRows(parts);

        doc.Save("stock.pdf");
        #endregion
    }

    #region Types: QrCodesInATable
    public record Part(string Name, string Shelf, int Count);
    #endregion

    public static void QrCodeAtAFixedPlace()
    {
        #region Sample: QrCodeAtAFixedPlace
        // A label of 4 by 6 inches. PrintScaling = false asks the viewer to print at exact size.
        var pdf = new PdfDocument { PrintScaling = false };
        var g = pdf.AddPage(new PageSize(PdfUnit.Inch(4), PdfUnit.Inch(6))).Graphics;
        g.DrawString("Parcel 4711", new PdfFont(PdfFontFamily.Arimo.Bold, 20), PdfColor.Black, 18, 40);

        // What it holds, the left and the top edge, and the width, with the light border.
        g.DrawQrCode("https://example.com/track/4711", 18, 60, 100);
        // For a label that gets dirty: up to 30% of the code can be damaged.
        g.DrawQrCode("https://example.com/track/4711", 150, 60, 120, QrErrorCorrection.High);

        pdf.Save("parcel.pdf");
        #endregion
    }
}
