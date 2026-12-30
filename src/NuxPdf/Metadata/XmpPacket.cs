using System.Globalization;
using System.Text;
using System.Xml;

namespace NuxPdf;

/// <summary>
/// The XMP metadata of a document: makes a packet from the document information, and changes single properties
/// in a packet that another producer wrote.
/// </summary>
/// <remarks>
/// <para>A packet from another producer holds more than the document information: the PDF/A and PDF/UA
/// identification, a document identifier, a history, schemas of the producer's own. So a packet is not read into
/// a model and written out again. <see cref="Update"/> finds the places of the properties that are to change
/// and replaces the text there, and every other character of the packet stays as it is: the wrapper, the padding,
/// comments, the way the producer quotes and indents.</para>
/// <para>The properties are looked for where XMP puts them: in the <c>rdf:Description</c> elements directly in
/// <c>rdf:RDF</c>, as an element or, for a plain value, as an attribute. A packet may have several of those
/// elements. A property that is there more than once is set where it comes first and removed from the other
/// places, so that no copy keeps the old value.</para>
/// <para>A value is written in the form XMP gives the property: a title and a description as a language
/// alternative (<c>rdf:Alt</c> with an item for <c>x-default</c>), the author as an ordered list
/// (<c>rdf:Seq</c>) of one item, the rest as plain text. In a language alternative with items for several
/// languages the default item gets the new text, and so does an item that repeated the default one. Where no item
/// is marked as the default one, the item that says what the document information said gets the new text. The other
/// items are taken out: they are the old text in other languages. A property that a producer wrote in another
/// form, a title as plain text for one, is written anew in the right form.</para>
/// <para>What was changed can be in the packet once more. Producers repeat the keywords, and some the subject, in
/// <c>dc:subject</c>, one item for each, and the creation date in <c>dc:date</c>. Those properties can also hold
/// what nothing else says, so only the items that repeat an old value go: see <see cref="OldTexts"/>.</para>
/// <para>A property that changes is also looked for in a second <c>rdf:RDF</c>, in an element of another name in place of
/// an <c>rdf:Description</c>, and in an <c>rdf:Description</c> directly in another, where it is about the document. There
/// it is only taken out: a value is written where XMP puts it.</para>
/// <para>A packet that cannot be changed is never replaced by a new one, because the document information does
/// not know what else the packet holds. <see cref="Create"/> is for a document that was made here.</para>
/// </remarks>
internal static class XmpPacket
{
    public const string RdfNamespace = "http://www.w3.org/1999/02/22-rdf-syntax-ns#";
    public const string DublinCoreNamespace = "http://purl.org/dc/elements/1.1/";
    public const string PdfNamespace = "http://ns.adobe.com/pdf/1.3/";
    public const string XmpNamespace = "http://ns.adobe.com/xap/1.0/";
    public const string PdfANamespace = "http://www.aiim.org/pdfa/ns/id/";
    public const string PdfUaNamespace = "http://www.aiim.org/pdfua/ns/id/";
    private const string XmlNamespace = "http://www.w3.org/XML/1998/namespace";

    /// <summary>Whether a packet has the name of a namespace in it as it is, in one of the encodings that XMP has. For a packet that is not read.</summary>
    public static bool Names(byte[] packet, string ns) => new[] { Utf8, Utf16LittleEndian, Utf16BigEndian, Utf32LittleEndian, Utf32BigEndian }.Any(encoding => packet.AsSpan().IndexOf(encoding.GetBytes(ns)) >= 0);

    /// <summary>What a program does in place of adding properties of a namespace that NuxPdf writes itself, or null for any other namespace.</summary>
    public static string? WrittenByNuxPdf(string ns) => ns switch
    {
        DublinCoreNamespace or PdfNamespace or XmpNamespace => $"Set {nameof(PdfDocument.Info)}.",
        PdfANamespace => $"Set {nameof(PdfDocument.PdfA)}.",
        RdfNamespace or XmlNamespace or "http://www.w3.org/2000/xmlns/" or "adobe:ns:meta/" => "They are how a packet is written.",
        _ when ns.StartsWith("http://www.aiim.org/pdfa/ns/", StringComparison.Ordinal) => "They describe the properties that are added.",
        _ => null,
    };

    /// <summary>The form XMP gives the value of a property.</summary>
    internal enum Form
    {
        /// <summary>Plain text.</summary>
        Text,
        /// <summary>The same text in several languages: rdf:Alt, with the item for x-default as the one that counts.</summary>
        LanguageAlternative,
        /// <summary>An ordered list: rdf:Seq.</summary>
        OrderedList,
    }

    /// <summary>A property of XMP: its namespace, the prefix that namespace usually has, its name and its form.</summary>
    internal sealed record Property(string Namespace, string Prefix, string Name, Form Form);

    public static readonly Property Title = new(DublinCoreNamespace, "dc", "title", Form.LanguageAlternative);
    public static readonly Property Creator = new(DublinCoreNamespace, "dc", "creator", Form.OrderedList);
    public static readonly Property Description = new(DublinCoreNamespace, "dc", "description", Form.LanguageAlternative);
    public static readonly Property Keywords = new(PdfNamespace, "pdf", "Keywords", Form.Text);
    public static readonly Property Producer = new(PdfNamespace, "pdf", "Producer", Form.Text);
    public static readonly Property CreatorTool = new(XmpNamespace, "xmp", "CreatorTool", Form.Text);
    public static readonly Property CreateDate = new(XmpNamespace, "xmp", "CreateDate", Form.Text);
    public static readonly Property ModifyDate = new(XmpNamespace, "xmp", "ModifyDate", Form.Text);
    public static readonly Property MetadataDate = new(XmpNamespace, "xmp", "MetadataDate", Form.Text);

    // By which a packet says that the file keeps to a standard. The first names its part, the second for PDF/A the level.
    private static readonly Property[][] Marks = [.. new[] { (PdfANamespace, "pdfaid"), (PdfUaNamespace, "pdfuaid") }
        .Select(mark => new[] { "part", "conformance", "amd", "corr", "rev" }.Select(name => new Property(mark.Item1, mark.Item2, name, Form.Text)).ToArray())];
    private static readonly Property Subjects = new(DublinCoreNamespace, "dc", "subject", Form.Text);
    private static readonly Property Dates = new(DublinCoreNamespace, "dc", "date", Form.Text);

    /// <summary>The names that early packets, as of Acrobat 5, have for a property. When the property changes they are taken out.</summary>
    public static IEnumerable<Property> EarlyNames(Property property)
    {
        string[] pdf = property == Title ? ["Title"] : property == Creator ? ["Author"] : property == Description ? ["Subject"]
            : property == CreatorTool ? ["Creator"] : property == CreateDate ? ["CreationDate"] : property == ModifyDate ? ["ModDate"] : [];
        string[] xmp = property == Title ? ["Title"] : property == Creator ? ["Author"] : property == Description ? ["Description"]
            : property == Keywords ? ["Keywords"] : [];
        foreach (string name in pdf) yield return new(PdfNamespace, "pdf", name, Form.Text);
        foreach (string name in xmp) yield return new(XmpNamespace, "xmp", name, Form.Text);
    }

