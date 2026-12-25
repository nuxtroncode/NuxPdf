using NuxPdf;
using NuxPdf.Objects;

/// <summary>
/// Whether the form fields of a document are one tree that reaches every widget of its pages: from the form's
/// list of fields through <c>Kids</c>, each kid naming the field above it as its <c>Parent</c>, and every widget
/// that a page lists reached once, as a field without kids or as a kid of one. A field that lists kids is not a
/// widget itself. This is what a checker of the file structure asks of a form.
/// </summary>
internal static class FieldTree
{
    /// <summary>What is wrong with the document's field tree, one line for each fault. Empty when it is sound.</summary>
    public static List<string> Faults(PdfDocument doc)
    {
        var faults = new List<string>();
        var reached = new Dictionary<PdfDictionary, int>(ReferenceEqualityComparer.Instance);
        var groups = new HashSet<PdfDictionary>(ReferenceEqualityComparer.Instance);
        var open = new Stack<(PdfObject Item, PdfDictionary? Above, int Depth)>();
        if (doc.Catalog.GetDict("AcroForm")?.GetArray("Fields") is { } fields)
            for (int i = fields.Count - 1; i >= 0; i--) open.Push((fields.Items[i], null, 0));
        while (open.TryPop(out var next))
        {
            if (next.Item.Resolve() is not PdfDictionary node) { faults.Add("a field that is not a dictionary"); continue; }
            reached[node] = reached.GetValueOrDefault(node) + 1;
            if (reached[node] > 1) { faults.Add(Name(node) + " is reached more than once"); continue; }
            if (next.Above is not null && !ReferenceEquals(node.Get("Parent"), next.Above))
                faults.Add(Name(node) + " does not name the field that lists it as its Parent");
            if (node.GetArray("Kids") is not { Count: > 0 } kids || next.Depth > 100) continue;
            groups.Add(node);
            for (int i = kids.Count - 1; i >= 0; i--) open.Push((kids.Items[i], node, next.Depth + 1));
        }
        for (int p = 0; p < doc.Pages.Count; p++)
        {
            if (doc.Pages[p].Dictionary.GetArray("Annots") is not { } annotations) continue;
            foreach (var item in annotations.Items)
            {
                if (item.Resolve() is not PdfDictionary widget || widget.GetName("Subtype") != "Widget") continue;
                if (groups.Contains(widget)) faults.Add($"{Name(widget)} on page {p} lists kids, so it is a field and not a widget");
                else if (!reached.ContainsKey(widget)) faults.Add($"{Name(widget)} on page {p} is not reached from the form's fields");
            }
        }
        return faults;
    }

    /// <summary>Fails with the faults of the document's field tree, if it has any.</summary>
    public static void IsSound(PdfDocument doc, string what = "")
    {
        var faults = Faults(doc);
        if (faults.Count > 0) throw new Exception(what + " the field tree has faults: " + string.Join("; ", faults));
    }

    private static string Name(PdfDictionary node) =>
        node.GetText("T") is { } name ? "field " + name : node.GetText("TU") is { } tip ? "widget " + tip : "a field or widget without a name";
}
