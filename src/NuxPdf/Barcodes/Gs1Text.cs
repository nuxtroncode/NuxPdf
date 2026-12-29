using System.Collections.Frozen;
using System.Globalization;

namespace NuxPdf.Barcodes;

/// <summary>
/// Reads GS1 content, written with each application identifier in brackets as it stands beneath a barcode: "(01)09506000134352(10)ABC". It checks
/// each value and makes what goes into the code, by the GS1 General Specifications, Release 26.0, sections 3 and 7.8.
/// </summary>
internal static class Gs1Text
{
    /// <summary>What ends a value that has no length of its own: FNC1 in a code, and this character in what a scanner gives.</summary>
    public const char Separator = '\x1D';

    // What each identifier takes. n: so many digits. N: 1 to so many. x and X: the same for letters, digits and signs. d: a date whose day can be 00.
    // e: a date with a day. t: hours and minutes. h: hours. c after it: its last digit is a check digit. ?: can be missing.
    private const string Known =
        "00 n18c|01-03 n14c|10 X20|11-13 d|15-17 d|20 n2|21-22 X20|30 N8|37 N8|90 X30|91-99 X90|235 X28|240-241 X30|242 N6|243 X20|250-251 X30|" +
        "253 n13c ?X17|254 X20|255 n13c ?N12|400-401 X30|402 n17c|403 X30|410-417 n13c|420 X20|421 n3 X9|422 n3|423 N15|424 n3|425 N15|426 n3|427 X3|" +
        "710-717 X20|3900-3909 N15|3910-3919 n3 N15|3920-3929 N15|3930-3939 n3 N15|3940-3943 n4|3950-3955 n6|4300-4301 X35|4302-4306 X70|4307 x2|" +
        "4308 X30|4309 n20|4310-4311 X35|4312-4316 X70|4317 x2|4318 X20|4319 X30|4320 X35|4321-4323 n1|4324-4325 d t|4326 e|4330-4333 n6 ?x1|" +
        "7001 n13|7002 X30|7003 e t|7004 N4|7005 X12|7006 e|7007 e ?e|7008 X3|7009 X10|7010 X2|7011 e ?t|7020-7022 X20|7023 X30|7030-7039 n3 X27|" +
        "7040 n1 x3|7041 X4|7230-7239 x2 X28|7240 X20|7241 n2|7242 X25|7250 n8|7251 n8 t|7252 n1|7253-7254 X40|7255 X10|7256 X90|7257 X70|7258 x3|" +
        "7259 X40|8001 n14|8002 X20|8003 n14c ?X16|8004 X30|8005 n6|8006 n14c n4|8007 X34|8008 e h ?N4|8009 X50|8010 X30|8011 N12|8012 X20|" +
        "8013-8014 X25|8017-8018 n18c|8019 N10|8020 X25|8026 n14c n4|8030 X90|8040-8041 n15|8042 n32|8043 n18 ?N2|8110 X70|8111 n4|8112 X70|8200 X70";

    internal static readonly FrozenDictionary<string, string> Takes = ReadKnown();

    private static FrozenDictionary<string, string> ReadKnown()
    {
        var all = new Dictionary<string, string>();
        void Add(int from, int to, int digits, string takes)
        {
            for (int i = from; i <= to; i++) all.Add(i.ToString("D" + digits, CultureInfo.InvariantCulture), takes);
        }
        foreach (string row in Known.Split('|'))
        {
            int space = row.IndexOf(' ');
            string[] ends = row[..space].Split('-');
            Add(int.Parse(ends[0], CultureInfo.InvariantCulture), int.Parse(ends[^1], CultureInfo.InvariantCulture), ends[0].Length, row[(space + 1)..]);
        }
        // Weights and measures: the last digit, 0 to 5, says how many of the six digits stand after the decimal point.
        foreach (var (from, to) in new[] { (310, 316), (320, 337), (340, 357), (360, 369) })
            for (int i = from; i <= to; i++) Add(i * 10, i * 10 + 5, 4, "n6");
        return all.ToFrozenDictionary();
    }

