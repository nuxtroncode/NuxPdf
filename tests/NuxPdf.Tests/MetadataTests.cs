using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using NuxPdf;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// The document information and the XMP metadata of a file say the same thing twice. These tests change the
/// information of files whose XMP another producer wrote, in the forms such packets take, and read the saved
/// packet with System.Xml to see that the two still agree and that nothing else in the packet was touched.
/// </summary>
public static partial class MetadataTests
{
    private const string RdfNs = "http://www.w3.org/1999/02/22-rdf-syntax-ns#";
    private const string DcNs = "http://purl.org/dc/elements/1.1/";
    private const string PdfNs = "http://ns.adobe.com/pdf/1.3/";
    private const string XmpNs = "http://ns.adobe.com/xap/1.0/";

    // ---- a file with document information and a packet -------------------------------------------------

    /// <summary>The document information of the test files. The packets below say the same.</summary>
    private static readonly (string Key, string Value)[] Information =
    {
        ("Title", "Old title"), ("Author", "Old author"), ("Subject", "Old subject"), ("Keywords", "old, keywords"),
        ("Creator", "Old creator tool"), ("Producer", "Old producer"),
        ("CreationDate", "D:20200102030405+01'00'"), ("ModDate", "D:20210203040506Z"),
    };

    private static readonly DateTimeOffset Created = new(2020, 1, 2, 3, 4, 5, TimeSpan.FromHours(1));
    private static readonly DateTimeOffset Modified = new(2021, 2, 3, 4, 5, 6, TimeSpan.Zero);

    private const string PageText = "The page of a file with metadata.";

    /// <summary>
    /// A file with one page, document information and an XMP packet, written out by hand.
    /// </summary>
    /// <param name="packet">The bytes of the metadata stream. Null for a file without one.</param>
    /// <param name="information">The document information. Null for a file without any.</param>
    /// <param name="compressed">Whether the metadata stream is compressed.</param>
    /// <param name="protection">For a file that is protected with a password.</param>
    /// <param name="metadataInTheClear">For a protected file: whether its metadata is left unencrypted.</param>
    /// <param name="saysCompressed">For a stream that says it is compressed and holds the packet as it is, so that it cannot be unpacked.</param>
    private static byte[] FileWith(byte[]? packet, (string Key, string Value)[]? information, bool compressed = false,
        RawPdf.Rc4Protection? protection = null, bool metadataInTheClear = false, bool saysCompressed = false)
    {
        byte[] Protected(int objectNumber, byte[] data) => protection is null ? data : protection.Encrypt(objectNumber, data);

        var objects = new List<string>
        {
            "<</Type /Catalog /Pages 2 0 R" + (packet is null ? "" : " /Metadata 5 0 R") + ">>",
            "<</Type /Pages /Kids [3 0 R] /Count 1>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 300 300] /Resources <</Font <</F1 6 0 R>>>> /Contents 4 0 R>>",
            RawPdf.Stream("", Protected(4, Encoding.ASCII.GetBytes($"BT /F1 12 Tf 20 250 Td ({PageText}) Tj ET"))),
        };
        if (packet is null) objects.Add("null");
        else
        {
            byte[] stored = packet;
            if (compressed)
            {
                using var packed = new MemoryStream();
                using (var zlib = new ZLibStream(packed, CompressionLevel.Optimal)) zlib.Write(packet);
                stored = packed.ToArray();
            }
            if (!metadataInTheClear) stored = Protected(5, stored);
            objects.Add(RawPdf.Stream("/Type /Metadata /Subtype /XML" + (compressed || saysCompressed ? " /Filter /FlateDecode" : ""), stored));
        }
        objects.Add("<</Type /Font /Subtype /Type1 /BaseFont /Helvetica>>");
        if (information != null)
            objects.Add("<<" + string.Join(" ", information.Select(entry => $"/{entry.Key} {RawPdf.Hex(Protected(7, Encoding.Latin1.GetBytes(entry.Value)))}")) + ">>");
        return RawPdf.Build("/Root 1 0 R" + (information is null ? "" : " /Info 7 0 R") + (protection is null ? "" : " " + protection.TrailerEntries), objects.ToArray());
    }

    private static byte[] FileWith(string packet) => FileWith(Encoding.UTF8.GetBytes(packet), Information);

    /// <summary>The document information of the test files with another title, or with none.</summary>
    private static (string Key, string Value)[] InformationWithTitle(string? title) =>
        Information.Where(entry => entry.Key != "Title").Concat(title is null ? Array.Empty<(string, string)>() : new[] { ("Title", title) }).ToArray();

    /// <summary>
    /// The text of a packet without the values of the two dates that every save writes, as elements or as
    /// attributes. Two packets that give the same text here differ in nothing else.
    /// </summary>
    private static string WithoutTheTwoDates(string packet)
    {
        packet = Regex.Replace(packet, @"(?<=<xmp:(?:ModifyDate|MetadataDate)(?:\s[^>]*)?>)[^<]*", "");
        return Regex.Replace(packet, @"(?<=xmp:(?:ModifyDate|MetadataDate)\s*=\s*[""'])[^""']*", "");
    }

    private static readonly string[] TheTwoDates = { "xmp:ModifyDate", "xmp:MetadataDate" };

    // ---- reading a packet with System.Xml --------------------------------------------------------------

    /// <summary>A packet as System.Xml reads it. Making one fails when the packet is not well-formed.</summary>
    private sealed class Packet
    {
        private readonly XmlDocument _xml = new() { PreserveWhitespace = true, XmlResolver = null };
        private readonly XmlNamespaceManager _ns;

        public byte[] Bytes { get; }
        public string Text { get; }

        public Packet(byte[] bytes, Encoding? encoding = null, int mark = 0)
        {
            Bytes = bytes;
            Text = (encoding ?? Encoding.UTF8).GetString(bytes, mark, bytes.Length - mark);
            _xml.LoadXml(Text);
            _ns = new XmlNamespaceManager(_xml.NameTable);
            _ns.AddNamespace("rdf", RdfNs);
            _ns.AddNamespace("dc", DcNs);
            _ns.AddNamespace("pdf", PdfNs);
            _ns.AddNamespace("xmp", XmpNs);
        }

        public static Packet Of(PdfDocument doc) => new(BytesOf(doc));

        public static byte[] BytesOf(PdfDocument doc) => ((PdfStream)doc.Catalog.Get("Metadata")!).Decode();

        public XmlNodeList All(string path) => _xml.SelectNodes("//rdf:RDF/rdf:Description/" + path, _ns)!;

        /// <summary>The value at a path below the rdf:Description elements, or null. It may be there once at most.</summary>
        private string? One(string path)
        {
            var found = All(path);
            True(found.Count <= 1, $"{path} is in the packet {found.Count} times");
            return found.Count == 0 ? null : found[0]!.InnerText;
        }

        // In the forms XMP gives them, and in no other: a language alternative with an item for x-default, an
        // ordered list, and plain text as an element or as an attribute of rdf:Description.
        public string? Title => One("dc:title/rdf:Alt/rdf:li[@xml:lang='x-default']");
        public string? Author => One("dc:creator/rdf:Seq/rdf:li");
        public string? Subject => One("dc:description/rdf:Alt/rdf:li[@xml:lang='x-default']");
        public string? Plain(string name)
        {
            string? element = One(name), attribute = One("@" + name);
            True(element is null || attribute is null, $"{name} is in the packet as an element and as an attribute");
            return element ?? attribute;
        }
        public string? Keywords => Plain("pdf:Keywords");
        public string? Producer => Plain("pdf:Producer");
        public string? CreatorTool => Plain("xmp:CreatorTool");
        public DateTimeOffset? Date(string name) => Plain(name) is { } text ? DateTimeOffset.Parse(text, CultureInfo.InvariantCulture) : null;

        /// <summary>
        /// Every property of the packet except the named ones, in the order the packet has them: an element with
        /// everything in it, or an attribute of rdf:Description with its value.
        /// </summary>
        public string Others(params string[] except)
        {
            var list = new StringBuilder();
            foreach (XmlElement description in _xml.SelectNodes("//rdf:RDF/rdf:Description", _ns)!)
            {
                foreach (XmlAttribute attribute in description.Attributes)
                    if (attribute.Prefix != "xmlns" && attribute.Name != "xmlns" && !except.Contains(Name(attribute)))
                        list.Append(Name(attribute)).Append(" = ").Append(attribute.Value).Append('\n');
                foreach (XmlNode child in description.ChildNodes)
                    if (child is XmlElement element && !except.Contains(Name(element)))
                        list.Append(Name(element)).Append(" : ").Append(element.OuterXml).Append('\n');
            }
            return list.ToString();
        }

        private string Name(XmlNode node) => (_ns.LookupPrefix(node.NamespaceURI) is { Length: > 0 } known ? known : "{" + node.NamespaceURI + "}") + ":" + node.LocalName;
    }

    /// <summary>The document information and the packet say the same, for every entry that both can hold.</summary>
    private static void Agree(PdfDocument doc, Packet xmp)
    {
        Equal(doc.Info.Title, xmp.Title, "title and dc:title");
        Equal(doc.Info.Author, xmp.Author, "author and dc:creator");
        Equal(doc.Info.Subject, xmp.Subject, "subject and dc:description");
        Equal(doc.Info.Keywords, xmp.Keywords, "keywords and pdf:Keywords");
        Equal(doc.Info.Creator, xmp.CreatorTool, "creator and xmp:CreatorTool");
        Equal(doc.Info.Producer, xmp.Producer, "producer and pdf:Producer");
        Equal(doc.Info.CreationDate, xmp.Date("xmp:CreateDate"), "creation date and xmp:CreateDate");
        Equal(doc.Info.ModificationDate, xmp.Date("xmp:ModifyDate"), "modification date and xmp:ModifyDate");
    }

    private static bool Holds(byte[] file, byte[] part) => file.AsSpan().IndexOf(part) >= 0;

    private static bool IsNow(DateTimeOffset? time, DateTimeOffset before) =>
        time is { } t && t >= before.AddSeconds(-1) && t <= DateTimeOffset.Now.AddSeconds(1);

    // ---- the forms a packet takes ----------------------------------------------------------------------

    private const string Wrapper = "<?xpacket begin=\"\uFEFF\" id=\"W5M0MpCehiHzreSzNTczkc9d\"?>\n";

    // What a producer leaves after the metadata so that it can be changed in place: lines of spaces.
    private static readonly string Padding = string.Concat(Enumerable.Repeat(new string(' ', 100) + "\n", 20)) + "<?xpacket end=\"w\"?>";

    /// <summary>A packet from another producer: the wrapper, the text between, the padding.</summary>
    private static string Wrapped(string xml) => Wrapper + xml.ReplaceLineEndings("\n").Trim() + "\n" + Padding;

