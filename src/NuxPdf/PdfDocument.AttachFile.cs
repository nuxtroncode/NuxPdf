using NuxPdf.Objects;
using static NuxPdf.PdfWarningLog;

namespace NuxPdf;

/// <summary>What a file that is attached to a document is to the document: see <see cref="PdfDocument.AttachFile"/>.</summary>
public enum PdfAttachmentRelationship
{
    /// <summary>Nothing is said. The default.</summary>
    Unspecified,
    /// <summary>The document was made from the file, such as from a spreadsheet.</summary>
    Source,
    /// <summary>The file has the data behind something in the document, such as the numbers of a table.</summary>
    Data,
    /// <summary>The file says the same as the document in another form, such as the XML of an electronic invoice.</summary>
    Alternative,
    /// <summary>The file adds something to the document.</summary>
    Supplement,
}

public sealed partial class PdfDocument
{
    // The attached files by name, as AttachFile left them: the array of names and files in turn, in the order of the names, and the names in it.
    private (PdfDictionary Tree, PdfArray Pairs, int Count, HashSet<string> Names)? _attached;

    /// <summary>
    /// Attaches a file to the document as a whole. Viewers list it among the attachments, where it can be saved. A document that was
    /// opened keeps the files it has.
    /// </summary>
    /// <param name="name">The name of the file, with its ending and without a folder: <c>factur-x.xml</c>.</param>
    /// <param name="data">What the file holds. It is copied.</param>
    /// <param name="mediaType">What kind of file it is, such as <c>text/xml</c>, <c>text/csv</c> or <c>application/pdf</c>.</param>
    /// <param name="relationship">What the file is to the document.</param>
    /// <param name="description">What the file is, in words that a viewer shows. Null writes none.</param>
    /// <param name="modified">When the file was last changed, which an electronic invoice has to say. Null writes no date.</param>
    /// <remarks>
    /// An ordinary PDF and PDF/A-3 (<see cref="PdfALevel.A3u"/>) take files of any kind, and PDF/A-2 none.
    /// What the file holds is not looked at. A file cannot be taken out again. For the XML of an electronic invoice there is <see cref="AttachInvoice"/>.
    /// </remarks>
    /// <example>
    /// <code>
    /// // using System.Text; using NuxPdf; using NuxPdf.Layout;
    /// var doc = new Document { Title = "Sales" };
    /// doc.AddSection().AddParagraph("The numbers are in the attached file.");
    /// PdfDocument pdf = doc.Render();
    /// pdf.AttachFile("sales.csv", Encoding.UTF8.GetBytes("month;total\n1;120\n"), "text/csv", PdfAttachmentRelationship.Data);
    /// pdf.Save("sales.pdf");
    /// </code>
    /// </example>
    /// <exception cref="ArgumentNullException"><paramref name="name"/>, <paramref name="data"/> or <paramref name="mediaType"/> is null.</exception>
    /// <exception cref="ArgumentException">The name is empty, has a / or \ in it, has only dots and spaces, has a control character, a character that
    /// overrides the direction of text or half of a surrogate pair in it, or is that of a file that is attached already; or
    /// <paramref name="mediaType"/> does not have two parts, as <c>text/xml</c> has.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="relationship"/> is none of <see cref="PdfAttachmentRelationship"/>.</exception>
    public void AttachFile(string name, byte[] data, string mediaType = "application/octet-stream", PdfAttachmentRelationship relationship = PdfAttachmentRelationship.Unspecified, string? description = null, DateTimeOffset? modified = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (name.AsSpan().ContainsAny('/', '\\')) throw new ArgumentException($"\"{name}\" is a path. Give the name of the file alone, without a folder.", nameof(name));
        if (name.All(c => c is '.' or ' ')) throw new ArgumentException($"\"{name}\" has only dots and spaces, which is no name for a file. Give the name of a file.", nameof(name));
        if (HasWhatNoNameHas(name)) throw new ArgumentException("The name of the file has a character in it that no name is meant to have: a line end or another control character, one that turns the direction of the text around so that it reads as another name, or half of a surrogate pair. Leave it out.", nameof(name));
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(mediaType);
        if (!IsMediaType(mediaType)) throw new ArgumentException($"\"{mediaType}\" is no media type. One has two parts, as text/xml has.", nameof(mediaType));
        GivenNumber.OneOf(relationship, "The relationship of an attached file", nameof(relationship));

        using var turn = TakeTurn();
        var catalog = OwnCatalog;
        var (tree, pairs, count, names) = AttachedByName(catalog);
        if (!names.Add(name)) throw new ArgumentException($"A file named \"{name}\" is attached to the document already. Give this one another name.", nameof(name));

        var about = new PdfDictionary();
        about.Set("Type", "EmbeddedFile");
        about.Set("Subtype", mediaType);
        var numbers = new PdfDictionary();
        numbers.Set("Size", (long)data.Length);
        if (modified is { } date) numbers.SetText("ModDate", PdfDocumentInfo.FormatDate(date));
        about["Params"] = numbers;
        var content = new PdfRef(PdfStream.Create(data, compress: true, about));
        var file = new PdfDictionary();
        file.Set("Type", "Filespec");
        file.SetText("F", name);
        file.SetText("UF", name);
        file.SetText("Desc", description);
        file.Set("AFRelationship", relationship.ToString());
        file["EF"] = new PdfDictionary { ["F"] = content, ["UF"] = content };
        var reference = new PdfRef(file);

        // In the order of the bytes of the names, as a reader looks a name up by halving the list (ISO 32000-1, 7.9.6).
        var key = PdfString.FromText(name);
        int low = 0, high = pairs.Items.Count / 2;
        while (low < high)
        {
            int middle = (low + high) / 2;
            if (KeyAt(pairs, middle).AsSpan().SequenceCompareTo(key.Bytes) <= 0) low = middle + 1; else high = middle;
        }
        pairs.Items.InsertRange(2 * low, [key, reference]);
        _attached = (tree, pairs, count + 2, names);
        catalog.GetOrCreateDict("Names")["EmbeddedFiles"] = tree;
        // PDF/A-3 asks for this list too.
        if (catalog.GetArray("AF") is { } associated) associated.Add(reference);
        else catalog["AF"] = new PdfArray(catalog.GetDict("AF") is null ? [reference] : [catalog["AF"]!, reference]);
    }

