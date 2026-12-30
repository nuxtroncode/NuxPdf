using System.Runtime.CompilerServices;
using System.Text;
using System.Xml;
using static NuxPdf.PdfWarningLog;

namespace NuxPdf.Imaging.Vector;

/// <summary>An element of an SVG file, or a piece of text between elements ("#text").</summary>
internal sealed class SvgElement(string name)
{
    private Dictionary<string, string>? _attributes;
    private List<SvgElement>? _children;

    public readonly string Name = name;
    public string Text = "";
    /// <summary>What stands in it, in characters: what looking at it once costs.</summary>
    public int Weight = 20;
    public SvgElement? Parent { get; private set; }
    public IReadOnlyList<SvgElement> Children => _children ?? (IReadOnlyList<SvgElement>)[];
    public IEnumerable<KeyValuePair<string, string>> Attributes => _attributes ?? [];
    public string? this[string attribute] => _attributes?.GetValueOrDefault(attribute);
    /// <summary>What it names with href, as SVG 2 has it, or xlink:href.</summary>
    public string? Reference => this["href"] ?? this["xlink:href"];

    /// <summary>All settings for it, of its own and of the style sheets, the strongest last: worked out once.</summary>
    public List<SvgSetting>? Settings;
    /// <summary>The picture of dots that it holds, or null for one that cannot be shown, once it was loaded.</summary>
    public (bool Known, PdfImage? Image, bool IsOneTooMany) Picture;

    public void Add(string attribute, string value)
    {
        (_attributes ??= new(StringComparer.Ordinal))[attribute] = value;
        // A picture is read once, however often it is shown.
        if (attribute is not ("href" or "xlink:href")) Weight += attribute.Length + value.Length;
    }

    public void Add(SvgElement child)
    {
        (_children ??= []).Add(child);
        child.Parent = this;
        Weight += 4 + child.Text.Length;
    }
}

/// <summary>Reads the XML of an SVG file, and its style sheets, within limits. Nothing outside the file is asked for.</summary>
internal sealed partial class SvgFile
{
    // The largest map or drawing that was thought of has a tenth of these.
    internal const int MostBytes = 16 * 1024 * 1024, MostElements = 200_000, MostDepth = 100, MostRules = 5000;
    /// <summary>
    /// How many characters are looked at. Reading each once takes no more than <see cref="MostBytes"/>, but an element can be used again and again, and a rule can
    /// be for every element: without this a small file could be made that keeps a program busy for hours.
    /// </summary>
    private const int MostRead = 40_000_000;
    private const int MostClasses = 50;

    private static readonly UTF8Encoding Utf8 = new(false);

    public SvgElement Root { get; }
    private readonly Dictionary<string, SvgElement> _ids = new(StringComparer.Ordinal);
    private int _count;
    private long _read;

