---
title: Sign PDFs
description: Sign a PDF with a certificate, visibly or not, with a key in the program or in a key service, and add a second signature without breaking the first.
order: 115
---

# Sign PDFs

Signing is in a package of its own, `NuxPdf.Signing`, always in the same version as `NuxPdf`:

```text
dotnet add package NuxPdf.Signing --prerelease
```

It brings `NuxPdf` along, and one package from Microsoft, `System.Security.Cryptography.Pkcs`, which is MIT-licensed too.

You need a certificate with a private key. NuxPdf makes none and sells none. An issuer gives it to you, or your company has one.

## Sign a document

```csharp sample=SignADocument
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Signing;

// A certificate made up here, to try it with: no viewer trusts it. A real
// one comes from an issuer, mostly as a file with its key and a password:
// X509CertificateLoader.LoadPkcs12FromFile("anna.pfx", password)
using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
var request = new CertificateRequest("CN=Anna Example", key, HashAlgorithmName.SHA256);
using var certificate = request.CreateSelfSigned(
    DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddYears(1));

var doc = new Document { Title = "Agreement", Language = "en" };
doc.AddSection().AddParagraph("Anna lets the garden shed to Ben for 20 euros a month.");

var signer = new PdfSigner(certificate)
{
    Reason = "I agree",
    Location = "Dublin",
    // In points from the top left corner of the first page. Without a box
    // the signature shows on no page and is as good.
    Box = new PdfSignatureBox(pageIndex: 0, new PdfRect(72, 200, 210, 60)),
};
// Signing is the last step: what is saved with NuxPdf afterwards is no longer signed.
File.WriteAllBytes("agreement.pdf", signer.Sign(doc.Render().ToArray()));
```

- **Sign last.** A signature is over the bytes of the finished file. Saving a signed file with NuxPdf breaks it, and
  `pdf.Warnings` then says `SignatureBroken`.
- `Sign` also takes two paths: `signer.Sign("contract.pdf", "contract-signed.pdf")`.
- The box shows "Signed by" with the name on the certificate, the date and time of the computer, and the reason if there is one, each on a line of its own. The words "Signed by" are English in every document.
  The text is black Arimo, 12 points or as much smaller as it needs to fit, down to 4. A thin gray line goes round the box, and
  the page shows through it. `Draw` replaces all of it, the line too, with what you draw, a picture for one.
- What the box shows proves nothing: whether the signature is valid, a viewer says beside the page.
- For a protected file, set `Password`. The file stays protected as it is.
- `OtherCertificates` takes the certificates between yours and the root. Add them if your issuer gave you some, because a viewer may not find
  them otherwise. NuxPdf never goes online for them.

## Put the box above a signature line

Give the line a fixed place on the page, in a [text frame](labels-and-fixed-positions.md), and compute the box from it:

```csharp sample=SignAboveALine
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Signing;

using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
var request = new CertificateRequest("CN=Anna Example", key, HashAlgorithmName.SHA256);
using var certificate = request.CreateSelfSigned(
    DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddYears(1));

var doc = new Document { Title = "Contract", Language = "en" };
var section = doc.AddSection();
section.AddHeading("Contract");
section.AddParagraph("Anna paints the fence of Ben by 1 June, for 300 euros.");

// The signature line, at a fixed place measured from the edges of the page.
var line = section.AddTextFrame(left: 72, top: 640, width: 220);
line.HorizontalReference = FrameReference.Page;
line.VerticalReference = FrameReference.Page;
line.AddParagraph("Anna Example, painter").Borders = new Borders { Top = new PdfPen(PdfColor.Black, 0.75) };

// The box ends 4 points above the line and is as wide as it.
const double height = 56;
var above = new PdfRect(line.Left, line.Top - 4 - height, 220, height);
// The frame is on the last page, because it was added last.
using var pdf = doc.Render();
var signer = new PdfSigner(certificate) { Box = new PdfSignatureBox(pdf.Pages.Count - 1, above) };
File.WriteAllBytes("contract-with-a-line.pdf", signer.Sign(pdf.ToArray()));
```

Check that the text of the last page ends above the box: neither the frame nor the box takes room in the text.

