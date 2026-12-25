using System.Text;
using NuxPdf;
using NuxPdf.Objects;

public static class PdfUaSamples
{
    public static void SayThatItIsPdfUa()
    {
        #region Sample: SayThatItIsPdfUa
        #pragma warning disable NUXPDF001
        // A file that you have checked.
        var pdf = PdfDocument.Open("accessible.pdf");

        const string Identifier = """
            <rdf:Description rdf:about="" xmlns:pdfuaid="http://www.aiim.org/pdfua/ns/id/">
              <pdfuaid:part>1</pdfuaid:part>
            </rdf:Description>
            """;
        var metadata = (PdfStream)pdf.Catalog.Get("Metadata")!;
        string xmp = Encoding.UTF8.GetString(metadata.Decode());
        xmp = xmp.Replace("</rdf:RDF>", Identifier + "\n</rdf:RDF>");
        var entries = new PdfDictionary();
        entries.Set("Type", "Metadata");
        entries.Set("Subtype", "XML");
        pdf.Catalog["Metadata"] = new PdfRef(PdfStream.Create(Encoding.UTF8.GetBytes(xmp), compress: false, entries));

        pdf.Save("accessible-ua.pdf");
        #endregion
    }
}
