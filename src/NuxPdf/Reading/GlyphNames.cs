using System.Collections.Frozen;
using System.Globalization;
using System.Text;

namespace NuxPdf.Reading;

/// <summary>The characters that the names of glyphs stand for, and those of the encodings that the PDF standard names (ISO 32000-1, annex D).</summary>
internal static class GlyphNames
{
    // A name and its character, by the character sets of annex D and the names that fonts for mathematics use.
    private const string Listed =
        "space   exclam ! quotedbl \" numbersign # dollar $ percent % ampersand & quotesingle ' quoteright ’ quoteleft ‘ parenleft ( parenright ) asterisk * plus + comma , hyphen - period . slash / " +
        "zero 0 one 1 two 2 three 3 four 4 five 5 six 6 seven 7 eight 8 nine 9 colon : semicolon ; less < equal = greater > question ? at @ bracketleft [ backslash \\ bracketright ] asciicircum ^ underscore _ grave ` " +
        "braceleft { bar | braceright } asciitilde ~ exclamdown ¡ cent ¢ sterling £ fraction ⁄ yen ¥ florin ƒ section § currency ¤ quotedblleft “ guillemotleft « guilsinglleft ‹ guilsinglright › " +
        "endash – dagger † daggerdbl ‡ periodcentered · middot · paragraph ¶ bullet • quotesinglbase ‚ quotedblbase „ quotedblright ” guillemotright » ellipsis … perthousand ‰ questiondown ¿ acute ´ circumflex ˆ tilde ˜ " +
        "macron ¯ breve ˘ dotaccent ˙ dieresis ¨ ring ˚ cedilla ¸ hungarumlaut ˝ ogonek ˛ caron ˇ emdash — AE Æ ordfeminine ª Lslash Ł Oslash Ø OE Œ ordmasculine º ae æ dotlessi ı lslash ł oslash ø oe œ germandbls ß " +
        "Eth Ð eth ð Thorn Þ thorn þ mu µ onesuperior ¹ twosuperior ² threesuperior ³ onequarter ¼ onehalf ½ threequarters ¾ degree ° multiply × divide ÷ plusminus ± logicalnot ¬ registered ® copyright © trademark ™ " +
        "minus − brokenbar ¦ Euro € euro € sfthyphen \u00AD nbspace   dcroat đ Dcroat Đ hbar ħ Hbar Ħ kgreenlandic ĸ eng ŋ Eng Ŋ dotlessj ȷ longs ſ napostrophe ŉ tbar ŧ Tbar Ŧ " +
        "Alpha Α Beta Β Gamma Γ Delta Δ Epsilon Ε Zeta Ζ Eta Η Theta Θ Iota Ι Kappa Κ Lambda Λ Mu Μ Nu Ν Xi Ξ Omicron Ο Pi Π Rho Ρ Sigma Σ Tau Τ Upsilon Υ Phi Φ Chi Χ Psi Ψ Omega Ω " +
        "alpha α beta β gamma γ delta δ epsilon ε zeta ζ eta η theta θ iota ι kappa κ lambda λ nu ν xi ξ omicron ο pi π rho ρ sigma σ sigma1 ς tau τ upsilon υ phi φ chi χ psi ψ omega ω theta1 ϑ phi1 ϕ omega1 ϖ epsilon1 ϵ rho1 ϱ Upsilon1 ϒ " +
        "lessequal ≤ greaterequal ≥ notequal ≠ approxequal ≈ equivalence ≡ similar ∼ congruent ≅ proportional ∝ infinity ∞ partialdiff ∂ summation ∑ product ∏ integral ∫ radical √ lozenge ◊ gradient ∇ nabla ∇ element ∈ notelement ∉ suchthat ∋ " +
        "universal ∀ existential ∃ emptyset ∅ intersection ∩ union ∪ propersuperset ⊃ reflexsuperset ⊇ propersubset ⊂ reflexsubset ⊆ notsubset ⊄ logicaland ∧ logicalor ∨ therefore ∴ perpendicular ⊥ angle ∠ aleph ℵ Ifraktur ℑ Rfraktur ℜ weierstrass ℘ " +
        "arrowleft ← arrowup ↑ arrowright → arrowdown ↓ arrowboth ↔ arrowdblleft ⇐ arrowdblright ⇒ arrowdblboth ⇔ arrowdblup ⇑ arrowdbldown ⇓ carriagereturn ↵ circlemultiply ⊗ circleplus ⊕ dotmath ⋅ asteriskmath ∗ minute ′ second ″ " +
        "spade ♠ club ♣ heart ♥ diamond ♦ angleleft 〈 angleright 〉 estimated ℮ numero № checkmark ✓ precedes ≺ follows ≻ prime ′ openbullet ◦ bardbl ‖ asteriskcentered ∗ similarequal ≃ arrownortheast ↗ arrowsoutheast ↘ " +
        "ff ff fi fi fl fl ffi ffi ffl ffl IJ IJ ij ij";