    /// <summary>Whether the length of a value is known by its first two digits (Table 7-6, which will not change), so that no separator follows it.</summary>
    private static bool Predefined(string identifier) =>
        int.Parse(identifier.AsSpan(0, 2), CultureInfo.InvariantCulture) is <= 4 or (>= 11 and <= 20) or (>= 31 and <= 36) or 41;

    /// <summary>What goes into the code, without the mark at its start: the identifiers and values, with a <see cref="Separator"/> where one is needed.</summary>
    /// <exception cref="ArgumentException">Something in the content is not as GS1 has it. The message says what.</exception>
    public static string Read(string text, string parameter) => Refusal(text, out string data) is { } refusal ? throw new ArgumentException(refusal, parameter) : data;

    /// <summary>Whether a text is GS1 content from its first character to its last, so that whoever gave it as plain text has most likely forgotten to say so.</summary>
    public static bool IsContent(string text) => text.Length > 4 && text[0] == '(' && char.IsAsciiDigit(text[1]) && Refusal(text, out _) is null;

    /// <summary>What is said of a code that holds GS1 content as plain text; null for any other.</summary>
    /// <param name="kind">What the code is.</param>
    /// <param name="gs1Kind">What it would be with GS1 content.</param>
    /// <param name="text">What it was given.</param>
    public static string? Forgotten(string kind, string gs1Kind, string text) => !IsContent(text) ? null :
        $"The {kind} \"{CodeSize.Shown(text, 40)}\" holds GS1 content as plain text, with its brackets, which scanners in shops, warehouses and pharmacies do not understand. Give gs1: true for a {gs1Kind}.";

