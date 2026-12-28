using System.Globalization;
using System.Text;
using System.Xml.Linq;
using NuxPdf;
using NuxPdf.Layout;

public static class ElectronicInvoiceSamples
{
    public static void ElectronicInvoice()
    {
        #region Sample: ElectronicInvoice
        // The data, which both the page and the XML are made from. All of it is made up.
        const string number = "2027-0042";
        var date = new DateTime(2027, 1, 13);
        var due = date.AddDays(30);
        var seller = new Party("Example Cycles GmbH", "Musterweg 1", "12345", "Musterstadt", "DE", "DE123456789");
        var buyer = new Party("Sample Bikes GmbH", "Beispielstr. 2", "54321", "Beispielstadt", "DE", null);
        const string iban = "DE89370400440532013000";
        Line[] lines = [new("Bicycle bell, brass", 10, 12.50m), new("Saddle, leather", 2, 80.00m)];
        const decimal rate = 19;
        decimal net = lines.Sum(line => line.Amount);
        decimal vat = Math.Round(net * rate / 100, 2, MidpointRounding.AwayFromZero);
        decimal total = net + vat;

        // 1. The page. An electronic invoice is PDF/A-3.
        var culture = CultureInfo.GetCultureInfo("en-GB");
        string Money(decimal amount) => amount.ToString("N2", culture) + " €";
        var doc = new Document { Title = "Invoice " + number, Author = seller.Name, Language = "en-GB", PdfA = PdfALevel.A3u };
        doc.PageSetup = new PageSetup { Size = PageSize.A4 };
        var section = doc.AddSection();
        section.AddHeading("Invoice " + number);
        section.AddParagraph($"{seller.Name}, {seller.Street}, {seller.Postcode} {seller.City}. VAT number {seller.VatNumber}");
        section.AddParagraph($"{buyer.Name}\n{buyer.Street}\n{buyer.Postcode} {buyer.City}");
        section.AddParagraph($"Date and delivery: {date.ToString("d MMMM yyyy", culture)}. Please pay by {due.ToString("d MMMM yyyy", culture)} to {iban}.");
        var table = section.AddTable();
        table.Border = null;
        table.RowBorder = new PdfPen(PdfColor.FromHex("#D0D5D8"), 0.5);
        table.AddColumn();
        foreach (int width in new[] { 60, 80, 90 }) table.AddColumn(width, TextAlignment.Right);
        table.AddHeaderRow("Item", "Quantity", "Price", "Amount");
        foreach (var line in lines) table.AddRow(line.Item, line.Quantity.ToString(culture), Money(line.Price), Money(line.Amount));
        table.AddRow("Net", "", "", Money(net));
        table.AddRow($"VAT {rate} %", "", "", Money(vat));
        table.AddRow("Total", "", "", Money(total)).TextStyle = new TextStyle { Bold = true };

        // 2. The same invoice as XML, in the form that Factur-X and ZUGFeRD have in common. NuxPdf does not make or check it.
        XNamespace rsm = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
        XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
        XNamespace udt = "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100";
        XElement E(string name, params object?[] content) => new(ram + name, content);
        string Amount(decimal amount) => amount.ToString("0.00", CultureInfo.InvariantCulture);
        XElement Day(DateTime day) => new(udt + "DateTimeString", new XAttribute("format", "102"), day.ToString("yyyyMMdd", CultureInfo.InvariantCulture));
        XElement Tax(params object?[] amounts) => E("ApplicableTradeTax", amounts.ElementAtOrDefault(0), E("TypeCode", "VAT"),
            amounts.ElementAtOrDefault(1), E("CategoryCode", "S"), E("RateApplicablePercent", rate));
        XElement Trader(string name, Party party) => E(name, E("Name", party.Name),
            E("PostalTradeAddress", E("PostcodeCode", party.Postcode), E("LineOne", party.Street), E("CityName", party.City), E("CountryID", party.Country)),
            party.VatNumber is null ? null : E("SpecifiedTaxRegistration", E("ID", new XAttribute("schemeID", "VA"), party.VatNumber)));

        var xml = new XElement(rsm + "CrossIndustryInvoice",
            new XAttribute(XNamespace.Xmlns + "rsm", rsm), new XAttribute(XNamespace.Xmlns + "ram", ram), new XAttribute(XNamespace.Xmlns + "udt", udt),
            new XElement(rsm + "ExchangedDocumentContext",
                E("GuidelineSpecifiedDocumentContextParameter", E("ID", "urn:cen.eu:en16931:2017"))),
            new XElement(rsm + "ExchangedDocument", E("ID", number), E("TypeCode", "380"), E("IssueDateTime", Day(date))),
            new XElement(rsm + "SupplyChainTradeTransaction",
                lines.Select((line, i) => E("IncludedSupplyChainTradeLineItem",
                    E("AssociatedDocumentLineDocument", E("LineID", i + 1)),
                    E("SpecifiedTradeProduct", E("Name", line.Item)),
                    E("SpecifiedLineTradeAgreement", E("NetPriceProductTradePrice", E("ChargeAmount", Amount(line.Price)))),
                    E("SpecifiedLineTradeDelivery", E("BilledQuantity", new XAttribute("unitCode", "C62"), line.Quantity)),
                    E("SpecifiedLineTradeSettlement", Tax(),
                        E("SpecifiedTradeSettlementLineMonetarySummation", E("LineTotalAmount", Amount(line.Amount)))))),
                E("ApplicableHeaderTradeAgreement", Trader("SellerTradeParty", seller), Trader("BuyerTradeParty", buyer)),
                E("ApplicableHeaderTradeDelivery", E("ActualDeliverySupplyChainEvent", E("OccurrenceDateTime", Day(date)))),
                E("ApplicableHeaderTradeSettlement",
                    E("InvoiceCurrencyCode", "EUR"),
                    E("SpecifiedTradeSettlementPaymentMeans", E("TypeCode", "58"), E("PayeePartyCreditorFinancialAccount", E("IBANID", iban))),
                    Tax(E("CalculatedAmount", Amount(vat)), E("BasisAmount", Amount(net))),
                    E("SpecifiedTradePaymentTerms", E("DueDateDateTime", Day(due))),
                    E("SpecifiedTradeSettlementHeaderMonetarySummation",
                        E("LineTotalAmount", Amount(net)), E("TaxBasisTotalAmount", Amount(net)),
                        E("TaxTotalAmount", new XAttribute("currencyID", "EUR"), Amount(vat)),
                        E("GrandTotalAmount", Amount(total)), E("DuePayableAmount", Amount(total))))));
        byte[] data = Encoding.UTF8.GetBytes("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n" + xml);

        // 3. The XML goes into the PDF, under the name that the standard gives it, and the metadata says so.
        PdfDocument pdf = doc.Render();
        pdf.AttachFile("factur-x.xml", data, "text/xml", PdfAttachmentRelationship.Alternative, "The invoice as data", modified: DateTimeOffset.Now);
        pdf.AddMetadata("urn:factur-x:pdfa:CrossIndustryDocument:invoice:1p0#", "fx", new Dictionary<string, string>
        {
            ["DocumentType"] = "INVOICE",
            ["DocumentFileName"] = "factur-x.xml",
            ["Version"] = "1.0",
            ["ConformanceLevel"] = "EN 16931",
        });
        pdf.Save("electronic-invoice.pdf");
        #endregion
    }

    #region Types: ElectronicInvoice
    public record Party(string Name, string Street, string Postcode, string City, string Country, string? VatNumber);

    public record Line(string Item, int Quantity, decimal Price)
    {
        public decimal Amount => Quantity * Price;
    }
    #endregion

    public static void AttachAFile()
    {
        #region Sample: AttachAFile
        using var pdf = PdfDocument.Open("report.pdf");

        byte[] numbers = Encoding.UTF8.GetBytes("month;total\n2027-01;1200\n2027-02;1350\n");
        pdf.AttachFile("sales.csv", numbers, "text/csv", PdfAttachmentRelationship.Data, "The numbers of the table");

        pdf.Save("report-with-numbers.pdf");
        #endregion
    }
}
