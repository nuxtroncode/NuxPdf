using static NuxPdf.PdfWarningLog;

namespace NuxPdf;

// Fonts with all weights in one file whose weight could not be drawn (NUXPDF-272).
public sealed partial class PdfDocument
{
    // The names of the fonts that were listed: the same file loaded twice is one font to the reader.
    private HashSet<string>? _weightsListed;

    // Fonts that were made for people to type in, with the number of glyphs that stayed as they are stored.
    private Dictionary<PdfFontFace, int>? _leftForTyping;

    /// <summary>Lists a font whose weights cannot be read at all, when it is first used in the document.</summary>
    internal void CheckWeight(PdfFontFace face)
    {
        if (face.WeightProblem is not { } found || !(_weightsListed ??= new()).Add(face.Name)) return;
        string message = $"The font {face.Name} holds all its weights in one file, and NuxPdf cannot read them: {found} It is drawn in the weight its outlines are stored in, which may be the thinnest, "
            + $"and bold text is imitated by thickening. {OneWeightPerFile}";
        _log.Note(PdfWarningKind.FontWeightNotDrawn, message);
        _textWarningListed?.Invoke(PdfWarningKind.FontWeightNotDrawn, message);
    }

    /// <summary>The letters of a font that people type in were made, and this many glyphs stayed as they are stored.</summary>
    internal void LeftForTyping(PdfFontFace face, int glyphs)
    {
        if (glyphs > 0) (_leftForTyping ??= new())[face] = glyphs;
    }

    private const string OneWeightPerFile = $"Use the font's file for one weight, such as Regular, and its Bold file as the bold face ({nameof(PdfFontFamily)}.{nameof(PdfFontFamily.FromFiles)}).";

    /// <summary>
    /// The fonts in which single glyphs are saved as they are stored, each with a message and the page the font is first used on (1
    /// where that is not known). It is known once the outlines are made, which is when the document is saved.
    /// </summary>
    internal List<(string Font, int Page, string Message)> GlyphsLeftAsStored()
    {
        var all = new List<(string, int, string)>();
        foreach (var (face, binding) in _fonts)
            if (binding.LeftAsStored is > 0 and var left) Add(face, left, binding.FirstOn is { } page ? NumberOf(page) : 1);
        foreach (var (face, left) in _leftForTyping ?? []) Add(face, left, 1);
        return all;

        void Add(PdfFontFace face, int left, int page) => all.Add((face.Name, Math.Max(1, page),
            $"The font {face.Name} holds all its weights in one file, and what it has for {(left == 1 ? "one glyph" : Say($"{left} glyphs"))} is damaged or costs more than NuxPdf reads. "
            + $"The rest of the text has the right weight, and these are drawn in the weight they are stored in, which may be the thinnest. {OneWeightPerFile}"));
    }

    /// <summary>Lists what <see cref="GlyphsLeftAsStored"/> found, each font once.</summary>
    private void ListGlyphsLeftAsStored()
    {
        foreach (var (font, _, message) in GlyphsLeftAsStored())
            if ((_weightsListed ??= new()).Add(font)) _log.Note(PdfWarningKind.FontWeightNotDrawn, message);
    }
}
