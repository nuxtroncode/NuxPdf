using System.Text;
using NuxPdf.Fonts;
using NuxPdf.Objects;

namespace NuxPdf;

/// <summary>
/// Several fonts as one, for a value of a form that is drawn in fonts the program gives (NUXPDF-283): each character is taken from the first
/// font that has it, whatever stands beside it, so that what measures a text and what draws it agree. Without kerning, as all text of a field is.
/// </summary>
internal sealed class FontsInOrder(PdfFontFace[] faces) : PdfFontFace
{
    /// <summary>Their names, for a message.</summary>
    public override string Name { get; } = string.Join(", ", faces.Select(face => face.Name));
    public int Count => faces.Length;
    public override double Ascent => faces[0].Ascent;
    public override double Descent => faces[0].Descent;
    public override double LineHeightFactor => faces[0].LineHeightFactor;
    internal override double CapHeight => faces[0].CapHeight;
    internal override bool HasAscii => faces[0].HasAscii;

    /// <summary>The font that draws a character, or the first one for a character that none has.</summary>
    internal override PdfFontFace For(int codePoint)
    {
        foreach (var face in faces) if (face.Has(codePoint)) return face;
        return faces[0];
    }

    internal override bool Has(int codePoint) => For(codePoint).Has(codePoint);
    public override double GetAdvance(int codePoint) => For(codePoint).GetAdvance(codePoint);
    internal override double WrittenAdvance(int codePoint) => For(codePoint).WrittenAdvance(codePoint);
    internal override bool TakesNoRoom(int codePoint) => For(codePoint).TakesNoRoom(codePoint);
    /// <summary>A letter goes with its marks: in the first font that has all of them.</summary>
    internal override LetterWithMarks? WithMarks(string letterAndMarks)
    {
        foreach (var face in faces)
            if (letterAndMarks.EnumerateRunes().All(rune => face.Printable(rune.Value) is var c && (c < 0 || face.Has(c))))
                return face.WithMarks(letterAndMarks) is { } its ? its with { Glyphs = [.. its.Glyphs.Select(glyph => glyph with { Face = face })] } : null;
        return null;
    }
    internal override bool PlacesBeside(int mark) => For(mark).PlacesBeside(mark);
    internal override bool? MarkMeets(int letter, int mark) => For(letter).MarkMeets(letter, mark);
    internal override FontBinding Bind(PdfDocument doc) => throw new NotSupportedException();
}

/// <summary>
/// Writes the text of one drawing in <see cref="FontsInOrder"/>, with a change of font where the next character is in another one. A font gets to be one
/// of the document only when something is drawn in it. The drawing has them as NuxF, NuxF1 and so on.
/// </summary>
internal sealed class DrawnInOrder(FontsInOrder fonts, Func<PdfFontFace, FontBinding> bind) : FontBinding
{
    private readonly List<(PdfFontFace Face, FontBinding Binding)> _used = [];
    private string _size = "";
    private int _now = -1;

    /// <summary>Starts a text of a size. The font is named before the first character.</summary>
    public void Start(string size) => (_size, _now) = (size, -1);

    /// <summary>The fonts that were drawn in, in the order they came: at least one.</summary>
    public IReadOnlyList<(PdfFontFace Face, FontBinding Binding)> Used
    {
        get
        {
            if (_used.Count == 0) Use(fonts.For(' '));
            return _used;
        }
    }

    public override void Encode(string text, StringBuilder sb, bool kerning)
    {
        int from = 0, at = 0;
        PdfFontFace? face = null;
        foreach (var rune in text.EnumerateRunes())
        {
            // What is not drawn goes along with what comes before it.
            if (fonts.Printable(rune.Value) is >= 0 and var drawn && fonts.For(drawn) is var next && !ReferenceEquals(next, face))
            {
                if (face is not null) { Write(face, text[from..at], sb); sb.Append(' '); from = at; }
                face = next;
            }
            at += rune.Utf16SequenceLength;
        }
        Write(face ?? fonts.For(' '), text[from..], sb);
    }

    public override void Encode(LetterWithMarks.Glyph glyph, StringBuilder sb) => Turn(glyph.Face!, sb).Encode(glyph, sb);

    private void Write(PdfFontFace face, string text, StringBuilder sb) => Turn(face, sb).Encode(text, sb, kerning: false);

    // Names the font where it is not the one that was drawn in last.
    private FontBinding Turn(PdfFontFace face, StringBuilder sb)
    {
        int at = Use(face);
        if (at != _now) sb.Append('/').Append(NameOf(at)).Append(' ').Append(_size).Append(ChangesFont);
        _now = at;
        return _used[at].Binding;
    }

    /// <summary>What a change of font ends with, before the text.</summary>
    public const string ChangesFont = " Tf ";

    private int Use(PdfFontFace face)
    {
        int at = _used.FindIndex(one => ReferenceEquals(one.Face, face));
        if (at >= 0) return at;
        _used.Add((face, bind(face)));
        return _used.Count - 1;
    }

    public static string NameOf(int at) => at == 0 ? "NuxF" : PdfWarningLog.Say($"NuxF{at}");
}
