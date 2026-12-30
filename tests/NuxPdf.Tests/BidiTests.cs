using System.Text;
using NuxPdf;
using NuxPdf.Fonts;
using Xunit;

/// <summary>
/// The order in which a line is shown that has text from right to left (NUXPDF-248): UAX 9 of Unicode 17.0.0, "Unicode Bidirectional Algorithm". The cases are
/// written for this project by the rules, each named, and by the examples in the text of the standard. As there, a capital letter stands for a letter that runs from right to left:
/// "A" is U+05D0, "B" U+05D1 and so on. In "arabic:" cases it is an Arabic letter (class AL), and the signs { and } are digits of that script (class AN).
/// </summary>
public static class BidiTests
{
    private const string Joined = "\u0628\u062A\u062B\u062C\u062D\u062E\u0633\u0634\u0635\u0636\u0637\u0638\u0639\u063A\u0641\u0642\u0643\u0644\u0645\u0646\u0647\u064A\u0631\u0632\u062F\u0630";

    private static char Real(char c, bool arabic) => c switch
    {
        >= 'A' and <= 'Z' => arabic ? Joined[c - 'A'] : (char)('\u05D0' + c - 'A'),
        '{' when arabic => '\u0661', '}' when arabic => '\u0662',
        _ => c,
    };
    private static char Shown(char c) => c switch
    {
        >= '\u05D0' and <= '\u05E9' => (char)('A' + c - '\u05D0'),
        '\u0661' => '{', '\u0662' => '}',
        _ when Joined.Contains(c) => (char)('A' + Joined.IndexOf(c)),
        _ => c,
    };

    /// <summary>The characters as they are seen from the left.</summary>
    internal static string Seen(string text, int direction, bool arabic = false)
    {
        string real = string.Concat(text.Select(c => Real(c, arabic)));
        var seen = new StringBuilder();
        var parts = PdfGraphics.PartsOf(real, direction);
        foreach (int k in Bidi.Order(parts.ConvertAll(part => part.Level).ToArray()))
        {
            string part = real[parts[k].From..parts[k].To];
            seen.Append(parts[k].Level % 2 == 0 ? part : string.Concat(part.Reverse().Select(c => (char)Bidi.Mirror(c))));
        }
        return string.Concat(seen.ToString().Where(c => c is not (>= '\u202A' and <= '\u202E' or >= '\u2066' and <= '\u2069' or '\u200E' or '\u200F' or '\u061C')).Select(Shown));
    }

    [Theory]
    // The first examples of the standard: each in a line from left to right (0) and from right to left (1).
    [InlineData("car means CAR.", 0, "car means RAC.")]
    [InlineData("car means CAR.", 1, ".RAC car means")]
    [InlineData("<car MEANS CAR.=", 0, "<car RAC SNAEM.=")]
    [InlineData("DID YOU SAY '\u202Ahe said \"\u202Bcar MEANS CAR\u202C\"\u202C'?", 1, "?'he said \"RAC SNAEM car\"' YAS UOY DID")]
    // Nothing but one direction.
    [InlineData("abc def", 0, "abc def")]
    [InlineData("ABC DEF", 1, "FED CBA")]
    [InlineData("ABC DEF", 0, "FED CBA")]
    [InlineData("abc def", 1, "abc def")]
    [InlineData("", 1, "")]
    [InlineData("...", 1, "...")]
    // W4 to W7: separators and signs of numbers.
    [InlineData("AB 1,250.00 CD", 1, "DC 1,250.00 BA")]
    [InlineData("AB 28.12.2026 CD", 1, "DC 28.12.2026 BA")]
    [InlineData("AB 09:30, CD", 1, "DC ,09:30 BA")]
    [InlineData("AB 1/2 CD", 1, "DC 1/2 BA")]
    [InlineData("AB 10%", 1, "10% BA")]
    [InlineData("AB $10", 1, "$10 BA")]
    [InlineData("AB 10 %", 1, "% 10 BA")]
    [InlineData("AB 1,,2", 1, "2,,1 BA")]
    [InlineData("AB 1, 2, 3", 1, "3 ,2 ,1 BA")]
    [InlineData("a1 AB", 1, "BA a1")]
    [InlineData("AB1", 0, "1BA")]
    [InlineData("AB 12 34", 1, "34 12 BA")]
    // N1 and N2: what is between the two.
    [InlineData("ab, cd EF", 1, "FE ab, cd")]
    [InlineData("AB cd EF", 0, "BA cd FE")]
    [InlineData("AB, cd", 1, "cd ,BA")]
    [InlineData("AB, cd", 0, "BA, cd")]
    [InlineData("ab - AB", 0, "ab - BA")]
    [InlineData("AB - 12", 1, "12 - BA")]
    [InlineData("AB 03-555-0147", 1, "03-555-0147 BA")]
    // N0: brackets go with what is in them, or with what is around them.
    [InlineData("AB (cd) EF", 1, "FE (cd) BA")]
    [InlineData("AB (CD) EF", 0, "FE (DC) BA")]
    [InlineData("ab (CD) ef", 0, "ab (DC) ef")]
    [InlineData("AB (cd 12) [EF]", 1, "[FE] (cd 12) BA")]
    [InlineData("ab(CD)", 1, "(DC)ab")]
    [InlineData("AB(cd]", 1, "[cd)BA")]
    [InlineData("a (B) c", 1, "c (B) a")]
    [InlineData("A (b (C) d) E", 1, "E (d (C) b) A")]
    [InlineData("f() AB", 1, "BA ()f")]
    // L1: spaces at the end belong to the line.
    [InlineData("ab  ", 1, "  ab")]
    [InlineData("AB  ", 0, "BA  ")]
    public static void ALineIsShownInTheOrderOfTheRules(string read, int direction, string seen) => Assert.Equal(seen, Seen(read, direction));