    // The parts that many of the packets below share. None of them is changed by the tests.
    private const string OtherSchemas = """
              <pdfaid:part xmlns:pdfaid="http://www.aiim.org/pdfa/ns/id/">2</pdfaid:part>
              <pdfaid:conformance xmlns:pdfaid="http://www.aiim.org/pdfa/ns/id/">B</pdfaid:conformance>
              <pdfuaid:part xmlns:pdfuaid="http://www.aiim.org/pdfua/ns/id/">1</pdfuaid:part>
              <xmpMM:DocumentID xmlns:xmpMM="http://ns.adobe.com/xap/1.0/mm/">uuid:0b9c1c5e-0000-4000-8000-000000000001</xmpMM:DocumentID>
              <ex:note xmlns:ex='http://example.org/ns/custom/' ex:kind='odd &amp; "quoted"'><![CDATA[kept <as> it is]]> &#x20AC; &lt;</ex:note>
              <pdfaExtension:schemas xmlns:pdfaExtension="http://www.aiim.org/pdfa/ns/extension/" xmlns:pdfaSchema="http://www.aiim.org/pdfa/ns/schema#" xmlns:pdfaProperty="http://www.aiim.org/pdfa/ns/property#">
                <rdf:Bag>
                  <rdf:li rdf:parseType="Resource">
                    <pdfaSchema:schema>A schema of the producer's own</pdfaSchema:schema>
                    <pdfaSchema:namespaceURI>http://example.org/ns/custom/</pdfaSchema:namespaceURI>
                    <pdfaSchema:prefix>ex</pdfaSchema:prefix>
                    <pdfaSchema:property>
                      <rdf:Seq>
                        <rdf:li rdf:parseType="Resource">
                          <pdfaProperty:name>note</pdfaProperty:name>
                          <pdfaProperty:valueType>Text</pdfaProperty:valueType>
                          <pdfaProperty:category>external</pdfaProperty:category>
                          <pdfaProperty:description>A title, a description and a creator are named here, and are none of them</pdfaProperty:description>
                        </rdf:li>
                      </rdf:Seq>
                    </pdfaSchema:property>
                  </rdf:li>
                </rdf:Bag>
              </pdfaExtension:schemas>
        """;

    /// <summary>
    /// What a packet with <see cref="OtherSchemas"/> must still hold after it was changed: that the file is PDF/A
    /// and PDF/UA, and the description of the producer's own schema. Looked for in the bytes, in the packet's encoding.
    /// </summary>
    private static void KeepsItsIdentification(byte[] packet, string what, Encoding? encoding = null)
    {
        foreach (string part in new[]
        {
            "<pdfaid:part xmlns:pdfaid=\"http://www.aiim.org/pdfa/ns/id/\">2</pdfaid:part>",
            "<pdfaid:conformance xmlns:pdfaid=\"http://www.aiim.org/pdfa/ns/id/\">B</pdfaid:conformance>",
            "<pdfuaid:part xmlns:pdfuaid=\"http://www.aiim.org/pdfua/ns/id/\">1</pdfuaid:part>",
            "<pdfaSchema:namespaceURI>http://example.org/ns/custom/</pdfaSchema:namespaceURI>",
            "<pdfaProperty:name>note</pdfaProperty:name>",
        })
            True(Holds(packet, (encoding ?? Encoding.UTF8).GetBytes(part)), $"{what}: the packet still holds {part}");
    }

    private static readonly Dictionary<string, string> Forms = new()
    {
        // Everything in one rdf:Description, each property an element: what most producers write.
        ["one description"] = Wrapped($"""
            <x:xmpmeta xmlns:x="adobe:ns:meta/" x:xmptk="Some Toolkit 1.0">
              <rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#">
                <rdf:Description rdf:about=""
                    xmlns:dc="http://purl.org/dc/elements/1.1/"
                    xmlns:pdf="http://ns.adobe.com/pdf/1.3/"
                    xmlns:xmp="http://ns.adobe.com/xap/1.0/">
                  <dc:format>application/pdf</dc:format>
                  <dc:title>
                    <rdf:Alt>
                      <rdf:li xml:lang="x-default">Old title</rdf:li>
                    </rdf:Alt>
                  </dc:title>
                  <dc:creator>
                    <rdf:Seq>
                      <rdf:li>Old author</rdf:li>
                    </rdf:Seq>
                  </dc:creator>
                  <dc:description>
                    <rdf:Alt>
                      <rdf:li xml:lang="x-default">Old subject</rdf:li>
                    </rdf:Alt>
                  </dc:description>
                  <!-- a comment, with <dc:title>something that looks like a title</dc:title> in it -->
                  <pdf:Keywords>old, keywords</pdf:Keywords>
                  <pdf:Producer>Old producer</pdf:Producer>
                  <xmp:CreatorTool>Old creator tool</xmp:CreatorTool>
                  <xmp:CreateDate>2020-01-02T03:04:05+01:00</xmp:CreateDate>
                  <xmp:ModifyDate>2021-02-03T04:05:06Z</xmp:ModifyDate>
                  <xmp:MetadataDate>2021-02-03T04:05:06Z</xmp:MetadataDate>
            {OtherSchemas}
                </rdf:Description>
              </rdf:RDF>
            </x:xmpmeta>
            """),

        // One rdf:Description for each schema, which is as common.
        ["several descriptions"] = Wrapped($"""
            <x:xmpmeta xmlns:x="adobe:ns:meta/">
             <rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#">
              <rdf:Description rdf:about="uuid:1234" xmlns:pdf="http://ns.adobe.com/pdf/1.3/">
               <pdf:Producer>Old producer</pdf:Producer>
               <pdf:Keywords>old, keywords</pdf:Keywords>
              </rdf:Description>
              <rdf:Description rdf:about="uuid:1234" xmlns:xmp="http://ns.adobe.com/xap/1.0/">
               <xmp:ModifyDate>2021-02-03T04:05:06Z</xmp:ModifyDate>
               <xmp:CreateDate>2020-01-02T03:04:05+01:00</xmp:CreateDate>
               <xmp:CreatorTool>Old creator tool</xmp:CreatorTool>
               <xmp:MetadataDate>2021-02-03T04:05:06Z</xmp:MetadataDate>
              </rdf:Description>
              <rdf:Description rdf:about="uuid:1234" xmlns:dc="http://purl.org/dc/elements/1.1/">
               <dc:format>application/pdf</dc:format>
               <dc:title><rdf:Alt><rdf:li xml:lang="x-default">Old title</rdf:li></rdf:Alt></dc:title>
               <dc:creator><rdf:Seq><rdf:li>Old author</rdf:li></rdf:Seq></dc:creator>
               <dc:description><rdf:Alt><rdf:li xml:lang="x-default">Old subject</rdf:li></rdf:Alt></dc:description>
              </rdf:Description>
              <rdf:Description rdf:about="uuid:1234">
            {OtherSchemas}
              </rdf:Description>
             </rdf:RDF>
            </x:xmpmeta>
            """),

        // Plain values as attributes of rdf:Description, which XMP allows and several producers write.
        ["attributes"] = Wrapped($"""
            <x:xmpmeta xmlns:x="adobe:ns:meta/">
              <rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#">
                <rdf:Description rdf:about="" xmlns:dc="http://purl.org/dc/elements/1.1/" xmlns:pdf="http://ns.adobe.com/pdf/1.3/"
                    xmlns:xmp="http://ns.adobe.com/xap/1.0/" xmlns:pdfaid="http://www.aiim.org/pdfa/ns/id/"
                    pdf:Producer="Old producer" pdf:Keywords='old, keywords' xmp:CreatorTool="Old creator tool"
                    xmp:CreateDate="2020-01-02T03:04:05+01:00" xmp:ModifyDate = "2021-02-03T04:05:06Z" xmp:MetadataDate="2021-02-03T04:05:06Z"
                    pdfaid:part="2" pdfaid:conformance="A" dc:format="application/pdf">
                  <dc:title><rdf:Alt><rdf:li xml:lang="x-default">Old title</rdf:li></rdf:Alt></dc:title>
                  <dc:creator><rdf:Seq><rdf:li>Old author</rdf:li></rdf:Seq></dc:creator>
                  <dc:description><rdf:Alt><rdf:li xml:lang="x-default">Old subject</rdf:li></rdf:Alt></dc:description>
                </rdf:Description>
              </rdf:RDF>
            </x:xmpmeta>
            """),

        // Nothing but attributes, in elements that are closed at once. The packet has no title and no author.
        ["attributes only"] = Wrapped("""
            <x:xmpmeta xmlns:x="adobe:ns:meta/">
              <rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#">
                <rdf:Description rdf:about="" xmlns:pdf="http://ns.adobe.com/pdf/1.3/" pdf:Producer="Old producer" pdf:Keywords="old, keywords"/>
                <rdf:Description rdf:about="" xmlns:xmp="http://ns.adobe.com/xap/1.0/" xmp:CreatorTool="Old creator tool" xmp:CreateDate="2020-01-02T03:04:05+01:00" xmp:ModifyDate="2021-02-03T04:05:06Z" />
                <rdf:Description rdf:about="" xmlns:pdfaid="http://www.aiim.org/pdfa/ns/id/" pdfaid:part="3" pdfaid:conformance="U"/>
              </rdf:RDF>
            </x:xmpmeta>
            """),

        // The title and the author as attributes too. XMP does not allow that for a list, but it is found.
        ["title as an attribute"] = Wrapped($"""
            <x:xmpmeta xmlns:x="adobe:ns:meta/">
              <rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#">
                <rdf:Description rdf:about="" xmlns:dc="http://purl.org/dc/elements/1.1/" dc:title="Old title" dc:creator="Old author" dc:format="application/pdf">
            {OtherSchemas}
                </rdf:Description>
              </rdf:RDF>
            </x:xmpmeta>
            """),

        // A title and an author written as plain text, and as the wrong kind of list.
        ["plain text where a list belongs"] = Wrapped($"""
            <x:xmpmeta xmlns:x="adobe:ns:meta/">
              <rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#">
                <rdf:Description rdf:about="" xmlns:dc="http://purl.org/dc/elements/1.1/">
                  <dc:title>Old title</dc:title>
                  <dc:creator><rdf:Bag><rdf:li>Old author</rdf:li><rdf:li>Old author, the second</rdf:li></rdf:Bag></dc:creator>
                  <dc:description><rdf:Alt><rdf:li xml:lang="x-default">Old subject</rdf:li></rdf:Alt></dc:description>
            {OtherSchemas}
                </rdf:Description>
              </rdf:RDF>
            </x:xmpmeta>
            """),

        // A title in several languages, where the item for English repeats the default one, and several authors.
        ["several languages"] = Wrapped($"""
            <x:xmpmeta xmlns:x="adobe:ns:meta/">
              <rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#">
                <rdf:Description rdf:about="" xmlns:dc="http://purl.org/dc/elements/1.1/">
                  <dc:title>
                    <rdf:Alt>
                      <rdf:li xml:lang="x-default">Old title</rdf:li>
                      <rdf:li xml:lang="en-US">Old title</rdf:li>
                      <rdf:li xml:lang="de">Alter Titel</rdf:li>
                    </rdf:Alt>
                  </dc:title>
                  <dc:creator>
                    <rdf:Seq>
                      <rdf:li>Old author</rdf:li>
                      <rdf:li>Old author, the second</rdf:li>
                    </rdf:Seq>
                  </dc:creator>
            {OtherSchemas}
                </rdf:Description>
              </rdf:RDF>
            </x:xmpmeta>
            """),

        // The same property in two places. One of them would keep the old value.
        ["a property twice"] = Wrapped($"""
            <x:xmpmeta xmlns:x="adobe:ns:meta/">
              <rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#">
                <rdf:Description rdf:about="" xmlns:dc="http://purl.org/dc/elements/1.1/" xmlns:pdf="http://ns.adobe.com/pdf/1.3/" pdf:Producer="Old producer">
                  <dc:title><rdf:Alt><rdf:li xml:lang="x-default">Old title</rdf:li></rdf:Alt></dc:title>
                  <dc:creator><rdf:Seq><rdf:li>Old author</rdf:li></rdf:Seq></dc:creator>
                </rdf:Description>
                <rdf:Description rdf:about="" xmlns:dc="http://purl.org/dc/elements/1.1/">
                  <dc:title><rdf:Alt><rdf:li xml:lang="x-default">Old title</rdf:li></rdf:Alt></dc:title>
                  <dc:creator><rdf:Seq><rdf:li>Old author</rdf:li></rdf:Seq></dc:creator>
            {OtherSchemas}
                </rdf:Description>
              </rdf:RDF>
            </x:xmpmeta>
            """),

        // Prefixes of the producer's own choosing, and no title yet.
        ["other prefixes"] = Wrapped("""
            <meta:xmpmeta xmlns:meta="adobe:ns:meta/">
              <r:RDF xmlns:r="http://www.w3.org/1999/02/22-rdf-syntax-ns#" xmlns:dublin="http://purl.org/dc/elements/1.1/">
                <r:Description r:about="" xmlns:p="http://ns.adobe.com/pdf/1.3/" xmlns:dc="http://example.org/not-dublin-core/">
                  <dublin:creator><r:Seq><r:li>Old author</r:li></r:Seq></dublin:creator>
                  <p:Producer>Old producer</p:Producer>
                  <dc:title>This is not a title: the prefix stands for another namespace here</dc:title>
                </r:Description>
              </r:RDF>
            </meta:xmpmeta>
            """),

        // RDF as the default namespace, so that its elements have no prefix at all.
        ["no prefix for RDF"] = Wrapped("""
            <x:xmpmeta xmlns:x="adobe:ns:meta/">
              <RDF xmlns="http://www.w3.org/1999/02/22-rdf-syntax-ns#">
                <Description xmlns:dc="http://purl.org/dc/elements/1.1/" xmlns:pdf="http://ns.adobe.com/pdf/1.3/">
                  <dc:title><Alt><li xml:lang="x-default">Old title</li></Alt></dc:title>
                  <pdf:Producer>Old producer</pdf:Producer>
                </Description>
              </RDF>
            </x:xmpmeta>
            """),

        // A packet that says nothing about the document yet, with and without a place to put it.
        ["an empty description"] = Wrapped("""
            <x:xmpmeta xmlns:x="adobe:ns:meta/">
              <rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#">
                <rdf:Description rdf:about=""></rdf:Description>
              </rdf:RDF>
            </x:xmpmeta>
            """),
        ["no description"] = Wrapped("""
            <x:xmpmeta xmlns:x="adobe:ns:meta/">
              <rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#"/>
            </x:xmpmeta>
            """),

        // Without the wrapper and the padding, and with rdf:RDF as the outermost element.
        ["no wrapper"] = $"""
            <x:xmpmeta xmlns:x="adobe:ns:meta/">
              <rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#">
                <rdf:Description rdf:about="" xmlns:dc="http://purl.org/dc/elements/1.1/" xmlns:xmp="http://ns.adobe.com/xap/1.0/">
                  <dc:title><rdf:Alt><rdf:li xml:lang="x-default">Old title</rdf:li></rdf:Alt></dc:title>
                  <dc:creator><rdf:Seq><rdf:li>Old author</rdf:li></rdf:Seq></dc:creator>
                  <xmp:ModifyDate>2021-02-03T04:05:06Z</xmp:ModifyDate>
            {OtherSchemas}
                </rdf:Description>
              </rdf:RDF>
            </x:xmpmeta>
            """.ReplaceLineEndings("\n"),
        ["RDF alone"] = """
            <?xml version="1.0" encoding="UTF-8"?>
            <rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#"><rdf:Description rdf:about="" xmlns:dc="http://purl.org/dc/elements/1.1/"><dc:title><rdf:Alt><rdf:li xml:lang="x-default">Old title</rdf:li></rdf:Alt></dc:title><dc:creator><rdf:Seq><rdf:li>Old author</rdf:li></rdf:Seq></dc:creator><dc:format>application/pdf</dc:format></rdf:Description></rdf:RDF>
            """.ReplaceLineEndings("\n"),

        // Lines that end as Windows ends them.
        ["Windows line ends"] = Wrapped($"""
            <x:xmpmeta xmlns:x="adobe:ns:meta/">
              <rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#">
                <rdf:Description rdf:about="" xmlns:pdf="http://ns.adobe.com/pdf/1.3/">
                  <pdf:Producer>Old producer</pdf:Producer>
            {OtherSchemas}
                </rdf:Description>
              </rdf:RDF>
            </x:xmpmeta>
            """).Replace("\n", "\r\n"),
    };

