using System.Text;
using NuxPdf;
using NuxPdf.Objects;

/// <summary>
/// The tags of a saved document as one line of text, as software that reads by the tags gets them: each element with what
/// is in it, in order. <c>P["See " Link["the terms " @1 "of use" @1] "."]</c> is a paragraph with a link over two lines:
/// text is in quotes, as it is read, and <c>@1</c> is an annotation on page 1. A cell that is joined with others says so:
/// <c>TD(rows 2)</c>.
/// </summary>
internal static class TagTree
{
    public static string Of(byte[] pdf) => Of(PdfDocument.Open(pdf));

    public static string Of(PdfDocument pdf)
    {
        var pages = pdf.Pages.Select(page => page.Dictionary).ToList();
        var texts = new Dictionary<(int Page, int Mcid), string>();
        for (int i = 0; i < pdf.Pages.Count; i++)
            foreach (var text in PageContent.WithoutCircles(pdf.Pages[i]).Texts)
                if (text.Mcid is { } mcid && text.Artifact is null) texts[(i, mcid)] = texts.GetValueOrDefault((i, mcid)) + text.Read;
        var said = new StringBuilder();

        void Content(int page, int mcid) => said.Append('"').Append(texts.GetValueOrDefault((page, mcid))).Append("\" ");
        int PageOf(PdfDictionary named, int otherwise) => named.Get("Pg")?.Resolve() is PdfDictionary page ? pages.FindIndex(known => ReferenceEquals(known, page)) : otherwise;

        void Element(PdfDictionary element)
        {
            said.Append(element.GetName("S"));
            if (element.GetDict("A") is { } attributes)
            {
                var joined = new[] { ("rows", attributes.GetInt("RowSpan", 1)), ("columns", attributes.GetInt("ColSpan", 1)) }.Where(span => span.Item2 != 1).Select(span => $"{span.Item1} {span.Item2}");
                if (joined.Any()) said.Append('(').Append(string.Join(", ", joined)).Append(')');
            }
            said.Append('[');
            int own = PageOf(element, -1);
            var kids = element.Get("K")?.Resolve();
            foreach (var kid in kids is PdfArray list ? list.Items.Select(item => item.Resolve()) : kids is null ? [] : [kids])
            {
                switch (kid)
                {
                    case PdfNumber number: Content(own, number.AsInt); break;
                    case PdfDictionary named when named.GetName("Type") == "MCR": Content(PageOf(named, own), named.GetInt("MCID", -1)); break;
                    case PdfDictionary named when named.GetName("Type") == "OBJR": said.Append('@').Append(PageOf(named, own) + 1).Append(' '); break;
                    case PdfDictionary child: Element(child); said.Append(' '); break;
                }
            }
            if (said[^1] == ' ') said.Length--;
            said.Append(']');
        }

        Element((PdfDictionary)pdf.Catalog.GetDict("StructTreeRoot")!.GetArray("K")![0].Resolve());
        return said.ToString();
    }

    /// <summary>The element that each link annotation of a page leads back to (/StructParent), in the order of the page's list; null for one that has none.</summary>
    public static List<PdfDictionary?> TagsOfAnnotations(PdfDocument pdf, int page)
    {
        var nums = pdf.Catalog.GetDict("StructTreeRoot")!.GetDict("ParentTree")!.GetArray("Nums")!;
        var result = new List<PdfDictionary?>();
        foreach (var item in pdf.Pages[page].Dictionary.GetArray("Annots")?.Items ?? [])
        {
            int key = ((PdfDictionary)item.Resolve()).GetInt("StructParent", -1);
            PdfDictionary? tag = null;
            for (int i = 0; i < nums.Count; i += 2) if ((int)nums.Number(i) == key) tag = nums[i + 1].Resolve() as PdfDictionary;
            result.Add(tag);
        }
        return result;
    }
}