    /// <summary>What is not in the standard but in HL3 and HL5, which let a program treat a sign better: the minus of a price stays before its digits.</summary>
    [Theory]
    [InlineData("AB -28.70 CD", 1, "DC -28.70 BA")]
    [InlineData("AB +972-3", 1, "+972-3 BA")]
    [InlineData("-5", 1, "-5")]
    [InlineData("(-5) AB", 1, "BA (-5)")]
    [InlineData("AB \u22125", 1, "\u22125 BA")]
    [InlineData("10-20", 1, "10-20")]
    [InlineData("AB-5", 1, "5-BA")]
    [InlineData("- 5", 1, "5 -")]
    public static void ASignStaysBeforeItsNumber(string read, int direction, string seen) => Assert.Equal(seen, Seen(read, direction));

    /// <summary>X1 to X8: characters that say a direction.</summary>
    [Theory]
    [InlineData("AB f()\u200E CD", 1, "DC f() BA")]
    [InlineData("AB \u2066f() CD\u2069 EF", 1, "FE f() DC BA")]
    [InlineData("AB \u2068f()\u2069 CD", 1, "DC f() BA")]
    [InlineData("ab \u2067CD ef\u2069 gh", 0, "ab ef DC gh")]
    [InlineData("ab \u202BCD ef\u202C gh", 0, "ab ef DC gh")]
    [InlineData("AB \u202Acd EF\u202C GH", 1, "HG cd FE BA")]
    [InlineData("\u202DAB cd\u202C", 1, "AB cd")]
    [InlineData("\u202Eab cd\u202C", 0, "dc ba")]
    [InlineData("AB\u200F 12", 0, "12 BA")]
    [InlineData("AB \u2069 cd", 1, "cd  BA")]
    [InlineData("AB \u2067CD", 0, "BA DC")]
    public static void CharactersThatSteerTheDirectionDo(string read, int direction, string seen) => Assert.Equal(seen, Seen(read, direction));

    /// <summary>W2 and W3: after an Arabic letter the digits 0 to 9 are treated as those of the script.</summary>
    [Theory]
    [InlineData("AB 12-34", 1, "34-12 BA")]
    [InlineData("AB {}", 1, "{} BA")]
    [InlineData("AB {},{}", 1, "{},{} BA")]
    [InlineData("AB 1+2", 1, "2+1 BA")]
    [InlineData("AB 10%", 1, "%10 BA")]
    [InlineData("ab {}", 0, "ab {}")]
    public static void NumbersAfterArabicLetters(string read, int direction, string seen) => Assert.Equal(seen, Seen(read, direction, arabic: true));

    /// <summary>U+2068 goes by the first letter in it: not by one in an isolate within it, nor by one behind its end.</summary>
    [Theory]
    [InlineData("\u2068a A\u2069 b", 1, "b a A")]
    [InlineData("\u2068A a\u2069 b", 0, "a A b")]
    [InlineData("x \u2068\u2067AB\u2069 a, C\u2069", 0, "x BA a, C")]
    [InlineData("x \u2068\u2066ab\u2069 A, c\u2069", 0, "x c ,A ab")]
    [InlineData("x \u20681, 2\u2069 A", 0, "x 1, 2 A")]
    [InlineData("x \u20681 \u2067A", 0, "x 1 A")]
    public static void AnIsolateGoesByTheFirstLetterInIt(string read, int direction, string seen) => Assert.Equal(seen, Seen(read, direction));

    [Fact]
    public static void SignsAndBracketsWithoutEndTakeNoLongerThanOtherText()
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        foreach (string sign in new[] { "\u2068", "\u2066", "\u2068\u2069", "\u2068(", "\u202B", "(", "(\u05D1)", "\u0300", "$", "-1 " })
            Bidi.Levels("\u05D0" + string.Concat(Enumerable.Repeat(sign, 300_000 / sign.Length)), 1);
        TestSupport.InTime(watch.Elapsed.TotalSeconds < 10, $"ten texts of 300,000 characters took {watch.Elapsed.TotalSeconds:0.0} s");
    }

    [Fact]
    public static void WhatIsEmbeddedDeeperThanTheRulesAllowIsTakenAsItComes()
    {
        string deep = string.Concat(Enumerable.Repeat("\u202B\u202A", 100)) + "\u05D0b" + new string('\u202C', 200);
        var levels = Bidi.Levels(deep, 0);
        Assert.Equal(Bidi.None, levels[0]);
        Assert.InRange(levels[200], 1, 126);
        Assert.Equal(levels.Length, deep.Length);
        // Many brackets, none of which closes, take no time that grows with their square (BD16 stops at 63).
        Assert.Equal(200_001, Bidi.Levels("\u05D0" + new string('(', 200_000), 0).Length);
    }

    [Fact]
    public static void OnlyLettersAndNumbersOfTheseScriptsNeedAnOrder()
    {
        foreach (string text in new[] { "", "Plain, caf\u00E9 1,250.00", "\u0394\u0416 \u20AC", "\u65E5\u672C\u8A9E", "\u200F\u200E\u202Eabc\u202C", "\u05B0", "\U0001F600" }) Assert.False(Bidi.Needs(text), text);
        foreach (string text in new[] { "\u05D0", "a \u05D0", "\u0661", "\u0627", "\uFB31", "\uFE8D", "\U0001E900", "\u65E5\u05D0" }) Assert.True(Bidi.Needs(text), text);
    }
}