    public static TheoryData<string> FormNames => new(Forms.Keys);

    // ---- the tests -------------------------------------------------------------------------------------

    [Fact]
    public static void TheTestPacketsSayWhatTheDocumentInformationSays()
    {
        // The first three forms hold all of the document information, so the two agree in the file as it is
        // opened. That makes "they agree after the change" mean something.
        foreach (string form in new[] { "one description", "several descriptions", "attributes" })
        {
            var doc = PdfDocument.Open(FileWith(Forms[form]));
            Agree(doc, Packet.Of(doc));
            Equal("Old title", doc.Info.Title);
            Equal(Created, doc.Info.CreationDate!.Value);
            Equal(Modified, doc.Info.ModificationDate!.Value);
        }
    }

    [Theory]
    [MemberData(nameof(FormNames))]
    public static void AChangedTitleAndAuthorAreInTheXmpWhateverFormItHas(string form)
    {
        string packet = Forms[form];
        var doc = PdfDocument.Open(FileWith(packet));
        doc.Info.Title = "New title";
        doc.Info.Author = "New author";
        var before = DateTimeOffset.Now;
        byte[] saved = doc.ToArray();

        var back = PdfDocument.Open(saved);
        var xmp = Packet.Of(back);                      // read with System.Xml: it is well-formed
        Equal("New title", back.Info.Title);
        Equal("New title", xmp.Title, "dc:title, as a language alternative");
        Equal("New author", back.Info.Author);
        Equal("New author", xmp.Author, "dc:creator, as an ordered list of one");

        // The time of saving, in both places and in xmp:MetadataDate.
        True(IsNow(back.Info.ModificationDate, before), $"the modification date is the time of saving: {back.Info.ModificationDate}");
        Equal(back.Info.ModificationDate, xmp.Date("xmp:ModifyDate"), "xmp:ModifyDate");
        Equal(back.Info.ModificationDate, xmp.Date("xmp:MetadataDate"), "xmp:MetadataDate");

        // Nothing else was touched: every other property is there as it was, with all it holds.
        string[] changed = { "dc:title", "dc:creator", "xmp:ModifyDate", "xmp:MetadataDate" };
        // A packet without an rdf:Description gets one, and with it the rdf:about that such an element has.
        if (form == "no description") changed = changed.Append("rdf:about").ToArray();
        Equal(new Packet(Encoding.UTF8.GetBytes(packet)).Others(changed), xmp.Others(changed), "the other properties");
        True(!xmp.Text.Contains("Old title") && !xmp.Text.Contains("Old author"), "no copy of the old values is left: " + xmp.Text);

        // The wrapper and the padding are as they were, and the packet is in the file as it is, for a program
        // that looks for it without reading the PDF.
        string lineEnd = packet.Contains("\r\n") ? "\r\n" : "\n", wrapper = Wrapper.Replace("\n", lineEnd);
        Equal(packet.StartsWith(wrapper), xmp.Text.StartsWith(wrapper), "the wrapper at the start");
        if (packet.StartsWith(wrapper)) True(xmp.Text.EndsWith(Padding.Replace("\n", lineEnd)), "the padding and the end of the wrapper");
        True(Holds(saved, xmp.Bytes), "the packet is stored as it is, without compression");
    }

    [Fact]
    public static void OnlyTheValuesChangeInAPacket()
    {
        // Character for character: the packet after the change is the packet before it with other values.
        string packet = Forms["one description"];
        var doc = PdfDocument.Open(FileWith(packet));
        doc.Info.Title = "New title";
        doc.Info.Author = "New author";
        doc.Info.Keywords = "new, keywords";
        string saved = Packet.Of(PdfDocument.Open(doc.ToArray())).Text;

        string expected = packet.Replace("Old title</rdf:li>", "New title</rdf:li>").Replace("Old author", "New author").Replace("old, keywords", "new, keywords");
        Assert.Equal(WithoutTheTwoDates(expected), WithoutTheTwoDates(saved));
        Assert.Contains("something that looks like a title", saved);    // the comment was not taken for the property
    }

    [Theory]
    [MemberData(nameof(FormNames))]
    public static void ASaveWithoutChangesKeepsThePacketApartFromTheTwoDates(string form)
    {
        string packet = Forms[form];
        var doc = PdfDocument.Open(FileWith(packet));
        // Reading is not changing, and neither is setting a value to what it is.
        _ = doc.Info.Title + doc.Info.Author + doc.Info.ModificationDate;
        doc.Info.Title = "Old title";
        doc.Info.CreationDate = Created;
        var before = DateTimeOffset.Now;
        byte[] saved = doc.ToArray();

        var back = PdfDocument.Open(saved);
        var was = new Packet(Encoding.UTF8.GetBytes(packet));
        var xmp = Packet.Of(back);

        // Every save writes the modification date, in both places, so that the two agree.
        True(IsNow(back.Info.ModificationDate, before), $"the modification date is the time of saving: {back.Info.ModificationDate}");
        Equal(back.Info.ModificationDate, xmp.Date("xmp:ModifyDate"), "xmp:ModifyDate");
        Equal(back.Info.ModificationDate, xmp.Date("xmp:MetadataDate"), "xmp:MetadataDate");
        Equal("Old title", back.Info.Title);

        // Nothing else is touched. Where the packet had both dates it is the same apart from their values,
        // character for character. Where it lacked one, that one is added, and every other property is as it was.
        bool hadBoth = was.Date("xmp:ModifyDate") != null && was.Date("xmp:MetadataDate") != null;
        if (form is "one description" or "several descriptions" or "attributes") True(hadBoth, "this form has both dates, as elements or as attributes");
        if (hadBoth) Assert.Equal(WithoutTheTwoDates(packet), WithoutTheTwoDates(xmp.Text));
        string[] dates = form == "no description" ? TheTwoDates.Append("rdf:about").ToArray() : TheTwoDates;
        Equal(was.Others(dates), xmp.Others(dates), "the other properties");
        string lineEnd = packet.Contains("\r\n") ? "\r\n" : "\n", wrapper = Wrapper.Replace("\n", lineEnd);
        Equal(packet.StartsWith(wrapper), xmp.Text.StartsWith(wrapper), "the wrapper at the start");
        if (packet.StartsWith(wrapper)) True(xmp.Text.EndsWith(Padding.Replace("\n", lineEnd)), "the padding and the end of the wrapper");
        True(Holds(saved, xmp.Bytes), "the packet is stored as it is, without compression");
    }

    [Fact]
    public static void ATitleInSeveralLanguagesLosesTheTranslationsOfTheOldOne()
    {
        var doc = PdfDocument.Open(FileWith(Forms["several languages"]));
        doc.Info.Title = "New title";
        doc.Info.Author = "New author";
        var xmp = Packet.Of(PdfDocument.Open(doc.ToArray()));

        var items = xmp.All("dc:title/rdf:Alt/rdf:li").Cast<XmlElement>().Select(item => item.GetAttribute("xml:lang") + ": " + item.InnerText).ToArray();
        // The default item and the English one that repeated it. The German one was the old title in German.
        Equal("x-default: New title | en-US: New title", string.Join(" | ", items));
        // The document information has one author, so the list has one.
        Equal("New author", string.Join(" | ", xmp.All("dc:creator/rdf:Seq/rdf:li").Cast<XmlElement>().Select(item => item.InnerText)));
    }

    /// <summary>A packet whose title has an item for German and one for English, and none for x-default.</summary>
    private static readonly string NoDefaultItem = Wrapped($"""
        <x:xmpmeta xmlns:x="adobe:ns:meta/">
          <rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#">
            <rdf:Description rdf:about="" xmlns:dc="http://purl.org/dc/elements/1.1/">
              <dc:title>
                <rdf:Alt>
                  <rdf:li xml:lang="de">Alt</rdf:li>
                  <rdf:li xml:lang="en">Old</rdf:li>
                </rdf:Alt>
              </dc:title>
        {OtherSchemas}
            </rdf:Description>
          </rdf:RDF>
        </x:xmpmeta>
        """);

