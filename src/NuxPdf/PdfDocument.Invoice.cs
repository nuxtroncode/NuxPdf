using System.Text;
using System.Xml;
using static NuxPdf.PdfWarningLog;

namespace NuxPdf;

/// <summary>The profile of an electronic invoice, Factur-X or ZUGFeRD: how much of the invoice its XML holds. See <see cref="PdfDocument.AttachInvoice"/>. Later versions may have more: give a <c>switch</c> a default.</summary>
public enum InvoiceProfile
{
    /// <summary>MINIMUM: the totals alone. In Germany it is no electronic invoice.</summary>
    Minimum,
    /// <summary>BASIC WL: the invoice without its lines. In Germany it is no electronic invoice.</summary>
    BasicWL,
    /// <summary>BASIC: the invoice with the most important data of its lines.</summary>
    Basic,
    /// <summary>EN 16931, once called COMFORT: all that the European standard has.</summary>
    EN16931,
    /// <summary>EXTENDED: more than the European standard has.</summary>
    Extended,
    /// <summary>XRECHNUNG: the European standard with the rules of the public offices in Germany. The attached file is named xrechnung.xml.</summary>
    XRechnung,
}

public sealed partial class PdfDocument
{
    /// <summary>
    /// What the standard asks for with each profile, all in this one place (Factur-X 1.10, which is ZUGFeRD 2.6): how the metadata spells it, how the
    /// XML names it, the name of the attached file, its relationship, and the version in the metadata (6.6.1 and 7.7, BR-HYBRID-10): null is the one in the name in the XML.
    /// </summary>
    private static readonly (InvoiceProfile Profile, string Level, string NameInXml, string File, PdfAttachmentRelationship Relationship, string? Version)[] InvoiceRules =
    [
        (InvoiceProfile.Minimum, "MINIMUM", "urn:factur-x.eu:1p0:minimum", "factur-x.xml", PdfAttachmentRelationship.Data, "1.0"),
        (InvoiceProfile.BasicWL, "BASIC WL", "urn:factur-x.eu:1p0:basicwl", "factur-x.xml", PdfAttachmentRelationship.Data, "1.0"),
        (InvoiceProfile.Basic, "BASIC", "urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic", "factur-x.xml", PdfAttachmentRelationship.Alternative, "1.0"),
        (InvoiceProfile.EN16931, "EN 16931", "urn:cen.eu:en16931:2017", "factur-x.xml", PdfAttachmentRelationship.Alternative, "1.0"),
        (InvoiceProfile.Extended, "EXTENDED", "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended", "factur-x.xml", PdfAttachmentRelationship.Alternative, "1.0"),
        // The name goes on with the version of XRechnung, such as 3.0, and for its extensions with more after that.
        (InvoiceProfile.XRechnung, "XRECHNUNG", "urn:cen.eu:en16931:2017#compliant#urn:xeinkauf.de:kosit:xrechnung_", "xrechnung.xml", PdfAttachmentRelationship.Alternative, null),
    ];

    private const string InvoiceNamespace = "urn:factur-x:pdfa:CrossIndustryDocument:invoice:1p0#";
    private const string InvoiceXml = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100", InvoiceXmlParts = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
    // An invoice can hold files, such as a list of hours, and is nested about ten deep. Hostile XML of this size takes seconds and not minutes.
    private const int LargestInvoice = 20_000_000, DeepestInvoice = 100;

    // Whether the metadata of the invoice is that of AttachInvoice: its description then has the name that the standard gives it.
    private bool _hasInvoice;

