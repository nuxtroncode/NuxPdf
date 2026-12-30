using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using NuxPdf.Fonts;
using NuxPdf.IO;
using NuxPdf.Objects;

namespace NuxPdf.Reading;

/// <summary>A font of a file as far as reading text needs it: how long its codes are, how wide each is and what it stands for.</summary>
internal sealed class ReadFont
{
    /// <summary>What a code stands for. <paramref name="Text"/> is null when the file does not tell.</summary>
    public readonly record struct Letter(string? Text, double Width);

    private readonly Dictionary<long, Letter> _letters = [];
    private readonly ToUnicodeMap? _map;
    private readonly bool _composite;
    private readonly string? _baseEncoding;
    private readonly Dictionary<int, string?>? _byCode;
    private readonly PdfArray? _simpleWidths;
    private readonly int _firstChar;
    private readonly double _missingWidth, _scale = 0.001;
    private readonly CoreFontMetrics.Entry? _core;
    private readonly Dictionary<int, double>? _wide;
    private readonly List<(int From, int To, double Width)> _wideRanges = [];
    private readonly double _defaultWidth = 1;
    private readonly ToUnicodeMap? _codes;   // the CMap that /Encoding is, for how long codes are and their CIDs
    private readonly Encoding? _legacy;
    private readonly int _addToLegacy;
    private readonly bool _utf16;
    private readonly Dictionary<int, int>? _ofGlyphs;
    private readonly byte[]? _toGlyphs;
    private readonly bool _isSymbol;
    // For a font for Chinese, Japanese or Korean: which collection its glyph numbers are of, and the number of a space and of ! where letters of the West are half as wide.
    private readonly string? _ordering;
    private readonly int _space, _firstNarrow;
    // Symbol or ZapfDingbats, for their widths.
    private readonly string? _signs;

    /// <summary>Whether text runs from top to bottom.</summary>
    public bool Vertical { get; }
    public double Ascent { get; } = 0.75;
    public double Descent { get; } = -0.25;

    private readonly FontsRead _among;

    // The largest that each is read from: a map of 65,536 codes has less than 2 MB, and a font of Chinese, Japanese or Korean 30 MB.
    private const int MostOfMap = 8 << 20, MostOfProgram = 64 << 20;