    private static string? Refusal(string text, out string content)
    {
        content = "";
        string shown = CodeSize.Shown(text, 60);
        if (text.Length == 0) return "The GS1 content of a code is empty.";
        if (text[0] != '(')
            return $"\"{shown}\" is not GS1 content: each application identifier stands in brackets before its value, as in \"(01)09506000134352(17)271231(10)ABC\".";
        var data = new System.Text.StringBuilder();
        var seen = new HashSet<string>();
        for (int at = 0; at < text.Length;)
        {
            int close = text.IndexOf(')', at);
            string identifier = close < 0 ? text[(at + 1)..] : text[(at + 1)..close];
            if (close < 0 || !Takes.TryGetValue(identifier, out string? takes))
                return $"\"({CodeSize.Shown(identifier, 10)}{(close < 0 ? "" : ")")}\" in \"{shown}\" is not a GS1 application identifier that NuxPdf knows (GS1 General Specifications 26.0). A value cannot have brackets in it.";
            int next = text.IndexOf('(', close + 1);
            if (next < 0) next = text.Length;
            string value = text[(close + 1)..next];
            if (Refusal(identifier, value, takes) is { } refusal) return refusal;
            if (!seen.Add(identifier)) return $"({identifier}) is in \"{shown}\" twice. A code holds each application identifier once.";
            data.Append(identifier).Append(value);
            if (next < text.Length && !Predefined(identifier)) data.Append(Separator);
            at = next;
        }
        content = data.ToString();
        return null;
    }

    private static string? Refusal(string identifier, string value, string takes)
    {
        string start = $"({identifier})";
        if (value.Length == 0) return $"{start} has no value after it.";
        string given = $"{start}{CodeSize.Shown(value, 40)}";
        for (int i = 0; i < Math.Min(value.Length, 100); i++)   // no value can be so long
            if (!(value[i] is >= '%' and <= '\'' or >= '*' and <= '?' or '!' or '"' or '_' || char.IsAsciiLetterOrDigit(value[i])))
                return $"\"{given}\": {(value[i] == ' ' ? "a space" : char.IsControl(value[i]) || char.IsSurrogate(value[i]) ? $"U+{(int)value[i]:X4}" : $"'{value[i]}'")} (character {i + 1} of the value) cannot be in GS1 content, which has only A to Z, a to z, 0 to 9 and ! \" % & ' * + , - . / : ; < = > ? _";
        var parts = takes.Split(' ');
        int least = 0, most = 0;
        foreach (string part in parts)
        {
            var (from, to) = Length(part);
            if (part[0] != '?') least += from;
            most += to;
        }
        string rule = $"{(takes.All(c => c is not ('x' or 'X')) ? "digits" : "characters")}";
        if (value.Length < least || value.Length > most)
        {
            string wanted = least == most ? $"{least}" : $"{least} to {most}", hint = "";
            if (takes == "n14c" && value.Length is 8 or 12 or 13 && value.All(char.IsAsciiDigit) && Check(value) == value[^1] - '0')
                hint = $" With zeros before it, it is {start}{value.PadLeft(14, '0')}.";
            else if (parts is [[.., 'c']] && value.Length == most - 1 && value.All(char.IsAsciiDigit))
                hint = $" If the check digit at the end is missing, it is {Check(value + "0")}.";
            else if (takes == "d") hint = " A date is written as year, month and day, two digits each: 271231.";
            return string.Create(CultureInfo.InvariantCulture, $"\"{given}\": {start} takes {wanted} {rule}, and this has {value.Length:N0}.{hint}");
        }
        int at = 0;
        foreach (string part in parts)
        {
            if (at == value.Length) break;   // the rest can be missing
            var (from, to) = Length(part);
            if (value.Length - at < from) return $"\"{given}\" ends too early: it has {value.Length} {rule}.";
            string own = value.Substring(at, Math.Min(to, value.Length - at));
            at += own.Length;
            char kind = part[0] == '?' ? part[1] : part[0];
            if (kind is not ('x' or 'X') && own.Any(c => !char.IsAsciiDigit(c)))
                return $"\"{given}\": {(parts.Length == 1 ? $"{start} takes digits alone" : $"\"{own}\" has to be digits alone")}.";
            if (part[^1] == 'c' && Check(own) is var check && check != own[^1] - '0')
                return $"\"{given}\" is not a valid number: by its other digits the last one{(own.Length < value.Length ? $" of {own}" : "")}, the check digit, is {check}. One of the digits is wrong.";
            if (kind is 'd' or 'e' && !IsDate(own, dayCanBeMissing: kind == 'd'))
                return $"\"{given}\": {own} is not a date. It is written as year, month and day, two digits each: 271231 is 31 December 2027.{(kind == 'd' ? " 00 as the day stands for the end of the month." : "")}";
            if (kind == 't' && (int.Parse(own.AsSpan(0, 2), CultureInfo.InvariantCulture) > 23 || own[2] > '5') || kind == 'h' && int.Parse(own, CultureInfo.InvariantCulture) > 23)
                return $"\"{given}\": {own} is not a time of day.";
        }
        return at < value.Length ? $"\"{given}\" is too long." : null;
    }

    private static (int From, int To) Length(string part)
    {
        part = part.TrimStart('?').TrimEnd('c');
        if (part.Length == 1) return part[0] switch { 't' => (4, 4), 'h' => (2, 2), _ => (6, 6) };
        int count = int.Parse(part.AsSpan(1), CultureInfo.InvariantCulture);
        return (char.IsAsciiLetterLower(part[0]) ? count : 1, count);
    }

    private static bool IsDate(string date, bool dayCanBeMissing)
    {
        int Two(int at) => (date[at] - '0') * 10 + date[at + 1] - '0';
        // A year of two digits is one from 1977 to 2076, so every fourth is a leap year.
        return Two(2) is >= 1 and <= 12 && (Two(4) == 0 ? dayCanBeMissing : Two(4) <= DateTime.DaysInMonth(2000 + Two(0), Two(2)));
    }

    /// <summary>The check digit that a number has to end with, by the digits before its last one.</summary>
    private static int Check(string number) => Bars.CheckDigit(number.AsSpan(..^1));
}
