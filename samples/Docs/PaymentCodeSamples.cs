using System.Globalization;
using NuxPdf;
using NuxPdf.Layout;

public static class PaymentCodeSamples
{
    public static void SepaCode()
    {
        #region Sample: SepaCode
        var invoice = new Invoice("2027-0042", 1249.50m);
        string seller = "Example Cycles GmbH", iban = "DE89 3704 0044 0532 0130 00", message = $"Invoice {invoice.Number}";

        var doc = new Document { Title = $"Invoice {invoice.Number}", Language = "en-GB" };
        doc.PageSetup = new PageSetup { Size = new PageSize(595, 298) };
        var section = doc.AddSection();
        section.AddHeading($"Invoice {invoice.Number}");

        // The code, and beside it the same in words, for everybody who does not scan.
        var pay = section.AddSideBySide();
        // Say what the code is for, not what it holds.
        pay.AddBox(PdfUnit.Mm(42)).AddQrCode(PaymentCode.Sepa(seller, iban, invoice.Total, message),
            width: PdfUnit.Mm(38), altText: "QR code for the bank transfer");
        var words = pay.AddBox();
        words.AddParagraph("Pay with your banking app: scan the code.");
        words.AddParagraph($"To: {seller}");
        words.AddParagraph($"IBAN: {iban}");
        words.AddParagraph("Amount: EUR " + invoice.Total.ToString("N2", CultureInfo.GetCultureInfo("en-GB")));
        words.AddParagraph($"Message: {message}");

        doc.Save("invoice-with-code.pdf");
        // Empty when every code is large enough to be scanned.
        foreach (var warning in doc.Warnings) Console.WriteLine(warning);
        #endregion
    }

    #region Types: SepaCode
    public record Invoice(string Number, decimal Total);
    #endregion

    public static void PaymentReference()
    {
        #region Sample: PaymentReference
        // Your own number, in a reference with check digits: a wrong digit is noticed before the money goes out.
        string reference = PaymentCode.CreditorReference("20270042");
        string code = PaymentCode.Sepa("Example Cycles GmbH", "DE89 3704 0044 0532 0130 00", 1249.50m, reference: reference);
        Console.WriteLine(reference);

        // One digit of this IBAN is wrong.
        try { PaymentCode.Sepa("Example Cycles GmbH", "DE89 3704 0044 0532 0130 01", 1249.50m); }
        catch (ArgumentException error) { Console.WriteLine(error.Message); }
        #endregion
    }
}