    /// <summary>
    /// The old values of a property, to find the texts that repeat them. White space, commas, semicolons and quotation
    /// marks divide words, and small and capital letters are the same.
    /// </summary>
    internal sealed class OldTexts
    {
        private readonly HashSet<string> _words = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _whole = new(StringComparer.OrdinalIgnoreCase);

        public void Add(string value)
        {
            var words = Words(value);
            if (words.Count == 0) return;
            _words.UnionWith(words);
            _whole.Add(string.Join(' ', words));
        }

        /// <summary>Whether there is an old value with a word in it.</summary>
        public bool Any => _words.Count > 0;

        /// <summary>Whether a text has the same words as an old value, in the same order.</summary>
        public bool Say(string text) => Any && _whole.Contains(string.Join(' ', Words(text)));

        /// <summary>
        /// Whether a text has no word but those of the old values. For keywords, which are divided over items in more
        /// ways than can be told from the outside.
        /// </summary>
        public bool HaveAllOf(string text) => Any && Words(text) is { Count: > 0 } words && words.TrueForAll(_words.Contains);

        private static List<string> Words(string text)
        {
            var words = new List<string>();
            int start = 0;
            for (int i = 0; i <= text.Length; i++)
            {
                if (i < text.Length && !char.IsWhiteSpace(text[i]) && text[i] is not (',' or ';' or '"' or '\u201C' or '\u201D' or '\u201E')) continue;
                if (i > start) words.Add(text[start..i]);
                start = i + 1;
            }
            return words;
        }
    }

    /// <summary>The old values of a date, to find the texts that repeat them as XMP writes dates.</summary>
    internal sealed class OldDates
    {
        private readonly HashSet<long> _seconds = new();
        private readonly HashSet<DateTime> _days = new();

        public void Add(DateTimeOffset date)
        {
            _seconds.Add(date.ToUnixTimeSeconds());
            _days.Add(date.Date);
        }

        public bool Any => _seconds.Count > 0;

