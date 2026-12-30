---
title: PDF/A and electronic invoices
description: Save a document as PDF/A for an archive, see all that stands in the way at once, attach files, and make an electronic invoice (Factur-X, ZUGFeRD, XRechnung).
order: 125
---

# PDF/A and electronic invoices

PDF/A is a standard (ISO 19005) for files that have to look the same in many years. Such a file holds all it needs, its fonts too, and
says in its metadata that it is PDF/A. Archives, courts and public offices ask for it, and electronic invoices are built on it.

## Save as PDF/A

Set `PdfA`, on a `Document` or on a `PdfDocument`:

```csharp sample=SaveAsPdfA
using NuxPdf;
using NuxPdf.Layout;

var doc = new Document { Title = "Annual report", Language = "en-GB", PdfA = PdfALevel.A2u };
var section = doc.AddSection();
section.AddHeading("Annual report");
section.AddParagraph("To be kept for ten years.");

doc.Save("annual-report-kept.pdf");
```

| Value | What the file is | For |
|---|---|---|
| `PdfALevel.A2u` | PDF/A-2u, without attached files | Archives |
| `PdfALevel.A3u` | PDF/A-3u, the same with attached files of any kind | Electronic invoices |
| `PdfALevel.None` | An ordinary PDF, the default | |

If you are asked for "PDF/A-2b" or "PDF/A-3b", use these too: level u has all the rules of level b, and one more, that the text
can be searched and copied.

NuxPdf adds the statement that the file is PDF/A and a description of its colors, and marks links as printed. The pages look as they do without it.

## When something is in the way

A document that would not be PDF/A is not saved. `Save` throws `InvalidOperationException`, writes nothing, and names everything
that is in the way, each with the first page that has it and with what to do:

```csharp sample=WhatIsInTheWay
using NuxPdf;
using NuxPdf.Layout;

var pdf = new PdfDocument { PdfA = PdfALevel.A2u };
var page = pdf.AddPage(PageSize.A4);
// Helvetica is one of the standard fonts, which a viewer brings and the file does not hold.
page.Graphics.DrawString("Minutes of the meeting", new PdfFont(PdfFontFace.Helvetica, 12), PdfColor.Black, 72, 72);
pdf.Security.Encrypt("open-me", "change-me");

try
{
    pdf.Save("minutes.pdf");
}
catch (InvalidOperationException e)
{
    Console.WriteLine(e.Message);
}
```

It prints:

```text output=WhatIsInTheWay
The document cannot be saved as PDF/A-2u, and nothing was saved. 2 things are in the way, each named with the first page that has it:
1. The document is protected with a password, which PDF/A does not allow. Leave out Security.Encrypt.
2. Page 1 has text in Helvetica, a standard font, which is not in the file. Use PdfFontFamily.Arimo, whose letters are as wide, or a font of your own.
```