    private static string TitleItems(Packet xmp) =>
        string.Join(" | ", xmp.All("dc:title/rdf:Alt/rdf:li").Cast<XmlElement>().Select(item => item.GetAttribute("xml:lang") + ": " + item.InnerText));

    [Fact]
    public static void ATitleWithoutADefaultItemGoesToTheItemThatSaidWhatTheTitleWas()
    {
        // The document information says "Old", and so does the English item. The German item comes first, and
        // it is a translation: the new title is not written into it, and it goes with the old one.
        var doc = PdfDocument.Open(FileWith(Encoding.UTF8.GetBytes(NoDefaultItem), InformationWithTitle("Old")));
        doc.Info.Title = "New";
        var xmp = Packet.Of(PdfDocument.Open(doc.ToArray()));
        Equal("en: New", TitleItems(xmp));
        // And nothing else is different, apart from the two dates, which this packet did not have and now has.
        Assert.Equal(NoDefaultItem.Replace("\n          <rdf:li xml:lang=\"de\">Alt</rdf:li>", "").Replace(">Old</rdf:li>", ">New</rdf:li>"), Regex.Replace(xmp.Text, @"\s*<xmp:(ModifyDate|MetadataDate)[^>]*>[^<]*</xmp:\1>", ""));
    }

    [Fact]
    public static void ATitleWithoutADefaultItemAndWithoutOneThatSaidItIsWrittenAnew()
    {
        // No item says what the document information said, or the document information said nothing: there is no
        // telling which item is meant. The new title becomes the default item, and the only one.
        foreach (string? was in new[] { "Something else", null })
        {
            var doc = PdfDocument.Open(FileWith(Encoding.UTF8.GetBytes(NoDefaultItem), InformationWithTitle(was)));
            doc.Info.Title = "New";
            var xmp = Packet.Of(PdfDocument.Open(doc.ToArray()));
            Equal("x-default: New", TitleItems(xmp), "the title was " + (was ?? "not set"));
            Equal("New", xmp.Title);
        }

        // With a default item, that item is the title, whatever the document information said.
        var plain = PdfDocument.Open(FileWith(Encoding.UTF8.GetBytes(NoDefaultItem.Replace("xml:lang=\"de\"", "xml:lang=\"x-default\"")), InformationWithTitle("Old")));
        plain.Info.Title = "New";
        Equal("x-default: New", TitleItems(Packet.Of(PdfDocument.Open(plain.ToArray()))));

        // A change to something else leaves a title without a default item as it is.
        var other = PdfDocument.Open(FileWith(Encoding.UTF8.GetBytes(NoDefaultItem), InformationWithTitle("Old")));
        other.Info.Author = "New author";
        Equal("de: Alt | en: Old", TitleItems(Packet.Of(PdfDocument.Open(other.ToArray()))));
    }

    [Fact]
    public static void APropertyThatIsNotInThePacketIsAddedWhereItsNamespaceIs()
    {
        // No title and no author in the packet, and no prefix for their namespace.
        var doc = PdfDocument.Open(FileWith(Forms["attributes only"]));
        doc.Info.Title = "New title";
        doc.Info.Author = "New author";
        doc.Info.Keywords = "new, keywords";
        doc.Info.Subject = "New subject";
        var back = PdfDocument.Open(doc.ToArray());
        var xmp = Packet.Of(back);
        Agree(back, xmp);
        // The keywords stay the attribute they were; the three-part PDF/A identification is where it was.
        Assert.Contains("pdf:Keywords=\"new, keywords\"", xmp.Text);
        Assert.Contains("<rdf:Description rdf:about=\"\" xmlns:pdfaid=\"http://www.aiim.org/pdfa/ns/id/\" pdfaid:part=\"3\" pdfaid:conformance=\"U\"/>", xmp.Text);

        // With prefixes of the producer's own: the title goes under the prefix the packet has for the namespace,
        // not under "dc", which stands for something else in that packet.
        doc = PdfDocument.Open(FileWith(Forms["other prefixes"]));
        doc.Info.Title = "New title";
        xmp = Packet.Of(PdfDocument.Open(doc.ToArray()));
        Equal("New title", xmp.Title);
        Assert.Contains("<dublin:title><r:Alt><r:li xml:lang=\"x-default\">New title</r:li></r:Alt></dublin:title>", xmp.Text);
        Assert.Contains("This is not a title", xmp.Text);
    }

    [Fact]
    public static void AValueIsWrittenSoThatItReadsBackAsItIs()
    {
        // Characters that mean something in XML, in an element and in an attribute, and characters that are
        // more than one byte or more than one UTF-16 unit.
        const string title = "Fish & <Chips> \"quoted\" 'single' ]]> é — € 😀", producer = "He said \"hi\" & 'bye' <now>\r\n\tnext line";
        foreach (string form in new[] { "one description", "attributes", "attributes only", "plain text where a list belongs" })
        {
            var doc = PdfDocument.Open(FileWith(Forms[form]));
            doc.Info.Title = title;
            doc.Info.Author = title;
            doc.Info.Producer = producer;
            doc.Info.Keywords = "one\r\ntwo";
            var back = PdfDocument.Open(doc.ToArray());
            var xmp = Packet.Of(back);
            Equal(title, back.Info.Title, form);
            Equal(title, xmp.Title, form);
            Equal(title, xmp.Author, form);
            Equal(producer, xmp.Producer, form);
            Equal("one\r\ntwo", xmp.Keywords, form);
        }

    }

    [Fact]
    public static void ACharacterThatXmlCannotHoldIsLeftOutOfThePacket()
    {
        // XML has no way to write a control character other than tab, line feed and carriage return, not even as
        // a character reference. The document information keeps such a character, and the packet has the value
        // without it. That cannot be helped, so it is pinned here: the two then differ by that character.
        const string title = "bell\u0007, vertical tab\u000B, form feed\u000C, one\u0001, tab\t and line\nend";
        foreach (string form in new[] { "one description", "attributes", "attributes only" })
        {
            var doc = PdfDocument.Open(FileWith(Forms[form]));
            doc.Info.Title = title;         // an element in the packet
            doc.Info.Keywords = title;      // an attribute in two of the three
            var back = PdfDocument.Open(doc.ToArray());
            var xmp = Packet.Of(back);      // read with System.Xml: it is well-formed
            Equal(title, back.Info.Title, form);
            Equal(title, back.Info.Keywords, form);
            Equal("bell, vertical tab, form feed, one, tab\t and line\nend", xmp.Title, form);
            Equal("bell, vertical tab, form feed, one, tab\t and line\nend", xmp.Keywords, form);
        }

        // A document made here gets its packet the same way.
        var made = new PdfDocument();
        made.AddPage();
        made.Info.Title = title;
        var saved = PdfDocument.Open(made.ToArray());
        Equal(title, saved.Info.Title);
        Equal("bell, vertical tab, form feed, one, tab\t and line\nend", Packet.Of(saved).Title);
    }

    [Fact]
    public static void AValueThatIsRemovedIsRemovedFromThePacket()
    {
        foreach (string form in new[] { "one description", "several descriptions", "attributes", "a property twice" })
        {
            string packet = Forms[form];
            var doc = PdfDocument.Open(FileWith(packet));
            doc.Info.Title = null;
            doc.Info.Producer = null;
            var back = PdfDocument.Open(doc.ToArray());
            var xmp = Packet.Of(back);
            Equal(null, back.Info.Title, form);
            Equal(0, xmp.All("dc:title").Count + xmp.All("@dc:title").Count, form + ": dc:title");
            Equal(0, xmp.All("pdf:Producer").Count + xmp.All("@pdf:Producer").Count, form + ": pdf:Producer");
            // Without a title a file is not PDF/UA (NUXPDF-231).
            string[] changed = { "dc:title", "pdf:Producer", "xmp:ModifyDate", "xmp:MetadataDate", "{http://www.aiim.org/pdfua/ns/id/}:part" };
            Equal(new Packet(Encoding.UTF8.GetBytes(packet)).Others(changed), xmp.Others(changed), form + ": the other properties");
        }
    }

    [Fact]
    public static void WhereTheTwoDisagreeInTheFileTheyAreLeftToDisagree()
    {
        // The dictionary says one thing and the packet another, as the file came.
        var information = Information.Select(entry => entry.Key == "Title" ? ("Title", "Title in the dictionary") : entry).ToArray();
        byte[] packet = Encoding.UTF8.GetBytes(Forms["one description"].Replace("Old title", "Title in the packet"));
        byte[] file = FileWith(packet, information);

        // The properties give what the dictionary says.
        var doc = PdfDocument.Open(file);
        Equal("Title in the dictionary", doc.Info.Title);

        // A save that changes nothing does not settle it: the packet is as it was apart from the two dates.
        var back = PdfDocument.Open(doc.ToArray());
        Equal("Title in the dictionary", back.Info.Title);
        Equal("Title in the packet", Packet.Of(back).Title);
        Assert.Equal(WithoutTheTwoDates(Encoding.UTF8.GetString(packet)), WithoutTheTwoDates(Packet.Of(back).Text));

        // Neither does changing something else: a value that was not changed is not touched.
        doc = PdfDocument.Open(file);
        doc.Info.Author = "New author";
        back = PdfDocument.Open(doc.ToArray());
        var xmp = Packet.Of(back);
        Equal("Title in the dictionary", back.Info.Title);
        Equal("Title in the packet", xmp.Title);
        Equal("New author", xmp.Author);

        // Setting the title settles it.
        doc = PdfDocument.Open(file);
        doc.Info.Title = "Title in the dictionary, set again";
        back = PdfDocument.Open(doc.ToArray());
        Agree(back, Packet.Of(back));
    }

    [Fact]
    public static void EveryEntryOfTheDocumentInformationHasItsPropertyInThePacket()
    {
        var created = new DateTimeOffset(2019, 12, 31, 23, 59, 58, TimeSpan.FromHours(-5));
        foreach (string form in new[] { "one description", "several descriptions", "attributes", "attributes only", "no description", "RDF alone" })
        {
            var doc = PdfDocument.Open(FileWith(Forms[form]));
            doc.Info.Title = "New title";
            doc.Info.Author = "New author";
            doc.Info.Subject = "New subject";
            doc.Info.Keywords = "new, keywords";
            doc.Info.Creator = "New creator tool";
            doc.Info.Producer = "New producer";
            doc.Info.CreationDate = created;
            var before = DateTimeOffset.Now;
            var back = PdfDocument.Open(doc.ToArray());
            var xmp = Packet.Of(back);
            Agree(back, xmp);
            Equal("New subject", xmp.Subject, form);
            Equal("new, keywords", xmp.Keywords, form);
            Equal("New creator tool", xmp.CreatorTool, form);
            Equal("New producer", xmp.Producer, form);
            Equal(created, xmp.Date("xmp:CreateDate")!.Value, form);
            True(IsNow(xmp.Date("xmp:ModifyDate"), before), form + ": xmp:ModifyDate is the time of saving");
            True(!xmp.Text.Contains("Old ") && !xmp.Text.Contains("old,") && !xmp.Text.Contains("2020-01-02") && !xmp.Text.Contains("2021-02-03"), form + ": nothing old is left: " + xmp.Text);
        }
    }

