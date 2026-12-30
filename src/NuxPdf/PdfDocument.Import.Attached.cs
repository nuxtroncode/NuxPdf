using NuxPdf.Objects;
using static NuxPdf.PdfWarningLog;

namespace NuxPdf;

public sealed partial class PdfDocument
{
    /// <summary>What a source says of a file that is attached to it, and the stream that holds the file. Read before a page comes.</summary>
    private sealed record AttachedFile(PdfObject Entry, string Name, PdfObject? Description, string Relationship, PdfDictionary About, PdfStream Content, PdfRef? Place, bool Listed);

    /// <summary>The attached files that can come along: those that hold something. The others are only counted.</summary>
    /// <param name="ofTags">Those that tags name. Some are in no list of the document, and come for the tag alone.</param>
    private List<AttachedFile> ReadAttachedFiles(List<PdfObject>? ofTags)
    {
        var read = new List<AttachedFile>();
        var (files, all) = AttachedFiles();
        // They were asked for, so a source in strict mode does not go on without some of them.
        if (!all && _log.Strict) throw PdfFormatException.Refusal("The list of the files that are attached to the document cannot be read to its end, and the document was opened with PdfOpenOptions.Strict. Import its pages without AttachedFiles, or open it without Strict to bring those that can be read.", null);
        var listed = new HashSet<PdfObject>(files.Select(file => file.Resolve()), ReferenceEqualityComparer.Instance);
        // Many files can name one stream.
        var abouts = new Dictionary<PdfStream, PdfDictionary?>(ReferenceEqualityComparer.Instance);
        foreach (var entry in ofTags is null ? files : [.. files, .. ofTags.Where(file => !listed.Contains(file.Resolve()))])
        {
            if (entry.Resolve() is not PdfDictionary file || file.GetDict("EF") is not { } held) continue;
            // The name for people comes first. DOS, Mac and Unix are of old files.
            string? place = new[] { "UF", "F", "DOS", "Mac", "Unix" }.FirstOrDefault(key => held.Get(key) is PdfStream);
            if (place is null || held.Get(place) is not PdfStream stream) continue;
            if (!abouts.TryGetValue(stream, out var about)) abouts[stream] = about = About(stream);
            if (about is null) continue;
            string? name = new[] { "UF", "F", "DOS", "Mac", "Unix" }.Select(key => file.Get(key) is PdfString { Bytes.Length: > 0 and <= LongestFileName } text ? text.ToText() : null).FirstOrDefault(text => text is not null);
            // Alternative says that the file is the same as the pages: that was so of the source, and is not of a document with other pages too.
            string relationship = file.GetName("AFRelationship") is { Length: <= PlainCopy.LongestName } its and not nameof(PdfAttachmentRelationship.Alternative) ? its : nameof(PdfAttachmentRelationship.Unspecified);
            _ = stream.RawData;
            read.Add(new(entry, name ?? "file", file.Get("Desc") as PdfString, relationship, about, stream, held[place] as PdfRef, listed.Contains(file)));
        }
        return read;
    }

    /// <summary>What a stream says of the file in it. Null for one that is packed with the help of another stream, or is in a file elsewhere: that is no attached file.</summary>
    private static PdfDictionary? About(PdfStream stream)
    {
        if (stream.Dictionary.ContainsKey("F")) return null;
        var about = new PdfDictionary();
        foreach (string key in new[] { "Filter", "DecodeParms" })
            if (stream.Dictionary.Get(key) is { } packed and not PdfNull)
            {
                int left = 50;
                if (Packing(packed, 0, ref left) is not { } copy) return null;
                about[key] = copy;
            }
        about.Set("Type", "EmbeddedFile");
        about.Set("Subtype", stream.Dictionary.GetName("Subtype") is { Length: > 0 and <= 255 } kind ? kind : "application/octet-stream");
        if (stream.Dictionary.GetDict("Params") is { } given)
        {
            var kept = new PdfDictionary();
            if (given.Get("Size") is PdfNumber size) kept["Size"] = size;
            foreach (string key in new[] { "CreationDate", "ModDate", "CheckSum" }) if (given.Get(key) is PdfString { Bytes.Length: <= PlainCopy.ShortText } said) kept[key] = PlainCopy.Of(said);
            about["Params"] = kept;
        }
        return about;
    }

    // In bytes. No system has files with longer names, and each is written several times.
    private const int LongestFileName = 512;

