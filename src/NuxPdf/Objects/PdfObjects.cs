using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using NuxPdf.IO;

namespace NuxPdf.Objects;

/// <summary>
/// What the compiler says to a program that uses the low-level objects of a PDF, which can change in any version. The
/// attribute stands on each public type here and on each public property elsewhere that gives one: the compiler does
/// not look at the type of a property, so <c>var trailer = pdf.Trailer;</c> would pass unnoticed.
/// </summary>
internal static class LowLevel
{
    public const string Id = "NUXPDF001";
    public const string Message = "The low-level objects of a PDF can change in any version of NuxPdf.";
}

/// <summary>Base class of all low-level PDF objects.</summary>
/// <remarks>
/// The low-level objects can change in any version of NuxPdf, also after version 1. So a program that names one of
/// these types, or uses a property that gives one, such as <see cref="PdfDocument.Trailer"/>, gets the compiler error
/// <c>NUXPDF001</c> there until it turns it off, with <c>#pragma warning disable NUXPDF001</c> above that code. Everything else in NuxPdf works without them.
/// </remarks>
[Experimental(LowLevel.Id, Message = LowLevel.Message)]
public abstract class PdfObject
{
    private protected PdfObject() { }

    internal abstract void Write(PdfOutput o);

    /// <summary>
    /// How many references <see cref="Resolve"/> follows one after the other: the one it is called on, and then
    /// objects that are each only a reference to another object. Real files have none of those, or one.
    /// </summary>
    internal const int LongestChain = 64;

    /// <summary>
    /// How deep arrays and dictionaries may be in one another without a reference between them, what they hold
    /// counted too. Nothing deeper is read from a file, and nothing deeper is written or copied: an object that
    /// holds itself would otherwise use up the stack, which ends the process and cannot be caught.
    /// </summary>
    internal const int MaxNesting = 200;

    /// <summary>Follows indirect references until a direct object is reached.</summary>
    /// <remarks>
    /// An object of a file can be nothing but a reference to another object. <see cref="Resolve"/> follows 64
    /// references one after the other: the one it is called on, and 63 such objects. Where an object of a file
    /// that was opened is the first of 64 such objects or more, or of some that lead round in a circle, it is
    /// treated as null and <see cref="PdfDocument.Warnings"/> says so, or <see cref="PdfFormatException"/> is thrown
    /// when the file was opened with <see cref="PdfOpenOptions.Strict"/>.
    /// </remarks>
    public PdfObject Resolve()
    {
        var x = this;
        for (int guard = 0; x is PdfRef r && guard < LongestChain; guard++) x = r.Value;
        // Still a reference: there is no object at the end, or it is too far away. The file says which, and how.
        return x is PdfRef && this is PdfRef { File: { } file } start ? file.EndOfChain(start) : x;
    }
}

/// <summary>
/// The null of the PDF format. An entry of a dictionary that holds it counts as missing and is not written.
/// </summary>
[Experimental(LowLevel.Id, Message = LowLevel.Message)]
public sealed class PdfNull : PdfObject
{
    /// <summary>The one object of this type.</summary>
    public static readonly PdfNull Instance = new();
    private PdfNull() { }
    internal override void Write(PdfOutput o) => o.Ascii("null");
}

/// <summary>True or false in a PDF file.</summary>
[Experimental(LowLevel.Id, Message = LowLevel.Message)]
public sealed class PdfBool : PdfObject
{
    /// <summary>
    /// The object for true, <c>PdfBool.True</c>, and the object for false, <c>PdfBool.False</c>. There are no others.
    /// </summary>
    public static readonly PdfBool True = new(true), False = new(false);
    /// <summary>The value as a <see cref="bool"/>.</summary>
    public bool Value { get; }
    private PdfBool(bool v) => Value = v;
    /// <summary>Gives <see cref="True"/> or <see cref="False"/>, whichever stands for the value.</summary>
    public static PdfBool Of(bool value) => value ? True : False;
    internal override void Write(PdfOutput o) => o.Ascii(Value ? "true" : "false");
}