    public ReadFont(PdfDictionary font, ReadingWork work, FontsRead among)
    {
        _among = among;
        work.Take(10_000);
        among.Holds(1_000);
        byte[]? Try(PdfStream stream, int most = MostOfMap) => work.DataOf(stream, most, "a font");
        // What several fonts share is read once: the map of all glyphs is often the same for each weight.
        ToUnicodeMap? Map(PdfStream stream) => among.Shared(stream, "map", () =>
        {
            if (Try(stream) is not { } data) return null;
            var map = ToUnicodeMap.Read(data);
            work.Take(20L * map.Entries);
            among.Holds(70L * map.Entries);
            return map;
        });
        // The same for what a font program says of its codes.
        SaidOfCodes? Said(PdfStream stream, string what, int most, Func<byte[], SaidOfCodes> read) => among.Shared(stream, what, () =>
        {
            if (Try(stream, most) is not { } program) return null;
            var said = read(program);
            work.Take(50L * (said.Characters?.Count ?? 0));
            among.Holds(100L * (said.Characters?.Count ?? 0));
            return said;
        });
        _composite = font.GetName("Subtype") == "Type0";
        if (font.Get("ToUnicode") is PdfStream map) _map = Map(map);
        var cid = _composite ? (font.GetArray("DescendantFonts") is { Count: > 0 } many ? many[0] as PdfDictionary : font.GetDict("DescendantFonts")) : null;
        var descriptor = (cid ?? font).GetDict("FontDescriptor");
        string name = (font.GetName("BaseFont") ?? "").Split('+')[^1];
        _isSymbol = name.StartsWith("Symbol", StringComparison.Ordinal);
        if (descriptor is not null)
        {
            double up = descriptor.GetNumber("Ascent") ?? 0, down = descriptor.GetNumber("Descent") ?? 0;
            if (down > 0) down = -down;
            if (up is >= 400 and <= 1300 && down is >= -600 and <= 0 && up - down >= 500) (Ascent, Descent) = (up / 1000, down / 1000);
        }
        if (_composite)
        {
            _wide = [];
            if (cid is not null)
            {
                _defaultWidth = (cid.GetNumber("DW") ?? 1000) / 1000;
                ReadWidths(cid.GetArray("W"), work);
                work.Take(50L * (_wide.Count + _wideRanges.Count));
                among.Holds(50L * (_wide.Count + _wideRanges.Count));
            }
            var encoding = font.Get("Encoding");
            string named = (encoding as PdfName)?.Value ?? "";
            if (encoding is PdfStream own)
            {
                Vertical = own.Dictionary.GetInt("WMode") == 1;
                _codes = Map(own);
                if (_codes is { HasLengths: false }) _codes = null;
            }
            else
            {
                Vertical = named.EndsWith("-V", StringComparison.Ordinal) || named == "V";
                (_legacy, _addToLegacy, _utf16) = Predefined(named);
            }
            if (cid?.GetDict("CIDSystemInfo") is { } system && system.GetText("Registry") == "Adobe") _ordering = system.GetText("Ordering");
            (_space, _firstNarrow) = Narrow(named);
            if (_map is null && cid?.GetName("Subtype") == "CIDFontType2" && descriptor?.Get("FontFile2") is PdfStream file)
            {
                _ofGlyphs = among.Shared(file, "characters of glyphs", () =>
                {
                    if (Try(file, MostOfProgram) is not { } program) return null;
                    var characters = CharactersOfGlyphs(program, work);
                    work.Take(50L * (characters?.Count ?? 0));
                    among.Holds(50L * (characters?.Count ?? 0));
                    return characters;
                });
                if (_ofGlyphs is not null && cid.Get("CIDToGIDMap") is PdfStream toGlyphs)
                    _toGlyphs = among.Shared(toGlyphs, "glyphs", () => { byte[]? all = Try(toGlyphs); among.Holds(all?.Length ?? 0); return all; });
            }
            return;
        }

        bool type3 = font.GetName("Subtype") == "Type3";
        if (type3)
        {
            _scale = font.GetArray("FontMatrix") is { Count: >= 6 } m ? Math.Sqrt(m.Number(0) * m.Number(0) + m.Number(1) * m.Number(1)) : 0.001;
            if (font.GetArray("FontBBox") is { Count: >= 4 } box && font.GetArray("FontMatrix") is { Count: >= 6 } matrix)
            {
                double low = box.Number(1) * matrix.Number(3), high = box.Number(3) * matrix.Number(3);
                if (low > high) (low, high) = (high, low);
                if (high - low is > 0.3 and < 3 && low <= 0) (Ascent, Descent) = (high, low);
            }
        }
        _simpleWidths = font.GetArray("Widths");
        _firstChar = font.GetInt("FirstChar");
        _missingWidth = descriptor?.GetNumber("MissingWidth") ?? 0;
        _core = Core(name);
        if (_core is not null && descriptor is null) (Ascent, Descent) = (_core.Ascender / 1000.0, _core.Descender / 1000.0);

        string? standard = _isSymbol ? "Symbol" : name.StartsWith("ZapfDingbats", StringComparison.Ordinal) ? "ZapfDingbats" : null;
        _signs = standard;
        var said2 = font.Get("Encoding");
        var described = said2 as PdfDictionary;
        _baseEncoding = (said2 as PdfName)?.Value ?? described?.GetName("BaseEncoding");
        // Codes of its own, which the font program gives names.
        bool isTrueType = font.GetName("Subtype") == "TrueType", itsOwn = false, saysStandard = false;
        if (_baseEncoding is null && descriptor?.Get("FontFile") is PdfStream type1
            && Said(type1, "names of Type 1", MostOfMap, program => { var names = NamesInType1(program, out bool own); return new(names, own, false); }) is { } letters)
            (_byCode, itsOwn, _) = letters;
        if (_baseEncoding is null && _byCode is null && descriptor?.Get("FontFile3") is PdfStream cff
            && Said(cff, "names of CFF", MostOfProgram, program => { var names = NamesInFonts.OfCff(program, work, out bool isStandard); return new(names, names is not null, isStandard); }) is { } outlines)
            (_byCode, itsOwn, saysStandard) = outlines;
        // A font for signs, as its descriptor says or everybody knows, has codes that mean what its glyphs show: a scroll, an arrow, a letter perhaps. Only the
        // font tells, and where it does not, the character is unknown. It is not the letter that other fonts have at that code.
        bool ofSigns = standard is null && ((descriptor?.GetInt("Flags") ?? 0) & 36) == 4;
        bool untold = among.IsNone(font) || standard is null && (Signs.Any(sign => name.StartsWith(sign, StringComparison.OrdinalIgnoreCase)) || _baseEncoding is null && (type3 || itsOwn || ofSigns && !saysStandard && (_byCode is not null || descriptor?.Get("FontFile") is null)));
        if (untold && isTrueType && _byCode is null && descriptor?.Get("FontFile2") is PdfStream trueType)
            _byCode = Said(trueType, "characters of codes", MostOfProgram, program => new(CharactersOfCodes(program, work), false, false))?.Characters;
        // A TrueType font that is not told otherwise is read by its own table, and nearly all of those that have ASCII have it as Windows has.
        _baseEncoding ??= standard ?? (isTrueType ? "WinAnsiEncoding" : "StandardEncoding");
        if (untold) _baseEncoding = null;
        if (standard is not null && said2 is null) _baseEncoding = standard;
        if (described?.GetArray("Differences") is { } differences)
        {
            // What the program says is there for other fonts too.
            _byCode = _byCode is null ? [] : new(_byCode);
            int code = 0, count = Math.Min(differences.Count, 5000);
            work.Take(10L * (_byCode.Count + count));
            for (int i = 0; i < count; i++)
                switch (differences[i])
                {
                    case PdfNumber number: code = number.AsInt; break;
                    case PdfName glyph: _byCode[code++] = GlyphNames.TextOf(glyph.Value); break;
                }
        }
    }