    /// <summary>
    /// Makes the document an electronic invoice of the kind Factur-X or ZUGFeRD, which are the same: attaches the invoice as XML under the name and with
    /// the relationship that the standard asks for, says so in the metadata, and sets <see cref="PdfA"/> to <see cref="PdfALevel.A3u"/>.
    /// </summary>
    /// <param name="xml">The invoice as XML (UN/CEFACT Cross Industry Invoice), at most 20 MB. Its bytes go into the file as they are. They are copied.</param>
    /// <param name="profile">The profile. Null, the default, takes the one that the XML names. Needed only where NuxPdf does not know that name.</param>
    /// <param name="modified">When the XML was last changed. Null takes the time of the call: give a time where <see cref="Reproducible"/> is to make the same bytes every time.</param>
    /// <remarks>
    /// <para>NuxPdf does not make the XML, and does not check what the invoice says, nor whether the pages say the same. It looks whether the data is XML of
    /// the kind that goes into a PDF, and which profile it names.</para>
    /// <para>For a <see cref="Layout.Document"/>, call <see cref="Layout.Document.Render"/> first. A call that throws leaves the document as it was.
    /// What else PDF/A-3 asks for, such as fonts that are in the file, is checked when the document is saved.</para>
    /// </remarks>
    /// <example>
    /// <code>
    /// // using NuxPdf; using NuxPdf.Layout;
    /// var doc = new Document { Title = "Invoice 2027-0042" };
    /// doc.AddSection().AddHeading("Invoice 2027-0042");
    /// PdfDocument pdf = doc.Render();
    /// pdf.AttachInvoice(File.ReadAllBytes("invoice-data.xml"));
    /// pdf.Save("invoice.pdf");
    /// </code>
    /// </example>
    /// <exception cref="ArgumentNullException"><paramref name="xml"/> is null.</exception>
    /// <exception cref="ArgumentException">The data is no XML, or no invoice of this kind, or is too large or nested too deep; or it names another profile than
    /// <paramref name="profile"/>, or none that NuxPdf knows while <paramref name="profile"/> is null; or it is an XRechnung whose name has no version.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="profile"/> is none of <see cref="InvoiceProfile"/>.</exception>
    /// <exception cref="InvalidOperationException">The document was opened from a file, has an invoice already, or is to be saved as PDF/A-2, which takes no such file.</exception>
    public void AttachInvoice(byte[] xml, InvoiceProfile? profile = null, DateTimeOffset? modified = null)
    {
        ArgumentNullException.ThrowIfNull(xml);
        GivenNumber.OneOf(profile, "The profile of an invoice", nameof(profile));

        using var turn = TakeTurn();
        if (_file is not null)
            throw new InvalidOperationException("The document was opened from a file, and cannot be made an electronic invoice. That has to be PDF/A-3, and NuxPdf saves as PDF/A only what it made itself, as it does not check what is in a file. Make the pages of the invoice with NuxPdf.");
        if (PdfA == PdfALevel.A2u)
            throw new InvalidOperationException($"An electronic invoice is PDF/A-3, and {nameof(PdfA)} is {nameof(PdfALevel)}.{nameof(PdfALevel.A2u)}, which takes no attached XML. Leave {nameof(PdfA)} out: this call sets it.");
        var attached = AttachedByName(CatalogAsItIs).Names;
        if (_moreMetadata.Exists(one => one.Namespace == InvoiceNamespace) || Array.Exists(InvoiceRules, one => attached.Contains(one.File)))
            throw new InvalidOperationException("The document has the XML of an invoice already, and a file can have only one. Make a document for each invoice.");

        string? name = ProfileNamedIn(xml);
        // A name that ends with _ is the beginning of one.
        int named = Array.FindIndex(InvoiceRules, one => one.NameInXml == name || one.NameInXml.EndsWith('_') && name?.StartsWith(one.NameInXml, StringComparison.Ordinal) == true);
        int given = Array.FindIndex(InvoiceRules, one => one.Profile == profile);
        if (named < 0 && given < 0)
            throw new ArgumentException(name is null
                ? $"The XML of the invoice does not name its profile (GuidelineSpecifiedDocumentContextParameter). Have the program that makes it write the name, or give the {nameof(profile)}."
                : $"The XML of the invoice names the profile \"{PdfForm.Cut(name, 200)}\", which NuxPdf does not know. Give the {nameof(profile)} that it belongs to.", nameof(xml));
        if (named >= 0 && given >= 0 && named != given)
            throw new ArgumentException($"The XML of the invoice says that its profile is {InvoiceRules[named].Level} (\"{PdfForm.Cut(name!, 200)}\"), and {nameof(profile)} says {InvoiceRules[given].Level}. Leave {nameof(profile)} out, or give the XML of the other profile.", nameof(profile));

        var rules = InvoiceRules[Math.Max(named, given)];
        string version = rules.Version ?? VersionOfXRechnung(name)
            ?? throw new ArgumentException($"The metadata of an XRechnung has to say its version, and the XML of the invoice {(name is null ? "does not name its profile" : $"names the profile \"{PdfForm.Cut(name, 200)}\", which has none")}. Have the program that makes the XML write the whole name, which ends with a version such as {rules.NameInXml}3.0.", nameof(xml));

