using System.Globalization;
using System.Text;

namespace NuxPdf.Barcodes;

/// <summary>
/// The bars of a barcode, counted in modules: the width of its narrowest bar. Code 128 is made by ISO/IEC 15417, EAN-13 and UPC-A by
/// ISO/IEC 15420.
/// </summary>
internal sealed class Bars
{
    /// <summary>A bar: where it begins, its width, and whether it reaches down between the digits beneath it.</summary>
    public readonly record struct Bar(int At, int Width, bool Long);

    /// <summary>A part of the text beneath, and the modules it has its place between.</summary>
    public readonly record struct Text(string Part, int From, int To);

    /// <summary>The most characters of a Code 128: they would be wider than a meter, and no scanner reads that.</summary>
    private const int MostCharacters = 1000;

    public string Value { get; }
    public BarcodeType Type { get; }
    public List<Bar> All { get; } = [];
    /// <summary>What stands beneath the bars, in the parts that have a place of their own.</summary>
    public Text[] Texts { get; }
    /// <summary>All the modules across, with the light space that a scanner needs at both sides.</summary>
    public int Width { get; }

    /// <exception cref="ArgumentException">The kind of barcode cannot hold the value. The message says why.</exception>
    public Bars(string value, BarcodeType type, string valueParameter, string typeParameter)
    {
        ArgumentNullException.ThrowIfNull(value, valueParameter);
        (Value, Type) = (value, GivenNumber.OneOf(type, "The kind of a barcode", typeParameter));
        if (Refusal(value, type) is { } refusal) throw new ArgumentException(refusal, valueParameter);
        (Width, Texts) = IsProduct ? Product() : Code128(type == BarcodeType.Gs1_128 ? Gs1Data(valueParameter) : null);
    }

    /// <summary>Whether it is the number of a product in shops, and no Code 128.</summary>
    public bool IsProduct => Type is BarcodeType.Ean13 or BarcodeType.UpcA;

    /// <summary>The most characters of a GS1-128, separators among them (GS1 General Specifications, 5.4.4.3).</summary>
    private const int MostGs1 = 48;

    private string Gs1Data(string parameter)
    {
        string data = Gs1Text.Read(Value, parameter);
        return data.Length <= MostGs1 ? data : throw new ArgumentException(string.Create(CultureInfo.InvariantCulture,
            $"\"{CodeSize.Shown(Value, 60)}\" is too long for a GS1-128 barcode: it takes {data.Length:N0} characters without the brackets, and GS1 allows {MostGs1}. Divide it into two barcodes, or use a Data Matrix with gs1: true."), parameter);
    }

    // ---- what is refused ---------------------------------------------------------------------

    private static string? Refusal(string value, BarcodeType type)
    {
        if (value.Length == 0) return "The value of a barcode is empty.";
        if (type == BarcodeType.Gs1_128) return null;   // Gs1Text says what is wrong with it
        if (type != BarcodeType.Code128) return RefusalOfProduct(value, type == BarcodeType.Ean13);
        if (value.Length > MostCharacters)
            return string.Create(CultureInfo.InvariantCulture, $"The value is too long for a barcode: it has {value.Length:N0} characters, and more than {MostCharacters:N0} are wider than any scanner reads. A QR code has room for more.");
        int other = value.AsSpan().IndexOfAnyExceptInRange('\0', '\x7F');
        if (other < 0) return null;
        string character = Rune.TryGetRuneAt(value, other, out var rune) && !Rune.IsControl(rune) ? $"'{rune}'" : $"U+{(int)value[other]:X4}";
        return $"\"{CodeSize.Shown(value, 40)}\" cannot be a Code 128 barcode: {character} (character {other + 1}) is not an ASCII character. A QR code holds any text.";
    }

    private static string? RefusalOfProduct(string value, bool ean)
    {
        int count = ean ? 13 : 12;
        string name = ean ? "EAN-13" : "UPC-A", start = $"\"{CodeSize.Shown(value, 40)}\" cannot be {(ean ? "an" : "a")} {name} barcode: it takes {count} digits";
        if (value.AsSpan().ContainsAnyExceptInRange('0', '9')) return start + " and nothing else, no spaces or hyphens either.";
        if (value.Length == count)
        {
            int check = CheckDigit(value.AsSpan(..^1));
            return check == value[^1] - '0' ? null : $"\"{value}\" is not a valid {name} number: by its other digits the last one, the check digit, is {check}. One of the digits is wrong.";
        }
        string hint = "";
        if (value.Length == count - 1)
        {
            hint = $" If the check digit at the end is missing, it is {CheckDigit(value)}.";
            // One in ten of them is right as a UPC-A by chance, so nobody but the caller can know which it is.
            if (ean && CheckDigit(value.AsSpan(..^1)) == value[^1] - '0') hint += $" If it is a whole UPC-A number, use {nameof(BarcodeType)}.{nameof(BarcodeType.UpcA)}.";
        }
        else if (!ean && value.Length == 13) hint = $" For 13 digits use {nameof(BarcodeType)}.{nameof(BarcodeType.Ean13)}.";
        return string.Create(CultureInfo.InvariantCulture, $"{start}, the check digit at the end among them, and this has {value.Length:N0}.{hint}");
    }

