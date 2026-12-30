---
title: Sign PDFs
description: Sign a PDF with a certificate, visibly or not, make empty signature fields, get a time stamp, and add a second signature without breaking the first.
order: 115
---

# Sign PDFs

Signing is in a package of its own, `NuxPdf.Signing`, always in the same version as `NuxPdf`:

```text
dotnet add package NuxPdf.Signing --prerelease
```

It brings `NuxPdf` along, and one package from Microsoft, `System.Security.Cryptography.Pkcs`, which is MIT-licensed too.

You need a certificate with a private key. NuxPdf makes none and sells none. An issuer gives it to you, or your company has one.
**One that you make yourself** is good for trying things out, and between people who have agreed on it. Nobody else has a reason to believe the name in it:
viewers warn about it, and a public office will refuse it.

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
doc.PageSetup.Size = new PageSize(612, 396);    // half a Letter sheet
var section = doc.AddSection();
section.AddHeading("Agreement");
section.AddParagraph("Anna lets the garden shed to Ben for 20 euros a month.");
section.AddParagraph("Ben may use it from 1 April 2027. Each of them can end this with a notice of a month.");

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
- What the box shows proves nothing: whether the signature is valid, a viewer says beside the page, and to a program [the check](check-signatures.md) says what speaks against it.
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
section.AddParagraph("The fence is 24 metres long. It is painted green, on both sides. Ben buys the paint, and Anna brings brushes and ladders.");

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

## Places for others to sign, and a time stamp

`AddSignatureField` makes an empty signature field, as a form has. Somebody signs in it later, with this package or in a viewer that can sign.
`Timestamp` has a time stamp server vouch for the time of the signature.

```csharp sample=SignInFieldsWithATimestamp
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Signing;

// Certificates made up here, to try it with. Real ones come from an issuer.
using var anna = MadeUp("Anna Example");
using var ben = MadeUp("Ben Example");

// 1. The document, with a place for each signature. All fields are made before anybody signs.
var doc = new Document { Title = "Lease", Language = "en" };
var section = doc.AddSection();
section.AddHeading("Lease");
section.AddParagraph("Anna lets the garden shed to Ben for 20 euros a month.");
section.AddParagraph("The rent is paid on the first day of the month. Ben keeps the shed dry and locked.");
section.AddParagraph("Each of them can end the lease with a notice of three months.");
section.AddTextField("start", "Start of the lease");
section.AddSignatureField("landlord", "Signature of the landlord").Width = 240;
var last = section.AddSignatureField("tenant", "Signature of the tenant");
last.Width = 240;
last.LocksForm = true;      // once Ben has signed, the start cannot be changed
doc.Save("lease.pdf");

// 2. Each signs in a field, found by its name, in any order.
using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20), MaxResponseContentBufferSize = 100_000 };
var signer = new PdfSigner(anna) { FieldName = "landlord", Timestamp = GetTimestamp };
File.WriteAllBytes("lease-1.pdf", await signer.SignAsync(File.ReadAllBytes("lease.pdf")));

signer = new PdfSigner(ben) { FieldName = "tenant", Timestamp = GetTimestamp };
File.WriteAllBytes("lease-2.pdf", await signer.SignAsync(File.ReadAllBytes("lease-1.pdf")));

// Sends the question to the time stamp server and returns the answer. NuxPdf checks it.
async Task<byte[]> GetTimestamp(ReadOnlyMemory<byte> question, CancellationToken cancel)
{
    using var body = new ReadOnlyMemoryContent(question);
    body.Headers.ContentType = new("application/timestamp-query");
    // Put the address of the service you have chosen here.
    using var answer = await http.PostAsync("https://timestamp.example.com", body, cancel);
    answer.EnsureSuccessStatusCode();
    return await answer.Content.ReadAsByteArrayAsync(cancel);
}

static X509Certificate2 MadeUp(string name)
{
    using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    return new CertificateRequest("CN=" + name, key, HashAlgorithmName.SHA256)
        .CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddYears(1));
}
```

**The order counts:** make the whole document, with all of its fields; have it filled in; then sign. A field that is added after the first signature, or a value that is
set, means saving the file anew, and that breaks what is signed.

