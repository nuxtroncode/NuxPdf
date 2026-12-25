using System.Collections;

namespace NuxPdf.Layout;

/// <summary>
/// What is left of the lines of a paragraph, or of the content of a table cell, after a page break: the pieces of the
/// whole from one of them on, where the first may be what is left of a piece that was itself divided. The pieces are
/// not copied, and those of a long remainder are not added up again. So dividing costs what is placed on the page,
/// whatever follows it.
/// </summary>
internal sealed class Remainder<T> : IReadOnlyList<T> where T : Fragment
{
    /// <summary>
    /// A remainder of more pieces than this, and of more than four times as many as were placed before it, has its
    /// height from <see cref="_below"/>.
    /// </summary>
    internal const int Long = 1000;

    private readonly List<T> _all;      // shared by all that is left after the same pieces; never changed
    private readonly int _from;
    private readonly T? _first;         // instead of _all[_from]; null where that is left whole
    private readonly double[]? _below;  // _below[i] is the height of _all[i] and all after it, with the space above each
    private readonly int[]? _runEnd;    // _runEnd[i] is the first piece from _all[i] on that is not kept with the next

    /// <summary>What is left of the content after its first pieces.</summary>
    /// <param name="content">The pieces: a list, or what was left of one before.</param>
    /// <param name="taken">How many of them are not in what is left. The piece that was divided is one of them.</param>
    /// <param name="rest">What is left of the piece that was divided, if anything is.</param>
    public static IReadOnlyList<T> After(IReadOnlyList<T> content, int taken, T? rest = null) =>
        taken == content.Count && rest is null ? [] : new Remainder<T>(content, taken, rest);

    private Remainder(IReadOnlyList<T> content, int taken, T? rest)
    {
        var before = content as Remainder<T>;
        _all = before?._all ?? (List<T>)content;
        _from = (before?._from ?? 0) + taken - (rest is null ? 0 : 1);
        _first = rest ?? (taken == 0 ? before?._first : null);
        _below = before?._below;
        _runEnd = before?._runEnd;
        // The sum of a short remainder is made anew from its first piece to its last, as that of a cell or a paragraph
        // is: a sum in another order differs in its last bits. Of a long one only that it does not fit on the page counts.
        IsLong = Count > Math.Max(Long, 4 * taken);
        if (!IsLong || _below != null) return;
        _below = new double[_all.Count + 1];
        _runEnd = new int[_all.Count];
        for (int i = _all.Count - 1; i >= 0; i--)
        {
            _below[i] = _below[i + 1] + _all[i].TopSpace + _all[i].Height;
            _runEnd[i] = !_all[i].KeepWithNext || _all[i].IsPageBreak ? i : i + 1 < _all.Count ? _runEnd[i + 1] : _all.Count;
        }
    }

    /// <summary>Whether <see cref="HeightOfLong"/> is to be used, and the pieces are not to be added up.</summary>
    public bool IsLong { get; }

    /// <summary>The height of all the pieces, with the space above each but the first.</summary>
    public double HeightOfLong => this[0].Height + _below![_from + 1];

    /// <summary>
    /// How many pieces at the start are kept each with the next, where they are more than <see cref="Long"/>, and their
    /// height as <see cref="HeightOfLong"/> gives it. The count is 0 for a shorter run.
    /// </summary>
    public (int Count, double Height) LongRun()
    {
        if (!IsLong || !this[0].KeepWithNext || this[0].IsPageBreak) return default;
        int end = _runEnd![_from + 1];
        return end - _from > Long ? (end - _from, this[0].Height + _below![_from + 1] - _below[end]) : default;
    }

    public int Count => _all.Count - _from;

    public T this[int index] => index == 0 && _first != null ? _first : _all[_from + index];

    public IEnumerator<T> GetEnumerator()
    {
        for (int i = 0; i < Count; i++) yield return this[i];
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