        /// <summary>
        /// Whether a text is an old date: to the second, where producers differ by one or two, to the minute, or only the
        /// day, which is the day in the date's own zone.
        /// </summary>
        public bool Say(string text)
        {
            text = text.Trim();
            if (DateTime.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)) return _days.Contains(day);
            int from = -2, to = 2;
            if (DateTimeOffset.TryParseExact(text, "yyyy-MM-ddTHH:mmK", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var time)) (from, to) = (0, 59);
            else if (!DateTimeOffset.TryParseExact(text, "yyyy-MM-ddTHH:mm:ss.FFFFFFFK", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out time)) return false;
            for (int i = from; i <= to; i++) if (_seconds.Contains(time.ToUnixTimeSeconds() + i)) return true;
            return false;
        }
    }

    /// <summary>A date as XMP writes it: 2026-12-13T09:30:00+01:00.</summary>
    public static string Date(DateTimeOffset date) => date.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture);

    /// <summary>A new packet, in UTF-8, that holds the given properties and nothing else.</summary>
    /// <param name="values">The properties, in the order they are written in.</param>
    /// <param name="more">More <c>rdf:Description</c> elements, each with a line end after it.</param>
    public static byte[] Create(IEnumerable<(Property Property, string Value)> values, string more = "")
    {
        var sb = new StringBuilder();
        sb.Append("<?xpacket begin=\"\uFEFF\" id=\"W5M0MpCehiHzreSzNTczkc9d\"?>\n<x:xmpmeta xmlns:x=\"adobe:ns:meta/\">\n<rdf:RDF xmlns:rdf=\"").Append(RdfNamespace).Append("\">\n");
        sb.Append("<rdf:Description rdf:about=\"\" xmlns:dc=\"").Append(DublinCoreNamespace).Append("\" xmlns:pdf=\"").Append(PdfNamespace).Append("\" xmlns:xmp=\"").Append(XmpNamespace).Append("\">\n");
        foreach (var (property, value) in values)
        {
            string name = property.Prefix + ":" + property.Name;
            sb.Append('<').Append(name).Append('>').Append(Content(property.Form, "rdf", value)).Append("</").Append(name).Append(">\n");
        }
        sb.Append("</rdf:Description>\n").Append(more).Append("</rdf:RDF>\n</x:xmpmeta>\n<?xpacket end=\"w\"?>");
        return Encoding.UTF8.GetBytes(sb.ToString());
    }

    /// <summary>
    /// The packet with the given properties set, or removed where the value is null. Everything else in the
    /// packet is kept byte for byte, and the packet stays in the encoding it has.
    /// </summary>
    /// <param name="packet">The bytes of the metadata stream.</param>
    /// <param name="changes">
    /// For each property its new value and the value it had before in the document information, which says which
    /// item of a language alternative is meant when none is marked as the default one.
    /// </param>
    /// <param name="keywords">The keywords that the document information has now, changed or not.</param>
    /// <param name="subjectsMayBeKeywords">
    /// False when an earlier save has taken the old keywords out of <c>dc:subject</c>: what is left there is something else.
    /// </param>
    /// <param name="keepsMark">
    /// Asked when the packet says that the file is PDF/A or PDF/UA, with the namespace of that and the level it gives, such as 2B: false takes the statement out.
    /// </param>
    /// <returns>
    /// The new packet, or null when this one cannot be changed: it is not well-formed XML, it has a document
    /// type declaration, it has no <c>rdf:RDF</c> element, its elements are nested more than
    /// <see cref="DeepestNesting"/> deep, it is UTF-16 or UTF-32 with bytes that are not, or its XML declaration
    /// names another encoding than the one it is in. Such a packet is not to be replaced: it holds things that
    /// only it knows.
    /// </returns>
    /// <remarks>
    /// <para>Zero bytes and white space after the packet are not part of it. Some producers fill a stream up with
    /// them. They are set aside and put back as they were.</para>
    /// <para>A byte that is not UTF-8 in a packet that is UTF-8 otherwise, such as one letter in Latin-1, does not
    /// stop the packet from being changed where XML allows any character: in the text of an element, in the value
    /// of an attribute, in a comment or a processing instruction. It is carried through as it is, like every
    /// other byte outside the properties that change. Where XML allows no such character, the packet is not
    /// well-formed and cannot be changed: in the name of an element or an attribute, between the parts of a tag,
    /// and outside the outermost element, which is where the padding is and where a sequence that is cut off at
    /// the very end would be.</para>
    /// <para>The wrapper of a packet ends with <c>&lt;?xpacket end="w"?&gt;</c> or <c>end="r"</c>. The second
    /// asks a program that patches a packet in place, without reading the file around it, to leave the packet
    /// alone. That is not what happens here: the whole stream is written anew, by a program that knows the file.
    /// So a packet marked that way is changed like any other, and its marker stays as it is.</para>
    /// </remarks>
    public static byte[]? Update(byte[] packet, IReadOnlyList<(Property Property, string? Value, string? Old)> changes, string? keywords = null, bool subjectsMayBeKeywords = true, Func<string, string, bool>? keepsMark = null)
    {
        if (!TryDecode(packet, out var read)) return null;
        try
        {
            if (!IsWellFormed(read.ForChecking(read.Text))) return null;
            var rdf = FindRdf(Parse(read.Text));
            if (rdf.Count == 0) return null;
            var editor = new Editor(read.Text, rdf);
            foreach (var (property, value, old) in changes) editor.Set(property, value, old);
            editor.SetRepeated(changes, keywords, subjectsMayBeKeywords);
            foreach (var mark in Marks)
                if (editor.LevelOf(mark) is { } level && keepsMark?.Invoke(mark[0].Namespace, level) == false)
                    foreach (var property in mark) editor.Set(property, null, null);
            string updated = editor.Apply();
            // Whatever a packet looked like, one that is not well-formed is never written.
            if (!IsWellFormed(read.ForChecking(updated))) return null;

            byte[] body = read.Encode(updated);
            var result = new byte[read.Mark + body.Length + (packet.Length - read.End)];
            packet.AsSpan(0, read.Mark).CopyTo(result);
            body.CopyTo(result, read.Mark);
            packet.AsSpan(read.End).CopyTo(result.AsSpan(read.Mark + body.Length));
            return result;
        }
        // XmlException is what the code above throws itself, by name, for a packet it cannot change: Parse,
        // StartTag and After where the markup is not what they expect, and Apply where two changes meet. Such
        // a packet is left as it is. No other exception is caught: one would be a defect of this code, and a
        // defect is not to be passed off as a packet that cannot be read.
        catch (XmlException) { return null; }
    }

    // ---- reading ---------------------------------------------------------------------------

    private static readonly Encoding Utf8 = new UTF8Encoding(false, throwOnInvalidBytes: true);
    private static readonly Encoding Utf16BigEndian = new UnicodeEncoding(bigEndian: true, byteOrderMark: false, throwOnInvalidBytes: true);
    private static readonly Encoding Utf16LittleEndian = new UnicodeEncoding(bigEndian: false, byteOrderMark: false, throwOnInvalidBytes: true);
    private static readonly Encoding Utf32BigEndian = new UTF32Encoding(bigEndian: true, byteOrderMark: false, throwOnInvalidCharacters: true);
    private static readonly Encoding Utf32LittleEndian = new UTF32Encoding(bigEndian: false, byteOrderMark: false, throwOnInvalidCharacters: true);

    // A byte that is not UTF-8 is kept in the text as one character from U+DC80 to U+DCFF: half of a surrogate
    // pair, which UTF-8 text never gives, with the byte in its low eight bits. Names are kept the same way.
    private const char FirstStrayByte = '\uDC80', LastStrayByte = '\uDCFF';

    /// <summary>The text of a packet, and what is needed to turn changed text into bytes again.</summary>
    private readonly struct Decoded
    {
        public string Text { get; init; }
        public Encoding Encoding { get; init; }
        /// <summary>The length of the byte order mark the packet starts with.</summary>
        public int Mark { get; init; }
        /// <summary>Where the packet ends in the stream. What follows is zero bytes and white space.</summary>
        public int End { get; init; }
        /// <summary>True when the text holds bytes that are not UTF-8, each as a character of its own.</summary>
        public bool HasStrayBytes { get; init; }

        /// <summary>
        /// The text as an XML reader can take it: a stray byte is no character, so U+FFFD stands in for it. The
        /// text keeps its length, so every place in it is the same place in both.
        /// </summary>
        public string ForChecking(string text)
        {
            if (!HasStrayBytes) return text;
            var checkable = new StringBuilder(text.Length);
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])) checkable.Append(c).Append(text[++i]);
                else checkable.Append(c is >= FirstStrayByte and <= LastStrayByte ? '\uFFFD' : c);
            }
            return checkable.ToString();
        }

        public byte[] Encode(string text)
        {
            if (!HasStrayBytes) return Encoding.GetBytes(text);
            var bytes = new MemoryStream(text.Length + 16);
            Span<byte> one = stackalloc byte[4];
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                // A pair first: the second half of a pair can have the number of a stray byte.
                if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                    bytes.Write(one[..new Rune(c, text[++i]).EncodeToUtf8(one)]);
                else if (c is >= FirstStrayByte and <= LastStrayByte) bytes.WriteByte((byte)(c - 0xDC00));
                else bytes.Write(one[..(char.IsSurrogate(c) ? Rune.ReplacementChar : new Rune(c)).EncodeToUtf8(one)]);
            }
            return bytes.ToArray();
        }
    }

    private static string DecodeKeepingStrayBytes(ReadOnlySpan<byte> utf8)
    {
        var text = new StringBuilder(utf8.Length);
        Span<char> one = stackalloc char[2];
        while (!utf8.IsEmpty)
        {
            // Strict UTF-8: the bytes of half a surrogate pair written as if it were a character are not UTF-8,
            // so nothing that is read as a character here can be taken for a stray byte later.
            if (Rune.DecodeFromUtf8(utf8, out var rune, out int used) == System.Buffers.OperationStatus.Done)
                text.Append(one[..rune.EncodeToUtf16(one)]);
            else
                for (int i = 0; i < used; i++) text.Append((char)(0xDC00 + utf8[i]));
            utf8 = utf8[used..];
        }
        return text.ToString();
    }

    // A byte order mark says which encoding a packet is in. Without one, the zero bytes of its first character do
    // (XML 1.0, appendix F): a packet starts with an ASCII character, "<" or white space.
    private static bool TryDecode(byte[] bytes, out Decoded read)
    {
        var (encoding, mark, unit) = bytes switch
        {
            [0xEF, 0xBB, 0xBF, ..] => (Utf8, 3, 1),
            [0x00, 0x00, 0xFE, 0xFF, ..] => (Utf32BigEndian, 4, 4),
            [0xFF, 0xFE, 0x00, 0x00, ..] => (Utf32LittleEndian, 4, 4),
            [0xFE, 0xFF, ..] => (Utf16BigEndian, 2, 2),
            [0xFF, 0xFE, ..] => (Utf16LittleEndian, 2, 2),
            [0x00, 0x00, 0x00, not 0x00, ..] => (Utf32BigEndian, 0, 4),
            [not 0x00, 0x00, 0x00, 0x00, ..] => (Utf32LittleEndian, 0, 4),
            [0x00, not 0x00, ..] => (Utf16BigEndian, 0, 2),
            [not 0x00, 0x00, ..] => (Utf16LittleEndian, 0, 2),
            _ => (Utf8, 0, 1),
        };

        // What follows the packet is not part of it: zero bytes that fill the stream up, and white space. A packet
        // ends with ">". In UTF-16 and UTF-32 that character has zero bytes of its own, which may be the last
        // ones, so the end is moved back up to a whole character.
        int end = bytes.Length;
        while (end > mark && bytes[end - 1] is 0x00 or 0x20 or 0x09 or 0x0A or 0x0D) end--;
        end = Math.Min(bytes.Length, mark + (end - mark + unit - 1) / unit * unit);

        var body = bytes.AsSpan(mark, end - mark);
        string text;
        bool strayBytes = false;
        // GetString throws this, and only this, for bytes that are not in the encoding: each of the encodings
        // above was made to throw on such bytes. The bytes are those of the packet, so only the file's data
        // can cause it.
        try { text = encoding.GetString(body); }
        catch (DecoderFallbackException)
        {
            // Bytes that are not in the encoding. In UTF-8 they are carried along; a packet in UTF-16 or UTF-32
            // that has some is not read.
            if (!ReferenceEquals(encoding, Utf8)) { read = default; return false; }
            text = DecodeKeepingStrayBytes(body);
            strayBytes = true;
        }
        // An XML declaration may name an encoding. Where that is not the one the bytes are in, a reader that goes
        // by the declaration reads other text than this code does, and what is written here would not be what
        // that reader finds. Such a packet is not changed.
        if (DeclaredEncoding(text) is { } declared)
        {
            string name = unit switch { 1 => "utf-8", 2 => "utf-16", _ => "utf-32" };
            bool bigEndian = ReferenceEquals(encoding, Utf16BigEndian) || ReferenceEquals(encoding, Utf32BigEndian);
            if (!declared.Equals(name, StringComparison.OrdinalIgnoreCase)
                && !(unit > 1 && declared.Equals(name + (bigEndian ? "BE" : "LE"), StringComparison.OrdinalIgnoreCase)))
            {
                read = default;
                return false;
            }
        }
        read = new Decoded { Text = text, Encoding = encoding, Mark = mark, End = end, HasStrayBytes = strayBytes };
        return true;
    }

    /// <summary>The encoding that the XML declaration of a document names, or null when it has none or names none.</summary>
    private static string? DeclaredEncoding(string text)
    {
        if (!text.StartsWith("<?xml", StringComparison.Ordinal) || text.Length < 6 || !IsSpace(text[5])) return null;
        int end = text.IndexOf("?>", StringComparison.Ordinal);
        if (end < 0) return null;
        var declaration = text.AsSpan(0, end);
        int at = declaration.IndexOf("encoding", StringComparison.Ordinal);
        if (at < 0) return null;
        var rest = declaration[(at + "encoding".Length)..].TrimStart();
        if (rest.IsEmpty || rest[0] != '=') return null;
        rest = rest[1..].TrimStart();
        if (rest.IsEmpty || rest[0] is not ('"' or '\'')) return null;
        int length = rest[1..].IndexOf(rest[0]);
        return length < 0 ? null : rest.Slice(1, length).ToString();
    }

    /// <summary>
    /// How deep the elements of a packet may be nested: the outermost element is at 1, an element in it at 2.
    /// </summary>
    /// <remarks>
    /// A packet that nests deeper is not read, and so is written back as it was. The deepest thing XMP has, the
    /// description of an extension schema with its value types, is some fifteen elements deep, so no packet that
    /// a producer wrote comes near this. The limit is there for a packet that was made to do harm: with it,
    /// nothing here takes time or memory by how deep a packet goes. Reading stops at the first element that is
    /// too deep, <see cref="Lookup"/> never climbs more than this many elements, and nothing recurses. The doc
    /// comment of <see cref="PdfDocumentInfo"/> and the guide (existing-pdfs.md) name the number, so change it there too.
    /// </remarks>
    internal const int DeepestNesting = 100;

    /// <summary>True when the text is well-formed XML without a document type declaration and is not nested too deep.</summary>
    private static bool IsWellFormed(string text)
    {
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
        try
        {
            using var reader = XmlReader.Create(new StringReader(text), settings);
            // The reader counts from 0. It is stopped at the first element that is too deep, so that a packet of
            // a hundred thousand nested elements costs no more than its first hundred.
            while (reader.Read())
                if (reader.NodeType == XmlNodeType.Element && reader.Depth >= DeepestNesting) return false;
            return true;
        }
        catch (XmlException) { return false; }
    }

    private sealed class Attribute
    {
        public string Prefix = "", Local = "", Namespace = "", Value = "";
        public bool IsDeclaration;    // xmlns or xmlns:prefix
        public char Quote;
        // Start is where the white space before the name starts, End is after the closing quote.
        public int Start, NameStart, ValueStart, ValueEnd, End;
    }

    private sealed class Node
    {
        public Node? Parent;
        public string Prefix = "", Local = "", Namespace = "";
        // A packet can have a million elements that have none of these, so each is made when there is something for it.
        private List<Attribute>? _attributes;
        private List<Node>? _children;
        private StringBuilder? _more;
        private string _text = "";
        public IReadOnlyList<Attribute> Attributes => _attributes ?? (IReadOnlyList<Attribute>)[];
        public IReadOnlyList<Node> Children => _children ?? (IReadOnlyList<Node>)[];
        public void Add(Attribute attribute) => (_attributes ??= new(1)).Add(attribute);
        public void Add(Node child) => (_children ??= new(1)).Add(child);
        public Dictionary<string, string>? Declared;      // prefix to namespace, as declared on this element
        public string Text => _more?.ToString() ?? _text; // the character data directly in the element
        public bool HasText { get; private set; }         // whether some of it is not white space
        public bool EmptyTag;                             // written as <name/>
        // Start is the "<" of the start tag and End is after the ">" of the end tag. The content lies between
        // ContentStart and ContentEnd; for an empty tag both are End.
        public int Start, ContentStart, ContentEnd, End;

        public string Name => Prefix.Length > 0 ? Prefix + ":" + Local : Local;
        public bool IsNamed(ReadOnlySpan<char> name) => Prefix.Length == 0 ? name.SequenceEqual(Local)
            : name.Length == Prefix.Length + 1 + Local.Length && name[Prefix.Length] == ':' && name.StartsWith(Prefix) && name[(Prefix.Length + 1)..].SequenceEqual(Local);
        public bool Is(string ns, string local) => Namespace == ns && Local == local;

        // Whether there is text is noted here: to look through a StringBuilder of many parts takes time by their square.
        public void Append(string text)
        {
            if (_text.Length == 0) _text = text;
            else (_more ??= new(_text)).Append(text);
            HasText = HasText || text.AsSpan().ContainsAnyExcept(" \t\r\n");
        }
    }

    private static bool IsSpace(char c) => c is ' ' or '\t' or '\r' or '\n';

    private static string? Lookup(Node? scope, string prefix)
    {
        if (prefix == "xml") return XmlNamespace;
        for (var n = scope; n != null; n = n.Parent)
            if (n.Declared != null && n.Declared.TryGetValue(prefix, out var ns)) return ns;
        return null;
    }

    /// <summary>
    /// Reads the elements of a document with the place of each in the text. The text has been through
    /// <see cref="IsWellFormed"/>, so this only has to find where things are, not to check them.
    /// </summary>
    private static Node? Parse(string s)
    {
        Node? root = null, current = null;
        int i = 0, depth = 0;     // depth: how many elements are open
        while (i < s.Length)
        {
            if (s[i] != '<')
            {
                int next = s.IndexOf('<', i);
                if (next < 0) next = s.Length;
                current?.Append(Unescape(s.AsSpan(i, next - i)));
                i = next;
            }
            // A processing instruction is passed over, and so are the two that make the wrapper of a packet. The
            // one at the end says end="w" or end="r"; neither stops the packet from being changed, see Update.
            else if (At(s, i, "<?")) i = After(s, "?>", i + 2);
            else if (At(s, i, "<!--")) i = After(s, "-->", i + 4);
            else if (At(s, i, "<![CDATA["))
            {
                int end = After(s, "]]>", i + 9);
                current?.Append(s[(i + 9)..(end - 3)]);
                i = end;
            }
            else if (At(s, i, "<!")) throw new XmlException("A declaration in an XMP packet.");
            else if (At(s, i, "</"))
            {
                if (current is null) throw new XmlException("An end tag without its start tag.");
                current.ContentEnd = i;
                current.End = i = After(s, ">", i + 2);
                current = current.Parent;
                depth--;
            }
            else
            {
                // The text has been checked for this already. It is checked here too, so that what walks the
                // elements does not depend on the check before it.
                if (depth >= DeepestNesting) throw new XmlException("Elements that are nested too deep.");
                var node = StartTag(s, i, current);
                if (current is null) root ??= node; else current.Add(node);
                if (node.EmptyTag) i = node.End;
                else { current = node; i = node.ContentStart; depth++; }
            }
        }
        return root;
    }

    private static Node StartTag(string s, int at, Node? parent)
    {
        var node = new Node { Parent = parent, Start = at };
        int p = at + 1, nameStart = p;
        while (p < s.Length && !IsSpace(s[p]) && s[p] is not ('>' or '/')) p++;
        // The items of a list have one name, which is kept once.
        if (parent is { Children: [.., var before] } && before.IsNamed(s.AsSpan(nameStart, p - nameStart))) (node.Prefix, node.Local) = (before.Prefix, before.Local);
        else SplitName(s[nameStart..p], out node.Prefix, out node.Local);
        while (true)
        {
            int space = p;
            while (p < s.Length && IsSpace(s[p])) p++;
            if (p >= s.Length) throw new XmlException("A start tag without its end.");
            if (s[p] == '>') { node.ContentStart = p + 1; break; }
            if (s[p] == '/')
            {
                if (!At(s, p, "/>")) throw new XmlException("A start tag without its end.");
                node.EmptyTag = true;
                node.ContentStart = node.ContentEnd = node.End = p + 2;
                break;
            }
            var a = new Attribute { Start = space, NameStart = p };
            while (p < s.Length && !IsSpace(s[p]) && s[p] != '=') p++;
            SplitName(s[a.NameStart..p], out a.Prefix, out a.Local);
            while (p < s.Length && IsSpace(s[p])) p++;
            if (p >= s.Length || s[p] != '=') throw new XmlException("An attribute without a value.");
            p++;
            while (p < s.Length && IsSpace(s[p])) p++;
            if (p >= s.Length || s[p] is not ('"' or '\'')) throw new XmlException("An attribute value without quotes.");
            a.Quote = s[p];
            a.ValueStart = p + 1;
            a.ValueEnd = s.IndexOf(a.Quote, a.ValueStart);
            if (a.ValueEnd < 0) throw new XmlException("An attribute value without its closing quote.");
            a.End = p = a.ValueEnd + 1;
            a.Value = Unescape(s.AsSpan(a.ValueStart, a.ValueEnd - a.ValueStart));
            a.IsDeclaration = a.Prefix == "xmlns" || (a.Prefix.Length == 0 && a.Local == "xmlns");
            if (a.IsDeclaration) (node.Declared ??= new(StringComparer.Ordinal))[a.Prefix.Length == 0 ? "" : a.Local] = a.Value;
            node.Add(a);
        }
        // A declaration counts for the element it is on, and for its other attributes, wherever it stands in the tag.
        node.Namespace = Lookup(node, node.Prefix) ?? "";
        foreach (var a in node.Attributes)
            if (!a.IsDeclaration && a.Prefix.Length > 0) a.Namespace = Lookup(node, a.Prefix) ?? "";
        return node;
    }

    private static void SplitName(string name, out string prefix, out string local)
    {
        int colon = name.IndexOf(':');
        prefix = colon < 0 ? "" : name[..colon];
        local = name[(colon + 1)..];
    }

    private static bool At(string s, int i, string token) => string.CompareOrdinal(s, i, token, 0, token.Length) == 0;

    private static int After(string s, string token, int from)
    {
        int at = s.IndexOf(token, from, StringComparison.Ordinal);
        if (at < 0) throw new XmlException("Markup without its end.");
        return at + token.Length;
    }

    /// <summary>The rdf:RDF elements, in the order of the document. One inside another is not looked for.</summary>
    private static List<Node> FindRdf(Node? root)
    {
        var found = new List<Node>();
        if (root is null) return found;
        // With a list of what is still to look at, not by calling itself for each child: how deep a packet goes
        // must not decide how much of the stack is used.
        var pending = new Stack<Node>();
        pending.Push(root);
        while (pending.TryPop(out var node))
        {
            if (node.Is(RdfNamespace, "RDF")) { found.Add(node); continue; }
            for (int i = node.Children.Count - 1; i >= 0; i--) pending.Push(node.Children[i]);
        }
        return found;
    }

    private static string Unescape(ReadOnlySpan<char> raw)
    {
        if (raw.IndexOf('&') < 0) return raw.ToString();
        var sb = new StringBuilder(raw.Length);
        for (int i = 0; i < raw.Length; i++)
        {
            int length = raw[i] == '&' ? raw[i..].IndexOf(';') : -1;
            string? character = null;
            if (length > 1)
            {
                var name = raw.Slice(i + 1, length - 1);
                character = name switch { "lt" => "<", "gt" => ">", "amp" => "&", "quot" => "\"", "apos" => "'", _ => null };
                if (character is null && name.Length > 1 && name[0] == '#')
                {
                    bool hex = name[1] == 'x';
                    if (int.TryParse(hex ? name[2..] : name[1..], hex ? NumberStyles.AllowHexSpecifier : NumberStyles.None, CultureInfo.InvariantCulture, out int code)
                        && code is > 0 and <= 0x10FFFF and not (>= 0xD800 and <= 0xDFFF))
                        character = char.ConvertFromUtf32(code);
                }
            }
            if (character is null) sb.Append(raw[i]);
            else { sb.Append(character); i += length; }
        }
        return sb.ToString();
    }

    // ---- writing ---------------------------------------------------------------------------

    /// <summary>What goes between the start tag and the end tag of a property.</summary>
    private static string Content(Form form, string rdfPrefix, string value)
    {
        string rdf = rdfPrefix.Length > 0 ? rdfPrefix + ":" : "";
        string text = EscapeText(value);
        return form switch
        {
            Form.LanguageAlternative => $"<{rdf}Alt><{rdf}li xml:lang=\"x-default\">{text}</{rdf}li></{rdf}Alt>",
            Form.OrderedList => $"<{rdf}Seq><{rdf}li>{text}</{rdf}li></{rdf}Seq>",
            _ => text,
        };
    }

    // XML 1.0 has no way to write most control characters, U+FFFE or U+FFFF. A value that holds one is written
    // without it.
    // Half of a surrogate pair is no character either, but none arrives here. The values come from the document
    // information, and a text string has U+FFFD in place of half a pair: that is what is written for it when
    // the value is set, and what is read. So the packet has U+FFFD there too, like the dictionary. Were half a
    // pair to arrive all the same, it is left out, because in the text of a packet it stands for a stray byte
    // (see FirstStrayByte) and must not become one.
    private static void AppendEscaped(StringBuilder sb, string value, char quote)
    {
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (char.IsHighSurrogate(c) && i + 1 < value.Length && char.IsLowSurrogate(value[i + 1])) { sb.Append(c).Append(value[++i]); continue; }
            switch (c)
            {
                case '&': sb.Append("&amp;"); break;
                case '<': sb.Append("&lt;"); break;
                case '>': sb.Append("&gt;"); break;
                // A reader turns a carriage return into a line feed, and in an attribute every line end and tab into a space.
                case '\r': sb.Append("&#xD;"); break;
                case '\n' when quote != '\0': sb.Append("&#xA;"); break;
                case '\t' when quote != '\0': sb.Append("&#x9;"); break;
                case '"' when quote == '"': sb.Append("&quot;"); break;
                case '\'' when quote == '\'': sb.Append("&apos;"); break;
                default:
                    if (c >= ' ' && !char.IsSurrogate(c) && c < '\uFFFE' || c is '\n' or '\t') sb.Append(c);
                    break;
            }
        }
    }

    internal static string EscapeText(string value)
    {
        var sb = new StringBuilder(value.Length + 8);
        AppendEscaped(sb, value, '\0');
        return sb.ToString();
    }

    internal static string EscapeAttribute(string value, char quote)
    {
        var sb = new StringBuilder(value.Length + 8);
        AppendEscaped(sb, value, quote);
        return sb.ToString();
    }

    /// <summary>Collects the changes to a packet as replacements of parts of its text, and makes them in one go.</summary>
    private sealed class Editor
    {
        private readonly string _s;
        private readonly Node _rdf;
        private readonly List<Node> _descriptions = new();
        // What else holds properties of the document though XMP does not write it so. Old values are taken out there,
        // and nothing is written.
        private readonly List<Node> _elsewhere = new();
        private readonly List<(int Start, int End, string Text)> _edits = new();
        // New properties for each element that gets some, in the order in which they were asked for.
        private readonly List<(Node Into, List<string> Elements)> _additions = new();
        private readonly List<(Property Property, string Value)> _withoutDescription = new();
        private readonly string _lineEnd;

        public Editor(string text, List<Node> rdf)
        {
            _s = text;
            _rdf = rdf[0];
            foreach (var child in _rdf.Children)
                if (child.Is(RdfNamespace, "Description")) _descriptions.Add(child);
            // A description of another resource, a picture in the document for one, has a title and an author of its own.
            string? document = _descriptions.Count > 0 ? About(_descriptions[0]) : null;
            bool OfTheDocument(Node node) => About(node) is var about && (string.IsNullOrEmpty(about) || about == document);
            foreach (var child in rdf.SelectMany(r => r.Children))
                if ((child.Parent != _rdf || !child.Is(RdfNamespace, "Description")) && OfTheDocument(child)) _elsewhere.Add(child);
            foreach (var d in _descriptions) if (OfTheDocument(d)) AddNested(d);
            for (int i = 0; i < _elsewhere.Count; i++) AddNested(_elsewhere[i]);

            void AddNested(Node node)
            {
                foreach (var child in node.Children)
                    if (child.Is(RdfNamespace, "Description") && OfTheDocument(child)) _elsewhere.Add(child);
            }
            _lineEnd = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        }

        /// <summary>
        /// What a node is about: its <c>rdf:about</c>, which early packets write without a prefix, or an <c>rdf:ID</c> or
        /// <c>rdf:nodeID</c>, which name something in the packet. Null where it does not say.
        /// </summary>
        private static string? About(Node node)
        {
            foreach (var a in node.Attributes)
            {
                if (a.IsDeclaration || !(a.Namespace == RdfNamespace || a.Prefix.Length == 0)) continue;
                if (a.Local == "about") return a.Value;
                if (a.Local == "ID") return "#" + a.Value;
                if (a.Local == "nodeID") return "_:" + a.Value;
            }
            return null;
        }

        /// <param name="property">The property to set.</param>
        /// <param name="value">Its new value, or null to remove it.</param>
        /// <param name="old">What the document information said before, or null when it said nothing or that is not known.</param>
        public void Set(Property property, string? value, string? old)
        {
            var (elements, attributes) = Places(property, _descriptions);

            int kept = 0;
            if (value != null && elements.Count > 0)
            {
                Rewrite(elements[0], property.Form, value, old);
                elements.RemoveAt(0);
                kept++;
            }
            else if (value != null && attributes.Count > 0 && property.Form == Form.Text)
            {
                // A plain value may be an attribute of rdf:Description. It stays one.
                var a = attributes[0];
                Replace(a.ValueStart, a.ValueEnd, EscapeAttribute(value, a.Quote));
                attributes.RemoveAt(0);
                kept++;
            }
            foreach (var e in elements) Remove(e);
            foreach (var a in attributes) Replace(a.Start, a.End, "");
            if (value != null && kept == 0) Add(property, value);

            // The dates of saving are set in every save, one that changes nothing too: that one leaves the other places alone.
            if (property == ModifyDate || property == MetadataDate) return;
            (elements, attributes) = Places(property, _elsewhere);
            foreach (var e in elements) Remove(e);
            foreach (var a in attributes) Replace(a.Start, a.End, "");
        }

        private static (List<Node> Elements, List<Attribute> Attributes) Places(Property property, IEnumerable<Node> among)
        {
            var elements = new List<Node>();
            var attributes = new List<Attribute>();
            foreach (var d in among)
            {
                foreach (var a in d.Attributes)
                    if (!a.IsDeclaration && a.Namespace == property.Namespace && a.Local == property.Name) attributes.Add(a);
                foreach (var c in d.Children)
                    if (c.Is(property.Namespace, property.Name)) elements.Add(c);
            }
            return (elements, attributes);
        }

        /// <summary>The texts in an element and in everything beneath it, those in attributes too.</summary>
        private static List<string> Texts(Node element)
        {
            // Most are items of a list, of which there can be a million.
            if (element.Attributes.Count == 0 && element.Children.Count == 0) return element.HasText ? [element.Text] : [];
            var texts = new List<string>();
            var pending = new Stack<Node>();
            pending.Push(element);
            while (pending.TryPop(out var node))
            {
                if (node.HasText) texts.Add(node.Text);
                foreach (var a in node.Attributes)
                    if (!a.IsDeclaration && a.Namespace != XmlNamespace && !(a.Namespace == RdfNamespace && a.Local is "parseType" or "about")) texts.Add(a.Value);
                foreach (var child in node.Children) pending.Push(child);
            }
            return texts;
        }

        /// <summary>
        /// Brings the properties in step that can repeat what was changed: the items of <c>dc:subject</c> that
        /// repeat the old keywords or the old subject give way to the new ones, and the items of <c>dc:date</c>
        /// that repeat the old creation date are taken out. The other items stay.
        /// </summary>
        /// <remarks>
        /// Where only <c>dc:subject</c> has the keywords, nothing says which of its items are keywords. Keywords that are
        /// cleared then take all of it, as that is where XMP keeps them; new ones leave it as it is.
        /// </remarks>
        public void SetRepeated(IReadOnlyList<(Property Property, string? Value, string? Old)> changes, string? keywords, bool subjectsMayBeKeywords)
        {
            var added = new List<string>?[changes.Count];     // what is to be put in for a change, until it is
            OldTexts words = new(), subject = new();
            var dates = new OldDates();
            int ofKeywords = -1, ofSubject = -1;
            for (int i = 0; i < changes.Count; i++)
            {
                var (property, value, old) = changes[i];
                if (property == CreateDate)
                {
                    if (PdfDocumentInfo.ParseDate(old) is { } date) dates.Add(date);
                    foreach (string text in Said(property))
                        if (DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var inPacket)) dates.Add(inPacket);
                }
                else if (property == Keywords || property == Description)
                {
                    // The packet can say something else than the document information did. Both are old now.
                    var olds = property == Keywords ? words : subject;
                    if (old != null) olds.Add(old);
                    foreach (string text in Said(property)) olds.Add(text);
                    if (property == Keywords) { ofKeywords = i; added[i] = Divided(value); }
                    else { ofSubject = i; added[i] = string.IsNullOrWhiteSpace(value) ? new() : new() { value }; }
                }
            }
            if (dates.Any) Give(Dates, text => dates.Say(text) ? 0 : -1, null);
            if (ofKeywords < 0 && ofSubject < 0) return;

            // What a keyword that is still there says stays, also when the old subject said the same.
            var named = new OldTexts();
            foreach (string text in ofKeywords < 0 ? Said(Keywords).Append(keywords ?? "") : [keywords ?? ""])
                foreach (string one in Divided(text)) named.Add(one);
            if (subjectsMayBeKeywords && ofKeywords >= 0 && !words.Any && string.IsNullOrWhiteSpace(changes[ofKeywords].Value)) { Set(Subjects, null, null); return; }
            Give(Subjects, text => words.HaveAllOf(text) ? ofKeywords : subject.Say(text) && !named.Say(text) ? ofSubject : -1, added);
        }

        /// <summary>The part of a standard and the level that the packet gives the file, or null when it names no part.</summary>
        public string? LevelOf(Property[] mark) => Said(mark[0]).FirstOrDefault(part => part.Trim().Length > 0) is { } part
            ? (part + Said(mark[1]).FirstOrDefault()).Trim() : null;

        private static List<string> Divided(string? keywords) =>
            new((keywords ?? "").Split([',', ';'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Distinct());

        /// <summary>What the packet says for a property, under its early names too.</summary>
        private IEnumerable<string> Said(Property property)
        {
            foreach (var name in EarlyNames(property).Prepend(property))
            {
                var (elements, attributes) = Places(name, _descriptions.Concat(_elsewhere));
                foreach (var e in elements) foreach (string text in Texts(e)) yield return text;
                foreach (var a in attributes) yield return a.Value;
            }
        }

        /// <summary>
        /// Takes out the items of a list that repeat something, and puts what is to be added in the place of the
        /// first that repeats it. <paramref name="repeated"/> gives which change a text repeats, or -1.
        /// </summary>
        private void Give(Property property, Func<string, int> repeated, List<string>?[]? added)
        {
            Give(Places(property, _descriptions), repeated, added);
            Give(Places(property, _elsewhere), repeated, null);
        }

        private void Give((List<Node>, List<Attribute>) places, Func<string, int> repeated, List<string>?[]? added)
        {
            int Repeated(Node node)
            {
                foreach (string text in Texts(node)) if (repeated(text) is >= 0 and int change) return change;
                return -1;
            }

            var (elements, attributes) = places;
            foreach (var a in attributes) if (repeated(a.Value) >= 0) Replace(a.Start, a.End, "");
            foreach (var element in elements)
            {
                bool list = !element.HasText && element.Children.Count == 1 && element.Children[0] is { HasText: false, Children.Count: > 0 } container
                    && container.Namespace == RdfNamespace && container.Local is "Bag" or "Seq" or "Alt";
                // Not a list: the property as a whole is the one item.
                if (!list) { if (Repeated(element) >= 0) Remove(element); continue; }

                var items = element.Children[0].Children;
                var edits = new List<(Node Item, List<string>? New)>();
                bool some = false;
                foreach (var item in items)
                {
                    if (Repeated(item) is not (>= 0 and int change)) continue;
                    var texts = added?[change];
                    edits.Add((item, texts));
                    some |= texts is { Count: > 0 };
                    if (added != null) added[change] = null;
                }
                if (edits.Count == items.Count && !some) { Remove(element); continue; }
                foreach (var (item, texts) in edits)
                {
                    if (texts is not { Count: > 0 }) { Remove(item); continue; }
                    string between = IndentBefore(item.Start) is { } indent ? _lineEnd + indent : "";
                    Replace(item.Start, item.End, string.Join(between, texts.Select(text => "<" + item.Name + ">" + EscapeText(text) + "</" + item.Name + ">")));
                }
            }
        }

        private void Replace(int start, int end, string text) => _edits.Add((start, end, text));

        private void Remove(Node element)
        {
            // With the white space before it, which is the line end and the indentation of its line.
            int start = element.Start;
            while (start > 0 && IsSpace(_s[start - 1])) start--;
            Replace(start, element.End, "");
        }

        private void SetText(Node element, string value)
        {
            if (element.EmptyTag) Replace(element.End - 2, element.End, ">" + EscapeText(value) + "</" + element.Name + ">");
            else Replace(element.ContentStart, element.ContentEnd, EscapeText(value));
        }

        private static bool SaysWhatItHolds(Node element)
        {
            // rdf:parseType and rdf:resource say that the value is something other than what the content shows. Any
            // other attribute but xml:lang can hold the value, or say something of the old one.
            foreach (var a in element.Attributes)
                if (!a.IsDeclaration && a.Namespace != XmlNamespace) return true;
            return false;
        }

        /// <summary>
        /// The items of a property that is written as one container of the given kind with nothing but plain items
        /// in it, or null when it is written any other way.
        /// </summary>
        private static IReadOnlyList<Node>? Items(Node property, string container)
        {
            if (property.HasText || property.Children.Count != 1) return null;
            var list = property.Children[0];
            if (!list.Is(RdfNamespace, container) || list.HasText || list.Children.Count == 0) return null;
            foreach (var item in list.Children)
                if (!item.Is(RdfNamespace, "li") || item.Children.Count > 0 || SaysWhatItHolds(item)) return null;
            return list.Children;
        }

        private static bool IsDefaultLanguage(Node item)
        {
            foreach (var a in item.Attributes)
                if (a.Namespace == XmlNamespace && a.Local == "lang" && a.Value.Equals("x-default", StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private void Rewrite(Node element, Form form, string value, string? old)
        {
            if (!SaysWhatItHolds(element))
            {
                if (form == Form.Text && element.Children.Count == 0) { SetText(element, value); return; }
                if (form == Form.LanguageAlternative && Items(element, "Alt") is { } alternatives)
                {
                    // The item for x-default is the one that counts. Without one, the item that says what the
                    // document information said is the one that is meant, and not the first, which may be a
                    // translation. An item for another language that has the same text follows it.
                    string? before = alternatives.FirstOrDefault(IsDefaultLanguage)?.Text ?? old;
                    if (before != null && alternatives.Any(item => item.Text == before))
                    {
                        foreach (var item in alternatives)
                            if (item.Text == before) SetText(item, value); else Remove(item);
                        return;
                    }
                    // No item says it: the property is written anew.
                }
                if (form == Form.OrderedList && Items(element, "Seq") is { Count: 1 } single) { SetText(single[0], value); return; }
            }

            // Written in some other way: the property is written anew in the form XMP gives it. Its start tag
            // keeps its name and the namespaces it declares.
            var sb = new StringBuilder("<").Append(element.Name);
            foreach (var a in element.Attributes)
                if (a.IsDeclaration) sb.Append(' ').Append(_s, a.NameStart, a.End - a.NameStart);
            sb.Append('>').Append(Content(form, RdfPrefix(element), value)).Append("</").Append(element.Name).Append('>');
            Replace(element.Start, element.End, sb.ToString());
        }

        /// <summary>A prefix that stands for the namespace at this element, or null when none does.</summary>
        private static string? PrefixFor(Node scope, string ns)
        {
            for (var n = scope; n != null; n = n.Parent)
            {
                if (n.Declared is null) continue;
                foreach (var (prefix, declared) in n.Declared)
                    if (declared == ns && prefix.Length > 0 && Lookup(scope, prefix) == ns) return prefix;
            }
            return null;
        }

        // The prefix for rdf:Alt, rdf:Seq and rdf:li. Empty when the packet makes RDF its default namespace.
        private static string RdfPrefix(Node scope) => PrefixFor(scope, RdfNamespace) ?? (Lookup(scope, "") == RdfNamespace ? "" : "rdf");

        private static string NewElement(Node scope, Property property, string value)
        {
            string declaration = "";
            string? prefix = PrefixFor(scope, property.Namespace);
            if (prefix is null)
            {
                // The packet has no prefix for this namespace here: the new element declares one that is free.
                prefix = property.Prefix;
                for (int n = 1; Lookup(scope, prefix) != null; n++) prefix = property.Prefix + n.ToString(CultureInfo.InvariantCulture);
                declaration = " xmlns:" + prefix + "=\"" + EscapeAttribute(property.Namespace, '"') + "\"";
            }
            string name = prefix + ":" + property.Name;
            return "<" + name + declaration + ">" + Content(property.Form, RdfPrefix(scope), value) + "</" + name + ">";
        }

        private void Add(Property property, string value)
        {
            // Where the packet keeps the properties of this namespace, or else where it has a prefix for it.
            var into = _descriptions.Find(d => d.Children.Any(c => c.Namespace == property.Namespace)
                                               || d.Attributes.Any(a => !a.IsDeclaration && a.Namespace == property.Namespace))
                ?? _descriptions.Find(d => PrefixFor(d, property.Namespace) != null)
                ?? (_descriptions.Count > 0 ? _descriptions[0] : null);
            if (into is null) { _withoutDescription.Add((property, value)); return; }
            string element = NewElement(into, property, value);
            int known = _additions.FindIndex(a => ReferenceEquals(a.Into, into));
            if (known >= 0) _additions[known].Elements.Add(element);
            else _additions.Add((into, new List<string> { element }));
        }

        // The spaces and tabs that an element is indented with, or null when it does not start its line.
        private string? IndentBefore(int at)
        {
            int start = at;
            while (start > 0 && _s[start - 1] is ' ' or '\t') start--;
            return start == 0 || _s[start - 1] is '\n' or '\r' ? _s[start..at] : null;
        }

        private void AddChildren(Node into, List<string> elements)
        {
            var sb = new StringBuilder();
            if (into.Children.Count > 0)
            {
                // After the last child, each on a line of its own that is indented like that child's.
                var last = into.Children[^1];
                string? indent = IndentBefore(last.Start);
                foreach (string element in elements)
                {
                    if (indent != null) sb.Append(_lineEnd).Append(indent);
                    sb.Append(element);
                }
                Replace(last.End, last.End, sb.ToString());
                return;
            }
            string? own = IndentBefore(into.Start);
            foreach (string element in elements)
            {
                if (own != null) sb.Append(_lineEnd).Append(own).Append("  ");
                sb.Append(element);
            }
            if (!into.EmptyTag) { Replace(into.ContentStart, into.ContentStart, sb.ToString()); return; }
            // <rdf:Description ... /> has to be opened up to take an element.
            if (own != null) sb.Append(_lineEnd).Append(own);
            Replace(into.End - 2, into.End, ">" + sb + "</" + into.Name + ">");
        }

        public string Apply()
        {
            foreach (var (into, elements) in _additions) AddChildren(into, elements);
            if (_withoutDescription.Count > 0)
            {
                // rdf:RDF with no rdf:Description in it: it gets one for what is to be added.
                if (_rdf.Prefix.Length == 0) throw new XmlException("RDF without a prefix and without a description.");
                var sb = new StringBuilder("<").Append(_rdf.Prefix).Append(":Description ").Append(_rdf.Prefix).Append(":about=\"\">");
                foreach (var (property, value) in _withoutDescription) sb.Append(NewElement(_rdf, property, value));
                sb.Append("</").Append(_rdf.Prefix).Append(":Description>");
                AddChildren(_rdf, new List<string> { sb.ToString() });
            }

            // From the start of the text to its end. Where something is put in at the place where a replacement
            // starts, it comes first.
            _edits.Sort((a, b) => a.Start != b.Start ? a.Start.CompareTo(b.Start) : a.End.CompareTo(b.End));
            var result = new StringBuilder(_s.Length + 256);
            int at = 0;
            foreach (var (start, end, text) in _edits)
            {
                if (start < at) throw new XmlException("Two changes to the same part of the packet.");
                result.Append(_s, at, start - at).Append(text);
                at = end;
            }
            return result.Append(_s, at, _s.Length - at).ToString();
        }
    }
}