    private static readonly (string Name, char Mark)[] Marks =
    [
        ("acute", '\u0301'), ("grave", '\u0300'), ("circumflex", '\u0302'), ("dieresis", '\u0308'), ("tilde", '\u0303'), ("ring", '\u030A'), ("cedilla", '\u0327'), ("caron", '\u030C'), ("breve", '\u0306'),
        ("macron", '\u0304'), ("ogonek", '\u0328'), ("dotaccent", '\u0307'), ("hungarumlaut", '\u030B'), ("commaaccent", '\u0326'),
    ];

    private static readonly FrozenDictionary<string, string> Names = Read();
    internal static IReadOnlyDictionary<string, string> Short => Names;

    private static FrozenDictionary<string, string> Read()
    {
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        string[] parts = Listed.Split(' ');
        for (int i = 0; i + 1 < parts.Length; i += 2)
        {
            // The two spaces stand as nothing between two spaces.
            if (parts[i + 1].Length == 0) { names[parts[i]] = " "; i++; continue; }
            names[parts[i]] = parts[i + 1];
        }
        return names.ToFrozenDictionary(StringComparer.Ordinal);
    }

    /// <summary>What a glyph of this name shows, or null when the name does not tell.</summary>
    public static string? TextOf(string name)
    {
        if (Names.TryGetValue(name, out string? text)) return text;
        if (name.Length == 1 && char.IsAsciiLetter(name[0])) return name;
        // A form of a letter: a.sc, one.oldstyle.
        int dot = name.IndexOf('.');
        if (dot == 0 || name.Length is 0 or > 200) return null;
        if (dot > 0) return TextOf(name[..dot]);
        if (name.Contains('_'))
        {
            var all = new StringBuilder();
            foreach (string part in name.Split('_')) if (part.Length > 0 && TextOf(part) is { } one) all.Append(one); else return null;
            return all.ToString();
        }
        if (name.StartsWith("uni", StringComparison.Ordinal) && name.Length >= 7 && (name.Length - 3) % 4 == 0 && AllHex(name.AsSpan(3)))
        {
            var units = new StringBuilder();
            for (int i = 3; i < name.Length; i += 4) units.Append((char)ushort.Parse(name.AsSpan(i, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture));
            return units.ToString();
        }
        if (name[0] == 'u' && name.Length is >= 5 and <= 7 && AllHex(name.AsSpan(1)))
            return Rune.TryCreate(int.Parse(name.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture), out var rune) ? rune.ToString() : null;
        // Most files need none of the rest.
        if (ReadingTables.TextOf(name) is { } listed) return listed;
        // Aacute, scommaaccent.
        if (char.IsAsciiLetter(name[0]))
            foreach (var (mark, character) in Marks)
                if (name.Length == mark.Length + 1 && name.EndsWith(mark, StringComparison.Ordinal))
                    return (name[..1] + character).Normalize(NormalizationForm.FormC);
        return null;
    }

    private static bool AllHex(ReadOnlySpan<char> text) { foreach (char c in text) if (!char.IsAsciiHexDigitUpper(c)) return false; return true; }

    // From 0xA1 on, a space for a code that stands for nothing.
    private const string StandardHigh = "¡¢£⁄¥ƒ§¤'“«‹›ﬁﬂ –†‡· ¶•‚„”»…‰ ¿ `´ˆ˜¯˘˙¨ ˚¸ ˝˛ˇ—                Æ ª    ŁØŒº     æ   ı  łøœß";
    private const string SymbolLow = " !∀#∃%&∋()∗+,−./0123456789:;<=>?≅ΑΒΧΔΕΦΓΗΙϑΚΛΜΝΟΠΘΡΣΤΥςΩΞΨΖ[∴]⊥_\u203Eαβχδεφγηιϕκλμνοπθρστυϖωξψζ{|}∼";
    private const string SymbolHigh = "€ϒ′≤⁄∞ƒ♣♦♥♠↔←↑→↓°±″≥×∝∂•÷≠≡≈…\u23D0\u23AF↵ℵℑℜ℘⊗⊕∅∩∪⊃⊇⊄⊂⊆∈∉∠∇®©™∏√⋅¬∧∨⇔⇐⇑⇒⇓◊〈®©™∑⎛⎜⎝⎡⎢⎣⎧⎨⎩⎪ 〉∫⌠⎮⌡⎞⎟⎠⎤⎥⎦⎫⎬⎭";

    public static readonly Encoding Mac = CodePagesEncodingProvider.Instance.GetEncoding(10000)!;

    /// <summary>The character of a code in one of the encodings that the standard names, or null.</summary>
    public static string? Standard(string? encoding, int code)
    {
        if (encoding == "WinAnsiEncoding") return Fonts.StandardFontFace.FromWinAnsi(code) is > 0 and int c ? ((char)c).ToString() : code is 0x7F or 0x81 or 0x8D or 0x8F or 0x90 or 0x9D ? "•" : null;
        if (code < 32) return null;
        if (encoding == "MacRomanEncoding") return code == 0xCA ? " " : Mac.GetString([(byte)code]);
        if (encoding == "Symbol") return code < 0x7F ? SymbolLow[code - 32].ToString() : code >= 0xA0 && code - 0xA0 < SymbolHigh.Length && SymbolHigh[code - 0xA0] != ' ' ? SymbolHigh[code - 0xA0].ToString() : null;
        if (encoding == "ZapfDingbats") return Dingbat(code) is > 0 and int d ? ((char)d).ToString() : null;
        if (code < 0x7F) return code switch { 0x27 => "’", 0x60 => "‘", _ => ((char)code).ToString() };
        return code >= 0xA1 && code - 0xA1 < StandardHigh.Length && StandardHigh[code - 0xA1] != ' ' ? StandardHigh[code - 0xA1].ToString() : null;
    }

    // Unicode took over the order of this font for its block of dingbats, but for the signs that it had elsewhere.
    private static int Dingbat(int code) => code switch
    {
        0x20 => 0x20, 0x25 => 0x260E, 0x2A => 0x261B, 0x2B => 0x261E, 0x48 => 0x2605, 0x6C => 0x25CF, 0x6E => 0x25A0, 0x73 => 0x25B2, 0x74 => 0x25BC, 0x75 => 0x25C6, 0x77 => 0x25D7,
        > 0x20 and < 0x7F => 0x2700 + code - 0x20,
        >= 0xA1 and <= 0xA7 => 0x2761 + code - 0xA1, 0xA8 => 0x2663, 0xA9 => 0x2666, 0xAA => 0x2665, 0xAB => 0x2660, >= 0xAC and <= 0xB5 => 0x2460 + code - 0xAC, >= 0xB6 and <= 0xD4 => 0x2776 + code - 0xB6,
        0xD5 => 0x2192, 0xD6 => 0x2194, 0xD7 => 0x2195, >= 0xD8 and <= 0xEF => 0x2798 + code - 0xD8, >= 0xF1 and <= 0xFE => 0x27B1 + code - 0xF1, _ => 0,
    };
}