    // What a font program says of its codes: their characters, that these are its own, and that they are those of the standard encoding.
    private sealed record SaidOfCodes(Dictionary<int, string?>? Characters, bool IsItsOwn, bool IsStandard);

    // Fonts whose glyphs are pictures, whatever encoding the file names for them.
    private static readonly string[] Signs = ["Wingdings", "Webdings", "Marlett", "MT Extra", "MTExtra"];

    private static CoreFontMetrics.Entry? Core(string name)
    {
        bool bold = name.Contains("Bold", StringComparison.OrdinalIgnoreCase), italic = name.Contains("Italic", StringComparison.OrdinalIgnoreCase) || name.Contains("Oblique", StringComparison.OrdinalIgnoreCase);
        int family = name.StartsWith("Helvetica", StringComparison.Ordinal) || name.StartsWith("Arial", StringComparison.Ordinal) ? 0 : name.StartsWith("Times", StringComparison.Ordinal) ? 4 : name.StartsWith("Courier", StringComparison.Ordinal) ? 8 : -1;
        return family < 0 ? null : CoreFontMetrics.All[family + (italic ? 2 : 0) + (bold ? 1 : 0)];
    }

    private void ReadWidths(PdfArray? widths, ReadingWork work)
    {
        if (widths is null) return;
        int left = 200_000;
        int i = 0;
        for (; i + 1 < widths.Count && left > 0;)
        {
            int from = widths[i] is PdfNumber a ? a.AsInt : 0;
            if (widths[i + 1] is PdfArray each)
            {
                for (int k = 0; k < each.Count && left-- > 0; k++) _wide![from + k] = each.Number(k) / 1000;
                i += 2;
            }
            else
            {
                if (i + 2 >= widths.Count) break;
                int to = Math.Min(widths[i + 1] is PdfNumber b ? b.AsInt : 0, 0xFFFF);
                left--;
                if (from <= to) _wideRanges.Add((from, to, widths.Number(i + 2) / 1000));
                i += 3;
            }
        }
        work.Take(i + 200_000L - Math.Max(0, left));
        _wideRanges.Sort((one, other) => one.From.CompareTo(other.From));
    }

    // The encodings in which the letters of ASCII are the glyphs of half the width, by the CMaps of the collections.
    private static (int Space, int First) Narrow(string encoding) => encoding switch
    {
        "90ms-RKSJ-H" or "90ms-RKSJ-V" or "EUC-H" or "EUC-V" or "RKSJ-H" or "RKSJ-V" or "Ext-RKSJ-H" or "Ext-RKSJ-V" or "Add-RKSJ-H" or "Add-RKSJ-V" or "UniJIS-UCS2-HW-H" or "UniJIS-UCS2-HW-V" => (231, 232),
        "GB-EUC-H" or "GB-EUC-V" or "GBK-EUC-H" or "GBK-EUC-V" => (7716, 814),
        "ETen-B5-H" or "ETen-B5-V" => (13648, 13649),
        "KSC-EUC-H" or "KSC-EUC-V" or "KSCms-UHC-HW-H" or "KSCms-UHC-HW-V" => (8094, 8095),
        _ => default,
    };

    // Of a font whose encoding gives characters: the widths of the file are those of glyph numbers, which the collection knows.
    private double WidthOf(string text)
    {
        int cid = _space > 0 && text is [>= ' ' and <= '~'] ? text[0] == ' ' ? _space : _firstNarrow + text[0] - '!' : GlyphCollection.Of(_ordering)?.NumberOf(text) ?? -1;
        return cid > 0 ? WidthOf(cid) : text is [< (char)0x100] ? 0.5 : _defaultWidth;
    }