    // The marks for a direction alone (U+200E, U+200F) are in sound Arabic and Hebrew names. Those that embed, override or isolate hide an ending.
    private static bool HasWhatNoNameHas(string name) => name.Any(c => char.IsControl(c) || c is '\u2028' or '\u2029' or (>= '\u202A' and <= '\u202E') or (>= '\u2066' and <= '\u2069') or '\uFFFE' or '\uFFFF') || HasHalfAPair(name);

    /// <summary>Whether a text has one half of a surrogate pair without the other, which no encoding can write.</summary>
    private static bool HasHalfAPair(string text)
    {
        for (int i = 0; i < text.Length; i++)
            if (char.IsSurrogate(text[i]) && !(char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[++i]))) return true;
        return false;
    }

    private static byte[] KeyAt(PdfArray pairs, int pair) => (pairs.Items[2 * pair].Resolve() as PdfString)?.Bytes ?? [];

    /// <summary>The attached files as one list without branches: the one of the last call, or made from the tree that the document has.</summary>
    private (PdfDictionary Tree, PdfArray Pairs, int Count, HashSet<string> Names) AttachedByName(PdfDictionary catalog)
    {
        var there = catalog.GetDict("Names")?.GetDict("EmbeddedFiles");
        if (_attached is { } known && ReferenceEquals(known.Tree, there) && known.Pairs.Items.Count == known.Count) return known;

        var found = new List<(PdfObject Key, PdfObject File)>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        // A damaged tree can lead back to itself: each list is read once.
        var seen = new HashSet<PdfObject>(ReferenceEqualityComparer.Instance);
        var open = new Stack<PdfObject>();
        if (there is not null) open.Push(there);
        while (open.TryPop(out var next))
        {
            if (next.Resolve() is not PdfDictionary node) continue;
            if (node.GetArray("Names") is { } list && seen.Add(list))
                for (int i = 1; i < list.Count; i += 2)
                {
                    found.Add((list.Items[i - 1], list.Items[i]));
                    if (list.Items[i - 1].Resolve() is PdfString key) names.Add(key.ToText());
                    if (list.Items[i].Resolve() is PdfDictionary file && (file.GetText("UF") ?? file.GetText("F")) is { } called) names.Add(called);
                }
            if (node.GetArray("Kids") is { } kids && seen.Add(kids)) foreach (var kid in kids.Items) open.Push(kid);
        }
        MakeKeysSound(found);
        var pairs = new PdfArray();
        foreach (var (key, file) in found.OrderBy(one => (one.Key.Resolve() as PdfString)?.Bytes ?? [], Comparer<byte[]>.Create((a, b) => a.AsSpan().SequenceCompareTo(b))))
        {
            pairs.Add(key);
            pairs.Add(file);
        }
        return (new PdfDictionary { ["Names"] = pairs }, pairs, pairs.Items.Count, names);
    }

    /// <summary>
    /// Gives each file of a damaged list a key of its own: a reader finds only one of two with the same, and none whose key is no text. The key
    /// is no more than the place in the list; the name that a viewer shows is in the file's own entry.
    /// </summary>
    private static void MakeKeysSound(List<(PdfObject Key, PdfObject File)> found)
    {
        static string Bytes(PdfString text) => System.Text.Encoding.Latin1.GetString(text.Bytes);
        var first = new Dictionary<string, PdfObject>(StringComparer.Ordinal);
        var without = new List<PdfObject>();
        var sound = new List<(PdfObject Key, PdfObject File)>();
        foreach (var (key, file) in found)
            if (key.Resolve() is PdfString text && first.TryAdd(Bytes(text), file.Resolve())) sound.Add((key, file));
            else without.Add(file);
        if (sound.Count == found.Count) return;
        int number = 1;
        var there = new HashSet<PdfObject>(first.Values, ReferenceEqualityComparer.Instance);
        foreach (var file in without)
        {
            // It is in the list under a key of its own already.
            if (!there.Add(file.Resolve())) continue;
            var about = file.Resolve() as PdfDictionary;
            string name = about?.GetText("UF") ?? about?.GetText("F") ?? "file";
            var key = PdfString.FromText(name);
            while (!first.TryAdd(Bytes(key), file)) key = PdfString.FromText(Say($"{name} ({++number})"));
            sound.Add((key, file));
        }
        found.Clear();
        found.AddRange(sound);
    }

    /// <summary>Whether a text is a type and a subtype as RFC 6838, 4.2, has them.</summary>
    private static bool IsMediaType(string text) =>
        text.Split('/') is [{ Length: > 0 and < 128 } type, { Length: > 0 and < 128 } kind]
        && (type + kind).All(c => char.IsAsciiLetterOrDigit(c) || "!#$&-^_.+".Contains(c));
}
