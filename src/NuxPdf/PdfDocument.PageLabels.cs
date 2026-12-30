using NuxPdf.Objects;

namespace NuxPdf;

public sealed partial class PdfDocument
{
    /// <summary>What a viewer shows as the number of a page: how it is written (/S, null for no number), what stands before it, and the number.</summary>
    internal sealed record PageLabel(string? Style, PdfString? Prefix, long Number);

    // Set once pages with labels came: from then on each page has its own, which goes with it when it is moved, and the list in the catalog is made anew by each save.
    private bool _labelled;
    private PdfObject? _labelsWritten;
    private Func<int, PageLabel>? _labelsOnce;

    /// <summary>
    /// Each page that comes keeps the label it had in its own file, also where that file has none and a viewer showed the place of the page there. Nothing is
    /// written as long as neither this document nor a source has labels.
    /// </summary>
    /// <param name="first">The index that the first of the pages has in its own document.</param>
    /// <param name="theirs">The label of each page there, or null for a document without.</param>
    /// <param name="added">The copies.</param>
    private void BringPageLabels(int first, Func<int, PageLabel>? theirs, List<PdfPage> added)
    {
        for (int i = 0; i < added.Count; i++) added[i].Label = theirs?.Invoke(first + i) ?? new("D", null, first + i + 1L);
        if (!_labelled)
        {
            var ours = LabelsAsTheyAre();
            if (ours is null && theirs is null) return;
            _labelled = true;
            for (int i = 0; i < _pages.Count - added.Count; i++) _pages[i].Label ??= ours?.Invoke(i) ?? new("D", null, i + 1L);
            _labelsWritten = CatalogAsItIs["PageLabels"];
        }
    }

    private Func<int, PageLabel>? LabelsAsTheyAre()
    {
        if (_labelled) return i => _pages[i].Label ?? new("D", null, i + 1L);
        if (AsOpened && _labelsOnce is { } known) return known;
        if (CatalogAsItIs["PageLabels"] is not { } tree) return null;
        var ranges = new SortedDictionary<int, PageLabel>();
        var seen = new HashSet<PdfObject>(ReferenceEqualityComparer.Instance);
        var open = new Stack<PdfObject>([tree]);
        int left = 1_000_000;
        while (left-- > 0 && open.TryPop(out var next))
        {
            if (next.Resolve() is not PdfDictionary node || !seen.Add(node)) continue;
            if (node.GetArray("Nums") is { } pairs && seen.Add(pairs))
                for (int i = 1; i < pairs.Count && left-- > 0; i += 2)
                    if (pairs[i - 1] is PdfNumber { IsInteger: true, Value: >= 0 and < int.MaxValue } at && pairs[i] is PdfDictionary range)
                        ranges.TryAdd(at.AsInt, new(range.GetName("S") is "D" or "r" or "R" or "a" or "A" ? range.GetName("S") : null,
                            // A longer one is none that a viewer shows, and each range would have it.
                            range.Get("P") is PdfString { Bytes.Length: > 0 and <= 255 } prefix ? prefix : null,
                            range.Get("St") is PdfNumber { Value: >= 1 and < int.MaxValue } start ? start.AsLong : 1));
            if (node.GetArray("Kids") is { } kids && seen.Add(kids))
                for (int i = 0; i < kids.Count && left-- > 0; i++) open.Push(kids.Items[i]);
        }
        if (ranges.Count == 0) return null;
        var starts = ranges.Keys.ToArray();
        var labels = ranges.Values.ToArray();
        PageLabel Of(int page)
        {
            int at = Array.BinarySearch(starts, page);
            if (at < 0) at = ~at - 1;
            return at < 0 ? new("D", null, page + 1L) : labels[at] with { Number = labels[at].Number + page - starts[at] };
        }
        if (AsOpened) _labelsOnce = Of;
        return Of;
    }

    /// <summary>Writes the labels of the pages as ranges, where pages with labels came and the program has not put a list of its own there since.</summary>
    private void WritePageLabels()
    {
        if (!_labelled || !ReferenceEquals(CatalogAsItIs["PageLabels"], _labelsWritten)) return;
        var ranges = new PdfArray();
        PageLabel? last = null;
        for (int i = 0; i < _pages.Count; i++)
        {
            var label = _pages[i].Label ?? new("D", null, i + 1L);
            bool goesOn = last is not null && last.Style == label.Style && last.Number + 1 == label.Number
                && (last.Prefix?.Bytes ?? []).AsSpan().SequenceEqual(label.Prefix?.Bytes ?? []);
            last = label;
            if (goesOn) continue;
            var range = new PdfDictionary();
            if (label.Style is { } style) range.Set("S", style);
            if (label.Prefix is { } prefix) range["P"] = PlainCopy.Of(prefix);
            if (label.Number != 1) range.Set("St", label.Number);
            ranges.Add(new PdfNumber((long)i));
            ranges.Add(range);
        }
        CatalogAsItIs["PageLabels"] = _labelsWritten = new PdfDictionary { ["Nums"] = ranges };
    }
}