    [Fact]
    public static void AChangeMadeInTheDictionaryItselfReachesThePacketToo()
    {
        // Not through Info: saving goes by what the document information says, not by how it was changed.
        var doc = PdfDocument.Open(FileWith(Forms["one description"]));
        doc.Trailer.GetDict("Info")!["Title"] = PdfString.FromText("New title");
        var back = PdfDocument.Open(doc.ToArray());
        Equal("New title", Packet.Of(back).Title);
        Agree(back, Packet.Of(back));

        // A file with a packet and no document information at all: setting a title gives it both.
        doc = PdfDocument.Open(FileWith(Encoding.UTF8.GetBytes(Forms["one description"]), information: null));
        Equal(null, doc.Info.Title, "the title of the packet is not returned");
        doc.Info.Title = "New title";
        back = PdfDocument.Open(doc.ToArray());
        Equal("New title", back.Info.Title);
        Equal("New title", Packet.Of(back).Title);
        Equal("Old author", Packet.Of(back).Author, "what the packet said and nobody changed");
    }

    /// <summary>The saved file says it was changed at this time, in the document information and in both dates of its packet.</summary>
    private static void SaysItWasModified(PdfDocument saved, Func<DateTimeOffset?, bool> when, string what)
    {
        var xmp = Packet.Of(saved);
        True(when(saved.Info.ModificationDate), $"{what}: the modification date is {saved.Info.ModificationDate}");
        Equal(saved.Info.ModificationDate, xmp.Date("xmp:ModifyDate"), what + ": xmp:ModifyDate");
        Equal(saved.Info.ModificationDate, xmp.Date("xmp:MetadataDate"), what + ": xmp:MetadataDate");
    }

    [Fact]
    public static void EverySaveWritesTheModificationDateInBothPlaces()
    {
        // One rule, with XMP and without: a file that is saved was changed now.
        var before = DateTimeOffset.Now;

        // Without XMP: in the document information, and no packet is made for it.
        var plain = PdfDocument.Open(PdfDocument.Open(FileWith(null, Information)).ToArray());
        True(IsNow(plain.Info.ModificationDate, before), "a file without XMP gets the time of saving");
        True(plain.Catalog.Get("Metadata") is null, "and no packet is made for it");
        var changed = PdfDocument.Open(FileWith(null, Information));
        changed.Info.Title = "New title";
        True(PdfDocument.Open(changed.ToArray()).Catalog.Get("Metadata") is null, "not when its title is changed either");

        // With XMP and nothing changed at all.
        SaysItWasModified(PdfDocument.Open(PdfDocument.Open(FileWith(Forms["one description"])).ToArray()), date => IsNow(date, before), "nothing changed");

        // With XMP and something changed that is not document information: a page added, a page removed.
        var doc = PdfDocument.Open(FileWith(Forms["several descriptions"]));
        doc.AddPage();
        var saved = PdfDocument.Open(doc.ToArray());
        Equal(2, saved.Pages.Count);
        SaysItWasModified(saved, date => IsNow(date, before), "a page added");
        Agree(saved, Packet.Of(saved));
        doc.RemovePage(0);
        SaysItWasModified(PdfDocument.Open(doc.ToArray()), date => IsNow(date, before), "a page removed");

        // With XMP and document information changed.
        doc = PdfDocument.Open(FileWith(Forms["attributes"]));
        doc.Info.Subject = "New subject";
        saved = PdfDocument.Open(doc.ToArray());
        SaysItWasModified(saved, date => IsNow(date, before), "the subject changed");
        Agree(saved, Packet.Of(saved));

        // Saved a second time: the time of the second save, in both again.
        var first = saved.Info.ModificationDate!.Value;
        var again = PdfDocument.Open(doc.ToArray());
        SaysItWasModified(again, date => IsNow(date, before) && date >= first, "saved again");
        Equal("New subject", Packet.Of(again).Subject);

        // A packet without the two dates gets them.
        saved = PdfDocument.Open(PdfDocument.Open(FileWith(Forms["title as an attribute"])).ToArray());
        SaysItWasModified(saved, date => IsNow(date, before), "a packet that had no dates");

        // XMP and no document information: the packet gets the dates, and no document information is made for them.
        saved = PdfDocument.Open(PdfDocument.Open(FileWith(Encoding.UTF8.GetBytes(Forms["one description"]), information: null)).ToArray());
        True(saved.Trailer.Get("Info") is null, "a file without document information gets none");
        True(IsNow(Packet.Of(saved).Date("xmp:ModifyDate"), before) && IsNow(Packet.Of(saved).Date("xmp:MetadataDate"), before), "its packet has the time of saving");

        // Neither XMP nor document information: neither is made.
        var bare = PdfDocument.Open(PdfDocument.Open(FileWith(null, null)).ToArray());
        True(bare.Trailer.Get("Info") is null && bare.Catalog.Get("Metadata") is null, "a file with neither gets neither");
    }

    [Fact]
    public static void AModificationDateThatWasSetIsTheOneThatIsWritten()
    {
        var chosen = new DateTimeOffset(2024, 5, 6, 7, 8, 9, TimeSpan.FromHours(2));
        bool IsChosen(DateTimeOffset? date) => date == chosen;

        // A file with XMP: the date goes into the document information and into both dates of the packet, with
        // its offset from UTC.
        var doc = PdfDocument.Open(FileWith(Forms["one description"]));
        doc.Info.ModificationDate = chosen;
        byte[] file = doc.ToArray();
        var saved = PdfDocument.Open(file);
        SaysItWasModified(saved, IsChosen, "set on a file with XMP");
        Equal("D:20240506070809+02'00'", saved.Trailer.GetDict("Info")!.GetText("ModDate"));
        Assert.Contains("<xmp:ModifyDate>2024-05-06T07:08:09+02:00</xmp:ModifyDate>", Packet.Of(saved).Text);
        Assert.Contains("<xmp:MetadataDate>2024-05-06T07:08:09+02:00</xmp:MetadataDate>", Packet.Of(saved).Text);

        // It stays the date of the document: on a second save, and when something else is changed.
        SaysItWasModified(PdfDocument.Open(doc.ToArray()), IsChosen, "saved again");
        doc.Info.Title = "New title";
        doc.AddPage();
        saved = PdfDocument.Open(doc.ToArray());
        SaysItWasModified(saved, IsChosen, "with a new title");
        Equal("New title", Packet.Of(saved).Title);

        // Set to null, the time of saving is used again.
        var before = DateTimeOffset.Now;
        doc.Info.ModificationDate = null;
        SaysItWasModified(PdfDocument.Open(doc.ToArray()), date => IsNow(date, before), "set to null");

        // The date the file has can be kept by setting it to what it is.
        doc = PdfDocument.Open(FileWith(Forms["one description"]));
        doc.Info.ModificationDate = doc.Info.ModificationDate;
        doc.AddPage();
        SaysItWasModified(PdfDocument.Open(doc.ToArray()), date => date == Modified, "set to the date it had");

        // A file without XMP.
        doc = PdfDocument.Open(FileWith(null, Information));
        doc.Info.ModificationDate = chosen;
        saved = PdfDocument.Open(doc.ToArray());
        Equal(chosen, saved.Info.ModificationDate!.Value);
        True(saved.Catalog.Get("Metadata") is null, "still no packet");

        // A document made here, saved twice.
        var made = new PdfDocument();
        made.AddPage();
        made.Info.Title = "Made here";
        made.Info.ModificationDate = chosen;
        SaysItWasModified(PdfDocument.Open(made.ToArray()), IsChosen, "a document made here");
        SaysItWasModified(PdfDocument.Open(made.ToArray()), IsChosen, "a document made here, saved again");
        made.Info.ModificationDate = null;
        before = DateTimeOffset.Now;
        SaysItWasModified(PdfDocument.Open(made.ToArray()), date => IsNow(date, before), "a document made here, set to null");

        // Not set: a document made here gets the time of saving, each time.
        var plain = new PdfDocument();
        plain.AddPage();
        SaysItWasModified(PdfDocument.Open(plain.ToArray()), date => IsNow(date, before), "a document made here, not set");
    }

    [Fact]
    public static void AValueSetBackAfterASaveIsSetBackInThePacketToo()
    {
        // The same document is saved, changed and saved again. Each save writes what the information says then,
        // also when that is what the file said when it was opened.
        var doc = PdfDocument.Open(FileWith(Forms["one description"]));
        doc.Info.Title = "New title";
        Equal("New title", Packet.Of(PdfDocument.Open(doc.ToArray())).Title);

        doc.Info.Title = "Old title";
        var back = PdfDocument.Open(doc.ToArray());
        Equal("Old title", back.Info.Title);
        Equal("Old title", Packet.Of(back).Title);
        Agree(back, Packet.Of(back));

        doc.Info.Author = "New author";
        doc.Info.Title = null;
        back = PdfDocument.Open(doc.ToArray());
        Equal(null, Packet.Of(back).Title);
        Equal("New author", Packet.Of(back).Author);
        Agree(back, Packet.Of(back));
    }

    // ---- packets that cannot be changed ---------------------------------------------------------------

    private static byte[] Utf16WithHalfASurrogatePair()
    {
        byte[] bytes = Encoding.BigEndianUnicode.GetBytes(Forms["one description"]);
        int at = bytes.AsSpan().IndexOf(Encoding.BigEndianUnicode.GetBytes("Old producer"));
        bytes[at + 6] = 0xD8;       // the space after "Old" becomes the first half of a pair,
        bytes[at + 7] = 0x3D;       // and what follows it is not the second half
        return bytes;
    }

    private static byte[] Utf16WithAByteTooMany()
    {
        byte[] bytes = Encoding.Unicode.GetBytes(Forms["one description"]);
        return bytes.Take(301).Concat(bytes.Skip(300)).ToArray();
    }

    // Each is the first of the forms above, which says that the file is PDF/A and PDF/UA and describes a schema
    // of the producer's own, with one thing wrong with it. The last two are no packets at all.
    private static readonly Dictionary<string, (byte[] Packet, Encoding? Encoding)> Unreadable = new()
    {
        ["an element that is not closed"] = (Encoding.UTF8.GetBytes(Forms["one description"].Replace("</dc:format>", "")), Encoding.UTF8),
        ["a prefix that is not declared"] = (Encoding.UTF8.GetBytes(Forms["one description"].Replace("xmlns:pdf=\"http://ns.adobe.com/pdf/1.3/\"", "")), Encoding.UTF8),
        ["an entity that XML does not have"] = (Encoding.UTF8.GetBytes(Forms["one description"].Replace("Old producer", "Old &nbsp; producer")), Encoding.UTF8),
        ["a control character"] = (Encoding.UTF8.GetBytes(Forms["one description"].Replace("Old producer", "Old\u0001producer")), Encoding.UTF8),
        ["zero bytes in the middle"] = (Encoding.UTF8.GetBytes(Forms["one description"].Replace("</rdf:RDF>", "</rdf:RDF>\0\0\0\0")), Encoding.UTF8),
        ["text after the packet"] = (Encoding.UTF8.GetBytes(Forms["one description"] + "\nand something else"), Encoding.UTF8),
        ["a document type declaration"] = (Encoding.UTF8.GetBytes(Forms["one description"].Replace("<x:xmpmeta", "<!DOCTYPE x:xmpmeta [<!ENTITY old \"Old title\">]>\n<x:xmpmeta")), Encoding.UTF8),
        ["XML with no RDF in it"] = (Encoding.UTF8.GetBytes(Forms["one description"].Replace("rdf:RDF", "rdf:NotRDF")), Encoding.UTF8),
        // Latin-1 by its own account, with a letter that is one byte there. A reader that goes by the declaration
        // would not find a new title that was written as UTF-8.
        ["an encoding of its own"] = (Encoding.Latin1.GetBytes("<?xml version=\"1.0\" encoding=\"ISO-8859-1\"?>\n"
            + Forms["one description"][Wrapper.Length..^"<?xpacket end=\"w\"?>".Length].Replace("Old subject", "Old subject, café")), Encoding.Latin1),
        // A byte that is not UTF-8 is carried through where XML allows any character. In these places it does not:
        // the letter é as one byte in a name, between two attributes, in the padding after the outermost element,
        // and the first two bytes of a euro sign after the end of the packet.
        ["a byte that is not UTF-8 in a name"] = (OneByteEach(Forms["one description"].Replace("ex:note", "ex:noté")), Encoding.UTF8),
        ["a byte that is not UTF-8 between two attributes"] = (OneByteEach(Forms["one description"].Replace("rdf:about=\"\"", "rdf:about=\"\" é")), Encoding.UTF8),
        ["a byte that is not UTF-8 in the padding"] = (OneByteEach(Forms["one description"].Replace("\n<?xpacket end", "é\n<?xpacket end")), Encoding.UTF8),
        ["half a character at the very end"] = (Encoding.UTF8.GetBytes(Forms["one description"]).Concat(new byte[] { 0xE2, 0x82 }).ToArray(), Encoding.UTF8),
        ["UTF-16 with half a surrogate pair"] = (Utf16WithHalfASurrogatePair(), Encoding.BigEndianUnicode),
        ["UTF-16 with a byte too many"] = (Utf16WithAByteTooMany(), Encoding.Unicode),
        ["not XML at all"] = (Encoding.UTF8.GetBytes("Old title, in a packet that is not XML"), null),
        ["nothing"] = (Array.Empty<byte>(), null),
    };