    /// <summary>Whether a file begins as SVG does: as XML, with the element svg near its start. A comment of a program may stand in front of it.</summary>
    public static bool IsSvg(ReadOnlySpan<byte> data)
    {
        // A picture of dots is known by its first byte: a mark for the way letters are written, or a blank or <, is none of its.
        if (data.IsEmpty || data[0] is not (0xEF or 0xFE or 0xFF or (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n' or (byte)'<')) return false;
        string start = StartOf(data);
        if (HasSvg(start)) return true;
        if (!start.StartsWith('<')) return false;
        // A long comment can stand in front, such as a license.
        return BehindComments(ref data) && HasSvg(StartOf(data));

        static bool HasSvg(string start) => start.StartsWith('<') && (start.Contains("<svg", StringComparison.Ordinal) || start.Contains(":svg", StringComparison.Ordinal));
    }

    /// <summary>Whether a file can still turn out to be one when more of it is read.</summary>
    public static bool MayBeSvg(ReadOnlySpan<byte> data) => StartOf(data) is "" or ['<', ..] && (!BehindComments(ref data) || data.Length < Start);

    /// <summary>Goes behind the comments and instructions that a file begins with. False when one does not end.</summary>
    private static bool BehindComments(ref ReadOnlySpan<byte> data)
    {
        if (EncodingOf(data) is var encoding && encoding != Utf8) data = Encoding.UTF8.GetBytes(encoding.GetString(data[..Math.Min(data.Length, MostBytes)]));
        while (true)
        {
            data = data.TrimStart("\uFEFF \t\r\n"u8);
            var end = data.StartsWith("<!--"u8) ? "-->"u8 : data.StartsWith("<?"u8) ? "?>"u8 : default;
            if (end.IsEmpty) return true;
            int at = data.IndexOf(end);
            if (at < 0) return false;
            data = data[(at + end.Length)..];
        }
    }

    private const int Start = 4096;

    private static string StartOf(ReadOnlySpan<byte> data)
    {
        data = data[..Math.Min(data.Length, Start)];
        return EncodingOf(data).GetString(data).TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
    }

    private static Encoding EncodingOf(ReadOnlySpan<byte> data) =>
        data.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE]) ? Encoding.Unicode : data.StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF]) ? Encoding.BigEndianUnicode : Utf8;

    /// <exception cref="PdfNotSupportedException">The file is no SVG picture, is damaged or is beyond a limit.</exception>
    public SvgFile(byte[] data)
    {
        if (data.Length > MostBytes) throw new PdfNotSupportedException(Say($"The SVG picture is more than {MostBytes:N0} bytes long, which is more than NuxPdf takes. Simplify it in a drawing program, or save it as PNG."));
        // A document type is passed over and not read: older drawing programs write one. What it declares is not there then.
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null, IgnoreComments = true };
        SvgElement? root = null;
        var open = new Stack<SvgElement>();
        var sheets = new List<SvgElement>();
        try
        {
            using var reader = XmlReader.Create(new MemoryStream(data, writable: false), settings);
            while (reader.Read())
            {
                switch (reader.NodeType)
                {
                    case XmlNodeType.ProcessingInstruction:
                        if (reader.Name == "xml-stylesheet") RulesLeftOut.Add("a style sheet in another file (xml-stylesheet)");
                        break;
                    case XmlNodeType.Element:
                    {
                        if (reader.Depth >= MostDepth) throw new PdfNotSupportedException(Say($"The SVG picture has more than {MostDepth} elements inside one another, which is more than NuxPdf takes. Take groups out of one another in a drawing program."));
                        // Elements of other kinds, which drawing programs keep their notes in, are none that is drawn.
                        bool own = reader.NamespaceURI is "" or "http://www.w3.org/2000/svg", empty = reader.IsEmptyElement;
                        var element = One(own ? reader.LocalName : "#other");
                        while (own && reader.MoveToNextAttribute())
                        {
                            string? before = reader.NamespaceURI switch { "" => "", "http://www.w3.org/1999/xlink" => "xlink:", "http://www.w3.org/XML/1998/namespace" => "xml:", _ => null };
                            if (before is not null) element.Add(before.Length == 0 ? reader.LocalName : before + reader.LocalName, reader.Value);
                        }
                        if (root is null) root = element;
                        else open.Peek().Add(element);
                        if (element["style"] is { } looks && looks.Contains("--", StringComparison.Ordinal)) NoteVariables(looks);
                        if (element["id"] is { } id) _ids.TryAdd(id, element);
                        if (element.Name == "style") sheets.Add(element);
                        if (!empty) open.Push(element);
                        break;
                    }
                    case XmlNodeType.EndElement: open.Pop(); break;
                    case XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.SignificantWhitespace or XmlNodeType.Whitespace:
                        if (open.TryPeek(out var holder) && holder.Name is "text" or "tspan" or "a" or "style")
                        {
                            var text = One("#text");
                            text.Text = reader.Value;
                            holder!.Add(text);
                        }
                        break;
                }
            }
        }
        catch (XmlException e)
        {
            // A web page is mostly no XML, and its first mistake says nothing of what is wrong here.
            if (root is not (null or { Name: "svg" }) || root is null && StartOf(data).Contains("<html", StringComparison.OrdinalIgnoreCase)) throw NotSvg();
            // The words of the exception can be those of its resource only, in a program that was trimmed so.
            bool entity = e.Message.Contains("undeclared", StringComparison.OrdinalIgnoreCase) && e.Message.Contains("entity", StringComparison.OrdinalIgnoreCase);
            string why = e.Message.Length > 300 ? e.Message[..300] + "..." : e.Message;
            throw new PdfNotSupportedException(entity
                ? "The SVG picture uses an entity, a short name such as &ns_svg; for a longer text. Entities can be made to use up memory, so NuxPdf does not read them. Save the picture anew as plain SVG, without the data of the drawing program."
                : "The SVG picture cannot be read, because it is not the XML that it should be: " + why, e);
        }
        if (root is not { Name: "svg" }) throw NotSvg();
        Root = root;
        foreach (var sheet in sheets)
        {
            if (sheet["type"]?.Trim() is { Length: > 0 } type && !type.Equals("text/css", StringComparison.OrdinalIgnoreCase)) continue;
            string css = WithoutComments(string.Concat(sheet.Children.Select(child => child.Text)));
            NoteVariables(css);
            // The attribute for the kind of screen is as a rule around all of it.
            ReadSheet(sheet["media"] is { } media ? $"@media {media}{{{css}}}" : css);
        }

        PdfNotSupportedException NotSvg() => new(StartOf(data).Contains("<html", StringComparison.OrdinalIgnoreCase)
            ? "This is not an SVG picture: it is a web page (HTML). If there is one in it, save that as a file of its own."
            : "This is not an SVG picture: it is XML, and its first element is not svg.");

        SvgElement One(string name) => ++_count <= MostElements ? new(name)
            : throw new PdfNotSupportedException(Say($"The SVG picture has more than {MostElements:N0} elements and pieces of text, which is more than NuxPdf takes. Simplify it in a drawing program, or save it as PNG."));
    }

    /// <summary>The element that "#name" stands for, or null.</summary>
    public SvgElement? Find(string? reference) => reference is ['#', .. var id] ? _ids.GetValueOrDefault(id) : null;

    /// <summary>
    /// Called wherever something is in itself again. A program that has no stack left ends without a word, and threads can have a small one: there the picture is read
    /// anew on a thread of its own (<see cref="SvgReader.Read(byte[], PdfImageOptions)"/>).
    /// </summary>
    /// <exception cref="NoRoomException">The thread has too little stack left.</exception>
    public static void HasRoom()
    {
        if (!RuntimeHelpers.TryEnsureSufficientExecutionStack()) throw new NoRoomException();
    }

    /// <summary>It says nothing of the picture: how much stack is left depends on the thread, and on how .NET has compiled the code by then.</summary>
    internal sealed class NoRoomException : Exception
    {
        /// <summary>For a program that cannot have another thread, as in a browser.</summary>
        public PdfNotSupportedException ForTheCaller() => new("The SVG picture needs more room on the stack than the thread that NuxPdf runs on has left. Load it on a thread with a larger stack, such as new Thread(work, maxStackSize: 1024 * 1024), or take groups out of one another in a drawing program.");
    }

    /// <summary>Called before something is gone through that can be gone through again.</summary>
    public void Spend(long characters)
    {
        if ((_read += characters) > MostRead)
            throw new PdfNotSupportedException("The SVG picture is far more work than it looks: parts of it are used again and again, or many rules of its style sheet are for many elements. That is more than NuxPdf takes. Simplify it in a drawing program, or save it as PNG.");
    }
}