## Add a second signature, with a key that is elsewhere

A key service or a security device signs without giving out the key. Give `PdfSigner` the certificate and a function that gets a hash
and returns its signature:

```csharp sample=SignWithAKeyElsewhere
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Signing;

// The key stands for one in a key service, which never gives it out.
using var service = ECDsa.Create(ECCurve.NamedCurves.nistP256);
var request = new CertificateRequest("CN=Ben Example", service, HashAlgorithmName.SHA256);
using var made = request.CreateSelfSigned(
    DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddYears(1));

// The program has the certificate without its key.
using var certificate = X509CertificateLoader.LoadCertificate(made.RawData);
var signer = new PdfSigner(certificate, async (hash, cancel) =>
{
    await Task.Delay(10, cancel);           // here the program asks the service
    return service.SignHash(hash.Span);
})
{
    Box = new PdfSignatureBox(0, new PdfRect(310, 200, 210, 60))
    {
        Draw = (graphics, size) => graphics.DrawText("Ben Example\nTenant",
            new PdfFont(PdfFontFamily.Tinos.Italic, 18), PdfColor.Black, new PdfRect(8, 6, size.Width - 16, size.Height - 12)),
    },
};
// The file is signed already. Nothing in it changes, so Anna's signature stays valid.
byte[] signed = await signer.SignAsync(File.ReadAllBytes("agreement.pdf"));
File.WriteAllBytes("agreement-signed-by-both.pdf", signed);
```

- The hash is SHA-256, for the curve P-384 SHA-384 and for P-521 SHA-512. **Do not hash it again**: choose the call of the service
  that signs a hash, or a digest.
- For an RSA key the padding is PKCS #1 v1.5, which services call `RS256` or `RSASSA_PKCS1_V1_5_SHA_256`. For an ECDSA key both usual forms of a signature are taken.
- The function is called once for each file. What it returns is checked against the certificate, and refused if it does not fit.
- `Sign` refuses such a signer, because it would have to block a thread. Use `SignAsync`.
- A key that .NET itself can use without asking anybody, from the certificate store of Windows for one, needs no function.
- **A card or a key that asks for a PIN** does not work without a function: NuxPdf opens no window, which would stop a server for ever, and
  signing then ends with a `CryptographicException`. Give the PIN in your function, through what the maker of the card offers for .NET, and sign the hash there.

## Sign a field that is in the file

`FieldName = "tenant"` signs the empty signature field of that name, where it lies on its page. If the file has no such field, a new one with that
name is made: check the spelling. Without a name, NuxPdf makes a new field with a name that is free.

A field can say which other fields its signature locks. NuxPdf makes those read-only when it signs, except push buttons, other signature fields and
what an earlier signature has locked already.

NuxPdf asks the signatures that are in the file first. One that certifies the document may allow no other signature, or only one in a field that is
there; one can also lock fields. A signature that a page shows and the form of the file does not list is asked too. What they forbid
is refused with `PdfNotSupportedException`.

## Sign a file from somebody else

```csharp sample=SignAFileThatCameIn
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Signing;

using var key = RSA.Create(3072);
var request = new CertificateRequest("CN=Carla Example", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
using var certificate = request.CreateSelfSigned(
    DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddYears(1));

try
{
    // Written whole or not at all. The first file is not changed.
    new PdfSigner(certificate).Sign("contract.pdf", "contract-signed.pdf");
    Console.WriteLine("Signed.");
}
catch (PdfException refused)
{
    // Damaged, locked by a signature it has, protected, or a form that viewers draw anew.
    Console.WriteLine("Not signed: " + refused.Message);
}
```