    /// <summary>The digit that makes the sum a multiple of ten, in which every other digit from the right counts three times.</summary>
    internal static int CheckDigit(ReadOnlySpan<char> digits)
    {
        int sum = 0;
        for (int i = 0; i < digits.Length; i++) sum += (digits[^(i + 1)] - '0') * (i % 2 == 0 ? 3 : 1);
        return (10 - sum % 10) % 10;
    }

    // ---- Code 128 ----------------------------------------------------------------------------

    // Six widths for each symbol, a bar first. 103 to 105 start a code in set A, B and C.
    private const string Symbols =
        "212222222122222221121223121322131222122213122312132212221213221312231212112232122132122231113222123122123221223211221132" +
        "221231213212223112312131311222321122321221312212322112322211212123212321232121111323131123131321112313132113132311211313" +
        "231113231311112133112331132131113123113321133121313121211331231131213113213311213131311123311321331121312113312311332111" +
        "314111221411431111111224111422121124121421141122141221112214112412122114122411142112142211241211221114413111241112134111" +
        "111242121142121241114212124112124211411212421112421211212141214121412121111143111341131141114113114311411113411311113141" +
        "114131311141411131211412211214211232";
    private const string Stop = "2331112";
    private const int ShiftOnce = 98, ToC = 99, ToB = 100, ToA = 101, StartA = 103, Fnc1 = 102;

    /// <param name="gs1">For a GS1-128 what goes into it, which begins with FNC1 there; null for another.</param>
    private (int Width, Text[] Texts) Code128(string? gs1)
    {
        const int quiet = 10;
        var symbols = SymbolsOf(gs1 ?? Value, gs1 != null);
        int sum = symbols[0];
        for (int i = 1; i < symbols.Count; i++) sum = (sum + symbols[i] * i) % 103;
        symbols.Add(sum % 103);
        int at = quiet;
        foreach (int symbol in symbols) at = Add(at, Symbols.AsSpan(symbol * 6, 6), dark: true);
        at = Add(at, Stop, dark: true) + quiet;
        return (at, [new(CodeSize.Shown(Value, Value.Length), 0, at)]);
    }

    /// <summary>
    /// The value in as few symbols as there can be, with the one that starts it. Set A has capitals and control characters, set B capitals and
    /// small letters, and set C two digits in one symbol. A symbol changes the set, or, between A and B, only for the next character.
    /// </summary>
    internal static List<int> SymbolsOf(string value, bool gs1 = false)
    {
        const int a = 0, b = 1, c = 2, never = int.MaxValue / 2;
        // In GS1 content the separator is FNC1, which every set has.
        bool Ends(char ch) => gs1 && ch == Gs1Text.Separator;
        int In(int set, char ch) => Ends(ch) ? Fnc1 : set == a ? (ch < 32 ? ch + 64 : ch < 96 ? ch - 32 : -1) : ch >= 32 ? ch - 32 : -1;
        // From each character to the end: the fewest symbols when the code is in a set there, and the set that the character is written in.
        var fewest = new int[value.Length + 1, 3];
        var how = new (int Set, bool Once)[value.Length, 3];
        Span<int> written = stackalloc int[3];
        for (int i = value.Length - 1; i >= 0; i--)
        {
            bool pair = i + 1 < value.Length && char.IsAsciiDigit(value[i]) && char.IsAsciiDigit(value[i + 1]);
            written[a] = In(a, value[i]) >= 0 ? 1 + fewest[i + 1, a] : never;
            written[b] = In(b, value[i]) >= 0 ? 1 + fewest[i + 1, b] : never;
            written[c] = pair ? 1 + fewest[i + 2, c] : Ends(value[i]) ? 1 + fewest[i + 1, c] : never;
            for (int set = a; set <= c; set++)
            {
                (fewest[i, set], how[i, set]) = (written[set], (set, false));
                for (int to = a; to <= c; to++)
                    if (to != set && written[to] + 1 < fewest[i, set]) (fewest[i, set], how[i, set]) = (written[to] + 1, (to, false));
                if (set != c && In(1 - set, value[i]) >= 0 && 2 + fewest[i + 1, set] < fewest[i, set]) (fewest[i, set], how[i, set]) = (2 + fewest[i + 1, set], (1 - set, true));
            }
        }
        // It starts in the set that takes the fewest: B, unless another takes fewer.
        int now = b;
        foreach (int set in new[] { a, c }) if (fewest[0, set] < fewest[0, now]) now = set;
        var symbols = new List<int> { StartA + now };
        if (gs1) symbols.Add(Fnc1);
        for (int i = 0; i < value.Length;)
        {
            var (set, once) = how[i, now];
            if (once)
            {
                symbols.Add(ShiftOnce);
                symbols.Add(In(set, value[i++]));
                continue;
            }
            if (set != now) symbols.Add(set switch { a => ToA, b => ToB, _ => ToC });
            now = set;
            if (now != c || Ends(value[i])) symbols.Add(In(now, value[i++]));
            else
            {
                symbols.Add((value[i] - '0') * 10 + value[i + 1] - '0');
                i += 2;
            }
        }
        return symbols;
    }

