namespace NuxPdf.Signing;

/// <summary>
/// Where a signature shows on a page, and what it shows there: the name on the certificate, the date and time and the reason,
/// or what <see cref="Draw"/> draws. The signature is as good without a box: the box is a picture, and what counts is what
/// a viewer says of the signature.
/// </summary>
/// <remarks>In a file that says it is PDF/UA (<see cref="PdfDocument.PdfUA"/>) the signature gets a tag and words for a screen reader. In another a box has no tag.</remarks>
public sealed class PdfSignatureBox
{
    /// <summary>A place on a page.</summary>
    /// <param name="pageIndex">The page. The first one is 0.</param>
    /// <param name="area">The place in points, from the top left corner of the page as it is seen, also where the page is turned.</param>
    public PdfSignatureBox(int pageIndex, PdfRect area)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(pageIndex);
        (PageIndex, Area) = (pageIndex, area);
    }

    /// <summary>The page. The first one is 0.</summary>
    public int PageIndex { get; }

    /// <summary>The place in points, from the top left corner of the page as it is seen.</summary>
    public PdfRect Area { get; }

    /// <summary>
    /// Draws what the box shows, in place of the name, the date and the reason: a picture of a signature, for one. It is given
    /// the size of the box, and draws from its top left corner. Null for the text.
    /// </summary>
    public Action<PdfGraphics, PdfSize>? Draw { get; init; }
}
