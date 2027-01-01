---
title: Blazor WebAssembly
description: Make a PDF in the browser with Blazor WebAssembly and offer it as a download. Fonts and pictures as bytes, dates in other languages, and what does not work.
order: 135
---

# Blazor WebAssembly

A Blazor WebAssembly app runs in the browser, and NuxPdf runs there with it: the PDF is made on the computer of the person
who looks at the page, and no server sees it. Tried with .NET 10 in Chrome.

| Works in the browser | Does not work there |
| --- | --- |
| Text, tables, charts, barcodes and QR codes, pictures, your own fonts | Saving with a password |
| Making, filling in and flattening forms | Opening a file that is protected with a password |
| Opening, changing and merging PDFs that are not protected | Signing |
| PDF/A with an attached file | |

For what does not work, see [Passwords and signing](#passwords-and-signing). If your app has a server anyway, making the PDF there
is simpler: [Saving](saving.md#save-asynchronously-as-in-a-web-application) shows how to send it.

## Make a PDF and offer it as a download

A browser has no folder with your fonts and pictures. Give them to NuxPdf as bytes. The method `PriceList` below needs no file, so it
works in every program. The first statement tries it on your computer, and does not go into the app:

```csharp sample=PriceListFromBytes
using NuxPdf;
using NuxPdf.Layout;

File.WriteAllBytes("juice-prices.pdf", PriceList(File.ReadAllBytes("fonts/DejaVuSans.ttf"), File.ReadAllBytes("logo.png")));

static byte[] PriceList(byte[] font, byte[] logo)
{
    var fonts = new PdfFontCollection().AddBytes(font);
    var doc = new Document { Title = "Price list", Language = "en-GB", Font = fonts.GetFamily("DejaVu Sans") };

    var section = doc.AddSection();
    section.AddImage(PdfImage.FromBytes(logo), width: 120, altText: "Our logo");
    section.AddHeading("Price list");

    var table = section.AddTable();
    table.AddColumn();
    table.AddColumn(80, TextAlignment.Right);
    table.AddHeaderRow("Item", "Price");
    table.AddRow("Apple juice, 1 l", "£2.40");
    table.AddRow("Pear juice, 1 l", "£2.60");
    table.AddRow("Cherry juice, 1 l", "£3.80");
    table.AddRow("Grape juice, 1 l", "£2.90");
    table.AddRow("Rhubarb juice, 0.5 l", "£2.20");
    table.AddRow("Carrot juice, 0.5 l", "£1.90");

    return doc.ToArray();
}
```

Put the font into the folder `wwwroot/fonts` of the app and the picture into `wwwroot`, install `NuxPdf`, and copy the method into this page,
`Pages/Prices.razor`:

```razor
@page "/prices"
@using NuxPdf
@using NuxPdf.Layout
@inject HttpClient Http
@inject IJSRuntime JS

<button @onclick="Download">Download the price list</button>

@code {
    async Task Download()
    {
        byte[] font = await Http.GetByteArrayAsync("fonts/DejaVuSans.ttf");
        byte[] logo = await Http.GetByteArrayAsync("logo.png");
        byte[] pdf = PriceList(font, logo);

        using var file = new DotNetStreamReference(new MemoryStream(pdf));
        await JS.InvokeVoidAsync("downloadPdf", "juice-prices.pdf", file);
    }

    // The method PriceList goes here.
}
```

.NET cannot start a download by itself. A few lines of JavaScript in `wwwroot/index.html`, before the `<script>` that loads `_framework/blazor.webassembly`, do:

```html
<script>
  window.downloadPdf = async (name, file) => {
    const url = URL.createObjectURL(new Blob([await file.arrayBuffer()], { type: "application/pdf" }));
    const link = document.createElement("a");
    link.href = url;
    link.download = name;
    link.click();
    setTimeout(() => URL.revokeObjectURL(url), 60000);
  };
</script>
```

- The [fonts that come with NuxPdf](fonts.md#the-fonts-that-come-with-nuxpdf) are part of the app and need nothing. A font or a picture
  can also be an embedded resource of the app: `AddResources`, or a stream for `PdfImage.FromStream`.
- Methods that take a path, such as `Save("a.pdf")`, use files that the browser keeps in memory. Nobody sees them, and they are
  gone when the page is loaded again. Use `ToArray()`.
- NuxPdf added about 2.6 MB to the download of a small app, compressed, more than half of it the built-in fonts.
  The package `NuxPdf.Hyphenation`, which [divides words](text-and-paragraphs.md#divide-words-at-the-end-of-a-line), adds about 0.3 MB more, with the patterns of all its languages, and
  `NuxPdf.Fonts.Amharic`, with [the font for Amharic](fonts.md#fonts-for-more-languages), about the same. Those for Georgian and Armenian add less than 0.1 MB each.

## Dates and numbers in other languages

Blazor loads the data of only some languages. For the others .NET writes English dates and numbers **without any error**: in an English browser
`CultureInfo.GetCultureInfo("da-DK")` and `"pl-PL"` did. When a document has dates, numbers or amounts for a certain country, add this to the project
file of the app:

```xml
<PropertyGroup>
  <BlazorWebAssemblyLoadAllGlobalizationData>true</BlazorWebAssemblyLoadAllGlobalizationData>
</PropertyGroup>
```

It adds about 0.2 MB to the download. With it, Danish and Polish came out as on a computer.

## Passwords and signing

.NET has no AES and no MD5 in a browser, and neither certificates nor signatures. So these throw `PdfNotSupportedException`, with a message that
says so:

- `PdfDocument.Open` and `OpenAsync` for a file that is protected, whatever password is given, also for one that anybody can open.
- Saving after `pdf.Security.Encrypt(...)`. Nothing is written.
- `new PdfSigner(...)` of `NuxPdf.Signing`. Mostly the program does not get that far: loading the certificate already throws
  a `PlatformNotSupportedException` or a `CryptographicException`, which come from .NET. The compiler warns of both in most places (CA1416).

Do that part on a server, for example in a web API that the page calls: the page sends the finished PDF, and gets it back
protected or signed. The key of a signature belongs on a server in any case, since everybody can read what an app has in the browser.

## A long document blocks the page

The app has one thread. While a PDF is made, the page does not react to clicks and shows nothing new, also with `SaveAsync`.
A page or two take a fraction of a second. A table of 445 pages took about three seconds, nearly four times as long as on the same computer
outside the browser. Show a message first and give the browser a moment to draw it, with `StateHasChanged()` and `await Task.Delay(50)`,
or make long documents on a server.

## Not supported

- Passwords and signing, as above.
- Other browsers, telephones, .NET 11 in the browser, and an app that is compiled ahead of time (`RunAOTCompilation`) were not tried.
