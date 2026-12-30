# NuxPdf.Signing

Signs PDF files with a certificate, in C#. An addition to [NuxPdf](https://www.nuxpdf.com), always in the same version.

```text
dotnet add package NuxPdf.Signing --prerelease
```

```csharp
using System.Security.Cryptography.X509Certificates;
using NuxPdf.Signing;

using var certificate = X509CertificateLoader.LoadPkcs12FromFile("anna.pfx", password);
new PdfSigner(certificate) { Reason = "I agree" }.Sign("contract.pdf", "contract-signed.pdf");
```

- Visibly in a box on a page, or not.
- With a key in the program, or in a key service that never gives it out.
- In an empty signature field, which NuxPdf makes with `AddSignatureField`, so that several people can sign one after the other.
- With a time stamp from a server that you choose, or without. NuxPdf never goes online: your program sends the question, and NuxPdf checks the answer.
- No byte of the file changes, so signatures that are in it stay valid. What an earlier signature forbids is refused.
- Every signed file is read back and checked before you get it.

**What a signature shows:** that the file was not changed since, and which certificate signed it. Without a time stamp the date is what
the clock of the signing computer said, and once the certificate has run out, a viewer may stop calling the signature valid. With a time stamp the server vouches for the time, to those who trust it. It is not yet proof for many years:
the proofs about the certificates are not put into the file.
NuxPdf promises nothing about its effect in law.

It does not check signatures that are in a file, and does not work in a browser (Blazor WebAssembly): sign on a server.

The guide has whole programs, all limits and what to do when a file is refused: [Sign PDFs](https://www.nuxpdf.com/docs/signing), or
`docs/guide/signing.md` in the folder of the `NuxPdf` package.

## Licence

MIT. The signature itself is made by `System.Security.Cryptography.Pkcs`, a package from Microsoft under the MIT licence.