    /// <summary>The names of the ways a stream is packed, with their numbers. A sound file has a few, and many streams can name one list.</summary>
    private static PdfObject? Packing(PdfObject value, int level, ref int left)
    {
        if (left-- <= 0 || level > 3) return null;
        switch (value.Resolve())
        {
            case PdfArray list:
                var items = new PdfArray();
                foreach (var item in list.Items) { if (Packing(item, level + 1, ref left) is not { } one) return null; items.Add(one); }
                return items;
            case PdfDictionary dict:
                var entries = new PdfDictionary();
                foreach (var (key, entry) in dict.Entries) { if (Packing(entry, level + 1, ref left) is not { } one) return null; entries[key] = one; }
                return entries;
            default: return PlainCopy.Scalar(value.Resolve());
        }
    }

    // Attached files that only a tag names.
    private int _filesOfTags;

    /// <summary>Puts files into the lists of this document, each under its name or, where that is taken, under name_2 and so on, as form fields get theirs.</summary>
    private void TakeAttached(List<(string Name, Func<string, PdfRef> Make)> files)
    {
        if (files.Count == 0) return;
        var catalog = CatalogAsItIs;
        var (tree, pairs, _, names) = AttachedByName(catalog);
        var all = new List<(PdfObject Key, PdfObject File)>(pairs.Items.Count / 2 + files.Count);
        for (int i = 1; i < pairs.Items.Count; i += 2) all.Add((pairs.Items[i - 1], pairs.Items[i]));
        var associated = new PdfArray(catalog.Get("AF") switch { PdfArray list => list.Items, null or PdfNull => [], _ => [catalog["AF"]!] });
        var next = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (name, make) in files)
        {
            string free = name;
            if (!names.Add(free))
            {
                // Before the ending: factur-x_2.xml.
                int dot = name.LastIndexOf('.');
                if (dot <= 0) dot = name.Length;
                int n = next.GetValueOrDefault(name, 1);
                do free = Say($"{name[..dot]}_{++n}{name[dot..]}"); while (!names.Add(free));
                next[name] = n;
            }
            var file = make(free);
            all.Add((PdfString.FromText(free), file));
            associated.Add(file);
        }
        pairs.Items.Clear();
        foreach (var (key, file) in all.OrderBy(one => (one.Key.Resolve() as PdfString)?.Bytes ?? [], Comparer<byte[]>.Create((a, b) => a.AsSpan().SequenceCompareTo(b)))) pairs.Items.AddRange([key, file]);
        _attached = (tree, pairs, pairs.Items.Count, names);
        catalog.GetOrCreateDict("Names")["EmbeddedFiles"] = tree;
        // PDF/A-3 asks for this list too.
        catalog["AF"] = associated;
    }

    private sealed partial class Importer
    {
        // The attached files of the source that came, by what the source has of them.
        private readonly Dictionary<PdfObject, PdfRef> _filesBrought = new(ReferenceEqualityComparer.Instance);

        /// <summary>Attaches the files of the source to the target. What a file is packed with stays as it is, so it is not unpacked.</summary>
        public void BringAttachedFiles(List<AttachedFile> files)
        {
            if (files.Count == 0) return;
            // Several entries can name one stream or one description.
            var contents = new Dictionary<PdfStream, PdfRef>(ReferenceEqualityComparer.Instance);
            var words = new Dictionary<PdfObject, PdfObject>(ReferenceEqualityComparer.Instance);
            _target.TakeAttached(files.FindAll(file => file.Listed).ConvertAll(file => (file.Name, (Func<string, PdfRef>)(name => Copied(file, name)))));
            foreach (var file in files) if (!file.Listed) { Copied(file, file.Name); _target._filesOfTags++; }

            PdfRef Copied(AttachedFile file, string name)
            {
                // One that a page has too came with the page.
                if (!contents.TryGetValue(file.Content, out var content))
                {
                    contents[file.Content] = content = file.Place is { } place && PlaceOf(place) is PdfRef { Value: PdfStream } there ? there : new PdfRef(new PdfStream(file.About, file.Content.RawData) { Origin = file.Content.Origin, OriginNumber = file.Content.OriginNumber, Home = _target.Log });
                    // PDF/A-3 asks for it.
                    if (content.Value is PdfStream { Dictionary: var its } && !its.ContainsKey("Subtype")) its["Subtype"] = file.About["Subtype"]!;
                }
                var spec = new PdfDictionary();
                spec.Set("Type", "Filespec");
                spec.SetText("F", name);
                spec.SetText("UF", name);
                if (file.Description is PdfString text)
                {
                    if (!words.TryGetValue(text, out var said)) words[text] = said = text.Bytes.Length > PlainCopy.ShortText ? new PdfRef(PlainCopy.Of(text)) : PlainCopy.Of(text);
                    spec["Desc"] = said is PdfRef ? said : PlainCopy.Of((PdfString)said);
                }
                spec.Set("AFRelationship", file.Relationship);
                spec["EF"] = new PdfDictionary { ["F"] = content, ["UF"] = content };
                return _filesBrought[file.Entry.Resolve()] = new PdfRef(spec);
            }
        }
    }
}