    private double WidthOf(int cid)
    {
        if (_wide!.TryGetValue(cid, out double width)) return width;
        int last = ToUnicodeMap.Last(_wideRanges.Count, i => _wideRanges[i].From <= cid);
        return last >= 0 && cid <= _wideRanges[last].To ? _wideRanges[last].Width : _defaultWidth;
    }

    // The CMaps that the standard names. Those of Unicode need no table, and .NET has the code pages of the others.
    private static (Encoding?, int, bool) Predefined(string name)
    {
        if (name.StartsWith("Identity", StringComparison.Ordinal)) return default;
        if (name.Contains("UCS2", StringComparison.Ordinal) || name.Contains("UTF16", StringComparison.Ordinal)) return (null, 0, true);
        int page = name switch
        {
            "H" or "V" or "EUC-H" or "EUC-V" => 20932,
            _ when name.Contains("RKSJ", StringComparison.Ordinal) => 932,
            _ when name.StartsWith("GBK2K", StringComparison.Ordinal) => 54936,
            _ when name.StartsWith("GB", StringComparison.Ordinal) => 936,
            _ when name.Contains("B5", StringComparison.Ordinal) => 950,
            _ when name.StartsWith("KSC-Johab", StringComparison.Ordinal) => 1361,
            _ when name.StartsWith("KSC", StringComparison.Ordinal) => 949,
            _ => 0,
        };
        if (page == 0) return default;
        return (CodePagesEncodingProvider.Instance.GetEncoding(page), name is "H" or "V" ? 0x8080 : 0, false);
    }

    /// <summary>Takes the next code from a string.</summary>
    public Letter Next(ReadOnlySpan<byte> shown, ref int at, ReadingWork work, out bool isSpaceCode)
    {
        int code, length = 1;
        if (!_composite) code = shown[at];
        else if (_codes is not null) { work.Take(4L * _codes.Lengths); (code, length) = _codes.Next(shown[at..]); }
        else if (_legacy is not null && _addToLegacy == 0 && !IsLead(shown[at])) code = shown[at];
        else if (_legacy?.CodePage == 54936 && at + 3 < shown.Length && shown[at + 1] is >= 0x30 and <= 0x39) (code, length) = (BinaryPrimitives.ReadInt32BigEndian(shown[at..]), 4);
        else if (at + 1 < shown.Length) (code, length) = (shown[at] << 8 | shown[at + 1], 2);
        else code = shown[at];
        // A character of two units, such as a rare one in a Japanese name.
        if (_utf16 && code is >= 0xD800 and < 0xDC00 && at + 3 < shown.Length && (shown[at + 2] & 0xFC) == 0xDC) (code, length) = (char.ConvertToUtf32((char)code, (char)(shown[at + 2] << 8 | shown[at + 3])), 4);
        isSpaceCode = length == 1 && code == 32;
        at += length;
        long key = (long)length << 32 | (uint)code;
        if (_letters.TryGetValue(key, out var letter)) return letter;
        letter = Read(code, length);
        long holds = 50 + 2L * (letter.Text?.Length ?? 0);
        work.Take(holds);
        if (_letters.Count < 100_000) { _letters[key] = letter; _among.Holds(holds); }
        return letter;
    }

    private bool IsLead(byte b) => b >= 0x81 && b != 0xFF && !(_legacy!.CodePage == 932 && b is >= 0xA0 and <= 0xDF);

