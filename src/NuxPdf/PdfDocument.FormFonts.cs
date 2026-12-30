using System.Text;
using NuxPdf.Objects;

namespace NuxPdf;

public sealed partial class PdfDocument
{
    /// <summary>
    /// The names that default appearances of imported fields use and no form had: the kind of resource and the name.
    /// Another form's resource does not get such a name, or the field would be drawn with it.
    /// </summary>
    private HashSet<(string Kind, string Name)>? _missingFormNames;
    private bool _ownFieldsAsked;

    /// <summary>
    /// The same for the fields that a file itself has: asked once, before the first field comes from another document.
    /// </summary>
    private void FindMissingFormNames(PdfDictionary form)
    {
        if (_ownFieldsAsked) return;
        _ownFieldsAsked = true;
        if (_file is null) return;
        var resources = form.GetDict("DR");
        var seen = new HashSet<PdfObject>(ReferenceEqualityComparer.Instance);
        var todo = new Stack<PdfObject>();
        todo.Push(form);
        while (todo.TryPop(out var next))
        {
            try
            {
                if (next.Resolve() is not PdfDictionary field || !seen.Add(field)) continue;
                if (field.Get("DA") is PdfString appearance)
                    Importer.Renamed(appearance, (kind, name) =>
                    {
                        if (resources?.GetDict(kind)?.Get(name) is null && field.GetDict("DR")?.GetDict(kind)?.Get(name) is null) (_missingFormNames ??= new()).Add((kind, name));
                        return name;
                    });
                if (field.GetArray(ReferenceEquals(field, form) ? "Fields" : "Kids") is { } beneath && seen.Add(beneath)) foreach (var item in beneath.Items) todo.Push(item);
            }
            // A document in strict mode refuses to give a field that is damaged. That is a matter of whoever needs it.
            catch (PdfFormatException refusal) when (refusal.IsRefusal) { }
        }
    }

    /// <summary>
    /// For a name that several forms had for different resources: the name that each has here, found by what it says
    /// (<see cref="Importer.PrintOf"/>), and the first number that was not tried yet, of F1_2, F1_3 and so on.
    /// </summary>
    private readonly Dictionary<(string Kind, string Name, ulong Print), string> _formNamesByPrint = new();
    private readonly Dictionary<(string Kind, string Name), int> _formNumbers = new();

    /// <summary>
    /// A field says in its default appearance (/DA) what its text is drawn with, by a name in the resources of its
    /// form (/DR). Two forms can have different fonts under one name, and a document has one form. So where the
    /// target has something else under a name, what an imported field uses comes under another: F1_2, F1_3 and so on,
    /// and the default appearance of the field is changed to that.
    /// </summary>
    private sealed partial class Importer
    {
        // What each name of the source's form that a field used is in the target, with what the two forms had then.
        private readonly Dictionary<(string Kind, string Name), (PdfObject? Theirs, string Chosen, PdfObject? Ours)> _formNames = new();
        // The default appearances that fields share, as they were changed.
        private readonly Dictionary<(PdfString, PdfDictionary?), PdfString> _sharedAppearances = new();
        // What the resources of the source's form say, as PrintOf has it.
        private readonly Dictionary<PdfObject, ulong?> _prints = new(ReferenceEqualityComparer.Instance);

        /// <summary>Gives the fields that have come, each once, the names that the target has for what they are drawn with.</summary>
        private void NameResources(List<Field> work)
        {
            if (_sourceForm is null || _target.CatalogAsItIs.GetDict("AcroForm") is not { } form) return;
            foreach (var field in work) NameResources(form, field);
            foreach (var annotation in _arriving)
                if (_known.TryGetValue(annotation, out var field)) NameResources(form, field);
        }

        private void NameResources(PdfDictionary form, Field field)
        {
            // One of an earlier call that was refused does not refuse this one.
            if (field.Named || field.Call != _call || !(field.Group is null ? field.Filled : field.Made)) return;
            NoteForm();
            Name(form, field);
            field.Named = true;
        }