    public static TheoryData<string> UnreadablePackets => new(Unreadable.Keys);

    [Theory]
    [MemberData(nameof(UnreadablePackets))]
    public static void APacketThatCannotBeReadIsWrittenBackAsItWas(string what)
    {
        // Such a packet may hold what nothing else in the file says. A new one made from the document information
        // would not say that the file is PDF/A. So it is never replaced and never dropped: the document
        // information gets the new values, the packet stays, and the two may then disagree.
        var (packet, encoding) = Unreadable[what];
        if (encoding != null) KeepsItsIdentification(packet, what + ", the test packet", encoding);

        var doc = PdfDocument.Open(FileWith(packet, Information));
        doc.Info.Title = "New title";
        doc.Info.Author = "New author";
        var before = DateTimeOffset.Now;
        byte[] saved = doc.ToArray();

        var back = PdfDocument.Open(saved);
        Assert.Equal(packet, Packet.BytesOf(back));
        True(Holds(saved, packet), what + ": the packet is in the saved file as it was");
        if (encoding != null) KeepsItsIdentification(Packet.BytesOf(back), what, encoding);
        Equal("New title", back.Info.Title, what);
        Equal("New author", back.Info.Author, what);
        True(IsNow(back.Info.ModificationDate, before), what + ": the modification date in the document information is the time of saving");
        var stream = (PdfStream)back.Catalog.Get("Metadata")!;
        Equal("Metadata", stream.Dictionary.GetName("Type"));
        Equal("XML", stream.Dictionary.GetName("Subtype"));

        // The same on a save that changes nothing, and on a second save of the same document.
        Assert.Equal(packet, Packet.BytesOf(PdfDocument.Open(PdfDocument.Open(FileWith(packet, Information)).ToArray())));
        doc.Info.Subject = "New subject";
        Assert.Equal(packet, Packet.BytesOf(PdfDocument.Open(doc.ToArray())));
    }

    [Fact]
    public static void AStreamThatCannotBeUnpackedIsWrittenBackAsItWas()
    {
        // The stream says it is compressed, and what it holds is not: it cannot be unpacked, so nobody knows what
        // is in it. It is kept as it is stored, with what it says about itself.
        byte[] stored = Encoding.UTF8.GetBytes(Forms["one description"]);
        var doc = PdfDocument.Open(FileWith(stored, Information, saysCompressed: true));
        doc.Info.Title = "New title";
        var back = PdfDocument.Open(doc.ToArray());
        var stream = (PdfStream)back.Catalog.Get("Metadata")!;
        Assert.Equal(stored, stream.RawData.ToArray());
        Equal("FlateDecode", stream.Dictionary.GetName("Filter"));
        Equal("New title", back.Info.Title);
    }

    // ---- packets that look damaged and are changed all the same ----------------------------------------

    public static TheoryData<string, string, int> Tails => new()
    {
        // The encoding, what follows the packet (a zero byte is written "0", white space as it is), and the
        // length of the byte order mark before it.
        { "utf-8", "00000000000000000000", 0 },      // twenty zero bytes
        { "utf-8", "000", 3 },
        { "utf-8", "\n  \r\n\t ", 0 },
        { "utf-8", " \n000\n 00", 0 },
        { "utf-16BE", "0000", 2 },
        { "utf-16BE", "000", 0 },                    // an odd number: not even whole characters
        { "utf-16", "00000", 2 },                    // low byte first: the last ">" ends in a zero byte of its own
        { "utf-16", "0", 0 },
        { "utf-32BE", "0000000", 4 },
        { "utf-32", "00000", 0 },                    // low byte first: the last ">" ends in three zero bytes of its own
    };

    [Theory]
    [MemberData(nameof(Tails))]
    public static void ZeroBytesAndWhiteSpaceAfterAPacketDoNotStopItFromBeingChanged(string name, string after, int markLength)
    {
        // Some producers fill the stream up after the packet. That is not part of the packet, and it stays.
        var encoding = Encoding.GetEncoding(name);
        string text = Forms["one description"];
        byte[] mark = markLength == 0 ? Array.Empty<byte>() : encoding.GetPreamble();
        byte[] tail = after.Select(c => c == '0' ? (byte)0 : (byte)c).ToArray();
        byte[] packet = mark.Concat(encoding.GetBytes(text)).Concat(tail).ToArray();
        string what = $"{name} followed by {tail.Length} bytes";

        var doc = PdfDocument.Open(FileWith(packet, Information));
        doc.Info.Title = "New title";
        doc.Info.Author = "New author";
        var back = PdfDocument.Open(doc.ToArray());
        byte[] saved = Packet.BytesOf(back);

        // What followed the packet follows it still, and the mark is in front.
        Assert.Equal(mark, saved[..markLength]);
        Assert.Equal(tail, saved[^tail.Length..]);
        // The packet between them is changed like any other, and has lost nothing.
        var xmp = new Packet(saved[..^tail.Length], encoding, markLength);
        Equal("New title", xmp.Title, what);
        Equal("New author", xmp.Author, what);
        Agree(back, xmp);
        KeepsItsIdentification(saved, what, encoding);
        string expected = text.Replace("Old title</rdf:li>", "New title</rdf:li>").Replace("Old author", "New author");
        Assert.Equal(WithoutTheTwoDates(expected), WithoutTheTwoDates(xmp.Text));

        // A save that changes nothing: only the two dates differ.
        byte[] kept = Packet.BytesOf(PdfDocument.Open(PdfDocument.Open(FileWith(packet, Information)).ToArray()));
        Assert.Equal(tail, kept[^tail.Length..]);
        Assert.Equal(WithoutTheTwoDates(text), WithoutTheTwoDates(new Packet(kept[..^tail.Length], encoding, markLength).Text));
    }

    [Fact]
    public static void AByteThatIsNotUtf8IsCarriedThroughAsItIs()
    {
        // One letter as Latin-1 has it, a single byte, in a packet that is UTF-8 otherwise: a producer copied a
        // subject into the packet without converting it. No XML reader takes that, and yet the packet holds the
        // PDF/A identification. It is changed like any other packet, and the byte stays the byte it is.
        string text = Forms["one description"].Replace("Old subject", "Old subject, café").Replace("old, keywords", "old, naïve keywords");
        byte[] packet = OneByteEach(text);
        byte[] cafe = { (byte)'c', (byte)'a', (byte)'f', 0xE9, (byte)'<' }, naive = { (byte)'n', (byte)'a', 0xEF, (byte)'v', (byte)'e' };
        True(Holds(packet, cafe) && Holds(packet, naive), "the test packet has the bytes E9 and EF");
        Throws<DecoderFallbackException>(() => new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(packet));

        var doc = PdfDocument.Open(FileWith(packet, Information));
        doc.Info.Title = "New title";
        doc.Info.Author = "New author";
        var back = PdfDocument.Open(doc.ToArray());
        byte[] saved = Packet.BytesOf(back);

        // Byte for byte what it was, apart from the two values and the two dates.
        string expected = text.Replace("Old title</rdf:li>", "New title</rdf:li>").Replace("Old author", "New author");
        Assert.Equal(WithoutTheTwoDates(expected), WithoutTheTwoDates(OneCharacterEach(saved)));
        KeepsItsIdentification(saved, "a byte that is not UTF-8");
        Equal("New title", back.Info.Title);

        // A new value with letters of its own is written as UTF-8, beside the stray bytes.
        doc.Info.Title = "Zoë’s 日本語 😀";
        saved = Packet.BytesOf(PdfDocument.Open(doc.ToArray()));
        True(Holds(saved, Encoding.UTF8.GetBytes("<rdf:li xml:lang=\"x-default\">Zoë’s 日本語 😀</rdf:li>")), "the new title is UTF-8");
        True(Holds(saved, cafe) && Holds(saved, naive), "the bytes E9 and EF are still what they were");
        KeepsItsIdentification(saved, "a byte that is not UTF-8, second save");

        // The property with a stray byte can be set, and then has none.
        doc.Info.Subject = "New subject";
        saved = Packet.BytesOf(PdfDocument.Open(doc.ToArray()));
        True(!Holds(saved, cafe) && Holds(saved, Encoding.UTF8.GetBytes(">New subject</rdf:li>")), "the subject is new and its byte E9 is gone");
        True(Holds(saved, naive), "the byte EF, in another property, is still there");

        // A save that changes nothing: only the two dates differ.
        saved = Packet.BytesOf(PdfDocument.Open(PdfDocument.Open(FileWith(packet, Information)).ToArray()));
        Assert.Equal(WithoutTheTwoDates(text), WithoutTheTwoDates(OneCharacterEach(saved)));

        // Bytes that would be half a surrogate pair, which is no character, and two sequences that are cut short.
        byte[] odd = Encoding.UTF8.GetBytes(Forms["one description"]);
        int at = odd.AsSpan().IndexOf(Encoding.UTF8.GetBytes("Old subject"));
        byte[] stray = { 0xED, 0xB2, 0x80, 0xE2, 0x82, 0xF0, 0x9F };
        odd = odd[..at].Concat(stray).Concat(odd[at..]).ToArray();
        doc = PdfDocument.Open(FileWith(odd, Information));
        doc.Info.Title = "New title 😀";
        saved = Packet.BytesOf(PdfDocument.Open(doc.ToArray()));
        True(Holds(saved, stray.Concat(Encoding.UTF8.GetBytes("Old subject</rdf:li>")).ToArray()), "the bytes are where they were");
        True(Holds(saved, Encoding.UTF8.GetBytes(">New title 😀</rdf:li>")), "and the title is new");
        KeepsItsIdentification(saved, "bytes that are not UTF-8");

        // The other places where XML allows any character: a comment, the value of an attribute, a processing
        // instruction. Where it does not, the packet cannot be read: those cases are with the unreadable packets.
        text = Forms["one description"].Replace("<!-- a comment", "<!-- a commént").Replace("Some Toolkit", "Some Toolkít")
            .Replace("<x:xmpmeta", "<?producer café?>\n<x:xmpmeta");
        packet = OneByteEach(text);
        Throws<DecoderFallbackException>(() => new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(packet));
        doc = PdfDocument.Open(FileWith(packet, Information));
        doc.Info.Title = "New title";
        saved = Packet.BytesOf(PdfDocument.Open(doc.ToArray()));
        Assert.Equal(WithoutTheTwoDates(text.Replace("Old title</rdf:li>", "New title</rdf:li>")), WithoutTheTwoDates(OneCharacterEach(saved)));
    }