        // Nothing is changed before this, and nothing below refuses.
        AttachFile(rules.File, xml, "text/xml", rules.Relationship, "The invoice as data", modified ?? DateTimeOffset.Now);
        AddMetadata(InvoiceNamespace, "fx", [new("DocumentType", "INVOICE"), new("DocumentFileName", rules.File), new("Version", version), new("ConformanceLevel", rules.Level)]);
        _hasInvoice = true;
        PdfA = PdfALevel.A3u;
    }

    /// <summary>The 3.0 of a name with xrechnung_3.0 in it, at its end or before the # of an extension, or null.</summary>
    private static string? VersionOfXRechnung(string? name)
    {
        const string Before = "xrechnung_";
        if (name is null || name.IndexOf(Before, StringComparison.Ordinal) is var at && at < 0) return null;
        string version = name[(at + Before.Length)..].Split('#')[0];
        // Without a 0 in front, as in 03.00.
        static bool IsNumber(string text) => text.Length > 0 && text.All(char.IsAsciiDigit) && (text == "0" || text[0] != '0');
        return version.Length < 10 && version.Split('.') is [var major, var minor] && IsNumber(major) && IsNumber(minor) ? version : null;
    }

    /// <summary>The name that the XML of an invoice gives its profile, or null. All of the XML is read, so that one that was cut short is noticed.</summary>
    private static string? ProfileNamedIn(byte[] xml)
    {
        if (xml.Length > LargestInvoice) throw new ArgumentException(Say($"The XML of the invoice has {xml.Length:N0} bytes, and NuxPdf takes at most {LargestInvoice:N0}."), nameof(xml));
        try
        {
            using var reader = XmlReader.Create(new MemoryStream(xml, writable: false), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            reader.MoveToContent();
            if (reader.NamespaceURI != InvoiceXml || reader.LocalName != "CrossIndustryInvoice")
                throw new ArgumentException($"The XML begins with <{PdfForm.Cut(reader.LocalName)}> of \"{PdfForm.Cut(reader.NamespaceURI, 200)}\", and an invoice that goes into a PDF begins with <CrossIndustryInvoice> of \"{InvoiceXml}\"."
                    + (reader.NamespaceURI.StartsWith("urn:oasis:names:specification:ubl:", StringComparison.Ordinal) ? " This one is UBL, the other form of XRechnung, which is sent as it is, without a PDF around it." : ""), nameof(xml));
            // The invoice, its ExchangedDocumentContext, the parameter, and its ID: each element says anew what the ones beneath it are in.
            bool inContext = false, inGuideline = false, inId = false;
            var names = new List<StringBuilder>();
            bool Is(string name, string space) => reader.LocalName == name && reader.NamespaceURI == space;
            while (reader.Read())
            {
                if (inId && reader is { Depth: 4, NodeType: XmlNodeType.Text or XmlNodeType.CDATA }) names[^1].Append(reader.Value);
                if (reader.NodeType != XmlNodeType.Element) continue;
                if (reader.Depth >= DeepestInvoice) throw new ArgumentException($"The XML of the invoice has elements nested more than {DeepestInvoice} deep, as no invoice has.", nameof(xml));
                if (reader.Depth == 1) inContext = Is("ExchangedDocumentContext", InvoiceXml);
                else if (reader.Depth == 2) inGuideline = inContext && Is("GuidelineSpecifiedDocumentContextParameter", InvoiceXmlParts);
                else if (reader.Depth == 3 && (inId = inGuideline && Is("ID", InvoiceXmlParts))) names.Add(new());
                else if (reader.Depth == 4 && inId) throw new ArgumentException($"The XML of the invoice has the element <{PdfForm.Cut(reader.LocalName)}> where the name of its profile has to be (GuidelineSpecifiedDocumentContextParameter). Have the program that makes it write the name there, as text.", nameof(xml));
            }
            // What XML counts as white space, and nothing else.
            var found = names.Select(name => name.ToString().Trim(' ', '\t', '\r', '\n')).Where(name => name.Length > 0).Distinct().Take(2).ToList();
            return found.Count < 2 ? found.FirstOrDefault()
                : throw new ArgumentException($"The XML of the invoice names two profiles, \"{PdfForm.Cut(found[0], 200)}\" and \"{PdfForm.Cut(found[1], 200)}\", and an invoice has one. Have the program that makes it write one name.", nameof(xml));
        }
        catch (XmlException e)
        {
            // XmlReader throws it, and only for data that is no XML, or none that is taken here. Two of its messages are for who writes the reader:
            // that of a DTD tells how to allow one. The others say what is wrong and where, and can repeat a name of any length.
            const string Encoding = "System does not support '";
            throw new ArgumentException(e.Message.Contains(nameof(DtdProcessing), StringComparison.Ordinal)
                    ? "The XML of the invoice has a document type (<!DOCTYPE ...>), which an invoice does not have and which can be used for attacks. Have the program that makes it leave that out."
                : e.Message.StartsWith(Encoding, StringComparison.Ordinal)
                    ? $"The XML of the invoice says that it is written in \"{PdfForm.Cut(e.Message[Encoding.Length..].Split('\'')[0])}\", an encoding that is not read here. Have the program that makes it write it as UTF-8."
                : "The data of the invoice cannot be read as XML: " + PdfForm.Cut(e.Message, 300), nameof(xml));
        }
    }
}
