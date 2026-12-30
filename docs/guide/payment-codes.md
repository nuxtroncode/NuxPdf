---
title: Payment codes on invoices
description: Put a payment code on an invoice with NuxPdf, so that a banking app fills in the bank transfer. SEPA codes for transfers in euro, checked before they are made.
order: 56
---

# Payment codes on invoices

A customer scans the code with a banking app, and the app fills in the transfer: who is paid, the account, the amount and the number of the invoice.
Do not put the text of such a code together yourself: `PaymentCode.Sepa` checks the values and gives it to you.

## A transfer in euro (SEPA)

```csharp sample=SepaCode
using System.Globalization;
using NuxPdf;
using NuxPdf.Layout;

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

public record Invoice(string Number, decimal Total);
```

- `PaymentCode.Sepa(name, iban, amount, message)` gives a text. Every call that takes the text of a QR code takes it: `AddQrCode` in a section, a table cell, a footer or
  a frame, and `page.Graphics.DrawQrCode`. Leave out the `errorCorrection`: the guideline asks for `Medium`, the usual one.
- **Write the same in words beside the code**, as here. The guideline asks for it, and a screen reader cannot read the code.
- An `amount` of `null` leaves it to the payer. For a credit note, make no code.
- The BIC of the bank is needed only outside the European Economic Area, such as in Switzerland or in the United Kingdom: `bic: "..."`.
- The rules are those of the guideline EPC069-12 of the European Payments Council, version 3.1 of March 2024. **A bank may read such codes, and does not have to.** They
  are usual in Germany, Austria, Belgium, Finland and the Netherlands. Try a printed code with the banking apps of your customers before you send a thousand.
- The code has to be [large enough to be scanned](barcodes.md#how-large-a-qr-code-has-to-be). 38 mm, as above, is plenty.

## A reference with check digits

A message is for people. For a program that finds the invoice to a payment, give a creditor reference (ISO 11649) in its place: `RF`, two check digits, and your number.

```csharp sample=PaymentReference
using System.Globalization;
using NuxPdf;
using NuxPdf.Layout;

// Your own number, in a reference with check digits: a wrong digit is noticed before the money goes out.
string reference = PaymentCode.CreditorReference("20270042");
string code = PaymentCode.Sepa("Example Cycles GmbH", "DE89 3704 0044 0532 0130 00", 1249.50m, reference: reference);
Console.WriteLine(reference);

// One digit of this IBAN is wrong.
try { PaymentCode.Sepa("Example Cycles GmbH", "DE89 3704 0044 0532 0130 01", 1249.50m); }
catch (ArgumentException error) { Console.WriteLine(error.Message); }
```

It prints:

```text
RF3920270042
The check digits of the IBAN "DE89370400440532013001" do not match the rest, so a letter or a digit in it is wrong. Copy it again from the bank. (Parameter 'iban')
```

## What is checked

What is wrong throws where the code is made, so a loop over invoices can catch one and go on. The message says what to write instead.

| | |
|---|---|
| IBAN | Its country, how long it is there, and its check digits. Spaces may be in it. Only accounts in the countries of SEPA are taken (as of June 2026): no bank could make another transfer that the code asks for. A Swiss QR-IBAN is refused, as it is for Swiss francs alone: give the ordinary IBAN of the account |
| Amount | 0.01 to 999,999,999.99, with two decimals at most. More decimals are refused, not rounded: round as the total on the invoice is rounded |
| Name and message | Not longer than 70 and 140 characters, and without line breaks and invisible characters, such as those that come along when a text is copied from a web page. The name cannot be empty |
| Reference | Starts with `RF`, 5 to 25 letters and digits, and its check digits. A code holds a message or a reference, not both |
| BIC | 8 or 11 letters and digits |
| All of it | 331 bytes at most, where `ü` counts as two and `€` as three |

**Whether an account exists, and whose it is, only a bank knows.** Take the IBAN from your settings, not from a text that somebody sent.

An [electronic invoice](pdf-a.md#electronic-invoices) has the same facts as data for a program. The two go well together.