    private Letter Read(int code, int length)
    {
        string? text = _map?.TextOf(code, length);
        // A character that stands for nothing says as little as none, and one for private use says something only to the font.
        // Word writes the signs of the font Symbol so, 0xF000 and the code of the sign.
        if (text is { Length: 1 } && text[0] is >= '\uF020' and <= '\uF0FF' && _isSymbol) text = GlyphNames.Standard("Symbol", text[0] & 0xFF);
        bool isPrivate = text is [>= '\uE000' and <= '\uF8FF', ..];
        if (text is not null && SaysNothing(text)) text = null;
        if (!_composite)
        {
            if (text is null && !(_byCode is not null && _byCode.TryGetValue(code, out text)) && !isPrivate && _baseEncoding is not null) text = GlyphNames.Standard(_baseEncoding, code);
            if (text is not null && SaysNothing(text)) text = null;
            double width;
            if (_simpleWidths is not null && (long)code - _firstChar is >= 0 and var place && place < _simpleWidths.Count) width = _simpleWidths.Number((int)place) * _scale;
            else if (_simpleWidths is null && _core is not null)
                width = text is { Length: > 0 } && StandardFontFace.ToWinAnsi(text[0]) is >= 32 and int ansi && ansi - 32 < _core.Widths.Length ? _core.Widths[ansi - 32] / 1000.0 : 0.5;
            else if (_simpleWidths is null && _signs is not null && ReadingTables.WidthOf(_signs, code) is > 0 and int wideSign) width = wideSign / 1000.0;
            else width = _simpleWidths is null && _missingWidth == 0 ? 0.5 : _missingWidth * _scale;
            return new Letter(Plain(text), width);
        }
        int cid = _codes is not null ? _codes.CidOf(code, length) : code;
        if (text is null && _utf16) text = code is >= 0xD800 and < 0xE000 ? null : char.ConvertFromUtf32(code);
        if (text is null && _legacy is not null)
        {
            int own = code + _addToLegacy;
            string read = _legacy.GetString(length == 4 ? [(byte)(own >> 24), (byte)(own >> 16), (byte)(own >> 8), (byte)own] : length == 1 && _addToLegacy == 0 ? [(byte)own] : [(byte)(own >> 8), (byte)own]);
            if (read.Length > 0 && !read.Contains('\uFFFD') && read[0] != '?') text = read;
        }
        if (text is null && _ofGlyphs is not null)
        {
            int glyph = _toGlyphs is null ? cid : 2 * cid + 1 < _toGlyphs.Length ? _toGlyphs[2 * cid] << 8 | _toGlyphs[2 * cid + 1] : 0;
            if (_ofGlyphs.TryGetValue(glyph, out int character)) text = new Rune(character).ToString();
        }
        if (text is null && !_utf16 && _legacy is null) text = GlyphCollection.Of(_ordering)?.TextOf(cid);
        double wide = _utf16 || _legacy is not null ? text is null ? _defaultWidth : WidthOf(text) : WidthOf(cid);
        return new Letter(Plain(text), wide);
    }

    private static bool SaysNothing(string text) => text.Length == 0 || text[0] is '\0' or '\uFFFD' or >= '\uE000' and <= '\uF8FF';

    // Letters that are drawn as one, and the forms that Arabic letters take in a word, as the letters that somebody types.
    private static string? Plain(string? text)
    {
        if (text is null || OperatingSystem.IsBrowser()) return text;
        foreach (char c in text)
            if (c is >= '\uFB00' and <= '\uFDFF' or >= '\uFE70' and <= '\uFEFC') return PageLines.Whole(text).Normalize(NormalizationForm.FormKC);
        return text;
    }