    // One byte for each character and back, so that a byte that is not UTF-8 can be written down and compared:
    // Latin-1 has a character for every byte. The mark in the wrapper is written as its three bytes.
    private static byte[] OneByteEach(string text) => Encoding.Latin1.GetBytes(text.Replace("\xFEFF", "ï»¿"));
    private static string OneCharacterEach(byte[] bytes) => Encoding.Latin1.GetString(bytes).Replace("ï»¿", "\xFEFF");

    [Fact]
    public static void HalfASurrogatePairInAValueIsWrittenAsTheReplacementCharacter()
    {
        // Half a pair is no character. A text string has U+FFFD in its place from the moment it is set, so the
        // dictionary has it, and the packet, which is written from the dictionary, has it too.
        const string set = "first half \uD83D alone, second half \uDE00 alone, and \uDC80",
                     written = "first half \xFFFD alone, second half \xFFFD alone, and \xFFFD";
        Equal(3, written.Count(c => c == (char)0xFFFD), "the test text has the replacement character three times");
        Equal(3, set.Count(char.IsSurrogate), "and what is set has half a pair three times");

        foreach (string form in new[] { "one description", "attributes" })
        {
            var doc = PdfDocument.Open(FileWith(Forms[form]));
            doc.Info.Title = set;         // an element in the packet
            doc.Info.Keywords = set;      // an attribute in the second form
            Equal(written, doc.Info.Title, form + ": as soon as it is set");
            var back = PdfDocument.Open(doc.ToArray());
            var xmp = Packet.Of(back);
            Equal(written, back.Info.Title, form);
            Equal(written, xmp.Title, form);
            Equal(written, xmp.Keywords, form);
            Agree(back, xmp);
            var stored = (PdfString)back.Trailer.GetDict("Info")!.Get("Title")!;
            True(stored.Bytes.AsSpan().IndexOf(new byte[] { 0xFF, 0xFD }) > 0, form + ": the dictionary holds U+FFFD, not half a pair");
        }

        // In a packet that has a byte that is not UTF-8, half a pair in a new value does not become such a byte.
        var odd = PdfDocument.Open(FileWith(OneByteEach(Forms["one description"].Replace("Old subject", "Old subject, café")), Information));
        odd.Info.Title = "second half \uDC80 here";
        byte[] saved = Packet.BytesOf(PdfDocument.Open(odd.ToArray()));
        True(Holds(saved, Encoding.UTF8.GetBytes(">second half \xFFFD here</rdf:li>")), "U+FFFD as UTF-8 in a packet with a stray byte");
        True(Holds(saved, new byte[] { (byte)'c', (byte)'a', (byte)'f', 0xE9, (byte)'<' }), "and the stray byte is where it was");

        // A document made here.
        var made = new PdfDocument();
        made.AddPage();
        made.Info.Title = set;
        var again = PdfDocument.Open(made.ToArray());
        Equal(written, again.Info.Title);
        Equal(written, Packet.Of(again).Title);
    }

    [Fact]
    public static void APacketMarkedAsReadOnlyIsChangedAndKeepsItsMarker()
    {
        // end="r" asks a program that changes a packet in place, without reading the file around it, to leave the
        // packet alone. Saving writes the whole file anew, so the packet is changed like any other. The marker is
        // not ours to change: it stays.
        string packet = Forms["one description"].Replace("<?xpacket end=\"w\"?>", "<?xpacket end=\"r\"?>");
        True(packet.EndsWith("<?xpacket end=\"r\"?>"), "the test packet is marked as read-only");

        var doc = PdfDocument.Open(FileWith(packet));
        doc.Info.Title = "New title";
        doc.Info.Author = "New author";
        var back = PdfDocument.Open(doc.ToArray());
        var xmp = Packet.Of(back);
        Equal("New title", xmp.Title);
        Agree(back, xmp);
        True(xmp.Text.EndsWith(Padding.Replace("end=\"w\"", "end=\"r\"")), "the padding and the marker are as they were");
        Assert.Equal(WithoutTheTwoDates(packet.Replace("Old title</rdf:li>", "New title</rdf:li>").Replace("Old author", "New author")), WithoutTheTwoDates(xmp.Text));

        // A save that changes nothing writes the two dates, and keeps the marker too.
        back = PdfDocument.Open(PdfDocument.Open(FileWith(packet)).ToArray());
        xmp = Packet.Of(back);
        Equal(back.Info.ModificationDate, xmp.Date("xmp:ModifyDate"), "the date is written to a packet marked as read-only");
        Assert.Equal(WithoutTheTwoDates(packet), WithoutTheTwoDates(xmp.Text));
    }

    // ---- packets that are nested deep -----------------------------------------------------------------

    /// <summary>
    /// The first form with a chain of elements in it, each inside the one before, so that the innermost is that
    /// many elements deep. The outermost element of the packet is at 1, so the first of the chain is at 2.
    /// </summary>
    private static byte[] NestedTo(int deepest)
    {
        string form = Forms["one description"];
        int at = form.IndexOf('>', form.IndexOf("<x:xmpmeta", StringComparison.Ordinal)) + 1;
        int links = deepest - 1;
        var text = new StringBuilder(form.Length + links * 7);
        text.Append(form, 0, at);
        for (int i = 0; i < links; i++) text.Append("<a>");
        for (int i = 0; i < links; i++) text.Append("</a>");
        text.Append(form, at, form.Length - at);
        return Encoding.UTF8.GetBytes(text.ToString());
    }

    [Theory]
    [InlineData(101)]         // one more than is read
    [InlineData(1_000)]
    [InlineData(12_001)]      // deep enough to use up the stack of a program that calls itself for each level
    [InlineData(200_001)]
    public static void APacketThatIsNestedTooDeepIsWrittenBackAsItWas(int deepest)
    {
        // No producer nests a packet like this. Somebody who wants to stop a program that merges the files it is
        // sent does. Such a packet is not read: saving neither fails nor takes long, and the packet stays as it
        // is. This test reads the saved packet as bytes only, never as XML.
        Equal(100, XmpPacket.DeepestNesting, "the limit that the doc comment of PdfDocumentInfo and the guide name");
        byte[] packet = NestedTo(deepest);
        byte[] file = FileWith(packet, Information);
        string what = deepest + " deep";

        // So that the times below are the time of saving, not of loading the code that saves.
        PdfDocument.Open(FileWith(Forms["one description"])).ToArray();

        // Saved with nothing changed.
        var doc = PdfDocument.Open(file);
        double started = ThreadCpu.Seconds();
        byte[] saved = doc.ToArray();
        long unchanged = (long)((ThreadCpu.Seconds() - started) * 1000);
        True(Packet.BytesOf(PdfDocument.Open(saved)).AsSpan().SequenceEqual(packet), what + ": saved without a change, the packet is byte for byte what it was");

        // Saved after a change of title, twice.
        doc = PdfDocument.Open(file);
        doc.Info.Title = "New title";
        started = ThreadCpu.Seconds();
        saved = doc.ToArray();
        long changed = (long)((ThreadCpu.Seconds() - started) * 1000);
        var back = PdfDocument.Open(saved);
        True(Packet.BytesOf(back).AsSpan().SequenceEqual(packet), what + ": saved with a new title, the packet is byte for byte what it was");
        True(Holds(saved, packet), what + ": and it is in the saved file as it was");
        KeepsItsIdentification(Packet.BytesOf(back), what);
        Equal("New title", back.Info.Title, what);
        doc.Info.Author = "New author";
        True(Packet.BytesOf(PdfDocument.Open(doc.ToArray())).AsSpan().SequenceEqual(packet), what + ": saved a second time");

        InTime(unchanged < 1000 && changed < 1000, $"{what}: saving took {unchanged} ms without a change and {changed} ms with one");
    }

    [Fact]
    public static void APacketNestedAsDeepAsIsReadIsStillChanged()
    {
        // The deepest that is read. Real packets stay far below it.
        byte[] packet = NestedTo(XmpPacket.DeepestNesting);
        string chain = string.Concat(Enumerable.Repeat("<a>", XmpPacket.DeepestNesting - 1)) + string.Concat(Enumerable.Repeat("</a>", XmpPacket.DeepestNesting - 1));
        True(Holds(packet, Encoding.ASCII.GetBytes("\">" + chain + "\n")) && !Holds(packet, Encoding.ASCII.GetBytes("<a>" + chain)), "the test packet has a chain of 99 elements in its outermost one");

        var doc = PdfDocument.Open(FileWith(packet, Information));
        doc.Info.Title = "New title";
        doc.Info.Author = "New author";
        var back = PdfDocument.Open(doc.ToArray());
        var xmp = Packet.Of(back);
        Equal("New title", xmp.Title);
        Agree(back, xmp);
        KeepsItsIdentification(xmp.Bytes, "nested as deep as is read");
        string expected = Encoding.UTF8.GetString(packet).Replace("Old title</rdf:li>", "New title</rdf:li>").Replace("Old author", "New author");
        Assert.Equal(WithoutTheTwoDates(expected), WithoutTheTwoDates(xmp.Text));

        // The same chain inside a property, below rdf:Description, where it ends three elements deeper: not read.
        string inside = Forms["one description"].Replace("<![CDATA[kept <as> it is]]>", chain + "<![CDATA[kept <as> it is]]>");
        byte[] deeper = Encoding.UTF8.GetBytes(inside);
        doc = PdfDocument.Open(FileWith(deeper, Information));
        doc.Info.Title = "New title";
        Assert.Equal(deeper, Packet.BytesOf(PdfDocument.Open(doc.ToArray())));
    }

    // ---- how the packet is stored ---------------------------------------------------------------------

    [Fact]
    public static void ACompressedPacketIsReadAndWrittenBackWithoutCompression()
    {
        byte[] packet = Encoding.UTF8.GetBytes(Forms["one description"]);
        byte[] file = FileWith(packet, Information, compressed: true);
        True(!Holds(file, Encoding.ASCII.GetBytes("Old title")), "the packet of the test file is compressed");

        // Nothing changed: the packet is unpacked, gets the two dates and is written without a filter, so that a
        // program that looks for the packet in the file finds it.
        var doc = PdfDocument.Open(file);
        Assert.Equal(packet, ((PdfStream)PdfDocument.Open(file).Catalog.Get("Metadata")!).Decode());
        var kept = (PdfStream)PdfDocument.Open(doc.ToArray()).Catalog.Get("Metadata")!;
        True(kept.Dictionary.Get("Filter") is null, "no filter after a save that changed nothing");
        Assert.Equal(WithoutTheTwoDates(Forms["one description"]), WithoutTheTwoDates(Encoding.UTF8.GetString(kept.RawData.ToArray())));

        // Changed: the same, and its stream says what it is.
        doc.Info.Title = "New title";
        doc.Info.Author = "New author";
        byte[] saved = doc.ToArray();
        var back = PdfDocument.Open(saved);
        var stream = (PdfStream)back.Catalog.Get("Metadata")!;
        True(stream.Dictionary.Get("Filter") is null, "no filter");
        Equal("Metadata", stream.Dictionary.GetName("Type"));
        Equal("XML", stream.Dictionary.GetName("Subtype"));
        Agree(back, Packet.Of(back));
        True(Holds(saved, Encoding.ASCII.GetBytes("New title</rdf:li>")), "the new title can be found in the file");
    }

