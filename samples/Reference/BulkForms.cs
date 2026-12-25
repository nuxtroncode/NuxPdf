using NuxPdf;
using NuxPdf.Layout;

/// <summary>
/// Reference document 6: one two-page form for each person, all in one file to
/// be printed or sent on together. The forms are built in parallel, each as a
/// document of its own, and merged in the order of the list of people. The first
/// page is laid out here. The second is a blank form that exists as a PDF, with
/// its fields filled in, and it can still be edited in the merged file.
/// </summary>
public static class BulkForms
{
    /// <summary>What one form is about. The people do not exist.</summary>
    /// <param name="Tag">The color of the key tag: "red" or "blue".</param>
    public sealed record Person(string Name, string Plot, bool Agrees, string Tag);

    /// <summary>The people, in the order their forms have in the file.</summary>
    public static readonly Person[] People =
    {
        new("Jules Fairhaven", "Plot 17", true, "red"),
        new("Robin Ashgrove", "Plot 3", false, "blue"),
        new("Alex Millbrook", "Plot 22", true, "blue"),
        new("Sam Thornfield", "Plot 8", true, "red"),
        new("Kit Larkspur", "Plot 41", false, "red"),
        new("Morgan Wexcombe", "Plot 12", true, "blue"),
        new("Ashley Penhallow", "Plot 30", false, "blue"),
        new("Jamie Coldwater", "Plot 5", true, "red"),
    };

    /// <summary>The file with the forms of <see cref="People"/>.</summary>
    /// <param name="blankForm">
    /// The bytes of the blank form: a PDF with the fields "name", "agree" and
    /// "color" on its first page.
    /// </param>
    public static PdfDocument Build(byte[] blankForm)
    {
        var merged = Merge(People, (person, number) => BuildOne(person, number, blankForm));
        merged.Info.Title = "Gate key requests";
        merged.Language = "en-US";
        return merged;
    }

    /// <summary>
    /// Builds one document for each item in parallel, and merges them in the
    /// order of the items.
    /// </summary>
    /// <param name="build">
    /// Makes the document of an item. It is given the item and its number,
    /// counted from 1, and is called on several threads at once.
    /// </param>
    public static PdfDocument Merge<T>(IReadOnlyList<T> items, Func<T, int, PdfDocument> build)
    {
        // Each document has a place of its own, so it does not matter which of
        // them is ready first.
        var parts = new PdfDocument[items.Count];
        Parallel.For(0, items.Count, i => parts[i] = build(items[i], i + 1));

        // A document is for one thread at a time. Parallel.For has returned, so
        // no other thread uses the parts any more, and this one may merge them.
        return PdfDocument.Merge(parts);
    }

    /// <summary>The two pages of one person.</summary>
    private static PdfDocument BuildOne(Person person, int number, byte[] blankForm)
    {
        // Page 1: the request, laid out.
        var doc = new Document { Title = "Gate key request" };
        doc.PageSetup = new PageSetup { Size = PageSize.Letter };
        var section = doc.AddSection();
        section.AddHeading("Gate key request");
        section.AddParagraph($"Request {number}, page 1 of 2");
        section.AddParagraph(
            $"{person.Name} asks for a key to the gate of the allotments, " +
            $"for {person.Plot}. The key stays the property of the Example " +
            "Valley Residents' Association and is handed back when the plot " +
            "is given up. The next page is the receipt for the key.");
        var pdf = doc.Render();

        // Page 2: the blank form. It is opened anew for each person, because a
        // document that is open belongs to one thread. The bytes are only read,
        // so all threads can share them.
        var receipt = PdfDocument.Open(blankForm);
        var form = receipt.Form
            ?? throw new ArgumentException("The blank form has no fields.", nameof(blankForm));
        form["name"].SetValue(person.Name);
        form["agree"].SetChecked(person.Agrees);
        form["color"].SetValue(person.Tag);

        // The merge gives fields of the same name a number: "name", "name_2",
        // "name_3". Each keeps its own value.
        var page = pdf.ImportPages(receipt, start: 0, count: 1)[0];
        using (var layer = page.CreateGraphics(PdfContentLayer.Over))
        {
            var font = new PdfFont(PdfFontFamily.Arimo.Regular, 11);
            layer.DrawString($"Request {number}, page 2 of 2", font, PdfColor.Black, 72, 48);
        }
        return pdf;
    }
}
