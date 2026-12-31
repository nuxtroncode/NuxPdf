---
title: Check signed PDFs
description: Find out who signed a PDF, whether it was changed since, and whether the certificate leads to an issuer you trust, and what no check can find.
order: 116
---

# Check signed PDFs

A program that receives signed files wants to know three things: who signed, whether the file was changed since, and whether the certificate comes from an issuer it trusts.
That is in the package `NuxPdf.Signing`, as is [signing](signing.md):

```text
dotnet add package NuxPdf.Signing --prerelease
```

## Check a file

```csharp sample=CheckASignedFile
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Signing;

// The issuer whose word you take for who signed. It comes from the issuer
// itself or from your own company, never from the file that is checked.
using var root = X509CertificateLoader.LoadCertificateFromFile("company-root.cer");
var checker = new PdfSignatureChecker([root])
{
    // NuxPdf never goes online, so it cannot tell whether a certificate was
    // withdrawn. Without this line that is a problem of every signature.
    AcceptUnknownRevocation = true,
};

byte[] file = File.ReadAllBytes("received-signed.pdf");
var report = checker.Check(file);
var signers = report.Signatures.Where(one => !one.IsTimestamp)
    .Select(one => one.Certificate?.GetNameInfo(X509NameType.SimpleName, false)).ToList();

if (report.Problems.Count > 0)
{
    Console.WriteLine("Not accepted:");
    foreach (string problem in report.Problems) Console.WriteLine("- " + problem);
}
// Who signed is half of the check: anybody with a certificate of this issuer can sign,
// and the box of a further signature can cover the text. So it has to be all of them, and nobody else.
else if (!signers.ToHashSet().SetEquals(["Anna Example"]))
    Console.WriteLine("Not signed by Anna alone, but by " + string.Join(", ", signers));
else
    Console.WriteLine("Signed by " + string.Join(", ", signers));

// Worth knowing, and no reason to refuse the file: that it was saved again after signing, for one.
foreach (string note in report.Notes) Console.WriteLine("Note: " + note);
```