    public static TheoryData<string, int> PacketEncodings => new()
    {
        { "utf-8", 3 }, { "utf-8", 0 }, { "utf-16BE", 2 }, { "utf-16BE", 0 }, { "utf-16", 2 }, { "utf-16", 0 },
        { "utf-32BE", 4 }, { "utf-32BE", 0 }, { "utf-32", 4 }, { "utf-32", 0 },
    };

    [Theory]
    [MemberData(nameof(PacketEncodings))]
    public static void APacketStaysInTheEncodingItHas(string name, int markLength)
    {
        // XMP may be in UTF-8, UTF-16 or UTF-32, with either byte order, with or without a byte order mark
        // in front of it.
        var encoding = Encoding.GetEncoding(name);
        string text = Forms["one description"];
        byte[] mark = markLength == 0 ? Array.Empty<byte>() : encoding.GetPreamble();
        Equal(markLength, mark.Length, "length of the byte order mark");
        byte[] packet = mark.Concat(encoding.GetBytes(text)).ToArray();

        var doc = PdfDocument.Open(FileWith(packet, Information));
        // Nothing changed: the same apart from the two dates, mark included.
        byte[] kept = Packet.BytesOf(PdfDocument.Open(doc.ToArray()));
        Assert.Equal(mark, kept[..markLength]);
        Assert.Equal(WithoutTheTwoDates(text), WithoutTheTwoDates(new Packet(kept, encoding, markLength).Text));
        doc.Info.Title = "New title — “新”";
        doc.Info.Author = "New author";
        var back = PdfDocument.Open(doc.ToArray());
        byte[] saved = Packet.BytesOf(back);
        Assert.Equal(mark, saved[..markLength]);
        var xmp = new Packet(saved, encoding, markLength);
        Agree(back, xmp);
        Equal("New title — “新”", xmp.Title);
        string[] changed = { "dc:title", "dc:creator", "xmp:ModifyDate", "xmp:MetadataDate" };
        Equal(new Packet(Encoding.UTF8.GetBytes(text)).Others(changed), xmp.Others(changed), "the other properties");
    }

    [Theory]
    [InlineData(false)]   // the metadata is encrypted like every other stream
    [InlineData(true)]    // /EncryptMetadata false: the packet is in the file as it is, for programs that cannot decrypt
    public static void TheXmpOfAProtectedFileFollowsToo(bool metadataInTheClear)
    {
        byte[] packet = Encoding.UTF8.GetBytes(Forms["one description"]);
        var protection = new RawPdf.Rc4Protection("user", "owner", encryptMetadata: !metadataInTheClear);
        byte[] file = FileWith(packet, Information, protection: protection, metadataInTheClear: metadataInTheClear);
        Equal(metadataInTheClear, Holds(file, packet), "the packet can be seen in the protected file");
        True(!Holds(file, Encoding.ASCII.GetBytes("Old author")) || metadataInTheClear, "the document information of the test file is encrypted");

        var doc = PdfDocument.Open(file, "owner");
        True(doc.Security.WasEncrypted && doc.Security.HasOwnerAccess, "opened with the owner password");
        Equal("Old title", doc.Info.Title, "the document information is decrypted");
        Assert.Equal(packet, Packet.BytesOf(PdfDocument.Open(file, "owner")));      // and the packet is read as it is, decrypted or not
        Throws<PdfPasswordException>(() => PdfDocument.Open(file, "wrong"));

        // Nothing changed, and saved with the protection of the file and with new protection: the packet apart from
        // the two dates and the statement that it is PDF/A, which no protected file is (NUXPDF-229). The protection of the file
        // keeps the packet in the clear where the file had it so (NUXPDF-64).
        string others = Regex.Replace(Forms["one description"], @"\s*<pdfaid:(\w+)[^>]*>[^<]*</pdfaid:\1>", "");
        string was = WithoutTheTwoDates(others);
        byte[] kept = doc.ToArray();
        Equal(metadataInTheClear, Holds(kept, Encoding.ASCII.GetBytes("Old title")), "the packet can be seen in the saved file");
        Assert.Equal(was, WithoutTheTwoDates(Packet.Of(PdfDocument.Open(kept, "owner")).Text));
        doc.Security.Encrypt("user", "owner");
        byte[] unchanged = doc.ToArray();
        True(!Holds(unchanged, Encoding.ASCII.GetBytes("Old title")), "the packet cannot be seen in the protected file");
        var same = PdfDocument.Open(unchanged, "owner");
        Assert.Equal(was, WithoutTheTwoDates(Packet.Of(same).Text));
        Equal(same.Info.ModificationDate, Packet.Of(same).Date("xmp:ModifyDate"), "the two dates agree in a protected file");

        // Changed, and saved with protection: NuxPdf encrypts the metadata with everything else.
        doc.Info.Title = "New title";
        doc.Info.Author = "New author";
        byte[] secret = doc.ToArray();
        True(!Holds(secret, Encoding.ASCII.GetBytes("New title")), "the new title cannot be seen in the protected file");
        var back = PdfDocument.Open(secret, "user");
        Equal("New title", back.Info.Title);
        Agree(back, Packet.Of(back));

        // And saved without protection.
        doc.Security.RemoveEncryption();
        back = PdfDocument.Open(doc.ToArray());
        Agree(back, Packet.Of(back));
        Equal("New author", Packet.Of(back).Author);
        string[] changed = { "dc:title", "dc:creator", "xmp:ModifyDate", "xmp:MetadataDate" };
        Equal(new Packet(Encoding.UTF8.GetBytes(others)).Others(changed), Packet.Of(back).Others(changed), "the other properties");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void TheProtectedTestFileIsOneAnotherReaderOpens(bool metadataInTheClear)
    {
        // The protected file above is encrypted by this test's own code. That another reader opens it with the
        // password shows that the code follows the standard, and that the test above reads what it thinks it reads.
        var protection = new RawPdf.Rc4Protection("user", "owner", encryptMetadata: !metadataInTheClear);
        byte[] file = FileWith(Encoding.UTF8.GetBytes(Forms["one description"]), Information, protection: protection, metadataInTheClear: metadataInTheClear);
        Assert.Contains(PageText, IndependentReader.TextOf(file, "user"));
    }

    // ---- a document made here -------------------------------------------------------------------------

    [Fact]
    public static void ANewDocumentGetsAPacketThatSaysWhatItsInformationSays()
    {
        var doc = new PdfDocument();
        doc.AddPage();
        doc.Info.Title = "Title & <more> — “新” 😀";
        doc.Info.Author = "Author";
        doc.Info.Subject = "Subject";
        doc.Info.Keywords = "one, two";
        doc.Info.Creator = "The program that made it";
        var before = DateTimeOffset.Now;
        byte[] first = doc.ToArray();
        var back = PdfDocument.Open(first);
        var xmp = Packet.Of(back);
        Agree(back, xmp);
        Equal("Title & <more> — “新” 😀", xmp.Title);
        Equal("NuxPdf", xmp.Producer);
        True(IsNow(xmp.Date("xmp:CreateDate"), before.AddMinutes(-1)) && IsNow(xmp.Date("xmp:MetadataDate"), before), "the dates of a new document");
        True(Holds(first, xmp.Bytes), "the packet is stored as it is");

        // Changed and saved again: the packet is made anew each time.
        doc.Info.Title = "Another title";
        doc.Info.Keywords = null;
        back = PdfDocument.Open(doc.ToArray());
        xmp = Packet.Of(back);
        Agree(back, xmp);
        Equal("Another title", xmp.Title);
        Equal(null, xmp.Keywords);
    }

    [Fact]
    public static void APacketThatTheProgramPutInADocumentItMadeIsWrittenAsItIs()
    {
        // NUXPDF-197: saving put its own packet in the place of this one.
        var doc = new PdfDocument();
        doc.AddPage();
        doc.Info.Title = "Title";
        doc.ToArray();   // a packet of this save is no packet of the program
        byte[] own = Encoding.UTF8.GetBytes(Forms["one description"]);
        doc.Catalog["Metadata"] = new PdfRef(PdfStream.Create(own, compress: false));
        for (int save = 1; save <= 2; save++)
            Assert.Equal(own, ((PdfStream)PdfDocument.Open(doc.ToArray()).Catalog.Get("Metadata")!).Decode());

        // Taken out again, or something that is no packet: the document gets one of its own, as before.
        foreach (var none in new PdfObject?[] { null, new PdfDictionary() })
        {
            if (none is null) doc.Catalog.Remove("Metadata"); else doc.Catalog["Metadata"] = none;
            doc.Info.Title = "Later " + (none is null);
            Equal(doc.Info.Title, Packet.Of(PdfDocument.Open(doc.ToArray())).Title);
        }
    }

    [Theory]
    [InlineData(null, null, "Metadata", "XML")]
    [InlineData(null, "Other", "Metadata", "Other")]
    [InlineData("Metadata", "XML", "Metadata", "XML")]
    [InlineData("EmbeddedFile", null, "EmbeddedFile", null)]
    public static void APacketThatTheProgramPutInSaysThatItIsMetadata(string? type, string? subtype, string typeSaved, string? subtypeSaved)
    {
        // NUXPDF-202: without the two entries other programs do not see the packet.
        var entries = new PdfDictionary();
        if (type != null) entries.Set("Type", type);
        if (subtype != null) entries.Set("Subtype", subtype);
        var doc = new PdfDocument();
        doc.AddPage();
        byte[] own = Encoding.UTF8.GetBytes(Forms["one description"]);
        doc.Catalog["Metadata"] = new PdfRef(PdfStream.Create(own, compress: false, entries));
        for (int save = 1; save <= 2; save++)
        {
            var saved = (PdfStream)PdfDocument.Open(doc.ToArray()).Catalog.Get("Metadata")!;
            Assert.Equal((typeSaved, subtypeSaved), (saved.Dictionary.GetName("Type"), saved.Dictionary.GetName("Subtype")));
            Assert.Equal(own, saved.Decode());
        }
    }

    [Fact]
    public static void APacketOfAnotherOpenFileIsNotChanged()
    {
        // The object belongs to the file it was read from, and the save that would take it is refused.
        var made = new PdfDocument();
        made.AddPage();
        made.Catalog["Plain"] = new PdfRef(PdfStream.Create(Encoding.UTF8.GetBytes(Forms["one description"]), compress: false));
        var other = PdfDocument.Open(made.ToArray());
        var doc = new PdfDocument();
        doc.AddPage();
        doc.Catalog["Metadata"] = other.Catalog["Plain"];
        Assert.Throws<InvalidOperationException>(() => doc.ToArray());
        True(!((PdfStream)other.Catalog.Get("Plain")!).Dictionary.ContainsKey("Type"), "the other file's object is as it was");
    }

    [Theory]
    [InlineData(1 << 21, true, true)]
    [InlineData(1 << 21, false, false)]
    [InlineData(1000, true, false)]
    public static void ALargePacketThatWasCompressedStaysSo(int more, bool compressed, bool after)
    {
        // NUXPDF-173: a file of 89 KB could become one of 60 MB when its title was changed.
        byte[] packet = Encoding.UTF8.GetBytes(Forms["one description"].Replace("</rdf:RDF>", "<!--" + new string('x', more) + "--></rdf:RDF>"));
        var doc = PdfDocument.Open(FileWith(packet, Information, compressed));
        doc.Info.Title = "New title";
        for (int save = 1; save <= 2; save++)
        {
            byte[] saved = doc.ToArray();
            var back = PdfDocument.Open(saved);
            Equal(after, ((PdfStream)back.Catalog.Get("Metadata")!).Dictionary.Get("Filter") is not null, "compressed:");
            Equal("New title", Packet.Of(back).Title);
            True(!after || saved.Length < 200_000, $"the file has {saved.Length} bytes");
        }
    }
}