        private void Name(PdfDictionary form, Field field)
        {
            // A page leads to its widgets, but not to what is above them.
            if (field.Group?.Value is PdfDictionary group && (_first ?? this) is { HasRefused: true } importer)
                importer.AskAgainForWhatWasRefused(group.Entries.Where(entry => entry.Key != "Kids").Select(entry => new PdfDictionary { [entry.Key] = entry.Value }).ToList());
            if ((field.Group ?? field.Copy)?.Value is not PdfDictionary copy || copy.Get("DA") is not PdfString appearance) return;
            // In old files a field, or one above it, can have resources of its own. They come along with it.
            PdfDictionary? own = null;
            for (var at = field; at is not null && own is null; at = at.Parent) own = at.Dict.GetDict("DR");
            bool shared = copy["DA"] is PdfRef;
            if (!shared || !_sharedAppearances.TryGetValue((appearance, own), out var named))
            {
                named = Renamed(appearance, (kind, name) => own?.GetDict(kind)?.Get(name) is not null ? name : SoundNameInForm(form, kind, name));
                if (shared) _sharedAppearances[(appearance, own)] = named;
            }
            if (!ReferenceEquals(named, appearance)) copy["DA"] = Shared(named);
            // SetValue drew it in a built-in font, and keeps the default appearance it had beside this one. It gets that
            // back, so its names are those of the target too. Without one of its own it had that of its form.
            if (!FormAsRead.KeepsBefore(copy, out var before)) return;
            if (before is null && field.Parent is null) before = _sourceForm!.Get("DA") as PdfString;
            if (before is not null) FormAsRead.ChangeBefore(copy, Renamed(before, (kind, name) => own?.GetDict(kind)?.Get(name) is not null ? name : SoundNameInForm(form, kind, name)));
        }

        /// <summary>As <see cref="NameInForm"/>. If the resource, or something it leads to, was refused, it is asked for again.</summary>
        private string SoundNameInForm(PdfDictionary form, string kind, string name)
        {
            string chosen = NameInForm(form, kind, name);
            if ((_first ?? this) is { HasRefused: true } importer && form.GetDict("DR")?.GetDict(kind)?[chosen] is { } resource)
                importer.AskAgainForWhatWasRefused(new() { new PdfDictionary { ["Resource"] = resource } });
            return chosen;
        }

        /// <summary>
        /// The name that the target's form has for a resource of the source's form. One that the target does not have
        /// is put there. One that the source does not have either stays missing.
        /// </summary>
        private string NameInForm(PdfDictionary form, string kind, string name)
        {
            var theirs = _sourceForm!.GetDict("DR")?.GetDict(kind) is { } from && from.Get(name) is not null ? from[name] : null;
            var ours = form.GetDict("DR")?.GetDict(kind);
            if (_formNames.TryGetValue((kind, name), out var known) && ReferenceEquals(known.Theirs, theirs) && ReferenceEquals(ours?[known.Chosen], known.Ours)) return known.Chosen;
            string chosen = name;
            int n = 2;
            ulong? print = null;
            // How much is compared in full, for all the names together.
            int left = (int)Math.Min(MostCompared, _mayCompare);
            if (theirs is not null && ours is not null && (HeldUnder(ours, name) is not null || IsMissing(kind, name, theirs)))
            {
                // Many forms can each have another font under one name: only one that may be the same is compared.
                if (!_prints.TryGetValue(theirs.Resolve(), out print)) _prints[theirs.Resolve()] = print = Print(theirs);
                if (print is { } says)
                {
                    if (_target._formNamesByPrint.TryGetValue((kind, name, says), out var same) && HeldUnder(ours, same) is not null) chosen = same;
                    else if (_target._formNumbers.TryGetValue((kind, name), out int next)) (chosen, n) = (name + "_" + next, next + 1);
                }
            }
            for (; ; chosen = name + "_" + n++)
            {
                var have = HeldUnder(ours, chosen);
                if (theirs is null)
                {
                    // A viewer finds a font of its own for such a name. The target's does as well when it is that font.
                    if (have is not null && !SaysItsName(kind, chosen, have)) continue;
                    if (have is null) (_target._missingFormNames ??= new()).Add((kind, chosen));
                    break;
                }
                if (have is not null)
                {
                    if (IsCopyOf(theirs, ours![chosen]!)) break;
                    // One that is too large to compare counts as another.
                    if (print is null) continue;
                    if (Print(have) is { } its)
                    {
                        _target._formNamesByPrint.TryAdd((kind, name, its), chosen);
                        int before = left;
                        bool same = its == print && Alike(theirs, have, ref left);
                        // To compare an object costs as much as to read some ten.
                        _mayCompare = Math.Max(0, _mayCompare - 10L * (before - left));
                        if (same) break;
                    }
                    n = Math.Max(n, _target._formNumbers.GetValueOrDefault((kind, name)));
                    _target._formNumbers[(kind, name)] = n;
                    continue;
                }
                if (IsMissing(kind, chosen, theirs)) continue;
                NoteForm();
                if (ours is null)
                {
                    if (form.GetDict("DR") is not { } resources) form["DR"] = resources = new PdfDictionary();
                    resources[kind] = ours = new PdfDictionary();
                }
                NoteKind(ours);
                ours[chosen] = CopyInto(_sourceForm.GetDict("DR")!.GetDict(kind)!, theirs, InKind(form, kind));
                // What is compared with it next has to find it there.
                Drain(needed: false);
                break;
            }
            _formNames[(kind, name)] = (theirs, chosen, ours?[chosen]);
            return chosen;
        }