/// <summary>A number in a PDF file, whole or with decimals. Most lengths in a file are in points.</summary>
[Experimental(LowLevel.Id, Message = LowLevel.Message)]
public sealed class PdfNumber : PdfObject
{
    // The whole number, or the bits of the one with decimals: a file can have a million numbers, so there is one field for both.
    private readonly long _held;
    /// <summary>
    /// The number. A <see cref="double"/> does not have room for every whole number beyond 2 to the power of 53, so
    /// such a one can lose its last digits here. <see cref="AsLong"/> has them all, and so has the file that is saved.
    /// </summary>
    public double Value => IsInteger ? _held : BitConverter.Int64BitsToDouble(_held);
    /// <summary>
    /// Whether the number is written without decimals: true for one made from a <see cref="long"/> or an
    /// <see cref="int"/>, and false for one made from a <see cref="double"/>, 5.0 included.
    /// </summary>
    public bool IsInteger { get; }
    /// <summary>Makes a whole number.</summary>
    public PdfNumber(long value) { _held = value; IsInteger = true; }
    /// <summary>
    /// Makes a number that may have decimals, of which 12 are written. One that is not a number (NaN) or infinite is
    /// written as 0, and one beyond 3.403E+38 either way, the largest that a PDF can hold, as about that.
    /// </summary>
    public PdfNumber(double value) { _held = BitConverter.DoubleToInt64Bits(value); IsInteger = false; }
    /// <summary>
    /// The number rounded to a whole one; a half goes to the even neighbor, so 2.5 gives 2 and 3.5 gives 4.
    /// One made from a whole number is that number.
    /// </summary>
    public long AsLong => IsInteger ? _held : (long)Math.Round(Value);

    /// <summary>
    /// The largest real number that a PDF may hold, either way (ISO 32000-1, annex C, which gives it in four
    /// digits). A number of a file up to this is read as it is.
    /// </summary>
    internal const double LargestReal = 3.403e38;
    /// <summary>
    /// What a number of a file beyond <see cref="LargestReal"/> is read as: the largest that a 32-bit float holds,
    /// 340282346638528859811704183484516925440, which every program reads.
    /// </summary>
    internal const double LargestFloat = float.MaxValue;
    /// <summary>
    /// The number rounded as by <see cref="AsLong"/>. One too large for an <see cref="int"/> gives the largest there
    /// is, or the smallest for a negative one.
    /// </summary>
    public int AsInt => (int)Math.Round(Value);
    // Objects keep (almost) full precision: values read from existing files, such as shading
    // function coefficients, must survive a rewrite unchanged.
    internal override void Write(PdfOutput o) => o.Ascii(IsInteger ? AsLong.ToString(CultureInfo.InvariantCulture) : Precise(Value));

    private static string Precise(double v)
    {
        if (double.IsNaN(v) || double.IsInfinity(v)) v = 0;
        // What the reader reads for a number that no PDF can hold is written for it.
        if (Math.Abs(v) > LargestReal) v = Math.CopySign(LargestFloat, v);
        // From 2 to the power of 63 on, a number without a decimal point is a whole number of more digits than
        // the 64 bits hold that programs keep one in, and they say so. With the point it is a real number, as it
        // was read. Every digit is written, so that it is read back as the number it is.
        if (Math.Abs(v) >= 9223372036854775808d) return ((System.Numerics.BigInteger)v).ToString(CultureInfo.InvariantCulture) + ".0";
        var s = v.ToString("0.############", CultureInfo.InvariantCulture);
        return s == "-0" ? "0" : s;
    }

    /// <summary>Compact formatting for generated page content, where 1/10000 pt is plenty.</summary>

    internal static string Format(double v)
    {
        if (double.IsNaN(v) || double.IsInfinity(v)) v = 0;
        var s = Math.Round(v, 4).ToString("0.####", CultureInfo.InvariantCulture);
        return s == "-0" ? "0" : s;
    }
}

/// <summary>
/// A name in a PDF file, such as /Type or /Page: a word the format gives a meaning. Text for people is a
/// <see cref="PdfString"/>.
/// </summary>
[Experimental(LowLevel.Id, Message = LowLevel.Message)]
public sealed class PdfName : PdfObject
{
    /// <summary>The name, without its leading slash.</summary>
    /// <remarks>
    /// A name read from a file is decoded as UTF-8. A byte that is not UTF-8, which names from older producers
    /// and from Chinese, Japanese and Korean ones can hold, is kept as one character in the range U+DC80 to
    /// U+DCFF, so that the name is written back with the bytes it had. Such a name is for comparing and for
    /// writing back, not for showing to a person.
    /// </remarks>
    public string Value { get; }
    /// <summary>Makes a name.</summary>
    /// <param name="value">The name without its slash: "Page" for /Page. Characters that need it are escaped when the
    /// name is written.</param>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is null.</exception>
    public PdfName(string value) => Value = value ?? throw new ArgumentNullException(nameof(value));
    /// <summary>
    /// The name with its slash in front, for a message or a log. Characters are not escaped as they are in a file.
    /// </summary>
    public override string ToString() => "/" + Value;

