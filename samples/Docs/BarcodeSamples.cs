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

    public static void BarcodesInATable()
    {
        #region Sample: BarcodesInATable
        var parts = new List<Part>
        {
            new("Brake cable", "4006381333931", "A-07"),
            new("Saddle, black", "4006381333948", "C-12"),
        };

        var doc = new Document { Title = "Stock", Language = "en-GB" };
        var table = doc.AddSection().AddTable<Part>(CultureInfo.GetCultureInfo("en-GB"));
        table.AddColumn("Part", part => part.Name);
        // Columns that are drawn. A code is made smaller to fit its column: leave it the width it needs, and the padding.
        table.AddColumn("In shops", (cell, part) => cell.AddBarcode(part.Ean, BarcodeType.Ean13), width: 135);
        table.AddColumn("Shelf", (cell, part) => cell.AddQrCode($"SHELF:{part.Shelf}", altText: $"Shelf {part.Shelf}"), width: 70);
        table.AddRows(parts);

        doc.Save("stock.pdf");
        // Empty when every code is large enough to be scanned.
        foreach (var warning in doc.Warnings) Console.WriteLine(warning);
        #endregion
    }

    #region Types: BarcodesInATable
    public record Part(string Name, string Ean, string Shelf);
    #endregion

    public static void CodesAtAFixedPlace()
    {
        #region Sample: CodesAtAFixedPlace
        // A label of 4 by 6 inches. PrintScaling = false asks the viewer to print at exact size.
        var pdf = new PdfDocument { PrintScaling = false };
        var g = pdf.AddPage(new PageSize(PdfUnit.Inch(4), PdfUnit.Inch(6))).Graphics;
        g.DrawString("Parcel 4711", new PdfFont(PdfFontFamily.Arimo.Bold, 20), PdfColor.Black, 18, 40);

        // What it holds, the left and the top edge, and the width, with the light border.
        g.DrawQrCode("https://example.com/track/4711", 18, 60, 100);
        // For a label that gets dirty: up to 30% of the code can be damaged.
        g.DrawQrCode("https://example.com/track/4711", 150, 60, 120, QrErrorCorrection.High);
        // The value and its kind, the left and the top edge, the width and the height, with the number beneath.
        g.DrawBarcode("PARCEL-4711", BarcodeType.Code128, 18, 200, 252, 90);

        pdf.Save("parcel.pdf");
        #endregion
    }
}