**You sign what is in the file, also what you do not see.** A file can be prepared so that it looks different after it was signed, with hidden
layers or a script. NuxPdf does not look for that. If the file has no signature yet, open it with NuxPdf and save it, which leaves out what nothing in it refers to, look at the
result, and sign that. [Before you pass a file on](existing-pdfs.md#before-you-pass-a-file-on) takes out more.

## What a signature shows, and what it does not

- It shows that the file was not changed since, and which certificate signed it.
- **It does not prove the time.** The date is what the clock of the signing computer said. NuxPdf adds no time stamp. Once the certificate has run
  out or was withdrawn, a viewer can no longer tell whether it was still good on the day, and may stop calling the signature
  valid. For files that have to be checked years later, that is not enough.
- **It does not prove who somebody is.** The issuer of the certificate vouches for the name. Viewers trust only the issuers on
  their own lists, and warn about a certificate that you made yourself.
- **NuxPdf does not judge the certificate for you.** It refuses one that has run out, has a weak key or is not meant for signing. It does not look at
  who issued it, whether it was withdrawn, or how the certificate itself was signed, so a viewer may still reject it.
- Whether it binds anybody in law depends on the certificate, the country and the kind of document. NuxPdf promises nothing about it.

It is a signature of the kind PAdES B-B (ETSI EN 319 142-1). Keys can be RSA with 2,048 bits or more, or ECDSA on P-256, P-384 or P-521. For a new
certificate choose P-256, or RSA with 3,072 bits: European guidance phases out shorter RSA keys by the end of 2028.

## When something goes wrong

| What happens | Exception | What to do |
| --- | --- | --- |
| The file is damaged | `PdfFormatException` | Without a signature in it: open it, save it, look at it, sign the saved file. A damaged file that has a signature cannot be saved without breaking that: ask for the file again. |
| The file has an XFA form, or asks viewers to draw its fields anew (`/NeedAppearances`), so it could look different after signing | `PdfNotSupportedException` | Make the fields part of the pages with `pdf.Form!.Flatten()`, save, and sign the saved file. |
| The file has usage rights, or a table that cannot be added to | `PdfNotSupportedException` | Open it, save it, and sign the saved file. |
| A signature in the file allows no other, or only in a field that is there | `PdfNotSupportedException` | Set `FieldName` to an empty field, if there is one. |
| A part of the file that signing reads or writes again has an entry twice, or a certification does not say what it allows | `PdfNotSupportedException` | Without a signature in it: open it, save it, look at it, sign the saved file. |
| The password is missing or wrong, or the file does not permit signing | `PdfPasswordException` | Set `Password`, if need be to the owner password. |
| The field is signed or no signature field, the box is not on the page, the font of the box lacks a letter of the name | `InvalidOperationException` | Change the setting. For the letters, draw the box yourself with a font that has them. |
| The certificate has run out or is for something else, its file holds the private key of another one, or the function returned a wrong signature | `InvalidOperationException` | The message says which. |
| The card or the store that holds the key failed, or would have to ask for a PIN | `CryptographicException` | See "with a key that is elsewhere" above. |
| `NuxPdf` and `NuxPdf.Signing` have different versions | `InvalidOperationException`, from the constructor | Give both the same version in the project. |
| The certificate has no private key with it, or a key of another kind | `ArgumentException`, from the constructor | Load the certificate with its key, or give a function. |

Every signed file is read back and checked before you get it. If something does not fit, there is an exception and no file.

## Not supported

- Signing in a browser: see [Blazor WebAssembly](blazor-webassembly.md#passwords-and-signing).
- Time stamps, and what makes a signature last for many years (the levels B-T, B-LT and B-LTA).
- Checking signatures that are in a file.
- Certifying a document, and making a signature field for somebody else to sign.
- RSA with PSS padding, Ed25519, and other kinds of keys.
- A tag for the box in a file that does not say it is PDF/UA. In one that does, such as a `Document` saved with [`PdfUA`](accessibility.md#save-as-pdf-ua), the
  signature gets a tag and words for a screen reader ("Signed by", the name, the date and the reason), with a box and without, and the file stays PDF/UA. When you
  draw the box yourself, use a font that is embedded. An empty signature field that the file has is left with the tag it has.
- Filling in a form that is signed without breaking the signature.
- Memory: a file is held several times while it is signed, about six times its size. A form of very many fields, or a file whose objects are packed, takes more:
  a file of 17 MB with 150,000 fields took 650 MB. So do very many packed pages: 14.5 MB with 1,500,000 pages took 5.7 GB, of which
  2.6 GB for opening it.
- A form with more than 150,000 entries, or pages with more than 150,000 annotations together.
