using System.Text;
using NuxPdf.IO;
using NuxPdf.Objects;

namespace NuxPdf.Fonts;

/// <summary>
/// A TrueType font in a file that NuxPdf wrote, with the letters that are in it: see <see cref="TrueTypeFontFace"/>, which
/// wrote it. A font of another program is never taken for one: its map to Unicode has to be, to the byte, what NuxPdf writes.
/// </summary>
internal sealed class EmbeddedLetters
{
    // A map with a line for each of 65,536 codes has less than this. And how many widths are read for all fonts of a file.
    private const int MostText = 4 * 1024 * 1024, MostWidths = 2_000_000;

    private readonly PdfDictionary _font, _cid, _descriptor;
    private readonly PdfStream _file;
    private readonly PdfArray _widths;
    private readonly SortedDictionary<int, (int Glyph, string Text)> _letters;

    private EmbeddedLetters(PdfDictionary font, PdfDictionary cid, PdfDictionary descriptor, PdfStream file, PdfArray widths, SortedDictionary<int, (int Glyph, string Text)> letters) =>
        (_font, _cid, _descriptor, _file, _widths, _letters) = (font, cid, descriptor, file, widths, letters);

    /// <summary>What the font is made of. An object that another font has as well is not to be replaced for one of them.</summary>
    public IEnumerable<PdfObject> Parts => [_font.Get("DescendantFonts")!, _cid, _descriptor, _file, _font.Get("ToUnicode")!];

    /// <summary>Reads the fonts of a file. A map that several of them have is read once.</summary>
    public sealed class Reader(UnpackBudget budget)
    {
        private readonly Dictionary<PdfStream, SortedDictionary<int, (int Glyph, string Text)>?> _maps = new(ReferenceEqualityComparer.Instance);
        private int _widthsRead;

        /// <summary>The font, or null when NuxPdf did not write it, or somebody changed in it what is read here.</summary>
        public EmbeddedLetters? Read(PdfDictionary font)
        {
            if (font.GetName("Subtype") != "Type0" || font.GetName("Encoding") != "Identity-H" || !IsTagged(font.GetName("BaseFont"))
                || font.GetArray("DescendantFonts") is not { Count: 1 } descendants || descendants.Items[0].Resolve() is not PdfDictionary cid
                || cid.GetName("Subtype") != "CIDFontType2" || cid.GetName("CIDToGIDMap") != "Identity" || cid.GetName("BaseFont") != font.GetName("BaseFont")
                || cid.GetDict("FontDescriptor") is not { } descriptor || descriptor.ContainsKey("CIDSet") || descriptor.Get("FontFile2") is not PdfStream file
                || cid.GetArray("W") is not { } widths || widths.Count % 2 != 0 || (_widthsRead += widths.Count / 2) > MostWidths
                || font.Get("ToUnicode") is not PdfStream map) return null;
            if (!_maps.TryGetValue(map, out var known)) _maps[map] = known = ReadMap(map);
            if (known is null) return null;
            int count = 0;
            // The widths name each code, also 0, which the map to Unicode leaves out.
            int before = -1;
            for (int i = 0; i < widths.Count; i += 2)
            {
                if (widths.Items[i].Resolve() is not PdfNumber code || code.Value != code.AsInt || code.AsInt <= before || code.AsInt > 0xFFFF
                    || widths.Items[i + 1].Resolve() is not PdfArray { Count: 1 }) return null;
                before = code.AsInt;
                if (before == 0) continue;
                if (!known.ContainsKey(before)) return null;
                count++;
            }
            // Fonts that share a map have the same letters: they are kept once.
            return count == known.Count ? new(font, cid, descriptor, file, widths, known) : null;
        }

        private SortedDictionary<int, (int Glyph, string Text)>? ReadMap(PdfStream map)
        {
            if (budget.Unpack(map, MostText) is not { } text) return null;
            var letters = new SortedDictionary<int, (int Glyph, string Text)>();
            foreach (string line in Encoding.ASCII.GetString(text).Split('\n'))
            {
                // <0041> <00410301>
                if (line.Length < 9 || line[0] != '<' || line[5] != '>' || line[7] != '<' || line[^1] != '>' || (line.Length - 9) % 4 != 0) continue;
                if (!int.TryParse(line.AsSpan(1, 4), System.Globalization.NumberStyles.AllowHexSpecifier, null, out int code)) return null;
                // The range of all codes, which is written in the same way. Nothing is said of code 0.
                if (code == 0) continue;
                var characters = new StringBuilder();
                for (int at = 8; at < line.Length - 1; at += 4)
                {
                    if (!ushort.TryParse(line.AsSpan(at, 4), System.Globalization.NumberStyles.AllowHexSpecifier, null, out ushort unit)) return null;
                    characters.Append((char)unit);
                }
                letters[code] = (code, characters.ToString());
            }
            return Encoding.ASCII.GetBytes(TrueTypeFontFace.BuildToUnicode(letters)).AsSpan().SequenceEqual(text) ? letters : null;
        }
    }

    private static bool IsTagged(string? name)
    {
        if (name is not { Length: > 7 } || name[6] != '+') return false;
        for (int i = 0; i < 6; i++) if (!char.IsAsciiLetterUpper(name[i])) return false;
        return true;
    }

    /// <summary>The font with these letters only, as NuxPdf would have written it for them, or null when it is not to be changed: it has no others, or it cannot be read.</summary>
    /// <remarks>What else a program put into the font stays in it. The font itself stays as it is.</remarks>
    public PdfDictionary? With(HashSet<int> codes, UnpackBudget budget)
    {
        var some = new SortedDictionary<int, (int Glyph, string Text)>();
        var widths = new PdfArray();
        for (int i = 0; i < _widths.Count; i += 2)
        {
            int code = ((PdfNumber)_widths.Items[i].Resolve()).AsInt;
            if (!codes.Contains(code)) continue;
            some.Add(code, code == 0 ? (0, "") : _letters[code]);
            widths.Add(_widths.Items[i]);
            widths.Add(_widths.Items[i + 1]);
        }
        if (some.Count == _widths.Count / 2 || budget.Unpack(_file) is not { } data) return null;
        // A code that the font says nothing of may have an outline all the same.
        if (FontProgram.Embedded(data) is not { } whole) return null;
        byte[] subset = whole.Subset(codes);

        string name = TrueTypeFontFace.TagOf(some.Keys) + _font.GetName("BaseFont")![6..];
        var file = PdfStream.Create(subset);
        file.Dictionary.Set("Length1", (long)subset.Length);
        var descriptor = new PdfDictionary(_descriptor) { ["FontFile2"] = new PdfRef(file) };
        descriptor.Set("FontName", name);
        var cid = new PdfDictionary(_cid) { ["FontDescriptor"] = new PdfRef(descriptor), ["W"] = widths };
        cid.Set("BaseFont", name);
        var font = new PdfDictionary(_font)
        {
            ["DescendantFonts"] = new PdfArray(new PdfObject[] { new PdfRef(cid) }),
            ["ToUnicode"] = new PdfRef(PdfStream.Create(Encoding.ASCII.GetBytes(TrueTypeFontFace.BuildToUnicode(some)))),
        };
        font.Set("BaseFont", name);
        return font;
    }
}
