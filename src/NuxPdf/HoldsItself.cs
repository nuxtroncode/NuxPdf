using NuxPdf.Objects;

namespace NuxPdf;

/// <summary>
/// Finds, for the message of a refusal, what holds itself, directly or through others. It is asked only once
/// something was found to be nested deeper than it may be, so sound content pays nothing for it.
/// </summary>
internal static class HoldsItself
{
    /// <summary>
    /// The first ring there is beneath <paramref name="root"/>. Before has the names of the steps that lead to
    /// it. Ring has what it is made of, each with the name of the step that leads there from the one before; the
    /// first is what the last one holds. Null when nothing holds itself. Everything is looked at once, without
    /// a method that calls itself, so neither the depth nor something that is held in many places matters.
    /// </summary>
    public static (List<string> Before, List<(object What, string Step)> Ring)? Find(object root, Func<object, IEnumerable<(object Held, string Step)>> holds)
    {
        var open = new List<(object What, string Step, IEnumerator<(object Held, string Step)> Held)> { (root, "", holds(root).GetEnumerator()) };
        var place = new Dictionary<object, int>(ReferenceEqualityComparer.Instance) { [root] = 0 };
        const int done = -1;
        while (open.Count > 0)
        {
            var held = open[^1].Held;
            if (!held.MoveNext())
            {
                place[open[^1].What] = done;
                open.RemoveAt(open.Count - 1);
                continue;
            }
            var (what, step) = held.Current;
            if (!place.TryGetValue(what, out int at))
            {
                place[what] = open.Count;
                open.Add((what, step, holds(what).GetEnumerator()));
            }
            else if (at != done)
            {
                var ring = open.Skip(at).Select(one => (one.What, one.Step)).ToList();
                ring[0] = (what, step);
                return (open.Take(at + 1).Skip(1).Select(one => one.Step).ToList(), ring);
            }
        }
        return null;
    }

    /// <summary>Steps for a message: those that say something, and of a long way only the first few.</summary>
    public static string Way(IEnumerable<string> steps, string between)
    {
        const int most = 8;
        var said = steps.Where(step => step.Length > 0).ToList();
        return said.Count <= most ? string.Join(between, said) : string.Join(between, said.Take(most - 1)) + between + "..." + between + said[^1];
    }

    /// <summary>What a message calls an object of a file.</summary>
    public static string Named(PdfObject root) => (root as PdfDictionary ?? (root as PdfStream)?.Dictionary)?["Type"] is PdfName { Value: var type }
        ? type == "Catalog" ? "the document catalog" : "an object of the type " + PdfName.Token(type)
        : "an object without a /Type";

    /// <summary>The refusal of a direct object, of a file to be, whose arrays and dictionaries are nested too deep.</summary>
    /// <param name="root">The outermost of them.</param>
    /// <param name="refused">What is not done, as the end of a sentence: "so it is not saved".</param>
    /// <param name="streamsApart">Whether a stream that is inside is an object of its own there, as it is when saving, so that no ring goes through it.</param>
    public static InvalidOperationException Refusal(PdfObject root, string refused, bool streamsApart = false)
    {
        string where = Named(root);
        if (Find(root, what => Held(what).Where(one => !streamsApart || one.Held is not PdfStream)) is not var (before, ring))
            return new InvalidOperationException(PdfWarningLog.Say(
                $"A value is inside {PdfObject.MaxNesting} or more arrays and dictionaries that are in one another, in {where}. No sound file needs that and NuxPdf does not read it, {refused}. Put a {nameof(PdfRef)} in place of one of them: what it leads to starts anew."));
        string kind = ring[0].What switch { PdfArray => "array", PdfStream => "stream", _ => "dictionary" };
        string which = before.Count == 0 ? $"{where}" : $"the {kind} at {Way(before, " ")} in {where}";
        return new InvalidOperationException(
            $"{char.ToUpperInvariant(which[0])}{which[1..]} holds itself: {Way(ring.Skip(1).Append(ring[0]).Select(one => one.Step), " ")} in it is the same {kind} again. That has no end, {refused}. To lead back to an object, make one {nameof(PdfRef)} of it and put that in every place that names it.");
    }

    private static IEnumerable<(object Held, string Step)> Held(object what)
    {
        if (what is PdfStream stream) yield return (stream.Dictionary, "");
        else if (what is PdfArray array)
        {
            for (int i = 0; i < array.Items.Count; i++)
                if (array.Items[i] is PdfArray or PdfDictionary or PdfStream) yield return (array.Items[i], PdfWarningLog.Say($"[{i}]"));
        }
        else foreach (var (key, value) in ((PdfDictionary)what).Entries)
            if (value is PdfArray or PdfDictionary or PdfStream) yield return (value, PdfName.Token(key));
    }
}