About the fields:

- `FieldName` is the name that the field was made with. If it is spelled another way, signing throws an `ArgumentException` that names the empty signature fields of the file.
- The people can sign in any order. PDF has no rule for it, so your program asks them in the order it wants.
- `LocksForm` closes the other fields once this one is signed. Signature fields that are still empty stay open. Set it for the one who signs last, or for all.
- A field has its `Label` above it. `Description` is what a screen reader says and what shows under the mouse; without one it is the label. `Width`, `Height`
  (56 points unless you set it), `Border` and `Background` are its look.
- On a page of a file that is there: `pdf.Pages[0].AddField(new PdfRect(72, 600, 240, 56), new SignatureField("witness") { Description = "Signature of the witness" })`.
- A lock that left all signature fields open also leaves open those that are added later or come with the pages of another file, as long as nobody has signed.
- After a signature that locks the form, give a `FieldName`. Without one the signature needs a new field, and that is refused with a `PdfNotSupportedException`.
- It is for a certificate. Nobody can write in it with a finger or a mouse. For a signature by pen, draw a line, as in the text frame above.
- Chrome and Firefox show the empty field and offer nothing to sign with. For that people need a program that signs PDFs.

About the time stamp:

- **NuxPdf never goes online.** Your function sends the question, so proxy, password and time limit are yours. Take over the limits of the sample: 20 seconds, and no
  answer over 100,000 bytes.
- Choose the service yourself: NuxPdf has none and recommends none. Take one that the viewers of your readers trust, and an address with `https`: NuxPdf cannot tell whether anybody trusts the
  server, and without `https` somebody on the way could answer in its place.
- The service is sent a hash of the signature, and nothing of the document.
- NuxPdf checks the answer: that it is for this signature and this question, that the certificate of the server is for time stamps alone, that it is signed with SHA-256 or better and an RSA key of
  2,048 bits or more (or an elliptic curve), and that it has 16,000 bytes at most. Its time can be up to 5 minutes before the question and up to an hour after the clock of your computer.
  NuxPdf does not check who issued the certificate of the server. If anything is wrong, or no answer comes, there is an exception and no file, never a file without the time stamp.
- It takes `SignAsync`. Each time stamp makes the file about 32,000 bytes larger, most of it empty room.
- **The date in the box is still that of your computer.** The box is drawn before the server is asked. The time that somebody vouches for is what a viewer says of the signature.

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

`FieldName = "tenant"` signs the empty signature field of that name, where it lies on its page: one made with `AddSignatureField`, or one that a file from somebody else has. If the file has empty signature fields and none has that name,
signing throws an `ArgumentException` that lists them. If it has no empty one at all, a new one with that name is made. Without a name, NuxPdf makes a new field with a name that is free.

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
- **Without a time stamp it does not prove the time.** The date is what the clock of the signing computer said. Once the certificate has run
  out or was withdrawn, a viewer can no longer tell whether it was still good on the day, and may stop calling the signature
  valid.
- **A time stamp is not yet proof for the long term.** To those who trust the server it shows that the signature was there at that time. To judge it years later, a viewer also needs the
  proofs that the certificates were good then, and those are not in the file. If the issuer no longer gives them out, they are missing. NuxPdf cannot add them.
- **It does not prove who somebody is.** The issuer of the certificate vouches for the name. Viewers trust only the issuers on
  their own lists, and warn about a certificate that you made yourself.
- **NuxPdf does not judge the certificate for you.** It refuses one that has run out, has a weak key or is not meant for signing. It does not look at
  who issued it, whether it was withdrawn, or how the certificate itself was signed, so a viewer may still reject it.
- Whether it binds anybody in law depends on the certificate, the country and the kind of document. NuxPdf promises nothing about it.