    // ---- EAN-13 and UPC-A --------------------------------------------------------------------

    // The widths of a digit: light, dark, light, dark in the left half, and the same widths from dark on in the right half.
    private static readonly string[] Digits = ["3211", "2221", "2122", "1411", "1132", "1231", "1114", "1312", "1213", "3112"];
    // Which of the six digits in the left half have their widths backwards (G). That says the first of the 13 digits, which has no bars.
    private static readonly string[] Halves = ["LLLLLL", "LLGLGG", "LLGGLG", "LLGGGL", "LGLLGG", "LGGLLG", "LGGGLL", "LGLGLG", "LGLGGL", "LGGLGL"];

    private (int Width, Text[] Texts) Product()
    {
        bool upc = Type == BarcodeType.UpcA;
        // A UPC-A is the EAN-13 with a 0 before it. It needs other light space, and its first and last digit stand beside the bars.
        string all = upc ? "0" + Value : Value, half = Halves[all[0] - '0'];
        int left = upc ? 9 : 11, right = upc ? 9 : 7;
        int at = Add(left, "111", dark: true, reach: true);
        for (int i = 1; i <= 6; i++)
        {
            string widths = Digits[all[i] - '0'];
            at = Add(at, half[i - 1] == 'L' ? widths : string.Concat(widths.Reverse()), dark: false, reach: upc && i == 1);
        }
        at = Add(at, "11111", dark: false, reach: true);
        for (int i = 7; i <= 12; i++) at = Add(at, Digits[all[i] - '0'], dark: true, reach: upc && i == 12);
        at = Add(at, "111", dark: true, reach: true);
        return (at + right, upc
            ? [new(Value[..1], 0, left - 1), new(Value[1..6], left + 10, left + 46), new(Value[6..11], left + 49, left + 85), new(Value[11..], at + 1, at + right)]
            : [new(Value[..1], 0, left - 1), new(Value[1..7], left + 3, left + 46), new(Value[7..], left + 49, left + 92)]);
    }

    /// <summary>Adds stripes of these widths, dark and light in turn, and returns where the next one begins.</summary>
    private int Add(int at, ReadOnlySpan<char> widths, bool dark, bool reach = false)
    {
        foreach (char digit in widths)
        {
            int width = digit - '0';
            if (dark) All.Add(new(at, width, reach));
            at += width;
            dark = !dark;
        }
        return at;
    }

    // ---- the drawing -------------------------------------------------------------------------

    /// <summary>The size of the text beneath bars with modules of a width, in a barcode of a height: its bars have at least half of that.</summary>
    public double TextSize(double module, double height = double.PositiveInfinity) =>
        Math.Min(IsProduct ? 10.4 * module : Math.Min(Type == BarcodeType.Gs1_128 ? 12 : 9, 9.4 * module), height / 2 / LineHeight);

    /// <summary>The height that text of a size takes beneath the bars.</summary>
    public double TextRoom(double size) => size * LineHeight;
    private double LineHeight => IsProduct ? 0.96 : 1.18;   // digits have nothing below their line

    /// <summary>The height of a barcode that was given none: bars of half an inch, or 15% of the width where that is more, and for a product as GS1 has them.</summary>
    public double HeightAt(double width, bool text)
    {
        double module = width / Width;
        return (Type == BarcodeType.Gs1_128 ? PdfUnit.Mm(31.75) : IsProduct ? 69 * module : Math.Max(36, 0.15 * width)) + (text ? TextRoom(TextSize(module)) : 0);
    }

    /// <summary>Writes the bars as one path and fills it, in modules across; down, 1 is a bar and <paramref name="reach"/> one that reaches further.</summary>
    public void Fill(StringBuilder content, double reach)
    {
        foreach (var bar in All)
        {
            content.Append(bar.At).Append(" 0 ").Append(bar.Width).Append(' ');
            if (bar.Long) content.Append(Objects.PdfNumber.Format(reach));
            else content.Append('1');
            content.Append(" re\n");
        }
        content.Append("f\n");
    }
}
