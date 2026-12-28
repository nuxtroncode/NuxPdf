using System.Collections.Concurrent;
using System.Text;
using NuxPdf.Objects;

namespace NuxPdf.Fonts;

/// <summary>One of the standard PDF fonts, limited to the Windows-1252 character set.</summary>
internal sealed class StandardFontFace : PdfFontFace
{
    private static readonly ConcurrentDictionary<string, StandardFontFace> Cache = new();
    private readonly CoreFontMetrics.Entry _m;

    private StandardFontFace(CoreFontMetrics.Entry m) => _m = m;

    public static StandardFontFace Get(string name) =>
        Cache.GetOrAdd(name, n => new StandardFontFace(CoreFontMetrics.All.First(e => e.Name == n)));

    public override string Name => _m.Name;
    // The closest fonts that word processors have installed.
    public override string FamilyName => _m.Name.StartsWith("Helvetica", StringComparison.Ordinal) ? "Arial" : _m.Name.StartsWith("Times", StringComparison.Ordinal) ? "Times New Roman" : "Courier New";
    public override double Ascent => _m.Ascender / 1000.0;
    public override double Descent => -_m.Descender / 1000.0;
    public override double LineHeightFactor => 1.15;

    public override double GetAdvance(int codePoint)
    {
        if (codePoint < 32) return 0;
        int code = ToWinAnsi(codePoint);
        if (code < 32) code = '?';
        return _m.Widths[code - 32] / 1000.0;
    }

    // Unicode values of cp1252 bytes 0x80..0x9F (0 = unassigned).
    private static readonly int[] High =
    {
        0x20AC, 0, 0x201A, 0x0192, 0x201E, 0x2026, 0x2020, 0x2021, 0x02C6, 0x2030, 0x0160, 0x2039, 0x0152, 0, 0x017D, 0,
        0, 0x2018, 0x2019, 0x201C, 0x201D, 0x2022, 0x2013, 0x2014, 0x02DC, 0x2122, 0x0161, 0x203A, 0x0153, 0, 0x017E, 0x0178,
    };

    /// <summary>The character that a byte of Windows-1252 stands for, or -1 for one that stands for none.</summary>
    internal static int FromWinAnsi(int code) =>
        code is >= 32 and <= 126 or >= 0xA0 and <= 0xFF ? code : code is >= 0x80 and < 0xA0 && High[code - 0x80] is > 0 and int c ? c : -1;

    /// <summary>Maps a code point to its Windows-1252 byte, or -1 if it has none.</summary>
    internal static int ToWinAnsi(int cp)
    {
        if (cp >= 32 && cp <= 126) return cp;
        if (cp >= 0xA0 && cp <= 0xFF) return cp;
        if (cp > 0xFF) { int i = Array.IndexOf(High, cp); if (i >= 0) return 0x80 + i; }
        return -1;
    }

    // A standard font is written in Windows-1252, so it draws what that encoding has.
    internal override bool Has(int codePoint) => ToWinAnsi(codePoint) >= 0;
    internal override bool HasAscii => true;

    internal override FontBinding Bind(PdfDocument doc) => new Binding(this);

    private sealed class Binding : FontBinding
    {
        private readonly StandardFontFace _face;

        public Binding(StandardFontFace face)
        {
            _face = face;
            var d = new PdfDictionary();
            d.Set("Type", "Font");
            d.Set("Subtype", "Type1");
            d.Set("BaseFont", face.Name);
            d.Set("Encoding", "WinAnsiEncoding");
            Ref.Value = d;
        }

        public override void Encode(string text, StringBuilder sb, bool kerning)
        {
            sb.Append('(');
            foreach (var rune in text.EnumerateRunes())
            {
                int cp = _face.Printable(rune.Value);
                if (cp < 0) continue;
                int b = ToWinAnsi(cp);
                if (b < 0) b = '?';
                if (b is '(' or ')' or '\\') sb.Append('\\').Append((char)b);
                else if (b < 127) sb.Append((char)b);
                else sb.Append('\\').Append(Convert.ToString(b, 8).PadLeft(3, '0'));
            }
            sb.Append(") Tj");
        }
    }
}
