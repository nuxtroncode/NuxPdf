using NuxPdf;
using NuxPdf.Objects;

public static class CleanFileSamples
{
    public static void BeforeYouPassAFileOn()
    {
        #region Sample: BeforeYouPassAFileOn
        #pragma warning disable NUXPDF001
        var pdf = PdfDocument.Open("received.pdf");

        // A page that the reader is not to have, and the fields of the form. Their values stay as text on the page.
        pdf.RemovePage(0);
        pdf.Form?.Flatten();

        // The title, the author and the rest of the document information, with all metadata beside it.
        pdf.Trailer.GetDict("Info")?.Entries.Clear();
        // What opens or runs with the file, attached files, and what programs keep for themselves.
        foreach (string entry in new[] { "Metadata", "OpenAction", "AA", "AF", "PieceInfo" }) pdf.Catalog.Entries.Remove(entry);
        foreach (string entry in new[] { "EmbeddedFiles", "JavaScript" }) pdf.Catalog.GetDict("Names")?.Entries.Remove(entry);

        // Without the line that flattens, the fields are left as they are: taking them off the pages would break the form.
        bool hasFields = pdf.Form is { Fields.Count: > 0 };
        foreach (var page in pdf.Pages)
        {
            foreach (string entry in new[] { "Metadata", "AA", "AF", "PieceInfo", "Thumb" }) page.Dictionary.Entries.Remove(entry);
            // Who made a placed graphic, and with what, as InDesign writes it beside the content of the page.
            foreach (var note in page.Dictionary.GetDict("Resources")?.GetDict("Properties")?.Entries.Values.ToList() ?? [])
                (note.Resolve() as PdfDictionary)?.Remove("Metadata");
            // Comments, stamps, highlighting and files on the page: all but the links. What is seen of them goes too.
            var marks = page.Dictionary.GetArray("Annots");
            for (int i = marks?.Count - 1 ?? -1; i >= 0; i--)
            {
                if (marks![i] is not PdfDictionary mark || mark.GetName("Subtype") == "Link" || hasFields && mark.GetName("Subtype") == "Widget") continue;
                marks.Items.RemoveAt(i);
                // Emptied as well, for the tags of a file can lead to it.
                mark.Entries.Clear();
            }
        }

        // The title is what a viewer and a screen reader show for the file.
        pdf.Info.Title = "Application";
        pdf.Save("to-pass-on.pdf");

        if (pdf.Catalog.GetDict("OCProperties") is not null) Console.WriteLine("The file has layers. Look at those that are hidden.");
        #endregion
    }
}
