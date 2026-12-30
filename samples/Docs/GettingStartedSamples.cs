using NuxPdf;
using NuxPdf.Layout;

public static class GettingStartedSamples
{
    public static void Hello()
    {
        #region Sample: Hello
        var doc = new Document { Title = "Hello", Language = "en-US" };
        var section = doc.AddSection();

        section.AddHeading("Hello, PDF");
        section.AddParagraph().AddText("Made with ").AddBold("NuxPdf").AddText(".");

        var visitors = new Dictionary<string, int>
        {
            ["Mon"] = 120, ["Tue"] = 145, ["Wed"] = 160, ["Thu"] = 152,
            ["Fri"] = 210, ["Sat"] = 340, ["Sun"] = 305,
        };
        section.AddBarChart("Visitors this week", visitors, day => day.Key, day => day.Value);

        var table = section.AddTable();
        table.AddHeaderRow("Day", "Visitors");
        foreach (var (day, count) in visitors) table.AddRow(day, $"{count}");

        doc.Save("hello.pdf");
        #endregion
    }

    public static void SaveToAStreamOrBytes()
    {
        #region Sample: SaveToAStreamOrBytes
        var doc = new Document { Title = "Receipt" };
        doc.AddSection().AddParagraph("Thank you for your order.");

        // To a stream, such as a file or a memory stream.
        using (var stream = File.Create("receipt.pdf"))
        {
            doc.Save(stream);
        }

        // Or as bytes, to keep in a database or to return from a web request.
        byte[] bytes = doc.ToArray();
        File.WriteAllBytes("receipt-copy.pdf", bytes);
        #endregion
    }

    public static void SameBytesEveryTime()
    {
        #region Sample: SameBytesEveryTime
        var doc = new Document { Title = "Price list" };
        doc.AddSection().AddParagraph("Prices from 1 March.");

        PdfDocument pdf = doc.Render();
        pdf.Reproducible = true;
        pdf.Save("price-list.pdf");

        // Made and saved again, in this run or another with the same .NET build, it is the same to the byte.
        PdfDocument again = doc.Render();
        again.Reproducible = true;
        bool same = File.ReadAllBytes("price-list.pdf").AsSpan().SequenceEqual(again.ToArray());
        Console.WriteLine(same ? "The same bytes." : "Other bytes.");
        #endregion
    }

    public static async Task SaveAsynchronously()
    {
        #region Sample: SaveAsynchronously
        var doc = new Document { Title = "Invoice" };
        doc.AddSection().AddParagraph("Thank you for your order.");

        // To a file.
        await doc.SaveAsync("invoice.pdf");

        // To a stream that must be written asynchronously, such as the response body in ASP.NET Core.
        await using (var stream = File.Create("invoice-copy.pdf", 4096, FileOptions.Asynchronous))
        {
            await doc.SaveAsync(stream);
        }
        #endregion
    }

    public static void NoSetup()
    {
        #region Sample: NoSetup
        // Nothing to set up first. What a document says is set on the document itself.
        var letter = new Document { Title = "Welcome", Language = "en-GB", FontSize = 12 };
        letter.AddSection().AddParagraph("Welcome to the association.");
        letter.Save("no-setup.pdf");

        // Limits and strict reading are given to each call that reads a file.
        var strict = new PdfOpenOptions { Strict = true, MaxDecodedSize = 16 * 1024 * 1024 };
        var opened = PdfDocument.Open("no-setup.pdf", strict);
        var logo = PdfImage.FromFile("logo.png", new PdfImageOptions { MaxPixels = 8_000_000 });
        Console.WriteLine($"{opened.Pages.Count} page; the logo is {logo.PixelWidth} by {logo.PixelHeight} pixels.");
        #endregion
    }
}
