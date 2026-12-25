using NuxPdf;

public static class TaggedFileSamples
{
    public static void IsItTagged()
    {
        #region Sample: IsItTagged
        #pragma warning disable NUXPDF001
        var pdf = PdfDocument.Open("chapters.pdf");

        // The catalog of a tagged file leads to the tree of its tags.
        bool tagged = pdf.Catalog.GetDict("StructTreeRoot") is not null;
        Console.WriteLine(tagged ? "The file is tagged." : "The file is not tagged.");
        #endregion
    }
}
