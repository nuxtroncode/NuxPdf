using System.Collections.ObjectModel;
using System.Reflection;
using System.Text;
using NuxPdf;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// A page or a structure element of another document is refused where it is given (NUXPDF-117): it would bring that
/// document's content into the saved file, outside its pages, where nobody sees it.
/// </summary>
public static class OtherDocumentTests
{
    private const string Secret = "SECRET-OF-THE-OTHER-DOCUMENT";
    private static readonly PdfFont Helvetica = new(PdfFontFace.Helvetica, 12);

    private static PdfDocument Other(bool opened)
    {
        var other = new PdfDocument().WithText(Secret);
        return opened ? RoundTrip(other) : other;
    }

    private static PdfDocument WithText(this PdfDocument doc, string text)
    {
        doc.AddPage().Graphics.DrawString(text, Helvetica, PdfColor.Black, 72, 72);
        return doc;
    }

    /// <summary>The unpacked data of every stream of a saved file, whether or not a page shows it.</summary>
    private static string Everything(PdfDocument doc)
    {
        var all = new StringBuilder();
        var seen = new HashSet<PdfObject>(ReferenceEqualityComparer.Instance);
        var open = new Stack<PdfObject>([RoundTrip(doc).Trailer]);
        while (open.TryPop(out var next))
        {
            if (!seen.Add(next)) continue;
            if (next is PdfRef reference) open.Push(reference.Value);
            if (next is PdfArray array) foreach (var item in array.Items) open.Push(item);
            if (next is PdfDictionary dictionary) foreach (var value in dictionary.Entries.Values) open.Push(value);
            if (next is not PdfStream stream) continue;
            open.Push(stream.Dictionary);
            all.Append(Encoding.Latin1.GetString(stream.Decode()));
        }
        return all.ToString();
    }

    [Theory, InlineData(false), InlineData(true)]
    public static void ALinkToAPageOfAnotherDocumentIsRefusedAndChangesNothing(bool opened)
    {
        var doc = new PdfDocument().WithText("own");
        var other = Other(opened);
        var refused = Assert.Throws<ArgumentException>(() => doc.Pages[0].AddLink(new PdfRect(0, 0, 10, 10), other.Pages[0]));
        Assert.Equal("target", refused.ParamName);
        Assert.Contains("ImportPages", refused.Message);
        Assert.Equal("target", Assert.Throws<ArgumentNullException>(() => doc.Pages[0].AddLink(new PdfRect(0, 0, 10, 10), (PdfPage)null!)).ParamName);
        Assert.False(doc.Pages[0].Dictionary.ContainsKey("Annots"));
        string all = Everything(doc);
        Assert.Contains("own", all);
        Assert.DoesNotContain(Secret, all);

        // What the message says to do works.
        var copy = doc.ImportPages(other)[0];
        doc.Pages[0].AddLink(new PdfRect(0, 0, 10, 10), copy, 50);
        var back = RoundTrip(doc);
        var annotation = Assert.IsType<PdfDictionary>(back.Pages[0].Dictionary.GetArray("Annots")![0]);
        Assert.Same(back.Pages[1].Dictionary, annotation.GetArray("Dest")![0]);
    }

    [Fact]
    public static void ALinkToARemovedPageOfTheSameDocumentIsStillTakenOutWhenSaving()
    {
        var doc = new PdfDocument().WithText("own").WithText(Secret);
        var page = doc.Pages[1];
        doc.RemovePage(1);
        doc.Pages[0].AddLink(new PdfRect(0, 0, 10, 10), page);
        Assert.DoesNotContain(Secret, Everything(doc));
    }

    [Theory, InlineData(false), InlineData(true)]
    public static void ABookmarkWithAPageOfAnotherDocumentIsRefused(bool opened)
    {
        var doc = new PdfDocument().WithText("own");
        var other = Other(opened);
        var item = doc.Outline.Add("own", doc.Pages[0]);
        Assert.Equal("page", Assert.Throws<ArgumentException>(() => doc.Outline.Add("x", other.Pages[0])).ParamName);
        Assert.Equal("page", Assert.Throws<ArgumentException>(() => item.Add("x", other.Pages[0])).ParamName);
        Assert.Equal("value", Assert.Throws<ArgumentException>(() => item.Page = other.Pages[0]).ParamName);
        Assert.Equal("item", Assert.Throws<ArgumentException>(() => doc.Outline.Items.Add(new PdfOutlineItem("x", other.Pages[0]))).ParamName);
        Assert.Equal("item", Assert.Throws<ArgumentException>(() => item.Children.Add(new PdfOutlineItem("x", other.Pages[0]))).ParamName);
        Assert.Equal("item", Assert.Throws<ArgumentException>(() => doc.Outline.Items[0] = new PdfOutlineItem("x", other.Pages[0])).ParamName);
        Assert.Same(item, Assert.Single(doc.Outline.Items));
        Assert.Same(doc.Pages[0], item.Page);
        Assert.Empty(item.Children);
        Assert.DoesNotContain(Secret, Everything(doc));
    }

