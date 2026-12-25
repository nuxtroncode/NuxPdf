using System.Runtime.CompilerServices;
using NuxPdf.Objects;

namespace NuxPdf;

/// <summary>
/// Lists of resources that pages share, for copies of the pages or forms made of them. Each copy gets a list of its own of
/// what is used. For a long one that is so for the first copy; those that take the same of it after that share one, which is
/// an object of its own: a small file can have thousands of pages that share a list of thousands.
/// </summary>
/// <param name="shareInner">What is written into the entries is the same object for all that have the list, as within one document. Otherwise it is copied, as it is when the list is asked for.</param>
internal sealed class LongLists(bool shareInner)
{
    // Entries, with what is written into them and 16 characters of a text counting for one. It is more than most lists of real files have.
    private const int Long = 200;

    private readonly Dictionary<(PdfObject From, int Names), (PdfRef Place, PdfObject? AsItWas, int Touches)> _kept = new();
    // For a file that is as it was opened: the place of a list that was found to be the same as one before.
    private readonly ConditionalWeakTable<PdfObject, PdfRef> _same = new();

    /// <summary>What is taken of a list, as it is given, or a reference to the same when it is long and is asked for again. Once the list has changed, or what is written into its entries, that begins anew.</summary>
    /// <param name="from">The list as the file has it.</param>
    /// <param name="taken">That list, or a new one with a part of it.</param>
    /// <param name="touches">Changes when an object of the file was handed out.</param>
    /// <param name="asOpened">The file is as it was opened, so nothing of it has changed.</param>
    public PdfObject Once(PdfObject from, PdfObject taken, int touches, bool asOpened)
    {
        int left = Long;
        if (!IsLonger(taken, ref left)) return taken;
        if (asOpened && _same.TryGetValue(taken, out var found)) return found;
        int names = 0;
        bool whole = ReferenceEquals(from, taken);
        if (!whole && taken is PdfDictionary { Entries.Keys: var keys }) foreach (string name in keys) names = unchecked(names + name.GetHashCode());
        if (_kept.TryGetValue((from, names), out var known) && known.Touches == touches && (whole && asOpened || (known.AsItWas is { } was ? Same(was, taken) : Same(known.Place.Value, taken, 1))))
        {
            if (asOpened) _same.AddOrUpdate(taken, known.Place);
            return known.Place;
        }
        var place = new PdfRef(taken switch
        {
            PdfDictionary dictionary => new PdfDictionary(dictionary),
            PdfArray array => new PdfArray(array.Items),
            _ => taken,
        });
        // Whoever was given an object of the file can write to it later, without a sign of that.
        _kept[(from, names)] = (place, asOpened || shareInner ? null : Snapshot(taken, 0) ?? PdfNull.Instance, touches);
        return taken;
    }

    /// <summary>A copy of what is written into a value, for <see cref="Same(PdfObject, PdfObject)"/>, or null when that goes too deep to be compared. What a reference leads to is no part of it.</summary>
    private static PdfObject? Snapshot(PdfObject value, int depth)
    {
        if (depth > 50) return null;
        switch (value)
        {
            case PdfString text: return new PdfString((byte[])text.Bytes.Clone(), text.Hex);
            case PdfArray array:
                var items = new PdfArray();
                foreach (var item in array.Items) if (Snapshot(item, depth + 1) is { } copy) items.Add(copy); else return null;
                return items;
            case PdfDictionary dictionary:
                var entries = new PdfDictionary();
                foreach (var (key, entry) in dictionary.Entries) if (Snapshot(entry, depth + 1) is { } copy) entries[key] = copy; else return null;
                return entries;
            default: return value;
        }
    }

    /// <summary>Whether a value has the same written into it as when the snapshot was made.</summary>
    private static bool Same(PdfObject snapshot, PdfObject value)
    {
        switch (snapshot, value)
        {
            case (PdfString was, PdfString text): return was.Hex == text.Hex && was.Bytes.AsSpan().SequenceEqual(text.Bytes);
            case (PdfArray was, PdfArray array):
                if (was.Count != array.Count) return false;
                for (int i = 0; i < was.Count; i++) if (!Same(was.Items[i], array.Items[i])) return false;
                return true;
            case (PdfDictionary was, PdfDictionary dictionary):
                if (was.Entries.Count != dictionary.Entries.Count) return false;
                foreach (var (key, entry) in dictionary.Entries) if (was[key] is not { } had || !Same(had, entry)) return false;
                return true;
            // A number, a name and the like never change, and a reference is the same or another.
            default: return ReferenceEquals(snapshot, value);
        }
    }

    private static bool IsLonger(PdfObject value, ref int left)
    {
        if (--left < 0) return true;
        switch (value)
        {
            case PdfString text: left -= text.Bytes.Length / 16; break;
            case PdfName name: left -= name.Value.Length / 16; break;
            case PdfArray array:
                foreach (var item in array.Items) if (IsLonger(item, ref left)) return true;
                break;
            case PdfDictionary dictionary:
                foreach (var (key, entry) in dictionary.Entries)
                {
                    left -= key.Length / 16;
                    if (IsLonger(entry, ref left)) return true;
                }
                break;
        }
        return left < 0;
    }

    /// <summary>Whether two lists have the same objects, also those of the lists in them, so many levels deep.</summary>
    private static bool Same(PdfObject one, PdfObject other, int levels)
    {
        if (ReferenceEquals(one, other)) return true;
        if (levels < 0) return false;
        if (one is PdfArray array) return other is PdfArray list && array.Count == list.Count && array.Items.Zip(list.Items).All(pair => ReferenceEquals(pair.First, pair.Second));
        if (one is not PdfDictionary dictionary || other is not PdfDictionary entries || dictionary.Entries.Count != entries.Entries.Count) return false;
        // The same entries stand in the same order as a rule.
        using var before = dictionary.Entries.GetEnumerator();
        bool inOrder = true;
        foreach (var (key, value) in entries.Entries)
            if (!(inOrder = inOrder && before.MoveNext() && ReferenceEquals(before.Current.Value, value) && before.Current.Key == key) && (dictionary[key] is not { } had || !Same(had, value, levels - 1))) return false;
        return true;
    }
}