It is a signature of the kind PAdES B-B, and with a time stamp B-T, by ETSI EN 319 142-1 V1.2.1. That is one of the formats that public offices in the EU
have to recognise from 23 February 2027 where they ask for an advanced electronic signature ([Regulation (EU) 2026/248](https://eur-lex.europa.eu/eli/reg_impl/2026/248/oj/eng)).
This is about the format alone: what else they ask for, above all of the certificate, is up to them. Keys can be RSA with 2,048 bits or more, or ECDSA on P-256, P-384 or P-521. For a new
certificate choose P-256, or RSA with 3,072 bits: European guidance phases out shorter RSA keys by the end of 2028.

## When something goes wrong

| What happens | Exception | What to do |
| --- | --- | --- |
| The file is damaged | `PdfFormatException` | Without a signature in it: open it, save it, look at it, sign the saved file. A damaged file that has a signature cannot be saved without breaking that: ask for the file again. |
| The file has an XFA form, or asks viewers to draw its fields anew (`/NeedAppearances`), so it could look different after signing | `PdfNotSupportedException` | Make the fields part of the pages with `pdf.Form.Flatten()`, save, and sign the saved file. |
| The file has usage rights, or a table that cannot be added to | `PdfNotSupportedException` | Open it, save it, and sign the saved file. |
| A signature in the file allows no other, or only in a field that is there | `PdfNotSupportedException` | Set `FieldName` to an empty field, if there is one. |
| A part of the file that signing reads or writes again has an entry twice, or a certification does not say what it allows | `PdfNotSupportedException` | Without a signature in it: open it, save it, look at it, sign the saved file. |
| The password is missing or wrong, or the file does not permit signing | `PdfPasswordException` | Set `Password`, if need be to the owner password. |
| The file has empty signature fields, and none has the name in `FieldName` | `ArgumentException` | The message lists their names. Give one of them, or leave `FieldName` out for a new field. |
| The field is signed or no signature field, the box is not on the page, the font of the box lacks a letter of the name | `InvalidOperationException` | Change the setting. For the letters, draw the box yourself with a font that has them. |
| The certificate has run out or is for something else, its file holds the private key of another one, or the function returned a wrong signature | `InvalidOperationException` | The message says which. |
| What came back as the time stamp does not fit, is too long, or is a web page | `InvalidOperationException` | The message says what is wrong. Check the address, the type `application/timestamp-query`, and the clock of your computer. |
| The time stamp server does not answer | What your function throws, such as `HttpRequestException` | No file was made. Try again later, or decide to sign without a time stamp. |
| `Sign` is called with a `Timestamp` or with a key that is elsewhere | `InvalidOperationException` | Call `SignAsync`. |
| Two signature fields have one name, or one object is added at two places | `InvalidOperationException` | Give each field an object and a name of its own. |
| The card or the store that holds the key failed, or would have to ask for a PIN | `CryptographicException` | See "with a key that is elsewhere" above. |
| `NuxPdf` and `NuxPdf.Signing` have different versions | `InvalidOperationException`, from the constructor | Give both the same version in the project. |
| The certificate has no private key with it, or a key of another kind | `ArgumentException`, from the constructor | Load the certificate with its key, or give a function. |

Every signed file is read back and checked before you get it. If something does not fit, there is an exception and no file.

## Not supported

- Signing in a browser: see [Blazor WebAssembly](blazor-webassembly.md#passwords-and-signing).
- What makes a signature last for many years: the proofs about the certificates in the file, and time stamps over the whole file (the levels B-LT and B-LTA).
- Certifying a document.
- Adobe Reader was not tried with empty signature fields for others, fields that a signature locks, and time stamps. They were checked with Poppler, OpenSSL and Apache PDFBox.
- RSA with PSS padding, Ed25519, and other kinds of keys.
- A tag for the box in a file that does not say it is PDF/UA. In one that does, such as a `Document` saved with [`PdfUA`](accessibility.md#save-as-pdf-ua), the
  signature gets a tag and words for a screen reader ("Signed by", the name, the date and the reason), with a box and without, and the file stays PDF/UA. When you
  draw the box yourself, use a font that is embedded. An empty signature field that the file has is left with the tag it has.
- Filling in a form that is signed without breaking the signature.
- Memory: a file is held several times while it is signed, about six times its size. A form of very many fields, or a file whose objects are packed, takes more:
  a file of 17 MB with 150,000 fields took 650 MB. So do very many packed pages: 14.5 MB with 1,500,000 pages took 5.7 GB, of which
  2.6 GB for opening it.
- A form with more than 150,000 entries, or pages with more than 150,000 annotations together.