    [Fact]
    public static void MarkedContentForAnElementOfAnotherDocumentIsRefusedAndWritesNothing()
    {
        var doc = new PdfDocument();
        var other = new PdfDocument();
        var g = doc.AddPage().Graphics;
        g.BeginMarkedContent(doc.Structure.Root.AddChild("P"));
        string before = g.ContentSoFar;
        foreach (var element in new[] { other.Structure.Root, other.Structure.Root.AddChild("P").AddChild("Span") })
        {
            var refused = Assert.Throws<ArgumentException>(() => g.BeginMarkedContent(element));
            Assert.Equal("element", refused.ParamName);
            Assert.Contains("Structure", refused.Message);
        }
        Assert.Equal("element", Assert.Throws<ArgumentNullException>(() => g.BeginMarkedContent(null!)).ParamName);
        // The paragraph that was open is open still.
        Assert.Equal(before, g.ContentSoFar);
        g.DrawString("text", Helvetica, PdfColor.Black, 10, 20);
        g.EndMarkedContent();
        Assert.Equal("P", Assert.Single(PageContent.Of(RoundTrip(doc).Pages[0]).Texts).Tag);
    }

    [Fact]
    public static void AnObjectOfAnotherOpenedFileIsNotSaved()
    {
        var other = Other(opened: true);
        // A dictionary of the other file, a reference out of it, and one inside something that was made here.
        PdfObject[] held = [other.Pages[0].Dictionary, other.Catalog["Pages"]!, new PdfRef(new PdfArray(new PdfObject[] { other.Catalog["Pages"]! }))];
        foreach (bool opened in new[] { false, true })
            foreach (var what in held)
            {
                var doc = new PdfDocument().WithText("own");
                if (opened) doc = RoundTrip(doc);
                doc.Catalog["X"] = what;
                foreach (bool reproducible in new[] { false, true })
                {
                    doc.Reproducible = reproducible;
                    string message = Assert.Throws<InvalidOperationException>(() => doc.ToArray()).Message;
                    Assert.Contains("of another opened file, in " + (what is PdfRef { File: null } ? "an object without a /Type" : "the document catalog"), message);
                    Assert.Contains("ImportPages", message);
                }
                // A file that is there stays as it is.
                string path = Path.Combine(Path.GetTempPath(), $"nuxpdf-117-{Guid.NewGuid():N}.pdf");
                try
                {
                    File.WriteAllText(path, "before");
                    Assert.Throws<InvalidOperationException>(() => doc.Save(path));
                    Assert.Equal("before", File.ReadAllText(path));
                }
                finally { File.Delete(path); }

                // What the message says to do works.
                doc.Catalog.Remove("X");
                doc.ImportPages(other);
                Assert.Contains(Secret, Everything(doc));
            }
        // The same file opened a second time is another file; objects made here belong to any document.
        byte[] file = other.ToArray();
        var (one, two) = (PdfDocument.Open(file), PdfDocument.Open(file));
        one.Trailer["Info"] = two.Catalog["Pages"]!;
        Assert.Contains("in the trailer", Assert.Throws<InvalidOperationException>(() => one.ToArray()).Message);
        one.Trailer["Info"] = new PdfRef(new PdfDictionary());
        one.ToArray();
    }

    /// <summary>
    /// Everything public that takes something of a document. A new one fails here until somebody has decided what
    /// it does with something of another document. Low-level objects (PdfObject and what is made from it) are looked
    /// at when the document is saved, so what takes those is not listed.
    /// </summary>
    [Fact]
    public static void EveryCallThatTakesSomethingOfADocumentIsKnown()
    {
        Type[] owned = [typeof(PdfPage), typeof(PdfStructureElement), typeof(PdfStructureTree), typeof(PdfOutlineItem), typeof(PdfOutline), typeof(PdfForm), typeof(PdfFormField), typeof(PdfGraphics), typeof(PdfDocumentInfo), typeof(PdfDocument)];
        bool Takes(ParameterInfo p) => owned.Any(type => type == p.ParameterType || type.MakeArrayType() == p.ParameterType || p.ParameterType.GetGenericArguments().Contains(type));
        var found = typeof(PdfDocument).Assembly.GetExportedTypes()
            .SelectMany(type => type.GetMembers(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly).OfType<MethodBase>())
            .Where(method => method.GetParameters().Any(Takes))
            .Select(method => $"{method.DeclaringType!.Name}.{method.Name}")
            .Order(StringComparer.Ordinal);
        Assert.Equal([
            "PdfDocument.ImportPages",              // copies the pages of another document
            "PdfDocument.ImportPages",              // with a say in what comes along
            "PdfDocument.Merge",                    // the same
            "PdfDocument.Merge",
            "PdfGraphics.BeginMarkedContent",
            "PdfGraphics.DrawPage",                 // copies what the page is drawn with: PlacedPageTests
            "PdfGraphics.DrawPage",
            "PdfOutline.Add",
            "PdfOutlineItem..ctor",                 // takes its document from the page; the lists refuse the item
            "PdfOutlineItem.Add",
            "PdfOutlineItem.set_Page",
            "PdfPage.AddLink",
        ], found);
        // The lists that can be changed and hold such things: they refuse one of another document (above).
        Assert.IsAssignableFrom<Collection<PdfOutlineItem>>(new PdfDocument().Outline.Items);
    }
}
