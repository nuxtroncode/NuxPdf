using static NuxPdf.PdfWarningLog;

namespace NuxPdf;

// Codes that were drawn too small to be read (NUXPDF-188).
public sealed partial class PdfDocument
{
    /// <summary>How many codes a document lists as too small. One more warning then says there are more.</summary>
    internal const int MostSmallCodes = 100;
    private int _smallCodes;

    internal void CodeIsTooSmall(PdfPage page, string message)
    {
        if (_smallCodes > MostSmallCodes) return;
        int number = _pages.IndexOf(page) + 1;
        _log.Note(PdfWarningKind.BarcodeTooSmall, _smallCodes++ == MostSmallCodes
            ? Say($"More than {MostSmallCodes} codes of this document are too small to be read safely. The first {MostSmallCodes} are listed, and the others are not.")
            : (number > 0 ? Say($"Page {number}: ") : "A page that is not in the document: ") + message);
    }
}