    internal override void Write(PdfOutput o) => WriteName(o, Value);

    internal static void WriteName(PdfOutput o, string value)
    {
        // Nearly every name is plain ASCII letters and digits; write those without building an escaped copy.
        bool plain = value.Length <= 127;
        for (int i = 0; plain && i < value.Length; i++)
        {
            char c = value[i];
            plain = c > 32 && c < 127 && c is not ('(' or ')' or '<' or '>' or '[' or ']' or '{' or '}' or '/' or '%' or '#');
        }
        if (plain)
        {
            Span<byte> buf = stackalloc byte[value.Length + 1];
            buf[0] = (byte)'/';
            for (int i = 0; i < value.Length; i++) buf[i + 1] = (byte)value[i];
            o.Bytes(buf);
            return;
        }
        o.Ascii(Token(value));
    }

    /// <summary>
    /// A name as it is written in a file or in page content: the slash, then its bytes, with every byte that is
    /// not a plain printable character written as #xx. The result is ASCII, so it can go into page content that
    /// is built as text. A name written this way is the same name as one written with the bytes themselves.
    /// </summary>
    internal static string Token(string value)
    {
        var sb = new StringBuilder("/", value.Length + 1);
        foreach (byte b in NameText.Encode(value))
        {
            bool regular = b > 32 && b < 127 && "()<>[]{}/%#".IndexOf((char)b) < 0;
            if (regular) sb.Append((char)b); else sb.Append('#').Append(b.ToString("X2"));
        }
        return sb.ToString();
    }
}

/// <summary>
/// A string in a PDF file: a text, such as a title, or bytes, such as a file identifier. <see cref="FromText"/> makes
/// one from a text and <see cref="ToText"/> reads it.
/// </summary>
[Experimental(LowLevel.Id, Message = LowLevel.Message)]
public sealed class PdfString : PdfObject
{
    /// <summary>
    /// The bytes of the string. For a string read from a file these are the bytes the file has, and they are
    /// written back as they are when the string is not replaced.
    /// </summary>
    public byte[] Bytes { get; }
    /// <summary>
    /// Whether the string is written in hexadecimal, as &lt;48656C6C6F&gt;. When false it is written as (Hello),
    /// unless it has bytes that are not printable ASCII.
    /// </summary>
    public bool Hex { get; }
    /// <summary>
    /// Makes a string of bytes, which are not copied. For a text use <see cref="FromText"/>, which picks the
    /// encoding.
    /// </summary>
    /// <param name="bytes">The bytes of the string.</param>
    /// <param name="hex">Whether to write it in hexadecimal; see <see cref="Hex"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="bytes"/> is null.</exception>
    public PdfString(byte[] bytes, bool hex = false) { Bytes = bytes ?? throw new ArgumentNullException(nameof(bytes)); Hex = hex; }

    /// <summary>Creates a PDF "text string" (document info, form values, etc.).</summary>
    /// <remarks>
    /// Text that has the same codes in PDFDocEncoding and in Latin-1 is written one byte for each character: tab,
    /// line feed, carriage return, U+0020 to U+007E and U+00A1 to U+00FF without the soft hyphen. Any other text is
    /// written as UTF-16BE with its mark.
    /// </remarks>
    public static PdfString FromText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var bytes = TextString.Encode(text, out bool utf16);
        return new PdfString(bytes, hex: utf16);
    }

    /// <summary>The text of a text string: a title, a field name or value, the text of a bookmark or an annotation.</summary>
    /// <remarks>
    /// <para>A string that starts with the mark FE FF is read as UTF-16BE and one that starts with EF BB BF as
    /// UTF-8. Any other string is read as PDFDocEncoding, which has dashes, the bullet, curly quotes, the euro sign
    /// and other characters where Latin-1 has control characters. A byte that PDFDocEncoding leaves undefined
    /// (0x7F, 0x9F, 0xAD and most control codes) is read as the character with the same number.</para>
    /// <para>In UTF-16, a surrogate without its partner is read as U+FFFD, a last byte without its pair is left
    /// out, and a language escape (U+001B, a language code, U+001B) is left out: it is not part of the text.
    /// A string that starts with FF FE is read as UTF-16 with the low byte first.</para>
    /// <para>Do not call this for a string that is not text, such as a file identifier or a destination name:
    /// use <see cref="Bytes"/> for those.</para>
    /// </remarks>
    public string ToText() => TextString.Decode(Bytes);

    internal override void Write(PdfOutput o)
    {
        if (o.Encrypting && o.EncryptString(Bytes) is { } encrypted) { o.Ascii("<" + Convert.ToHexString(encrypted) + ">"); return; }
        bool hex = Hex;
        if (!hex) foreach (byte b in Bytes) if (b < 32 || b > 126) { hex = true; break; }
        if (hex) { o.Ascii("<" + Convert.ToHexString(Bytes) + ">"); return; }
        var sb = new StringBuilder("(");
        foreach (byte b in Bytes)
        {
            if (b is (byte)'(' or (byte)')' or (byte)'\\') sb.Append('\\');
            sb.Append((char)b);
        }
        o.Ascii(sb.Append(')').ToString());
    }
}

