using System.Xml;
using NuxPdf.IO;
using NuxPdf.Objects;

namespace NuxPdf.Signing;

/// <summary>
/// NUXPDF-255. Whether the properties of a document say the same but for what every program writes anew when it saves: the date of the change, the name of the program
/// that saved, and the number of the version. A signer's program does so too, and nobody signs for these.
/// </summary>
internal static class PropertiesComparison
{
    private const string Rdf = "http://www.w3.org/1999/02/22-rdf-syntax-ns#", Xmp = "http://ns.adobe.com/xap/1.0/";
    // More is not read. A packet that a program writes is some ten thousand bytes.
    private const int MostBytes = 1_000_000;

    /// <summary>Whether two descriptions (/Info) differ in the date of the change and the name of the saving program at most.</summary>
    public static bool SameInfo(PdfObject? was, PdfObject? now, Func<PdfObject?, PdfObject?, bool> equal)
    {
        if (equal(was, now)) return true;
        if (was?.Resolve() is not (null or PdfNull or PdfDictionary) || now?.Resolve() is not PdfDictionary b) return false;
        var a = was?.Resolve() as PdfDictionary ?? new PdfDictionary();
        return a.Entries.Keys.Union(b.Entries.Keys).All(key => equal(a[key], b[key]) || key is "ModDate" or "Producer" && b.Get(key) is (null or PdfNull or PdfString));
    }

    /// <summary>The same for the XMP of the document (/Metadata). What cannot be read is not the same.</summary>
    /// <param name="was">Before.</param>
    /// <param name="now">Now.</param>
    /// <param name="count">Is told how much was read, and stops where that is too much for one file.</param>
    public static bool SameXmp(PdfObject? was, PdfObject? now, Action<long> count)
    {
        if (was?.Resolve() is not PdfStream a || now?.Resolve() is not PdfStream b || !Plain(a) || !Plain(b)) return false;
        return Said(a, count) is { } before && Said(b, count) is { } after && before.SequenceEqual(after);

        static bool Plain(PdfStream one) => one.Dictionary.GetName("Type") == "Metadata" && one.Dictionary.GetName("Subtype") == "XML"
            && one.Dictionary.Entries.Keys.All(key => key is "Type" or "Subtype" or "Length" or "Filter" or "DecodeParms");
    }

    private static bool ChangesWithEachSave(string space, string name) => (space, name) is (Xmp, "ModifyDate" or "MetadataDate") or ("http://ns.adobe.com/pdf/1.3/", "Producer") or ("http://ns.adobe.com/xap/1.0/mm/", "InstanceID");

    /// <summary>What a packet says, in order, without what changes with each save. Null where it cannot be read.</summary>
    private static List<string>? Said(PdfStream packet, Action<long> count)
    {
        var said = new List<string>();
        byte[] bytes;
        try
        {
            bytes = Filters.Decode(packet, new DecodeLimit(MostBytes, () => new PdfFormatException("The properties are too long.")), out string? damage, out string? passedOver);
            if (bytes.Length > MostBytes || damage is not null || passedOver is not null) return null;
        }
        catch (PdfException) { return null; }
        count(bytes.Length);
        // For each open element: its name, and where in the list it begins. One that is left out if it proves to hold plain text has a mark.
        var open = new Stack<(string Space, string Name, int At, bool Leaves)>();
        try
        {
            using var reader = XmlReader.Create(new MemoryStream(bytes, writable: false), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            while (reader.Read())
                switch (reader.NodeType)
                {
                    case XmlNodeType.Element:
                        Begin(reader);
                        break;
                    case XmlNodeType.EndElement: End(); break;
                    case XmlNodeType.Text or XmlNodeType.CDATA: said.Add("text " + reader.Value); break;
                    case XmlNodeType.ProcessingInstruction when reader.Name != "xpacket": return null;
                }
            return said;
        }
        catch (XmlException) { return null; }

        void Begin(XmlReader reader)
        {
            // A property stands in a description that stands in the packet itself.
            bool property = open.Count >= 2 && open.Peek() is (Rdf, "Description", _, _) && open.ElementAt(1) is (Rdf, "RDF", _, _);
            bool description = open.TryPeek(out var above) && above is (Rdf, "RDF", _, _) && reader is { NamespaceURI: Rdf, LocalName: "Description" };
            var (space, name, empty, at) = (reader.NamespaceURI, reader.LocalName, reader.IsEmptyElement, said.Count);
            said.Add($"begin {space} {name}");
            var attributes = new List<string>();
            while (reader.MoveToNextAttribute())
            {
                if (reader.NamespaceURI == "http://www.w3.org/2000/xmlns/" || description && ChangesWithEachSave(reader.NamespaceURI, reader.LocalName) || (space, reader.LocalName) is ("adobe:ns:meta/", "xmptk")) continue;
                attributes.Add($"with {reader.NamespaceURI} {reader.LocalName} {reader.Value}");
            }
            said.AddRange(attributes.Order(StringComparer.Ordinal));
            open.Push((space, name, at, property && ChangesWithEachSave(space, name)));
            if (empty) End();
        }

        void End()
        {
            var (space, name, at, leaves) = open.Pop();
            var held = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(said)[(at + 1)..];
            bool plain = leaves, bare = (space, name) is (Rdf, "Description");
            foreach (string one in held)
            {
                plain = plain && one.StartsWith("text ", StringComparison.Ordinal);
                bare = bare && one is ($"with {Rdf} about " or "with  about ");
                if (!plain && !bare) break;
            }
            // A plain value, or a description that has nothing in it but that.
            if (plain || bare) said.RemoveRange(at, said.Count - at);
            else said.Add("end");
        }
    }
}