    // "dup 65 /A put", in the part of the program that is not encrypted.
    private static Dictionary<int, string?>? NamesInType1(byte[] program, out bool itsOwn)
    {
        itsOwn = false;
        int end = program.AsSpan().IndexOf("eexec"u8);
        var head = program.AsSpan(0, end < 0 ? Math.Min(program.Length, 100_000) : Math.Min(end, 1_000_000));
        int at = head.IndexOf("/Encoding"u8);
        if (at < 0) return null;
        string[] words = Encoding.Latin1.GetString(head[at..]).Split([' ', '\n', '\r', '\t'], 6000, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length < 2 || words[1] == "StandardEncoding") return null;
        itsOwn = true;
        var names = new Dictionary<int, string?>();
        for (int i = 0; i + 3 < words.Length && !(names.Count > 0 && words[i] is "def" or "readonly"); i++)
        {
            if (words[i] != "dup") continue;
            // Some leave out the space: dup 65/A put.
            string number = words[i + 1], name = words[i + 2];
            int slash = number.IndexOf('/');
            if (slash > 0) (number, name) = (number[..slash], number[slash..]);
            if (name.StartsWith('/') && int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out int code)) names[code] = GlyphNames.TextOf(name[1..]);
        }
        return names.Count > 0 ? names : null;
    }

    // The table that gives characters their glyphs, the other way round.
    private static Dictionary<int, int>? CharactersOfGlyphs(byte[] font, ReadingWork work)
    {
        var d = font.AsSpan();
        int U16(ReadOnlySpan<byte> all, long at) => at >= 0 && at + 2 <= all.Length ? BinaryPrimitives.ReadUInt16BigEndian(all[(int)at..]) : 0;
        long U32(ReadOnlySpan<byte> all, long at) => at >= 0 && at + 4 <= all.Length ? BinaryPrimitives.ReadUInt32BigEndian(all[(int)at..]) : 0;
        // A loop ends where the data does, whatever the font claims to have.
        int tables = (int)Math.Min(U16(d, 4), d.Length / 16);
        work.Take(tables);
        long cmap = 0;
        for (int i = 0; i < tables; i++) if (U32(d, 12 + i * 16) == 0x636D6170) cmap = U32(d, 12 + i * 16 + 8);
        if (cmap == 0) return null;
        var found = new Dictionary<int, int>();
        int left = 400_000;
        for (int i = 0; i < Math.Min(U16(d, cmap + 2), 20) && left > 0; i++)
        {
            int platform = U16(d, cmap + 4 + i * 8), kind = U16(d, cmap + 6 + i * 8);
            if (!(platform == 0 || platform == 3 && kind is 1 or 10)) continue;
            long at = cmap + U32(d, cmap + 8 + i * 8);
            int format = U16(d, at);
            if (format == 4)
            {
                int segments = U16(d, at + 6) / 2;
                long ends = at + 14, starts = ends + segments * 2 + 2, deltas = starts + segments * 2, offsets = deltas + segments * 2;
                work.Take(Math.Clamp(d.Length - starts, 0, segments));
                for (int s = 0; s < segments && starts + s * 2 < d.Length && left > 0; s++)
                {
                    int from = U16(d, starts + s * 2), to = U16(d, ends + s * 2), delta = U16(d, deltas + s * 2), offset = U16(d, offsets + s * 2);
                    for (int c = from; c <= to && c != 0xFFFF && left-- > 0; c++)
                    {
                        int glyph = offset == 0 ? c + delta & 0xFFFF : U16(d, offsets + s * 2 + offset + (c - from) * 2) is > 0 and int g ? g + delta & 0xFFFF : 0;
                        if (glyph != 0 && c is < 0xD800 or > 0xF8FF) found.TryAdd(glyph, c);
                    }
                }
            }
            else if (format == 12)
            {
                long groups = Math.Clamp((d.Length - at - 16) / 12, 0, Math.Min(U32(d, at + 12), 100_000));
                work.Take(groups);
                for (long g = 0; g < groups && left > 0; g++)
                {
                    long from = U32(d, at + 16 + g * 12), to = U32(d, at + 20 + g * 12), glyph = U32(d, at + 24 + g * 12);
                    for (long c = from; c <= to && left-- > 0; c++) if (Rune.IsValid((int)c) && c is < 0xE000 or > 0xF8FF) found.TryAdd((int)(glyph + c - from), (int)c);
                }
            }
        }
        work.Take(400_000 - Math.Max(0, left));
        return found.Count > 0 ? found : null;
    }

    // What the codes of a font for signs show, where the font says it: a table of its codes leads to a glyph, and one of Unicode or its name says which character that is.
    // Where the only table is one of Unicode, the codes are characters.
    private static Dictionary<int, string?> CharactersOfCodes(byte[] font, ReadingWork work)
    {
        var characters = CharactersOfGlyphs(font, work);
        var found = new Dictionary<int, string?>();
        var names = NamesInFonts.OfGlyphs(font, work);
        if (characters is null && names is null) return found;
        bool hasCodes = false;
        int U16(long at) => at >= 0 && at + 2 <= font.Length ? BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan((int)at)) : 0;
        long U32(long at) => (long)U16(at) << 16 | (uint)U16(at + 2);
        long cmap = 0;
        for (int i = 0; i < Math.Min(U16(4), font.Length / 16); i++) if (U32(12 + i * 16) == 0x636D6170) cmap = U32(12 + i * 16 + 8);
        for (int i = 0; i < Math.Min(U16(cmap + 2), 20); i++)
        {
            int platform = U16(cmap + 4 + i * 8), kind = U16(cmap + 6 + i * 8);
            if (!(platform == 1 || platform == 3) || kind != 0) continue;
            hasCodes = true;
            long at = cmap + U32(cmap + 8 + i * 8);
            int format = U16(at);
            // A code is looked for by halves, twice.
            work.Take(format == 4 ? 256 * 30 : 256);
            for (int code = 0; code < 256; code++)
            {
                int glyph = format switch
                {
                    0 => at + 6 + code < font.Length ? font[at + 6 + code] : 0,
                    6 => code >= U16(at + 6) && code - U16(at + 6) < U16(at + 8) ? U16(at + 10 + 2 * (code - U16(at + 6))) : 0,
                    4 => GlyphOf(at, 0xF000 + code) is > 0 and int own ? own : GlyphOf(at, code),
                    _ => 0,
                };
                if (glyph == 0) continue;
                if (characters is not null && characters.TryGetValue(glyph, out int character)) found.TryAdd(code, new Rune(character).ToString());
                else if (names is not null && names.TryGetValue(glyph, out string? name)) found.TryAdd(code, name);
            }
        }
        if (!hasCodes && characters is not null) foreach (int character in characters.Values) if (character is >= 32 and < 127 or >= 160 and < 256) found[character] = ((char)character).ToString();
        return found;

        int GlyphOf(long at, int code)
        {
            // By halves: a table can have 32,768 parts.
            int segments = U16(at + 6) / 2, low = 0, high = segments;
            long ends = at + 14, starts = ends + segments * 2 + 2, deltas = starts + segments * 2, offsets = deltas + segments * 2;
            while (low < high) { int middle = (low + high) / 2; if (U16(ends + middle * 2) < code) low = middle + 1; else high = middle; }
            if (low == segments || U16(starts + low * 2) > code) return 0;
            int offset = U16(offsets + low * 2), delta = U16(deltas + low * 2);
            if (offset == 0) return code + delta & 0xFFFF;
            return U16(offsets + low * 2 + offset + (code - U16(starts + low * 2)) * 2) is > 0 and int g ? g + delta & 0xFFFF : 0;
        }
    }
}