/// <summary>
/// A list of objects in a PDF file. The indexer follows references to the objects they stand for; <see cref="Items"/>
/// and a foreach give the references themselves.
/// </summary>
[Experimental(LowLevel.Id, Message = LowLevel.Message)]
public sealed class PdfArray : PdfObject, IEnumerable<PdfObject>
{
    /// <summary>
    /// The entries as they are in the file, references not followed. Change the array through this list.
    /// </summary>
    public List<PdfObject> Items { get; } = new();
    /// <summary>Makes an empty array.</summary>
    public PdfArray() { }
    /// <summary>Makes an array of these objects, in their order.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="items"/> or one of the objects is null. <see cref="PdfNull.Instance"/> is the null of a PDF.</exception>
    public PdfArray(IEnumerable<PdfObject> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        Items.AddRange(items);
        for (int i = 0; i < Items.Count; i++)
            if (Items[i] is null) throw new ArgumentNullException(nameof(items), string.Create(CultureInfo.InvariantCulture, $"Object {i + 1} of the array is null. {UsePdfNull}"));
    }
    /// <summary>For a null where an object has to be: what to give for the null that a PDF knows.</summary>
    internal const string UsePdfNull = $"For the null of a PDF, give {nameof(PdfNull)}.{nameof(PdfNull.Instance)}.";

    /// <summary>Makes an array of numbers, such as a rectangle: <c>new PdfArray(0, 0, 612, 792)</c>.</summary>
    public PdfArray(params double[] numbers)
    {
        ArgumentNullException.ThrowIfNull(numbers);
        foreach (var n in numbers) Items.Add(new PdfNumber(n));
    }
    /// <summary>How many entries the array has.</summary>
    public int Count => Items.Count;
    /// <summary>The entry at an index, counted from 0, with a reference followed to its object.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The array has no entry at the index.</exception>
    public PdfObject this[int index] => Items[index]?.Resolve() ?? PdfNull.Instance;   // a null that a program put into the list is refused when it is saved
    /// <summary>
    /// Adds an object at the end. Add a <see cref="PdfRef"/> for an object that other places refer to as well.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="item"/> is null. <see cref="PdfNull.Instance"/> is the null of a PDF.</exception>
    public void Add(PdfObject item) => Items.Add(item ?? throw new ArgumentNullException(nameof(item), $"The object to add is null. {UsePdfNull}"));
    /// <summary>The number at an index, counted from 0, or 0 when the entry there is not a number.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The array has no entry at the index.</exception>
    public double Number(int index) => this[index] is PdfNumber n ? n.Value : 0;
    /// <summary>
    /// Goes through the entries as they are in the file: a reference is given as a <see cref="PdfRef"/>, and
    /// <see cref="PdfObject.Resolve"/> follows it.
    /// </summary>
    public IEnumerator<PdfObject> GetEnumerator() => Items.GetEnumerator();
    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => Items.GetEnumerator();

    internal override void Write(PdfOutput o)
    {
        o.Enter(this, Items.Count);
        o.Ascii("[");
        for (int i = 0; i < Items.Count; i++) { if (i > 0) o.Ascii(" "); (Items[i] ?? throw o.NullAt($"Object {i + 1} of an array")).Write(o); }
        o.Ascii("]");
        o.Leave();
    }
}

