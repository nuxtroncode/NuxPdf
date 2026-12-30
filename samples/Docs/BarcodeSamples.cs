using System.Globalization;
using NuxPdf;
using NuxPdf.Layout;

public static class BarcodeSamples
{
    public static void BarcodesInATable()
    {
        #region Sample: BarcodesInATable
        var parts = new List<Part>
        {
            new("Brake cable", "9521234000013", "A-07"),
            new("Saddle, black", "9521234000020", "C-12"),
            new("Bell, brass", "9521234000037", "A-02"),
            new("Pump", "9521234000044", "D-01"),
            new("Front light", "9521234000051", "B-05"),
            new("Lock with two keys", "9521234000068", "B-11"),
        };

        var doc = new Document { Title = "Stock", Language = "en-GB" };
        var section = doc.AddSection();
        section.AddHeading("Spare parts");
        var table = section.AddTable<Part>(CultureInfo.GetCultureInfo("en-GB"));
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

    public static void ALabelForAPallet()
    {
        #region Sample: ALabelForAPallet
        // Invented numbers: a company has its own from GS1. The last digit of each is its check digit.
        string product = "09521234000129", pallet = "395212340000004173";
        int cartons = 40;
        var bestBefore = new DateOnly(2027, 12, 31);

        var doc = new Document { Title = "Label for a pallet", Language = "en-GB", PrintScaling = false };
        doc.PageSetup = new PageSetup { Size = new PageSize(PdfUnit.Mm(148), PdfUnit.Mm(210)), Margins = new Margins(PdfUnit.Mm(6)) };
        var section = doc.AddSection();
        section.AddHeading("Example Foods Ltd");
        section.AddParagraph($"Product {product}, {cartons} cartons, best before {bestBefore.ToString("d MMMM yyyy", CultureInfo.InvariantCulture)}");

        // (02) the product in the cartons, (15) best before, (37) how many. NuxPdf checks each value and takes the brackets out of the code.
        string date = bestBefore.ToString("yyMMdd", CultureInfo.InvariantCulture);
        section.AddBarcode($"(02){product}(15){date}(37){cartons}", BarcodeType.Gs1_128, altText: "Barcode of the product, its date and the number of cartons");
        // The number of the pallet has a barcode of its own.
        section.AddBarcode($"(00){pallet}", BarcodeType.Gs1_128, altText: "Barcode of the number of the pallet");

        doc.Save("pallet-label.pdf");
        // Empty when every code is large enough to be scanned.
        foreach (var warning in doc.Warnings) Console.WriteLine(warning);
        #endregion
    }

    public static void AMedicineBoxAndAPart()
    {
        #region Sample: AMedicineBoxAndAPart
        // Invented numbers. The last digit of the product number is its check digit.
        string product = "09521234003458", serial = "K7M2Q9X4T1", lot = "B2217";
        var expiry = new DateOnly(2027, 12, 31);
        var culture = CultureInfo.InvariantCulture;

        var doc = new Document { Title = "Labels", Language = "en-GB", PrintScaling = false };
        doc.PageSetup = new PageSetup { Size = new PageSize(PdfUnit.Mm(105), PdfUnit.Mm(100)), Margins = new Margins(PdfUnit.Mm(6)) };
        var section = doc.AddSection();
        section.AddHeading("Exampril 10 mg");

        // The code, and the same facts beside it for people.
        var row = section.AddTable();
        row.Border = null;
        row.AddColumn(PdfUnit.Mm(20));
        row.AddColumn();
        var cells = row.AddRow();
        cells[0].AddDataMatrix($"(01){product}(21){serial}(17){expiry.ToString("yyMMdd", culture)}(10){lot}", altText: "Code with the product, serial number, expiry date and lot", gs1: true);
        cells[1].AddParagraph($"PC {product}\nSN {serial}\nEXP {expiry.ToString("MM.yyyy", culture)}\nLOT {lot}");

        // A part: any text, without gs1. A low and wide code is for a narrow place.
        section.AddParagraph("Bearing 6204, order 0815");
        section.AddDataMatrix("BRG-6204-2RS/0815", altText: "Code of the bearing");
        section.AddDataMatrix("BRG-6204-2RS/0815", altText: "Code of the bearing", rectangular: true);

        doc.Save("small-labels.pdf");
        // Empty when every code is large enough to be scanned.
        foreach (var warning in doc.Warnings) Console.WriteLine(warning);
        #endregion
    }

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
