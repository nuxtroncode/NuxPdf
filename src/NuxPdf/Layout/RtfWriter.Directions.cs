using System.Text;
using System.Text.RegularExpressions;
using NuxPdf.Fonts;

namespace NuxPdf.Layout;

// Text from right to left in RTF (NUXPDF-248). The word processor finds the order of a line itself, by the same rules of Unicode. It has to be told where the
// lines begin, and for which of its two sets of fonts and sizes a run of text is written.
internal sealed partial class RtfWriter
{
    /// <summary>Where a table says the direction of what is in it.</summary>
    private bool? _direction;
    private bool FromRight => _direction ?? _doc.TurnsRight;

    private bool _turned;   // the paragraph that is being written begins at the right
    private bool _mixed;    // it does, or has letters from right to left
    private bool _plain;    // it has letters from left to right alone, whose order is their own also where it begins at the right
    private string? _language; // the language it has itself

    /// <summary>Finds the direction of a paragraph that is written next, or, without one, of an entry of the style sheet.</summary>
    private void Turn(ParagraphFormat format, Paragraph? p)
    {
        _language = format.Language;
        _turned = format.Language is { } its ? LayoutEngine.IsRightToLeft(its) : FromRight;
        _plain = _turned && p is { ListMarker: null or "" } && !p.Inlines.Exists(static inline => inline.Kind == InlineKind.Tab || inline.Text.Contains('\t'))
            && Bidi.Letters(string.Concat(p.Inlines.Select(static inline => inline.Text))) is (0, > 0);
        _mixed = _turned || p != null && LayoutEngine.MayTurn(p);
        // The order of a line starts from the right where most letters do, as on the page: U+202B says so for the text alone, and the paragraph, its marker and its
        // indents stay at the left. LibreOffice forgets the direction of a footnote's last paragraph, so that one has it too.
        _embedded = _mixed && p != null && (!_turned || !_plain && p.Inlines is [{ Kind: InlineKind.NoteNumber }, ..])
            && Bidi.Letters(string.Concat(p.Inlines.Select(static inline => inline.Text))) is var (right, left) && right > (_turned ? 0 : left);
    }

    private bool _embedded; // the text of the paragraph says itself that its order starts from the right

    // U+200F at the end: LibreOffice shows a page number that ends the text at its other end without it.
    /// <summary>Begins or ends what goes from the right, for a line of a paragraph that says so itself.</summary>
    private void Embed(RtfText sb, ResolvedStyle s, bool begin)
    {
        if (!_embedded) return;
        sb.Append('{');
        // Small: a font without this sign has it from another one, whose lines may be higher.
        RunFormat(sb, s with { Size = 1 }, "\u05D0");
        sb.Append(Escape(begin ? "\u202B" : "\u200F\u202C")).Append('}');
    }

    [GeneratedRegex("\r\n|[\n\r\u2028\u2029](?!$)", RegexOptions.CultureInvariant)]
    private static partial Regex LineEnd();

    private void DirectionOfRun(RtfText sb, ResolvedStyle s, string? text)
    {
        var (right, left) = text is null ? default : Bidi.Letters(text);
        if (right == 0 && (left > 0 || !_turned)) return;
        sb.Append("\\rtlch\\af").Append(Font(s.Font)).Append("\\afs").Append((int)Math.Round(s.Size * 2));
        if (s.Bold) sb.Append("\\ab");
        if (s.Italic) sb.Append("\\ai");
        // Of such letters a word processor takes the language from here, and that of the others from \lang.
        if (RtfLanguage(s.Extras?.Language ?? _language) is { } language) sb.Append("\\alang").Append(language);
    }

    /// <summary>The text with a left-to-right mark before each sign that belongs to a number, which would be shown behind the number otherwise.</summary>
    private string WithSigns(string text, bool code = false)
    {
        if (!_mixed) return text;
        // Code keeps its own order, as on the page: "f()" has its brackets behind it.
        if (code) return "\u200E" + text + "\u200E";
        StringBuilder? marked = null;
        int done = 0;
        for (int i = 0; i < text.Length - 1; i++)
        {
            if (!Bidi.IsSignOfNumber(text, i)) continue;
            (marked ??= new()).Append(text, done, i - done).Append('\u200E');
            done = i;
        }
        text = marked is null ? text : marked.Append(text, done, text.Length - done).ToString();
        // The end of a line ends what goes from the right.
        return _embedded && text.AsSpan().IndexOfAny("\n\r\u2028\u2029") >= 0 ? LineEnd().Replace(text, "$0\u202B") : text;
    }
}