/// <summary>
/// A set of entries in a PDF file, each a name with an object: what pages, fonts and most other things in a file are
/// made of. Names are given without their slash, and upper and lower case differ.
/// </summary>
[Experimental(LowLevel.Id, Message = LowLevel.Message)]
public sealed class PdfDictionary : PdfObject
{
    /// <summary>The entries as they are in the file, references not followed.</summary>
    public Dictionary<string, PdfObject> Entries { get; } = new(StringComparer.Ordinal);
    /// <summary>Makes an empty dictionary.</summary>
    public PdfDictionary() { }
    /// <summary>
    /// Makes a dictionary with the entries of another. The objects in them are shared, not copied; adding or removing
    /// an entry of one leaves the other as it is.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="copyFrom"/> is null.</exception>
    public PdfDictionary(PdfDictionary copyFrom) { ArgumentNullException.ThrowIfNull(copyFrom); foreach (var kv in copyFrom.Entries) Entries[kv.Key] = kv.Value; }

    /// <summary>Gets or sets the raw (unresolved) value. Setting null removes the key.</summary>
    public PdfObject? this[string key]
    {
        get => Entries.TryGetValue(key, out var v) ? v : null;
        set { if (value is null) Entries.Remove(key); else Entries[key] = value; }
    }

    /// <summary>
    /// Whether there is an entry of the name, also when it holds the PDF null, for which <see cref="Get"/> gives
    /// null.
    /// </summary>
    public bool ContainsKey(string key) => Entries.ContainsKey(key);
    /// <summary>Takes the entry out and returns whether there was one.</summary>
    public bool Remove(string key) => Entries.Remove(key);

    /// <summary>Gets the resolved value, or null when missing or PDF null.</summary>
    public PdfObject? Get(string key)
    {
        if (!Entries.TryGetValue(key, out var v) || v is null) return null;
        v = v.Resolve();
        return v is PdfNull ? null : v;
    }

    /// <summary>
    /// The dictionary in the entry, with a reference followed; for a stream, the dictionary of the stream. Null when
    /// the entry is missing or something else.
    /// </summary>
    public PdfDictionary? GetDict(string key) => Get(key) as PdfDictionary ?? (Get(key) as PdfStream)?.Dictionary;
    /// <summary>
    /// The array in the entry, with a reference followed, or null when the entry is missing or not an array.
    /// </summary>
    public PdfArray? GetArray(string key) => Get(key) as PdfArray;
    /// <summary>
    /// The name in the entry, without its slash, or null when the entry is missing or not a name. A string is read
    /// with <see cref="GetText"/>.
    /// </summary>
    public string? GetName(string key) => (Get(key) as PdfName)?.Value;
    /// <summary>The number in the entry, or null when the entry is missing or not a number.</summary>
    public double? GetNumber(string key) => (Get(key) as PdfNumber)?.Value;
    /// <summary>
    /// The number in the entry rounded to a whole one, as by <see cref="PdfNumber.AsInt"/>, or
    /// <paramref name="fallback"/> when the entry is missing or not a number.
    /// </summary>
    public int GetInt(string key, int fallback = 0) => Get(key) is PdfNumber n ? n.AsInt : fallback;
    /// <summary>
    /// The text of the string in the entry, decoded as <see cref="PdfString.ToText"/> does, or null when the entry is
    /// missing or not a string. A name is read with <see cref="GetName"/>.
    /// </summary>
    public string? GetText(string key) => (Get(key) as PdfString)?.ToText();

    /// <summary>
    /// Stores a name under the key: <c>Set("Type", "Page")</c> writes /Type /Page. For a text use
    /// <see cref="SetText"/>.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="key"/> or <paramref name="name"/> is null. <see cref="Remove"/> takes an entry out.</exception>
    public void Set(string key, string name) => Entries[key] = new PdfName(name ?? throw new ArgumentNullException(nameof(name)));
    /// <summary>Stores a whole number under the key, in place of what was there.</summary>
    public void Set(string key, long value) => Entries[key] = new PdfNumber(value);
    /// <summary>Stores a number that may have decimals under the key, in place of what was there.</summary>
    public void Set(string key, double value) => Entries[key] = new PdfNumber(value);