/// <summary>A CMap in a file: what codes stand for, or how long they are and which glyphs they show. Ranges stay ranges, so a small file does not make a large map.</summary>
internal sealed class ToUnicodeMap
{
    private const int Most = 200_000;
    private readonly Dictionary<long, string> _single = [];
    private readonly List<(int Length, uint From, uint To, string Text)> _ranges = [];
    private readonly List<(int Length, uint From, uint To)> _lengths = [];
    private readonly List<(int Length, uint From, uint To, int Cid)> _cids = [];
    private bool _sorted;

    public bool HasLengths => _lengths.Count > 0;
    /// <summary>How many lists of codes there are: each is looked at for a code.</summary>
    public int Lengths => _lengths.Count;
    public int Entries => _single.Count + _ranges.Count + _cids.Count;

    public static ToUnicodeMap Read(byte[] d)
    {
        var map = new ToUnicodeMap();
        // A code or a text by its place in the data, or a number, -1 for [ and -2 for ].
        var parts = new List<(int From, int Length, int Number)>();
        int at = 0;
        bool within = false;
        while (at < d.Length && map.Entries < Most)
        {
            byte c = d[at];
            if (c == '%') { while (at < d.Length && d[at] is not (10 or 13)) at++; continue; }
            if (c == '<' && at + 1 < d.Length && d[at + 1] != '<')
            {
                int end = Array.IndexOf(d, (byte)'>', at);
                if (end < 0) break;
                if (within) parts.Add((at + 1, Math.Min(end - at - 1, 1000), 0));
                at = end + 1;
                continue;
            }
            if (c is (byte)'[' or (byte)']') { if (within) parts.Add((0, 0, c == '[' ? -1 : -2)); at++; continue; }
            if (PdfParser.IsWs(c) || PdfParser.IsDelim(c)) { at++; continue; }
            int start = at;
            while (at < d.Length && !PdfParser.IsWs(d[at]) && !PdfParser.IsDelim(d[at])) at++;
            var word = d.AsSpan(start, at - start);
            // One list of all is as good as many, but it has an end too.
            if (parts.Count > 3 * Most) break;
            if (word.StartsWith("begin"u8)) { parts.Clear(); within = word.SequenceEqual("beginbfchar"u8) || word.SequenceEqual("beginbfrange"u8) || word.SequenceEqual("begincodespacerange"u8) || word.SequenceEqual("begincidrange"u8) || word.SequenceEqual("begincidchar"u8); }
            else if (word.StartsWith("end"u8))
            {
                if (within) map.Take(d, Encoding.ASCII.GetString(word[3..]), parts);
                within = false;
                parts.Clear();
            }
            else if (within && int.TryParse(word, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int number)) parts.Add((0, 0, Math.Max(0, number)));
        }
        return map;
    }

    private void Take(byte[] d, string what, List<(int From, int Length, int Number)> parts)
    {
        // The place in the data is never 0, which a < would have to stand before.
        byte[]? Bytes(int i) => i < parts.Count && parts[i].From > 0 ? Hex(d.AsSpan(parts[i].From, parts[i].Length)) : null;
        for (int i = 0; i < parts.Count && Entries < Most;)
        {
            if (Bytes(i) is not { Length: > 0 and <= 4 } from) { i++; continue; }
            uint first = Number(from);
            var second = Bytes(i + 1);
            switch (what)
            {
                case "bfchar":
                    if (second is not null) _single[Key(from.Length, first)] = Text(second);
                    i += 2;
                    break;
                case "codespacerange":
                    if (second is not null && _lengths.Count < 100) _lengths.Add((from.Length, first, Number(second)));
                    i += 2;
                    break;
                case "cidchar":
                    _cids.Add((from.Length, first, first, i + 1 < parts.Count ? parts[i + 1].Number : 0));
                    i += 2;
                    break;
                case "cidrange":
                    if (second is not null && i + 2 < parts.Count) _cids.Add((from.Length, first, Number(second), parts[i + 2].Number));
                    i += 3;
                    break;
                case "bfrange":
                    if (second is null || i + 2 >= parts.Count) { i += 2; break; }
                    uint to = Number(second);
                    if (Bytes(i + 2) is { } text) { _ranges.Add((from.Length, first, to, Text(text))); i += 3; break; }
                    i += 3;
                    for (uint code = first; Bytes(i) is { } each && Entries < Most; i++, code++) if (code <= to) _single[Key(from.Length, code)] = Text(each);
                    break;
                default: return;
            }
        }
    }

