using NuxPdf;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// A drawing call that is refused leaves the page as it was before the call (NUXPDF-92): also what its callback
/// opened or closed. The glyphs it gave a font stay, as other pages may use them.
/// </summary>
public static class RefusedCallTests
{
    private static readonly PdfFont Helvetica = new(PdfFontFace.Helvetica, 12);

    [Fact]
    public static void WhatTheCallbackOfARefusedPathOpensOrEndsIsTakenBack()
    {
        var doc = new PdfDocument();
        var g = doc.AddPage().Graphics;
        var paragraph = doc.Structure.Root.AddChild("P");
        g.BeginMarkedContent(paragraph);
        g.DrawString("before", Helvetica, PdfColor.Black, 10, 20);
        string before = g.ContentSoFar;

        // A saved state, marked content of another element and an artifact, opened in the callback of a path that is refused.
        var figure = doc.Structure.Root.AddChild("Figure");
        Assert.Throws<ArgumentOutOfRangeException>(() => g.DrawPath(PdfPen.Black(), null, p =>
        {
            g.Save();
            g.BeginMarkedContent(figure);
            g.BeginArtifact();
            p.MoveTo(0, 0).LineTo(double.NaN, 1);
        }));
        Equal(before, g.ContentSoFar, "nothing of the call is in the content:");

        // Marked content is not begun inside an artifact, so the span is tagged only if the artifact was taken back.
        g.EndMarkedContent();
        var span = doc.Structure.Root.AddChild("Span");
        g.BeginMarkedContent(span);
        g.DrawString("span", Helvetica, PdfColor.Black, 10, 40);
        string open = g.ContentSoFar;

        // The span's marked content ended in the callback of a path whose callback throws.
        Assert.Throws<InvalidOperationException>(() => g.DrawPath(PdfPen.Black(), null, p =>
        {
            g.EndMarkedContent();
            throw new InvalidOperationException("the caller's own");
        }));
        Equal(open, g.ContentSoFar, "nothing of the second call is in the content:");
        g.DrawString("after", Helvetica, PdfColor.Black, 10, 60);
        g.EndMarkedContent();

        // The figure, put in the tree by the refused call, is put in it again after the span, where it is drawn.
        g.BeginMarkedContent(figure);
        g.DrawString("figure", Helvetica, PdfColor.Black, 10, 80);
        g.EndMarkedContent();
        var back = RoundTrip(doc);
        // Reading the content fails where a Q or an EMC has no q or BDC before it, or one is not closed.
        var page = PageContent.Of(back.Pages[0]);
        Equal("P Span Span Figure", string.Join(" ", page.Texts.Select(text => text.Tag)), "the text before and after is in the span:");
        var types = GuideTests.Elements(back.Catalog.GetDict("StructTreeRoot")!.Get("K")).Select(element => element.GetName("S")).ToList();
        Equal("Document P Span Figure", string.Join(" ", types), "the structure, in the order it was drawn:");
        var nums = back.Catalog.GetDict("StructTreeRoot")!.GetDict("ParentTree")!.GetArray("Nums")!;
        Equal(3, ((PdfArray)nums[1].Resolve()).Count, "the page has three marked-content ids:");
    }

    /// <summary>
    /// The glyphs a refused call gave a font stay in it: the font is the document's, and another page can have been
    /// given the same glyphs while the call ran, here in the callback of a path. Its text keeps them all.
    /// </summary>
    [Fact]
    public static void TheGlyphsAnotherPageWasGivenDuringARefusedCallStay()
    {
        var doc = new PdfDocument();
        var (g1, g2) = (doc.AddPage().Graphics, doc.AddPage().Graphics);
        var arimo = new PdfFont(PdfFontFamily.Arimo.Regular, 12);
        g1.DrawString("x", arimo, PdfColor.Black, 10, 20);
        Assert.Throws<ArgumentOutOfRangeException>(() => g1.DrawPath(PdfPen.Black(), null, p =>
        {
            g1.DrawString("a", arimo, PdfColor.Black, 10, 40);
            g2.DrawString("KLM on page two", arimo, PdfColor.Black, 10, 20);
            p.MoveTo(double.NaN, 0);
        }));
        byte[] pdf = TestOutput.Record(doc.ToArray());
        var pages = PageContent.OfAll(pdf);
        Equal("x", pages[0].AllText, "the text of page one:");
        Equal("KLM on page two", pages[1].AllText, "the text of page two:");
        Equal("KLM on page two", IndependentReader.TextOf(pdf, page: 2).Trim(), $"the text {IndependentReader.Name} reads on page two:");
    }
}