    /// <summary>Stores a text string under key. Null removes the key.</summary>
    /// <remarks>
    /// An entry that already holds this text is left as it is, so that a value read from a file keeps its bytes
    /// when it is set to what it already says.
    /// </remarks>
    public void SetText(string key, string? text)
    {
        if (text is null) { Entries.Remove(key); return; }
        if (Get(key) is PdfString held && held.ToText() == text) return;
        Entries[key] = PdfString.FromText(text);
    }

    /// <summary>Returns the dictionary stored under key (resolving references), creating it if missing.</summary>
    public PdfDictionary GetOrCreateDict(string key)
    {
        var d = GetDict(key);
        if (d is null) { d = new PdfDictionary(); Entries[key] = d; }
        return d;
    }

    internal override void Write(PdfOutput o)
    {
        o.Enter(this, Entries.Count);
        o.Ascii("<<");
        bool first = true;
        // The value of a signature is written as it is, also in a file that is encrypted.
        bool signature = o.Encrypting && Decryptor.IsSignature(this);
        foreach (var kv in Entries)
        {
            if (kv.Value is PdfNull) continue;
            if (kv.Value is null) throw o.NullAt("The entry " + PdfName.Token(kv.Key));
            if (!first) o.Ascii(" ");
            first = false;
            if (kv.Key is "ByteRange") o.MetByteRange(this);
            PdfName.WriteName(o, kv.Key);
            o.Ascii(" ");
            if (signature && kv.Key == "Contents")
            {
                o.InTheClear = true;
                try { kv.Value.Write(o); } finally { o.InTheClear = false; }
            }
            else kv.Value.Write(o);
        }
        o.Ascii(">>");
        o.Leave();
    }
}

/// <summary>A stream object: a dictionary plus (still encoded) data.</summary>
/// <remarks>
/// In a file a stream is always an object of its own that other objects refer to. A stream that is put into a
/// dictionary or an array itself, not through a <see cref="PdfRef"/>, is saved that way too: once, and every place that
/// holds it refers to it. The dictionary or array is not changed by that.
/// </remarks>
[Experimental(LowLevel.Id, Message = LowLevel.Message)]
public sealed class PdfStream : PdfObject
{
    /// <summary>
    /// The entries that describe the data, such as /Filter, which says how it is packed. /Length is set when the
    /// document is saved.
    /// </summary>
    public PdfDictionary Dictionary { get; }
    /// <summary>Data exactly as stored in the file, i.e. with the filters in /Filter still applied.</summary>
    /// <remarks>
    /// Memory that is not part of an array is copied when it is set, so that what a save checks is what it writes.
    /// An array is kept as it is, and is yours: do not change it while the document is being saved.
    /// </remarks>
    public ReadOnlyMemory<byte> RawData
    {
        get
        {
            if (_parts is { } parts) (_rawData, _parts) = (Filters.Joined(parts), null);
            return _rawData;
        }
        set => (_rawData, _parts) = (System.Runtime.InteropServices.MemoryMarshal.TryGetArray(value, out _) ? value : value.ToArray(), null);
    }
    private ReadOnlyMemory<byte> _rawData;

    // Data in parts that other streams have too, until somebody asks for it in one piece. A save writes it from the parts.
    private IReadOnlyList<Filters.Packed>? _parts;

    /// <summary>Makes a stream of parts that were packed before, which other streams can have as well.</summary>
    internal static PdfStream OfParts(PdfDictionary dict, IReadOnlyList<Filters.Packed> parts)
    {
        dict.Set("Filter", "FlateDecode");
        return new PdfStream(dict, ReadOnlyMemory<byte>.Empty) { _parts = parts };
    }

    /// <summary>Makes a stream from a dictionary and data that is packed already, as the /Filter of the dictionary says.</summary>
    /// <remarks>
    /// A stream made this way belongs to no file that was opened, so no file's
    /// <see cref="PdfOpenOptions.MaxDecodedSize"/> holds for it: <see cref="Decode"/> unpacks whatever the data
    /// unpacks to. The data is taken to be your own. Do not put compressed bytes from someone you do not know
    /// into such a stream and unpack them: a few kilobytes can unpack to gigabytes. Bytes that came in a PDF
    /// file are read with <see cref="PdfDocument.Open(byte[], PdfOpenOptions)"/>, which sets a limit.
    /// An array is not copied: see <see cref="RawData"/>.
    /// </remarks>
    public PdfStream(PdfDictionary dict, ReadOnlyMemory<byte> rawData)
    {
        ArgumentNullException.ThrowIfNull(dict);
        Dictionary = dict;
        RawData = rawData;
    }

