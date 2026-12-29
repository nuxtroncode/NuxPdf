using System.Text;
using System.Xml;
using static NuxPdf.PdfWarningLog;

namespace NuxPdf;

public sealed partial class PdfDocument
{
    // What AddMetadata was given: for each namespace the properties of the last call.
    private readonly List<(string Namespace, string Prefix, List<KeyValuePair<string, string>> Values)> _moreMetadata = new();

    /// <summary>
    /// Adds properties of a namespace of its own to the metadata of the file (XMP), for the programs that read them there: an electronic invoice
    /// says so what is attached. The values are texts.
    /// </summary>
    /// <param name="namespaceUri">The name of the namespace, as the makers of the properties give it, with the / or # at its end.</param>
    /// <param name="prefix">The short name of the namespace in the file, such as <c>fx</c>.</param>
    /// <param name="values">The names of the properties and their values.</param>
    /// <remarks>
    /// <para>In a document that is saved as PDF/A (<see cref="PdfA"/>), NuxPdf also writes the description of the properties that PDF/A asks for.</para>
    /// <para>A second call for the same namespace takes the place of the first. In a document that was opened, a property that the
    /// metadata has already gets the new value, and everything else stays. A packet that the program itself put in <see cref="Catalog"/> of a new
    /// document is written as it is, without these properties.</para>
    /// <para>The title, the author and the dates are set with <see cref="Info"/>. A control character that XML cannot hold is left out of a value.</para>
    /// </remarks>
    /// <example>
    /// <code>
    /// // using NuxPdf;
    /// using var pdf = PdfDocument.Open("letter.pdf");
    /// pdf.AddMetadata("https://example.org/archive/", "archive", new Dictionary&lt;string, string&gt;
    /// {
    ///     ["Department"] = "Sales",
    ///     ["KeepUntil"] = "2037-12-31",
    /// });
    /// pdf.Save("letter-for-the-archive.pdf");
    /// </code>
    /// </example>
    /// <exception cref="ArgumentNullException">An argument or a value is null.</exception>
    /// <exception cref="ArgumentException">
    /// The namespace is empty, has a space or a character that XML cannot hold in it, or is one that NuxPdf writes itself: the message says what sets those properties.
    /// Or the prefix, or a name, is none that XML allows. Or <paramref name="values"/> is empty or has a name twice.
    /// </exception>
    public void AddMetadata(string namespaceUri, string prefix, IEnumerable<KeyValuePair<string, string>> values)
    {
        ArgumentException.ThrowIfNullOrEmpty(namespaceUri);
        if (namespaceUri.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || c is '\uFFFE' or '\uFFFF') || HasHalfAPair(namespaceUri))
            throw new ArgumentException("That is no name of a namespace: it has a space, a control character or another character in it that XML cannot hold.", nameof(namespaceUri));
        if (XmpPacket.WrittenByNuxPdf(namespaceUri) is { } instead) throw new ArgumentException($"NuxPdf writes the properties of \"{namespaceUri}\" itself. {instead}", nameof(namespaceUri));
        ArgumentNullException.ThrowIfNull(prefix);
        // XML keeps the names that begin with xml for itself, and the packet has rdf for its own elements.
        if (!IsXmlName(prefix) || prefix == "rdf" || prefix.StartsWith("xml", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"\"{prefix}\" cannot be the prefix of a namespace. Give a short name of letters, such as fx.", nameof(prefix));
        ArgumentNullException.ThrowIfNull(values);
        var list = values.ToList();
        if (list.Count == 0) throw new ArgumentException("There is no property in it.", nameof(values));
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (name, value) in list)
        {
            if (value is null) throw new ArgumentNullException(nameof(values), $"The value of the property \"{name}\" is null.");
            if (name is null || !IsXmlName(name)) throw new ArgumentException($"\"{name}\" cannot be the name of a property. A name has letters, digits, - and _, and begins with a letter.", nameof(values));
            if (!names.Add(name)) throw new ArgumentException($"The property \"{name}\" is there twice.", nameof(values));
        }

        using var turn = TakeTurn();
        // These properties say nothing of the pages: see WhyNoMark.
        bool touched = _touchedSinceSave;
        Touch();
        _touchedSinceSave = touched;
        _moreMetadata.RemoveAll(one => one.Namespace == namespaceUri);
        _moreMetadata.Add((namespaceUri, prefix, list));
    }

    // Without a colon, which would divide it from a prefix.
    private static bool IsXmlName(string text) => text.Length > 0 && XmlConvert.IsStartNCNameChar(text[0]) && text.All(XmlConvert.IsNCNameChar);

    /// <summary>
    /// What the packet of a document made here says besides the document information: that it is PDF/A, the properties of
    /// <see cref="AddMetadata"/>, and for PDF/A their description (ISO 19005-2, 6.6.2.3).
    /// </summary>
    private string MoreMetadata()
    {
        var xml = new StringBuilder(PdfAIdentification());
        var added = _moreMetadata;
        if (PdfUA != PdfUALevel.None && !added.Exists(one => one.Namespace == XmpPacket.PdfUaNamespace)) added = [(XmpPacket.PdfUaNamespace, "pdfuaid", [new("part", "1")]), .. added];
        foreach (var (uri, prefix, values) in added)
        {
            xml.Append($"<rdf:Description rdf:about=\"\" xmlns:{prefix}=\"{XmpPacket.EscapeAttribute(uri, '"')}\">\n");
            foreach (var (name, value) in values) xml.Append($"<{prefix}:{name}>{XmpPacket.EscapeText(value)}</{prefix}:{name}>\n");
            xml.Append("</rdf:Description>\n");
        }
        if (PdfA == PdfALevel.None || added.Count == 0) return xml.ToString();

        xml.Append("<rdf:Description rdf:about=\"\" xmlns:pdfaExtension=\"http://www.aiim.org/pdfa/ns/extension/\" xmlns:pdfaSchema=\"http://www.aiim.org/pdfa/ns/schema#\" xmlns:pdfaProperty=\"http://www.aiim.org/pdfa/ns/property#\">\n<pdfaExtension:schemas>\n<rdf:Bag>\n");
        foreach (var (uri, prefix, values) in added)
        {
            xml.Append($"<rdf:li rdf:parseType=\"Resource\">\n<pdfaSchema:schema>{(_hasInvoice && uri == InvoiceNamespace ? "Factur-X PDFA Extension Schema" : prefix)}</pdfaSchema:schema>\n<pdfaSchema:namespaceURI>{XmpPacket.EscapeText(uri)}</pdfaSchema:namespaceURI>\n<pdfaSchema:prefix>{prefix}</pdfaSchema:prefix>\n<pdfaSchema:property>\n<rdf:Seq>\n");
            foreach (var (name, _) in values)
                xml.Append($"<rdf:li rdf:parseType=\"Resource\">\n<pdfaProperty:name>{name}</pdfaProperty:name>\n<pdfaProperty:valueType>Text</pdfaProperty:valueType>\n<pdfaProperty:category>external</pdfaProperty:category>\n<pdfaProperty:description>{name}</pdfaProperty:description>\n</rdf:li>\n");
            xml.Append("</rdf:Seq>\n</pdfaSchema:property>\n</rdf:li>\n");
        }
        return xml.Append("</rdf:Bag>\n</pdfaExtension:schemas>\n</rdf:Description>\n").ToString();
    }
}