    private static long Key(int length, uint code) => (long)length << 32 | code;
    private static uint Number(byte[] code) { uint n = 0; for (int i = 0; i < Math.Min(4, code.Length); i++) n = n << 8 | code[i]; return n; }
    private static string Text(byte[] units) => units.Length == 1 ? ((char)units[0]).ToString() : Encoding.BigEndianUnicode.GetString(units, 0, units.Length / 2 * 2);

    private static byte[] Hex(ReadOnlySpan<byte> digits)
    {
        Span<byte> all = stackalloc byte[digits.Length / 2 + 1];
        int count = 0;
        int half = -1;
        foreach (byte b in digits)
        {
            if (!char.IsAsciiHexDigit((char)b)) continue;
            int v = char.IsAsciiDigit((char)b) ? b - '0' : (b | 0x20) - 'a' + 10;
            if (half < 0) half = v; else { all[count++] = (byte)(half << 4 | v); half = -1; }
        }
        if (half >= 0) all[count++] = (byte)(half << 4);
        return all[..count].ToArray();
    }

    private void Sort()
    {
        if (_sorted) return;
        _sorted = true;
        _ranges.Sort((a, b) => (a.Length, a.From).CompareTo((b.Length, b.From)));
        _cids.Sort((a, b) => (a.Length, a.From).CompareTo((b.Length, b.From)));
    }

    public string? TextOf(int code, int length)
    {
        Sort();
        if (_single.TryGetValue(Key(length, (uint)code), out string? text)) return text;
        int found = Last(_ranges.Count, i => (_ranges[i].Length, _ranges[i].From).CompareTo((length, (uint)code)) <= 0);
        if (found >= 0 && _ranges[found] is var range && range.Length == length && (uint)code <= range.To)
        {
            uint add = (uint)code - range.From;
            if (add == 0 || range.Text.Length == 0) return range.Text;
            return range.Text.Length >= 2 && char.IsSurrogatePair(range.Text[^2], range.Text[^1])
                ? char.ConvertToUtf32(range.Text[^2], range.Text[^1]) + (long)add is <= 0x10FFFF and var last && Rune.TryCreate((int)last, out var rune) ? range.Text[..^2] + rune : null
                : range.Text[^1] + add <= 0xFFFF ? range.Text[..^1] + (char)(range.Text[^1] + add) : null;
        }
        // Some write the codes of a font of one byte with two.
        return length == 1 ? TextOf(code, 2) : null;
    }

    public int CidOf(int code, int length)
    {
        Sort();
        int found = Last(_cids.Count, i => (_cids[i].Length, _cids[i].From).CompareTo((length, (uint)code)) <= 0);
        long cid = found >= 0 && _cids[found].Length == length && (uint)code <= _cids[found].To ? _cids[found].Cid + (long)(uint)code - _cids[found].From : _cids.Count == 0 ? (uint)code : 0;
        // The numbers of glyphs have two bytes, and a file can say any other.
        return cid <= 0xFFFF ? (int)cid : 0;
    }

    internal static int Last(int count, Func<int, bool> atMost)
    {
        int low = 0, high = count;
        while (low < high) { int middle = (low + high) / 2; if (atMost(middle)) low = middle + 1; else high = middle; }
        return low - 1;
    }

    public (int Code, int Length) Next(ReadOnlySpan<byte> shown)
    {
        uint code = 0;
        for (int length = 1; length <= Math.Min(4, shown.Length); length++)
        {
            code = code << 8 | shown[length - 1];
            foreach (var (its, from, to) in _lengths)
            {
                if (its != length) continue;
                bool inside = true;
                for (int shift = 0; shift < length * 8; shift += 8) if ((code >> shift & 255) < (from >> shift & 255) || (code >> shift & 255) > (to >> shift & 255)) inside = false;
                if (inside) return ((int)code, length);
            }
        }
        int least = Math.Min(shown.Length, _lengths.Count > 0 ? _lengths.Min(one => one.Length) : 1);
        return ((int)Number(shown[..least].ToArray()), least);
    }
}