    /// <summary>
    /// The file the stream was read from and the number it has there, for a stream that was read from a file.
    /// Damage that is found when its data is unpacked is reported to that file's document, and the file says
    /// how much the data may unpack to. A copy that an import made of the stream keeps both, and has
    /// <see cref="Home"/> as well. A stream that was made here has none.
    /// </summary>
    internal PdfReader? Origin { get; init; }
    internal int OriginNumber { get; init; }

    /// <summary>
    /// For a stream that was copied into another document with the pages it belongs to: where that document
    /// collects its warnings. Damage that is found in the copy later is listed there, unless the file it
    /// came from was opened strict: then it is thrown. Null for every other stream.
    /// </summary>
    internal PdfWarningLog? Home { get; init; }

    /// <summary>Creates a stream from unencoded bytes, optionally Flate-compressing them.</summary>
    /// <remarks>
    /// The stream belongs to no file that was opened, so <see cref="Decode"/> gives the bytes back whatever
    /// their number: no <see cref="PdfOpenOptions.MaxDecodedSize"/> holds for data you supplied yourself.
    /// Data that is compressed here is copied by that. Without <paramref name="compress"/> the array is kept as
    /// it is: do not change it until the document is saved.
    /// </remarks>
    public static PdfStream Create(byte[] data, bool compress = true, PdfDictionary? dict = null)
    {
        dict ??= new PdfDictionary();
        if (compress)
        {
            ArgumentNullException.ThrowIfNull(data);
            data = Filters.Deflate(data);
            dict.Set("Filter", "FlateDecode");
        }
        return new PdfStream(dict, data);
    }

    /// <summary>Returns the data with all filters removed.</summary>
    /// <remarks>
    /// <para>Data that is damaged, compressed data that is cut short for one, is unpacked as far as it goes. For a
    /// stream of a file that was opened, that adds a <see cref="PdfWarning"/> of the kind
    /// <see cref="PdfWarningKind.StreamNotDecoded"/> to <see cref="PdfDocument.Warnings"/>, or throws
    /// <see cref="PdfFormatException"/> when the file was opened with <see cref="PdfOpenOptions.Strict"/>. A
    /// stream that came into a document with imported pages keeps the mode of the file it came from: for a
    /// strict file this throws, and otherwise the warning goes to the document the stream is in now.</para>
    /// <para>The data of a stream that was read from a file may unpack to
    /// <see cref="PdfOpenOptions.MaxDecodedSize"/> bytes at the most, as that file was opened: 256 MB unless it
    /// was set. Unpacking stops there and <see cref="PdfFormatException"/> is thrown. The stream keeps that
    /// limit after its pages were imported into another document, and after its <see cref="RawData"/> was
    /// replaced.</para>
    /// <para>A stream that your program made, with <see cref="Create"/> or the constructor, has no such limit:
    /// its data is your own, and it is unpacked whatever it unpacks to. Only what one array holds bounds it,
    /// 2,147,483,591 bytes, and that cannot be raised. While it is unpacked, a stream takes about twice what it
    /// unpacks to.</para>
    /// </remarks>
    /// <exception cref="PdfFormatException">
    /// What the stream says about how it is packed cannot be right, or its data unpacks to more than
    /// <see cref="PdfOpenOptions.MaxDecodedSize"/> allows for the file it was read from, or to more than an
    /// array holds.
    /// </exception>
    /// <exception cref="PdfNotSupportedException">The data is packed in a way NuxPdf cannot unpack.</exception>
    public byte[] Decode() => Filters.Decode(this);

    internal override void Write(PdfOutput o)
    {
        // The format knows a stream only as an object of its own. One that a dictionary or an array holds itself, as
        // PdfDictionary.Get gives it, is referred to there and written by itself.
        if (o.Inside) { o.Ascii(o.NumberOf(this) + " 0 R"); return; }
        if (_parts is { } parts)
        {
            // What is encrypted is a copy in any case: it is put together for that alone.
            if (o.Encrypting) { new PdfStream(Dictionary, Filters.Joined(parts)).Write(o); return; }
            Dictionary.Set("Length", parts.Sum(part => (long)part.Data.Length) + 8);
            Dictionary.Write(o);
            o.Ascii("\nstream\n");
            foreach (byte[] piece in Filters.Pieces(parts)) o.Bytes(piece);
            o.Ascii("\nendstream");
            return;
        }
        var encrypted = o.Encrypting ? o.EncryptStream(this) : null;
        ReadOnlySpan<byte> data = encrypted is null ? RawData.Span : encrypted;
        Dictionary.Set("Length", (long)data.Length);
        // A stream that is left in the clear where the others are encrypted may have to say so itself.
        (o.Encrypting ? o.Encryptor!.DictionaryFor(this) : Dictionary).Write(o);
        o.Ascii("\nstream\n");
        o.Bytes(data);
        o.Ascii("\nendstream");
    }
}