        /// <summary>
        /// What the target's form has under a name, or null. A font that it draws with, and that is made when the document is saved, is null in the file's sense until then: it is there,
        /// and it is another font than any that comes.
        /// </summary>
        private PdfObject? HeldUnder(PdfDictionary? ours, string name) =>
            ours?.Get(name) ?? (ours?[name] is PdfRef font && _target._bindingOf.ContainsKey(font) ? PdfNull.Instance : null);

        /// <summary>Whether a field that came before names this and has no such resource, and the resource is not what the name says.</summary>
        private bool IsMissing(string kind, string name, PdfObject resource) =>
            _target._missingFormNames?.Contains((kind, name)) == true && !SaysItsName(kind, name, resource);

        /// <summary>Whether a font is the one that its name in a form says by itself, as Helv says Helvetica.</summary>
        private static bool SaysItsName(string kind, string name, PdfObject resource) =>
            kind == "Font" && PdfFormField.TextFontOf(null, name) is { } said && resource.Resolve() is PdfDictionary font && PdfFormField.TextFontOf(font, name) == said;

        private bool IsCopyOf(PdfObject theirs, PdfObject ours) =>
            theirs is PdfRef from && (_map.TryGetValue(from, out var copy) || _first?._map.TryGetValue(from, out copy) == true) && ReferenceEquals(copy, ours);

        // The most objects that are looked at to find out whether two resources are the same. Of larger ones it is not
        // found out, and they count as different, which only costs a second copy.
        private const int MostCompared = 100_000;
        // And so many in all the resources that this imports: a file can have thousands that lead to one large object.
        private long _mayCompare = 100_000_000;

        private ulong? Print(PdfObject of)
        {
            if (_mayCompare <= 0) return null;
            var print = PrintOf(of, out int looked);
            _mayCompare -= looked;
            return print;
        }

        /// <summary>
        /// A number that is the same for two objects that say the same (<see cref="Alike"/>), as far as eight objects
        /// deep: an object can lead back to itself. Null for one with too much in it to compare.
        /// </summary>
        internal static ulong? PrintOf(PdfObject of, out int looked)
        {
            int left = MostCompared;
            ulong all = Of(of, 8);
            looked = MostCompared - left;
            return left < 0 ? null : all;

            ulong Of(PdfObject x, int deep)
            {
                if (--left < 0) return 0;
                switch (x.Resolve())
                {
                    case PdfBool b: return b.Value ? 2UL : 3;
                    // Zero is also written -0.
                    case PdfNumber n: return Mix(BitConverter.DoubleToUInt64Bits(n.Value + 0.0));
                    case PdfName n: return Mix((uint)n.Value.GetHashCode() + 5UL);
                    case PdfString t: return Bytes(t.Bytes);
                    case PdfArray a:
                        ulong items = (ulong)a.Count + 7;
                        if (deep > 0) foreach (var item in a.Items) items = Mix(items ^ Of(item, deep - 1));
                        return items;
                    case PdfDictionary d: return Entries(d, deep);
                    case PdfStream t: return Mix(Bytes(t.RawData.Span) + Entries(t.Dictionary, deep, ofStream: true));
                    default: return 1;
                }
            }

            // In whatever order the entries are.
            ulong Entries(PdfDictionary d, int deep, bool ofStream = false)
            {
                // Saving gives a stream that was made here its length.
                ulong entries = (ulong)Counted(d, ofStream) + 11;
                if (deep > 0)
                    foreach (var (key, value) in d.Entries)
                        if (!ofStream || key != "Length") entries += Mix(((ulong)(uint)key.GetHashCode() << 32) + Of(value, deep - 1));
                return entries;
            }

            static ulong Bytes(ReadOnlySpan<byte> bytes) { var h = new HashCode(); h.AddBytes(bytes); return Mix((uint)h.ToHashCode() + 13UL); }
            static ulong Mix(ulong x) { x = (x ^ (x >> 33)) * 0xFF51AFD7ED558CCD; return x ^ (x >> 29); }
        }

        private static int Counted(PdfDictionary d, bool ofStream) => d.Entries.Count - (ofStream && d.ContainsKey("Length") ? 1 : 0);