**Rely on a file only where `Problems` is empty, and everybody who signed is somebody you expect.** There is no property that says "valid", on purpose: whether a signature is good enough is for your program to decide.
What is not covered is under [What no check can find](#what-no-check-can-find) and [Formats, and limits](#formats-and-limits).

- `Problems` has all that speaks against the file, in English sentences, those of every signature together. A file that is not signed has a problem, and so has a damaged one. Neither throws.
- **What is not known is a problem too,** until you say that you accept it. `PdfFinding` has the values `Yes`, `No` and `Unknown`. Unknown is not No: tell your users the difference.
- Read the file once, and go on with the bytes that you checked. A file on disk can be another one a moment later.
- To show or keep just what somebody signed, take `file[..signature.SignedLength]`. That is the document as it was then, without the boxes of those who signed later.

## What the report says

`report.Signatures` has each signature, and each time stamp for the whole file, in the order they were made:

| Property | What it says |
| --- | --- |
| `FitsTheBytes` | Whether the signature fits the file from its first byte to `SignedLength`. By itself it proves nothing: somebody else can sign too, and things can be added afterwards. |
| `Changes` | What was added since: `Signatures`, `Proofs`, `Fields`, `Comments`, `Properties` or `Other`. |
| `ChangesPermitted` | Whether this signature allows it. Unknown where it says nothing about such a change. |
| `Certificate` | The certificate of who signed, as .NET has it. The name in it counts only where `FitsTheBytes` and `Trusted` are both Yes. |
| `Trusted` | Whether the certificate leads to one of your roots and was valid at the time. |
| `StrongAlgorithms` | No for SHA-1, for RSA keys under 2,048 bits and for elliptic curves under 256. |
| `StatedTime` | What the clock of the signer said. Nobody vouches for it. |
| `ProvenTime` | The time of a time stamp that fits, from a server you trust. |
| `IsTimestamp` | True for a time stamp for the whole file: it says when, and not who. |

`report.Notes` is a list beside `Problems`: things worth knowing that speak against nothing. The file was saved again after signing and nothing but a date is different, a signature names a wrong
algorithm, or it has a time stamp and you gave no `TimestampRoots`. **Show a note to people, and do not refuse the file for it.** A file without notes is not better for that.

## Whom to trust

- **The roots are yours to choose.** For contracts within a company that is the root of the company. With none, no signature is trusted.
- **Never take them from the file,** and do not add a certificate to them because a check failed: then the check says yes to anybody.
- **Issuers in the middle.** Most certificates come from an issuer that a root vouches for, and that one's certificate is needed too. NuxPdf looks for it in the whole file. Where it is missing, the
  problem names it. Then get it from the issuer itself, and give it together with the root: `new PdfSignatureChecker([root, issuer])`. By itself it is trusted for nothing: a way that does not end at a root is no way.
- The issuers that the computer trusts are a list of .NET: open an `X509Store` with `StoreName.Root` and give its `Certificates` to the checker. Then everybody who ever got a certificate from one
  of more than a hundred issuers has no problem, so comparing the name matters even more. Windows fetches some of these roots only when they are needed, so one can be missing.
- A name can be given twice. Where that matters, compare `Certificate.Thumbprint` with the one that you know.
- Time stamp servers have a list of their own, `checker.TimestampRoots`: `checker.TimestampRoots.Add(clockRoot)`. A signature with a time stamp is good without it, its time is then not proven, and a note says so. A time stamp for the whole file is
  a problem without it.

## Time, and certificates that ran out

Without a proven time the certificate is judged as of now. Once it has run out, `Trusted` is Unknown, because nobody can tell whether the signature was made before that. With a time stamp from
a server you trust it is judged as of that time.

The certificate of the time stamp server runs out too, often after some years. From then on the time stamp proves nothing here, and a problem says that this is why: NuxPdf does not read the proofs that keep a
signature good for longer. So a file that was signed many years ago can be refused although nothing is wrong with it. Keep the result of a check that you made in time.

**NuxPdf never goes online,** also not for the addresses in a certificate, which whoever made it can choose. So it does not know whether an issuer withdrew a certificate, for a stolen key for one. Where that matters, ask the issuer
in your program, with `X509Chain` of .NET, before you accept the file.

## What may be added after signing

A PDF can be added to without changing what was signed: that is how a second person signs. It is also how files are forged. NuxPdf compares the document that was signed with the one that the file shows now. It does the same with the document after every save in between: a change that a later save took back is named all the same.

| Added | Is it a problem? |
| --- | --- |
| Another signature (`Signatures`), with its box and the font for it | No, and each signature is checked by itself. **But the box can cover the text,** with a picture or with other words, whoever signed. So accept only signers you expect, and for what the first one signed show `file[..report.Signatures[0].SignedLength]` |
| A time stamp for the whole file, proofs about certificates (`Proofs`) | No. A time stamp that shows something on a page is one |
| Form fields filled in, or new fonts and defaults that a field or a text box could be drawn with (`Fields`), comments with their tags (`Comments`), title, author, keywords, the language of the XMP, or a claim to be PDF/A or PDF/UA (`Properties`) | Yes, until you accept it with `AcceptedChanges`, and always where the signature forbids it |
| The date of the last change, the name of the program that saved (`Producer`), the version number in the XMP, and in the tree of the pages a short text or number under a name that PDF does not know | No: programs write them anew with every signature. A save that has nothing else is told in `Notes`. So do not take the `Producer` or the dates that `PdfDocument.Info` gives for something the signer said |
| A signature in a new field, where the first one certifies the document | Yes: the box of the new one could cover the text, and the certification does not say whether it may be there |
| Any other change of the document (`Other`): pages, text, fonts, links, scripts, layers | Yes, always |

For a form that is filled in after the first signature, set `AcceptedChanges = PdfSignatureChanges.Signatures | PdfSignatureChanges.Proofs | PdfSignatureChanges.Fields`.

A comment can cover the text and look like a part of it, and a field can show something else than the value that it has. If you accept them, look at the file, or go on with the signed part alone.

## What no check can find

**No outside security expert has reviewed this check.** It is tested with files that were changed and forged for the purpose. That is evidence, not a guarantee.

- **Later signatures that were cut off.** Somebody who has a file with two signatures can pass on the part that the first person signed. It is a whole file and was signed as it is. If you expect two people, look for both.
- **What was prepared before signing:** a script, layers that are switched, a form that asks viewers to draw its fields anew, or a picture from elsewhere can make the signed document itself look different on another day.
  The signature covers it, and says nothing about it.
- **Whether a field shows its value,** where it was filled in afterwards.
- **What the signer saw,** and whether another viewer shows the signed part in the same way.
- **Whether it binds anybody in law.** That depends on the certificate, the country and the kind of document. NuxPdf promises nothing about it.

## Formats, and limits

- Read are signatures of the kinds `adbe.pkcs7.detached`, `ETSI.CAdES.detached` (PAdES), `adbe.pkcs7.sha1` (always with weak algorithms) and time stamps for the whole file (`ETSI.RFC3161`), with RSA or ECDSA. `FitsTheBytes` is Unknown for any other.
- Some programs sign with SHA-256 and write SHA-1 beside it. Such a signature is checked with the stronger hash that it is made with, if every byte of it is right, and a note says that the name is wrong.
- A file that NuxPdf would have to repair is a problem, also where `PdfDocument.Open` reads it. What follows a signature is held to more: its tables have to fit to the letter, and nothing in it may look like an object
  that the tables do not name, because another program could show that one. The part that was signed is taken as NuxPdf reads it.
- At most 64 signatures, and 64 saves after a signature. With more, or in a file that takes far more work than its size accounts for, the report says that it was not checked.
- For a protected file set `Password`. Without the right one there is a `PdfPasswordException`.
- Proofs in the file about withdrawn certificates (the levels B-LT and B-LTA) are not read.
- It takes about a second for a megabyte of pages with text, for each signature, and about six times the size of the file in memory. A form or a report with very many objects takes more: a report of 10.8 MB with 300,000 paragraphs and three signatures took 12 seconds.
- Not in a browser: see [Blazor WebAssembly](blazor-webassembly.md#passwords-and-signing).