/// <summary>An indirect object. References are identity based; object numbers are assigned when saving.</summary>
[Experimental(LowLevel.Id, Message = LowLevel.Message)]
public sealed class PdfRef : PdfObject
{
    private PdfObject? _value;
    private Func<PdfObject>? _loader;

    /// <summary>
    /// Makes an object that several places of a document can share: put this reference in each of them, and the
    /// object is written to the file once.
    /// </summary>
    public PdfRef(PdfObject value) => _value = value;
    internal PdfRef(Func<PdfObject> loader, int number = 0, PdfReader? file = null) { _loader = loader; Number = number; File = file; }

    /// <summary>The file the object is read from, for a reference the reader of a file made. Null for any other.</summary>
    internal PdfReader? File { get; }

    /// <summary>The number the object has in the file it is read from, or 0 for an object that was made here.</summary>
    internal int Number { get; }

    /// <summary>The object, or null while it was not read from its file. Asking for it reads nothing.</summary>
    internal PdfObject? AsRead => _value;

    /// <summary>For the copy of an object that is only a reference to another in the file it was imported from: it is written as that, not as the object it leads to.</summary>
    internal bool OnlyAReferenceInItsFile;

    /// <summary>
    /// For a reference the reader of a file made: the generation that the first reference the file wrote to
    /// the object gave, until the object is read, when the two are compared. <see cref="NotAsked"/> before
    /// any was read, <see cref="Loaded"/> once the object was.
    /// </summary>
    internal int Generation = NotAsked;
    internal const int NotAsked = -1, Loaded = -2;

    /// <summary>
    /// The object that is referred to. For an object of an opened file it is read from the file the first time.
    /// Setting it changes the object for every place that holds this reference.
    /// </summary>
    /// <exception cref="PdfFormatException">
    /// When it is read: the object is damaged and the file was opened with <see cref="PdfOpenOptions.Strict"/>, or it
    /// needs a stream that unpacks to more than <see cref="PdfOpenOptions.MaxDecodedSize"/> allows.
    /// </exception>
    /// <exception cref="PdfNotSupportedException">
    /// When it is read: the object is packed or protected in a way NuxPdf cannot read.
    /// </exception>
    public PdfObject Value
    {
        get
        {
            if (_value is { } known) return known;
            var l = _loader; _loader = null;
            _value = PdfNull.Instance; // guards against re-entrancy
            if (l is null) return PdfNull.Instance;
            // An object that could not be loaded does not turn into null: whoever asks for it again gets the
            // same exception again, so a document that failed once is not saved with a hole where the object
            // was.
            bool loaded = false;
            try
            {
                var value = l();
                _value = value;
                loaded = true;
                return value;
            }
            finally { if (!loaded) { _value = null; _loader = l; } }
        }
        set
        {
            if (File is not null) File.Replaced++;
            _value = value;
            _loader = null;
        }
    }

    /// <summary>
    /// For the reader of a file whose table turned out to be wrong: what the reference was resolved to by that
    /// table is let go, and the object is read again when it is asked for.
    /// </summary>
    internal void Forget(Func<PdfObject> loader)
    {
        _value = null;
        _loader = loader;
        Generation = NotAsked;
        _isFont = false;
    }

    /// <summary>The object is a font that NuxPdf makes when somebody asks for it, which is work.</summary>
    internal void IsMadeWhenAsked(Func<PdfObject> font)
    {
        Forget(font);
        _isFont = true;
    }

    private bool _isFont;

    /// <summary>Whether this is such a font and nobody asked for it yet. It leads to nothing but its own parts, so a walk through a document need not go into it.</summary>
    internal bool IsFontNotMadeYet => _isFont && _value is null;

    internal override void Write(PdfOutput o) => o.Ascii(o.NumberOf(this) + (o.GenerationOf(this) is var g and not 0 ? $" {g} R" : " 0 R"));
}