        /// <summary>
        /// Whether two objects say the same, through all references: the same font in two files, for one. No more
        /// objects are looked at than are <paramref name="left"/>; what is not found out by then counts as different.
        /// </summary>
        internal static bool Alike(PdfObject one, PdfObject other, ref int left)
        {
            var seen = new HashSet<(PdfObject, PdfObject)>();
            var open = new Stack<(PdfObject, PdfObject)>();
            open.Push((one, other));
            while (open.TryPop(out var pair))
            {
                if (--left < 0) return false;
                var (a, b) = (pair.Item1.Resolve(), pair.Item2.Resolve());
                if (ReferenceEquals(a, b) || !seen.Add((a, b))) continue;
                switch (a, b)
                {
                    case (PdfNull, PdfNull): continue;
                    case (PdfBool x, PdfBool y) when x.Value == y.Value: continue;
                    case (PdfNumber x, PdfNumber y) when x.Value == y.Value && x.AsLong == y.AsLong: continue;
                    case (PdfName x, PdfName y) when x.Value == y.Value: continue;
                    case (PdfString x, PdfString y) when x.Bytes.AsSpan().SequenceEqual(y.Bytes): continue;
                    case (PdfArray x, PdfArray y) when x.Count == y.Count:
                        for (int i = 0; i < x.Count; i++) open.Push((x.Items[i], y.Items[i]));
                        continue;
                    case (PdfDictionary x, PdfDictionary y) when Entries(x, y): continue;
                    case (PdfStream x, PdfStream y) when x.RawData.Span.SequenceEqual(y.RawData.Span) && Entries(x.Dictionary, y.Dictionary, ofStreams: true): continue;
                    default: return false;
                }
            }
            return true;

            bool Entries(PdfDictionary x, PdfDictionary y, bool ofStreams = false)
            {
                if (Counted(x, ofStreams) != Counted(y, ofStreams)) return false;
                foreach (var (key, value) in x.Entries)
                {
                    // How long the data is was compared with the data, and before it is saved a stream does not say it.
                    if (ofStreams && key == "Length") continue;
                    if (y[key] is not { } match) return false;
                    open.Push((value, match));
                }
                return true;
            }
        }

        /// <summary>The kind of resource that an operator takes by its name, of those a default appearance can have.</summary>
        private static string? KindOf(ReadOnlySpan<byte> token) =>
            token.SequenceEqual("Tf"u8) ? "Font" : token.SequenceEqual("gs"u8) ? "ExtGState"
            : token.SequenceEqual("cs"u8) || token.SequenceEqual("CS"u8) ? "ColorSpace"
            : token.SequenceEqual("scn"u8) || token.SequenceEqual("SCN"u8) ? "Pattern" : null;

        /// <summary>A default appearance with other names for what it is drawn with. All its other bytes stay, and it is the same object when no name changes.</summary>
        internal static PdfString Renamed(PdfString appearance, Func<string, string, string> nameFor)
        {
            var d = appearance.Bytes;
            List<byte>? changed = null;
            int copied = 0, nameStart = -1, nameEnd = 0;
            for (int i = 0; i < d.Length;)
            {
                byte c = d[i];
                if (c == '(')
                {
                    int nest = 1; i++;
                    for (; i < d.Length && nest > 0; i++)
                        if (d[i] == '\\') i++; else if (d[i] == '(') nest++; else if (d[i] == ')') nest--;
                    continue;
                }
                bool name = c == '/';
                if (IO.PdfParser.IsWs(c) || (IO.PdfParser.IsDelim(c) && !name)) { i++; continue; }
                int start = name ? ++i : i;
                while (i < d.Length && !IO.PdfParser.IsWs(d[i]) && !IO.PdfParser.IsDelim(d[i])) i++;
                if (name) { (nameStart, nameEnd) = (start, i); continue; }
                if (!char.IsAsciiLetter((char)c)) continue;
                // An operator takes what stands before it.
                if (nameStart >= 0 && KindOf(d.AsSpan(start, i - start)) is { } kind)
                {
                    string had = NameText.Written(d.AsSpan(nameStart, nameEnd - nameStart)), has = nameFor(kind, had);
                    if (has != had)
                    {
                        // The new name is the old one with something after it, so its bytes stay as they are written.
                        (changed ??= new List<byte>(d.Length + 8)).AddRange(d.AsSpan(copied, nameEnd - copied));
                        changed.AddRange(Encoding.ASCII.GetBytes(has[had.Length..]));
                        copied = nameEnd;
                    }
                }
                nameStart = -1;
            }
            if (changed is null) return appearance;
            changed.AddRange(d.AsSpan(copied));
            return new PdfString(changed.ToArray(), appearance.Hex);
        }
    }
}