| In the document | In a PDF/A file |
|---|---|
| Text in Arimo, Tinos, Cousine or a [font of your own](fonts.md) | Allowed: these fonts are in the file |
| Text in a standard font, such as `PdfFontFace.Helvetica` | Refused, with the font to use in its place |
| A character that the font lacks, and its [fallback fonts](fonts.md) too | Refused |
| PNG, JPEG and SVG pictures, with transparency too, and `SetOpacity` | Allowed. The colors of a picture are taken as sRGB, as in every PDF that NuxPdf makes. A color profile in it is not used: [Images](images.md#colors-of-a-photo) says what that means for photos |
| A JPEG picture in CMYK, the colors of a printing press | Refused: save the picture as RGB |
| Tables, links, bookmarks, footnotes, barcodes, charts, page numbers | Allowed |
| [Form fields](make-forms.md) of your own, filled in or flattened | Allowed, unless a value could not be drawn. See [Names in Japanese, Thai and other scripts](forms.md#names-in-japanese-thai-and-other-scripts) |
| [Attached files](#attach-a-file) | Allowed in `A3u`, refused in `A2u` |
| [Password protection](password-protection.md) | Refused |
| A document that was opened from a file, or a page of one, imported or drawn | Refused: see below |
| `Catalog`, `Trailer`, `Dictionary` and other low-level objects asked for | Refused: anything can have been changed there |
| A page smaller than 3 or larger than 14,400 points; a title or the address of a link longer than 32,767 bytes | Refused |
| A line of text of more than 16,000 characters; more than 25 calls of `Graphics.Save()` in one another | Refused |

A standard font is not replaced without a word, as the text would look a little different. The font that the message names has
letters of the same width, so no line moves.

`PdfDocument.Merge` keeps the level when all the documents have the same one. A document that was opened from a file has none.

## A PDF/A file of somebody else

A file that says it is PDF/A can be opened, changed and saved like any other. It then does not say so any more, because NuxPdf does not check whether it
is still true: saving takes the statement out of the metadata, and `pdf.Warnings` has a `ConformanceMarkRemoved` that gives the reason. The pages
stay as they are.

- The statement stays when a file is only opened and saved, also with another title, author or other value in `Info`
  of at most 32,767 bytes.
- To ask for `Form`, `Outline`, `Catalog`, or the `Graphics` or `Dictionary` of a page counts as a change, also when you do nothing with
  it, as they can be changed at any time after.
- It goes too when the file was damaged or protected, for PDF/A-1 unless you set `pdf.CompressObjects = false`, and always for
  PDF/A-4, which NuxPdf does not write.
- Metadata that NuxPdf cannot read stays as it is, with a `MetadataNotUpdated`. That warning says so when the statement is still in it
  after a change.
- The statement that a file is PDF/UA goes in the same way, with a warning of its own: see
  [Say that a file is PDF/UA](accessibility.md#say-that-a-file-is-pdf-ua). To make a file that is both, set `PdfUA` beside `PdfA`:
  [Save as PDF/UA](accessibility.md#save-as-pdf-ua).

## Attach a file

`AttachFile` puts a file of any kind into a PDF. Viewers list it among the attachments. It works for a new document and for one that was
opened, which keeps the files it has, with PDF/A and without:

```csharp sample=AttachAFile
using System.Globalization;
using System.Text;
using System.Xml.Linq;
using NuxPdf;
using NuxPdf.Layout;

using var pdf = PdfDocument.Open("report.pdf");

byte[] numbers = Encoding.UTF8.GetBytes("month;total\n2027-01;1200\n2027-02;1350\n");
pdf.AttachFile("sales.csv", numbers, "text/csv", PdfAttachmentRelationship.Data, "The numbers of the table");

pdf.Save("report-with-numbers.pdf");
```

Only the name and the bytes are required. The relationship says what the file is to the document: `Source`, `Data`, `Alternative`,
`Supplement`, or `Unspecified`. A second file of the same name is refused. For a `Document`, call `Render()` first and attach the
file to the `PdfDocument` it returns.

## Electronic invoices

An electronic invoice of the kind Factur-X or ZUGFeRD, which are the same, is a PDF/A-3 file that a person reads, with the same invoice as
XML attached for a program. `AttachInvoice` takes the XML and does the rest: it sets `PdfA`, attaches the file under the name and with the
relationship and the date that the standard asks for, and says so in the metadata.

```csharp sample=AttachInvoiceDataFromAFile
using NuxPdf;
using NuxPdf.Layout;

var doc = new Document { Title = "Invoice 2027-0042", Language = "en-GB" };
doc.AddSection().AddHeading("Invoice 2027-0042");   // and the rest of the page, with what the XML says

// The invoice as XML, which another program made. Its bytes go into the PDF as they are.
const string file = "invoice-data.xml";
PdfDocument pdf = doc.Render();
pdf.AttachInvoice(File.ReadAllBytes(file), modified: File.GetLastWriteTime(file));
pdf.Save("invoice-with-data.pdf");
```

- **NuxPdf does not make the XML, and does not check what the invoice says.** It looks whether the bytes are XML of the right kind, and which profile it names. The page has to say what the XML says, and NuxPdf does not compare the two.
- **Give it the bytes of the file,** and not a text or XML that was read and written again: that can change it. `modified` is its date, and the time of the call without it.
- **It is a method of `PdfDocument`.** For a `Document`, call `Render()` first, as above. A PDF that was opened is refused, as the pages have to be made with NuxPdf, and so is a second invoice.
- **Leave `PdfA` out,** and use fonts that are in the file, as for every PDF/A: `Save` names what is in the way.

The profile says how much of the invoice the XML has. `AttachInvoice` takes it from the XML:

| `InvoiceProfile` | In the metadata | `Version` there | Attached as | Relationship |
|---|---|---|---|---|
| `Minimum` | MINIMUM | 1.0 | `factur-x.xml` | Data |
| `BasicWL` | BASIC WL | 1.0 | `factur-x.xml` | Data |
| `Basic` | BASIC | 1.0 | `factur-x.xml` | Alternative |
| `EN16931` | EN 16931 | 1.0 | `factur-x.xml` | Alternative |
| `Extended` | EXTENDED | 1.0 | `factur-x.xml` | Alternative |
| `XRechnung` | XRECHNUNG | that of XRechnung, such as 3.0, from its name in the XML | `xrechnung.xml` | Alternative |

In Germany MINIMUM and BASIC WL are no electronic invoices. In France MINIMUM does not meet the rules for them, BASIC WL does only until 1 September 2027, and
XRECHNUNG is not for invoices from a French seller to a French buyer. NuxPdf does not look where an invoice goes.

Where the XML names no profile, or one that NuxPdf does not know, the call throws `ArgumentException`. Say then which it is:
`pdf.AttachInvoice(xml, InvoiceProfile.Extended)`. Where the two differ, it throws too, and for an XRechnung without a version in its name. Refused as well are UBL, the
other form of XRechnung, which is sent without a PDF, XML that is in another encoding than UTF-8, UTF-16 or ISO-8859-1, two different profiles, a `<!DOCTYPE>`, elements nested more than 100 deep, and more than 20 MB.

What the standard also asks for, and NuxPdf does not check: the invoice on the page is text and not a picture. Files attached beside the XML, with `AttachFile`, are
PDF, TXT, GIF, TIFF, JPG, CSV, XML, JSON, XLS, XLSX or ODS. The same invoice in a second form is named `factur-xubl.xml` or `factur-xedifact.edi`.

### The page and the XML from the same data

This program is whole. The people, the numbers and the bank account are made up:

```csharp sample=ElectronicInvoice
using System.Globalization;
using System.Text;
using System.Xml.Linq;
using NuxPdf;
using NuxPdf.Layout;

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

// 1. The page.
var culture = CultureInfo.GetCultureInfo("en-GB");
string Money(decimal amount) => amount.ToString("N2", culture) + " €";
var doc = new Document { Title = "Invoice " + number, Author = seller.Name, Language = "en-GB" };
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

// 2. The same invoice as XML, in the form that Factur-X and ZUGFeRD have in common. NuxPdf does not make it, or check what it says.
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
pdf.AttachInvoice(data);
pdf.Save("electronic-invoice.pdf");

public record Party(string Name, string Street, string Postcode, string City, string Country, string? VatNumber);

public record Line(string Item, int Quantity, decimal Price)
{
    public decimal Amount => Quantity * Price;
}
```

Have a validator for electronic invoices check a file of each kind you send: what is required differs with the country, the tax and the
customer. This invoice was checked once, with veraPDF as PDF/A-3u and with such a validator against EN 16931, and passed both. Rules that a
country or a customer has beside EN 16931 were not part of that. For what belongs to the PDF, NuxPdf follows Factur-X 1.10, the same as
ZUGFeRD 2.6, which applies from 4 January 2027. Use a validator that knows this version.

### Step by step, for special cases

France also allows the relationships Source and Data for BASIC, EN 16931 and EXTENDED. For that, or for a value in the metadata that
`AttachInvoice` does not write, do in its place what it does, on what `Render()` returns:

1. Set `PdfA` to `PdfALevel.A3u`.
2. Call `AttachFile` with the name in the table, the bytes, `"text/xml"`, the relationship, a description, and `modified`: the date is required.
3. Call `AddMetadata` with the namespace `urn:factur-x:pdfa:CrossIndustryDocument:invoice:1p0#`, the prefix `fx`, and four properties:
   `DocumentType` is `INVOICE`, `DocumentFileName` the name of the file, `Version` and `ConformanceLevel` as in the table, for the profile that
   the XML names. The file then differs from that of `AttachInvoice` in one text: the description of the four properties is named `fx`, and not
   "Factur-X PDFA Extension Schema".

### Properties of your own in the metadata

`AddMetadata` writes the texts you give it into the metadata of the file (XMP), under the namespace and the prefix you name. With PDF/A it also writes the
description of them, without which a validator refuses the file. An opened document gets them too, and keeps its others. The title, the author and the dates are set with
`Info`, not here.

## What it does not do

- It does not turn a file that is there into PDF/A. NuxPdf saves as PDF/A only what it made itself, because it does not check what other
  programs wrote. A file that NuxPdf wrote and opens again is such a file too: set `PdfA` in the program that makes it.
- There are no levels "a", which says that the tags describe the document rightly: that is for a person to judge. A file keeps its
  [tags](accessibility.md) at level u. There is no PDF/A-1 and no PDF/A-4.
- It does not replace a validator. veraPDF checks samples of NuxPdf on every change; where it matters, have it or another validator check your files.
- A font file whose own tables disagree about the widths of its letters is not noticed. A validator names rule 6.2.11.5 then. Such fonts are rare.
- It does not list, read or take out the files that are attached to a PDF, except all of them: see
  [Before you pass a file on](existing-pdfs.md#before-you-pass-a-file-on).
- `ImportPages` and `Merge` leave attached files behind, with a warning, unless you ask for them: see [What is attached to a file](existing-pdfs.md#what-is-attached-to-a-file).
- Merged electronic invoices are no electronic invoice, also with their XML attached: a file can have one, and a program that reads it books the first and misses the
  others. Keep each invoice as a file of its own, or attach the whole files to a new document with `AttachFile`.
- Whether the licence of a font allows you to put it into a file is for you to look up.
