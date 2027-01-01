// Shows that NuxPdf, NuxPdf.Signing, NuxPdf.Hyphenation and the packages with the fonts of a language work in a program that was compiled with Native AOT: makes a PDF with each of the parts that
// could need more of .NET than such a program has, and saves them for qpdf to check.
//   dotnet publish tools/AotCheck -c Release -o <folder>
//   <folder>/AotCheck tests/assets <folder for the PDFs>
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Signing;

if (args.Length != 2) { Console.Error.WriteLine("usage: AotCheck <tests/assets> <folder for the PDFs>"); return 2; }
if (RuntimeFeature.IsDynamicCodeSupported) { Console.Error.WriteLine("FAIL: this program was not compiled with Native AOT."); return 1; }
string assets = args[0], folder = args[1];
Directory.CreateDirectory(folder);
int saved = 0;

// A document from objects, with own fonts, pictures, charts and codes, as PDF/A with an attached file.
var fonts = new PdfFontCollection().AddFile(Path.Combine(assets, "DejaVuSans.ttf"));
var sales = Enumerable.Range(1, 12).Select(month => new Sale(new DateOnly(2027, month, 1), 1000m + 37 * month)).ToList();
var doc = new Document { Title = "Sales", Language = "en-GB", Font = fonts.GetFamily("DejaVu Sans"), PdfA = PdfALevel.A3u };
var section = doc.AddSection();
section.AddImage(PdfImage.FromFile(Path.Combine(assets, "logo.png")), 100, altText: "Logo");
section.AddImage(PdfImage.FromFile(Path.Combine(assets, "photo.jpg")), 100, altText: "Photo");
section.AddImage(PdfImage.FromFile(Path.Combine(assets, "svg", "plan.svg"), new PdfImageOptions { Fonts = fonts }), 100, altText: "Plan");
var table = section.AddTable<Sale>(CultureInfo.GetCultureInfo("en-GB"));
table.AddColumn("Month", sale => sale.Month, "MMMM yyyy");
table.AddColumn("Amount", sale => sale.Amount, "N2");
table.AddRows(sales, "none");
section.AddBarChart("Sales", sales, sale => sale.Month, sale => sale.Amount);
section.AddMarkdown("# Notes\n\n- one &copy;\n  - `two` [three](https://www.nuxpdf.com)\n\n|a|\n|-|\n|b|", headingLevel: 2);
section.AddQrCode("https://www.nuxpdf.com");
doc.Hyphenation.Add(LanguagePatterns.For("en-GB"));
section.AddQrCode(PaymentCode.Sepa("Example Cycles GmbH", "DE89370400440532013000", 1249.50m, "Invoice 2027-0042"));
section.AddBarcode("DN-2027-00410");
section.AddBarcode("(00)395212340000004173", BarcodeType.Gs1_128);
section.AddQrCode("(01)09521234000129(10)A1234", gs1: true);
section.AddDataMatrix("(01)09521234000129(10)A1234", gs1: true);
section.AddDataMatrix("Größe 42 部品", rectangular: true);
var archive = doc.Render();
archive.AttachFile("data.xml", "<a/>"u8.ToArray(), "text/xml", PdfAttachmentRelationship.Data, "The data", DateTimeOffset.UtcNow);
Save("document", archive.ToArray());

// Georgian, Armenian and Amharic, with the font of a package for each.
var languages = new Document { Title = "Languages", Language = "en-GB", Font = PdfFontFamily.Arimo.WithFallback(PdfFontFamily.Georgian, PdfFontFamily.Armenian, PdfFontFamily.Amharic), PdfA = PdfALevel.A2u };
languages.AddSection().AddParagraph("ინვოისი, Հաշիվ, ").AddBold("ደረሰኝ");
Save("languages", languages.ToArray());
Require(languages.Warnings.Count == 0, "a font for each language");

// A form, made, filled in and flattened.
var form = new Document { Title = "Form", Language = "en-GB" };
form.AddSection().AddTextField("name", "Name");
var filled = PdfDocument.Open(form.ToArray());
filled.Form["name"].SetValue("Anna Example");
Require(PdfDocument.Open(filled.ToArray()).Form["name"].Value == "Anna Example", "the value of the field");
filled.Form.Flatten();
Save("form", filled.ToArray());

// Protected with a password, and files with each older kind of protection.
archive = PdfDocument.Open(form.ToArray());
archive.Security.Encrypt("", "owner");
Save("protected", archive.ToArray());
Require(PdfDocument.Open(archive.ToArray(), "owner").Security.HasOwnerAccess, "the owner password");
foreach (string name in new[] { "enc-rc4", "enc-aes128", "enc-aes256" })
{
    var opened = PdfDocument.Open(Path.Combine(assets, name + ".pdf"), "owner");
    opened.Security.RemoveEncryption();
    Save(name, opened.ToArray());
}

// Signed, with each kind of key, and checked. A signer reads every file back before it gives it out.
using var ec = ECDsa.Create(ECCurve.NamedCurves.nistP256);
using var rsa = RSA.Create(2048);
foreach (var (name, request) in new[] { ("signed-ecdsa", new CertificateRequest("CN=Test", ec, HashAlgorithmName.SHA256)), ("signed-rsa", new CertificateRequest("CN=Test", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)) })
{
    using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddDays(1));
    byte[] signed = new PdfSigner(certificate) { Box = new PdfSignatureBox(pageIndex: 0, new PdfRect(72, 200, 210, 60)) }.Sign(form.ToArray());
    Save(name, signed);
    var checker = new PdfSignatureChecker([certificate]) { AcceptUnknownRevocation = true };
    Require(checker.Check(signed).Problems.Count == 0 && checker.Check(new PdfSigner(certificate).Sign(signed)).Signatures.Count == 2, name + " passes the check: " + string.Join(" ", checker.Check(signed).Problems));
    signed[signed.Length / 2] ^= 1;
    Require(checker.Check(signed).Problems.Count > 0, name + " does not pass it when a byte is changed");
}
Console.WriteLine($"Native AOT OK: {saved} PDFs saved by .NET {Environment.Version}.");
return 0;

void Save(string name, byte[] pdf)
{
    Require(PdfDocument.Open(pdf).Pages.Count > 0, name + " has pages");
    File.WriteAllBytes(Path.Combine(folder, name + ".pdf"), pdf);
    saved++;
}

static void Require(bool holds, string what)
{
    if (!holds) throw new InvalidOperationException("Not as it should be: " + what);
}

internal sealed record Sale(DateOnly Month, decimal Amount);
