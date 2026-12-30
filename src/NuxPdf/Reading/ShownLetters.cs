using System.Buffers.Text;
using System.Globalization;
using NuxPdf.Fonts;
using NuxPdf.IO;
using NuxPdf.Objects;

namespace NuxPdf.Reading;

/// <summary>A letter that a page shows, or several that are drawn as one, where it stands on the page as it is displayed: from the top left corner, in points.</summary>
internal struct ShownLetter
{
    /// <summary>What it stands for; the replacement character where the file does not tell.</summary>
    public string Text;
    /// <summary>Where it starts and ends on its baseline.</summary>
    public double X, Y, EndX, EndY;
    /// <summary>Where the next letter is expected, which is further on by the space between letters.</summary>
    public double NextX, NextY;
    /// <summary>The height of the font's em.</summary>
    public double Size;
    public PdfRect Area;
    /// <summary>The number of its marked content on the page (/MCID), or -1.</summary>
    public int Mark;
    public int Order;
    /// <summary>The file says that it draws this from the left although it is read from the right (/ReversedChars).</summary>
    public bool IsReversed;
    /// <summary>It is none of what the tags of the page tell: decoration by what the file says (/Artifact), such as a header, or what an annotation shows.</summary>
    public bool IsBeside;
}

/// <summary>Goes through what a page shows and collects its letters, as a viewer would draw them.</summary>
internal sealed class ShownLetters
{
    // A page set in letters of 4 points on a sheet of 60 by 84 cm has 230,000. Each takes some 500 bytes until it is part of a word.
    internal const int MostLetters = 500_000, MostCharacters = 1_000_000;
    private const int MostWithin = 30, MostSaved = 10_000, MostMarked = 10_000, MostOperands = 256, MostInArray = 500_000, MostInStrings = 4_000_000, MostInDictionary = 1 << 20, MostKept = 32 << 20;

    private struct State
    {
        public double A, B, C, D, E, F;   // to the page as it is displayed
        public ReadFont? Font;
        public bool HasNoFont;
        public string? Called;
        public double Size, LetterSpace, WordSpace, Scale, Leading, Rise;
        public int Mode;
    }

    private readonly struct Operand(char kind, double number, int from = 0, int length = 0, PdfObject? value = null)
    {
        public readonly char Kind = kind;   // n number, s string in _bytes, / name, o object, [ and ] around an array
        public readonly double Number = number;
        public readonly int From = from, Length = length;
        public readonly PdfObject? Value = value;
    }

    public readonly List<ShownLetter> Letters = [];
    /// <summary>How much of the page its pictures cover together, at most 1 for each.</summary>
    public double PictureShare { get; private set; }

    private readonly double _width, _height;
    private readonly FontsRead _fonts;
    private readonly HashSet<PdfObject> _hiddenLayers;
    private readonly HashSet<PdfStream> _within = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<PdfStream, byte[]> _content = new(ReferenceEqualityComparer.Instance);
    private readonly ReadingWork _work;
    private long _kept, _characters;
    // How often text was shown, also where nobody sees it, and the fonts that are missing.
    private long _codes;
    private bool _isMadeHere, _isBeside;
    private readonly HashSet<string> _said = [];
    // Around what is drawn in marked content that has a text of its own.
    private PdfRect? _drawn;

    public ShownLetters(double width, double height, FontsRead fonts, HashSet<PdfObject> hiddenLayers, ReadingWork work) =>
        (_width, _height, _fonts, _hiddenLayers, _work) = (width, height, fonts, hiddenLayers, work);

    private void Work(long steps) => _work.Take(steps);

    /// <summary>Goes through the content of the page.</summary>
    /// <param name="content">It, in parts that each end between two operands. Each is let go before the next is asked for.</param>
    /// <param name="resources">The resources of the page.</param>
    /// <param name="matrix">From the page of the file to the page as it is shown.</param>
    public void Read(IEnumerable<byte[]> content, PdfDictionary? resources, double[] matrix) =>
        Run(content, resources, new State { A = matrix[0], B = matrix[1], C = matrix[2], D = matrix[3], E = matrix[4], F = matrix[5], Scale = 1 }, marks: true);

    /// <summary>What an annotation shows in its rectangle (ISO 32000-1, 12.5.5).</summary>
    public void ReadAppearance(PdfStream form, PdfArray rect, double[] matrix, PdfDictionary? resources)
    {
        double[] box = form.Dictionary.GetArray("BBox") is { Count: >= 4 } b ? [b.Number(0), b.Number(1), b.Number(2), b.Number(3)] : [0, 0, 1, 1];
        double[] m = Matrix(form.Dictionary);
        double left = double.MaxValue, bottom = double.MaxValue, right = double.MinValue, top = double.MinValue;
        foreach (var (x, y) in new[] { (box[0], box[1]), (box[2], box[1]), (box[0], box[3]), (box[2], box[3]) })
        {
            double px = m[0] * x + m[2] * y + m[4], py = m[1] * x + m[3] * y + m[5];
            (left, right, bottom, top) = (Math.Min(left, px), Math.Max(right, px), Math.Min(bottom, py), Math.Max(top, py));
        }
        double toLeft = Math.Min(rect.Number(0), rect.Number(2)), toBottom = Math.Min(rect.Number(1), rect.Number(3)), toWidth = Math.Abs(rect.Number(2) - rect.Number(0)), toHeight = Math.Abs(rect.Number(3) - rect.Number(1));
        if (!(right > left && top > bottom && toWidth > 0 && toHeight > 0)) return;
        double sx = toWidth / (right - left), sy = toHeight / (top - bottom);
        var state = new State { A = matrix[0], B = matrix[1], C = matrix[2], D = matrix[3], E = matrix[4], F = matrix[5], Scale = 1 };
        Multiply(ref state, sx, 0, 0, sy, toLeft - left * sx, toBottom - bottom * sy);
        _isBeside = true;
        try { Form(form, resources, state, marks: false); }
        finally { _isBeside = false; }
    }

    private static double[] Matrix(PdfDictionary form) =>
        form.GetArray("Matrix") is { Count: >= 6 } m ? [m.Number(0), m.Number(1), m.Number(2), m.Number(3), m.Number(4), m.Number(5)] : [1, 0, 0, 1, 0, 0];

    private static void Multiply(ref State s, double a, double b, double c, double d, double e, double f) =>
        (s.A, s.B, s.C, s.D, s.E, s.F) = (a * s.A + b * s.C, a * s.B + b * s.D, c * s.A + d * s.C, c * s.B + d * s.D, e * s.A + f * s.C + s.E, e * s.B + f * s.D + s.F);

    private void Form(PdfStream form, PdfDictionary? outer, State state, bool marks)
    {
        if (_within.Count >= MostWithin || !_within.Add(form)) return;
        bool before = _isMadeHere;
        _isMadeHere = form.Origin is null;
        try
        {
            if (_content.TryGetValue(form, out byte[]? data)) Work(data.Length);
            else
            {
                data = _work.DataOf(form, ReadingWork.MostContent, "a part") ?? [];
                if (_kept + data.Length <= MostKept) { _content[form] = data; _kept += data.Length; }
            }
            var m = Matrix(form.Dictionary);
            Multiply(ref state, m[0], m[1], m[2], m[3], m[4], m[5]);
            Work(1000);
            Run([data], form.Dictionary.GetDict("Resources") ?? outer, state, marks && !form.Dictionary.ContainsKey("StructParents"));
        }
        finally { _within.Remove(form); _isMadeHere = before; }
    }

    // What stands for the letters of marked content (/ActualText), and where these began.
    private readonly record struct Marked(int Mark, bool Hidden, string? Actual, int From, long Codes, bool IsReversed, bool IsBeside);

    private void Run(IEnumerable<byte[]> content, PdfDictionary? resources, State state, bool marks)
    {
        var saved = new Stack<State>();
        var marked = new Stack<Marked>();
        int hidden = 0, inActual = 0, mark = -1, deeper = 0;
        bool isReversed = false;
        var operands = new List<Operand>();
        var bytes = new List<byte>();
        double ta = 1, tb = 0, tc = 0, td = 1, te = 0, tf = 0, la = 1, lb = 0, lc = 0, ld = 1, le = 0, lf = 0;
        var fonts = resources?.GetDict("Font");

        void End(Marked was)
        {
            if (was.Hidden) hidden--;
            if (was.Actual is not null && --inActual == 0)
            {
                // A picture or a drawing of letters, which has their text beside it.
                if (Letters.Count == was.From && _codes == was.Codes && hidden == 0 && !was.Hidden) InPlaceOf(was.Actual, mark);
                Replace(was.From, was.Actual);
                _drawn = null;
            }
            mark = was.Mark;
            isReversed = was.IsReversed;
            _isBeside = was.IsBeside;
        }
        void Show(ReadOnlySpan<byte> shown)
        {
            if (shown.Length == 0) return;
            // What was drawn since the file was opened, such as a comment, gets its font when the document is saved.
            if (state.Font is null && _isMadeHere) return;
            _codes++;
            if (hidden == 0 && (state.HasNoFont || state.Font is null) && _said.Add(state.Called ?? "") && _said.Count <= 20) _work.NoFont(state.Called);
            var font = state.Font ??= _fonts.None(_work);
            Work(shown.Length);
            double size = state.Size, scale = state.Scale;
            // The text matrix and the matrix of the page together, for one em.
            double a = ta * state.A + tb * state.C, b = ta * state.B + tb * state.D, c = tc * state.A + td * state.C, e = tc * state.B + td * state.D;
            double height = Math.Sqrt(c * c + e * e) * Math.Abs(size);
            for (int at = 0; at < shown.Length;)
            {
                var letter = font.Next(shown, ref at, _work, out bool isSpace);
                double x = te * state.A + tf * state.C + state.E, y = te * state.B + tf * state.D + state.F;
                double extra = state.LetterSpace + (isSpace ? state.WordSpace : 0);
                double wide = letter.Width * size * scale, on = font.Vertical ? 0 : wide + extra * scale, down = font.Vertical ? -size + extra : 0;
                if (hidden == 0 && height > 0.01 && double.IsFinite(x + y + a + b + c + e + wide + on))
                {
                    double ox = x + c * state.Rise, oy = y + e * state.Rise;
                    ShownLetter one;
                    if (font.Vertical)
                        one = new ShownLetter { X = ox, Y = oy, EndX = ox - c * size, EndY = oy - e * size, NextX = ox + c * down, NextY = oy + e * down, Area = Around(ox, oy, a, b, c, e, -wide / 2, wide / 2, -size, 0) };
                    else
                        one = new ShownLetter { X = ox, Y = oy, EndX = ox + a * wide, EndY = oy + b * wide, NextX = ox + a * on, NextY = oy + b * on, Area = Around(ox, oy, a, b, c, e, 0, wide, font.Descent * size, font.Ascent * size) };
                    double cx = one.Area.X + one.Area.Width / 2, cy = one.Area.Y + one.Area.Height / 2;
                    if (cx >= -1 && cy >= -1 && cx <= _width + 1 && cy <= _height + 1)
                    {
                        one.Text = letter.Text ?? "\uFFFD";
                        if (Letters.Count >= MostLetters || (_characters += one.Text.Length) > MostCharacters) throw _work.TooMuch();
                        one.Size = height;
                        one.Mark = mark;
                        one.IsReversed = isReversed;
                        one.IsBeside = _isBeside;
                        one.Order = Letters.Count;
                        Letters.Add(one);
                    }
                }
                (te, tf) = (on * ta + down * tc + te, on * tb + down * td + tf);
            }
        }
        void NextLine(double x, double y)
        {
            (le, lf) = (x * la + y * lc + le, x * lb + y * ld + lf);
            (ta, tb, tc, td, te, tf) = (la, lb, lc, ld, le, lf);
        }
        double N(int back) => operands.Count >= back && operands[^back].Kind == 'n' ? operands[^back].Number : 0;
        ReadOnlySpan<byte> S(Operand one) => System.Runtime.InteropServices.CollectionsMarshal.AsSpan(bytes).Slice(one.From, one.Length);
        string? Name(int back) => operands.Count >= back && operands[^back].Value is PdfName name ? name.Value : null;

        foreach (byte[] d in content)
        {
            int i = 0;
            while (i < d.Length)
            {
                byte c0 = d[i];
                if (PdfParser.IsWs(c0)) { i++; continue; }
                if (c0 == '%') { while (i < d.Length && d[i] is not (10 or 13)) i++; continue; }
                if (operands.Count > MostOperands && c0 != ']' && operands[0].Kind != '[') { operands.Clear(); bytes.Clear(); }
                if (operands.Count > MostInArray || bytes.Count > MostInStrings) throw _work.TooMuch();
                if (c0 == '(') { int from = bytes.Count; Literal(d, ref i, bytes); operands.Add(new('s', 0, from, bytes.Count - from)); continue; }
                if (c0 == '<')
                {
                    if (i + 1 < d.Length && d[i + 1] == '<')
                    {
                        int length = DictionaryLength(d, i);
                        Work(100 + 4L * Math.Abs(length));
                        if (length <= 0) { i += 2; continue; }
                        try { operands.Add(new('o', 0, value: new PdfParser(d, null, i).ParseObject())); }
                        catch (PdfFormatException) { Work(5000); }
                        i += length;
                    }
                    else { int from = bytes.Count; Hex(d, ref i, bytes); operands.Add(new('s', 0, from, bytes.Count - from)); }
                    continue;
                }
                if (c0 is (byte)'[' or (byte)']') { if (c0 == '[') { operands.Clear(); bytes.Clear(); } operands.Add(new((char)c0, 0)); i++; continue; }
                if (c0 == '/')
                {
                    int from = ++i;
                    while (i < d.Length && !PdfParser.IsWs(d[i]) && !PdfParser.IsDelim(d[i])) i++;
                    operands.Add(new('/', 0, value: new PdfName(NameText.Decode(d.AsSpan(from, i - from)))));
                    continue;
                }
                if (PdfParser.IsDelim(c0)) { i++; continue; }
                int start = i;
                while (i < d.Length && !PdfParser.IsWs(d[i]) && !PdfParser.IsDelim(d[i])) i++;
                var word = d.AsSpan(start, i - start);
                if (c0 is >= (byte)'0' and <= (byte)'9' or (byte)'-' or (byte)'+' or (byte)'.') { operands.Add(new('n', Number(word))); continue; }

                switch (word.Length switch { 1 => word[0], 2 => word[0] | word[1] << 8, 3 => word[0] | word[1] << 8 | word[2] << 16, _ => 0 })
                {
                    case 'q': if (saved.Count < MostSaved) saved.Push(state); break;
                    case 'Q': if (saved.Count > 0) state = saved.Pop(); break;
                    case 'c' | 'm' << 8: Multiply(ref state, N(6), N(5), N(4), N(3), N(2), N(1)); break;
                    case 'B' | 'T' << 8: (ta, tb, tc, td, te, tf) = (la, lb, lc, ld, le, lf) = (1, 0, 0, 1, 0, 0); break;
                    case 'T' | 'c' << 8: state.LetterSpace = N(1); break;
                    case 'T' | 'w' << 8: state.WordSpace = N(1); break;
                    case 'T' | 'z' << 8: state.Scale = N(1) / 100; break;
                    case 'T' | 'L' << 8: state.Leading = N(1); break;
                    case 'T' | 's' << 8: state.Rise = N(1); break;
                    case 'T' | 'r' << 8: state.Mode = (int)N(1); break;
                    case 'T' | 'f' << 8:
                        state.Size = N(1);
                        state.Called = Name(2);
                        state.HasNoFont = !(state.Called is { } called && fonts?.Get(called) is PdfDictionary);
                        state.Font = state.HasNoFont ? null : Font((PdfDictionary)fonts!.Get(state.Called!)!);
                        break;
                    case 'g' | 's' << 8:
                        // A font can be set with other things of the state too.
                        if (Name(1) is { } set && resources?.GetDict("ExtGState")?.GetDict(set)?.GetArray("Font") is { Count: >= 2 } of)
                        {
                            (state.Size, state.Called, state.HasNoFont) = (of.Number(1), set, of[0] is not PdfDictionary);
                            state.Font = of[0] is PdfDictionary its ? Font(its) : null;
                        }
                        break;
                    case 'm' or 'l': if (inActual > 0) Drawn(state, N(2), N(1), 0, 0); break;
                    case 'c' or 'v' or 'y': if (inActual > 0) Drawn(state, N(2), N(1), 0, 0); break;
                    case 'r' | 'e' << 8: if (inActual > 0) Drawn(state, N(4), N(3), N(2), N(1)); break;
                    case 'T' | 'd' << 8: NextLine(N(2), N(1)); break;
                    case 'T' | 'D' << 8: state.Leading = -N(1); NextLine(N(2), N(1)); break;
                    case 'T' | 'm' << 8: (ta, tb, tc, td, te, tf) = (la, lb, lc, ld, le, lf) = (N(6), N(5), N(4), N(3), N(2), N(1)); break;
                    case 'T' | '*' << 8: NextLine(0, -state.Leading); break;
                    case 'T' | 'j' << 8: if (operands.Count > 0 && operands[^1].Kind == 's') Show(S(operands[^1])); break;
                    case '\'': NextLine(0, -state.Leading); if (operands.Count > 0 && operands[^1].Kind == 's') Show(S(operands[^1])); break;
                    case '"':
                        state.WordSpace = N(3); state.LetterSpace = N(2);
                        NextLine(0, -state.Leading);
                        if (operands.Count > 0 && operands[^1].Kind == 's') Show(S(operands[^1]));
                        break;
                    case 'T' | 'J' << 8:
                        foreach (var one in operands)
                            if (one.Kind == 's') Show(S(one));
                            else if (one.Kind == 'n')
                            {
                                double back = -one.Number / 1000 * state.Size;
                                if (state.Font?.Vertical == true) (te, tf) = (te + back * tc, tf + back * td);
                                else (te, tf) = (te + back * state.Scale * ta, tf + back * state.Scale * tb);
                            }
                        break;
                    case 'D' | 'o' << 8:
                        if (Name(1) is { } named && resources?.GetDict("XObject")?.Get(named) is PdfStream drawn && hidden == 0 && !IsHidden(drawn.Dictionary.Entries.GetValueOrDefault("OC")))
                        {
                            if (drawn.Dictionary.GetName("Subtype") == "Form") Form(drawn, resources, state, marks);
                            else if (drawn.Dictionary.GetName("Subtype") == "Image") Picture(state);
                            Work(100);
                        }
                        break;
                    case 'B' | 'I' << 8: Picture(state); i = AfterImage(d, i); break;
                    case 'B' | 'M' << 8 | 'C' << 16: if (marked.Count >= MostMarked) deeper++; else { marked.Push(new(mark, false, null, 0, 0, isReversed, _isBeside)); isReversed |= Name(1) == "ReversedChars"; _isBeside |= Name(1) == "Artifact"; } break;
                    case 'B' | 'D' << 8 | 'C' << 16:
                    {
                        if (marked.Count >= MostMarked) { deeper++; break; }
                        PdfDictionary? given = null;
                        PdfObject? layer = null;
                        if (operands.Count >= 2)
                        {
                            given = operands[^1].Value as PdfDictionary;
                            if (Name(1) is { } property && resources?.GetDict("Properties") is { } properties) { layer = properties.Entries.GetValueOrDefault(property); given = properties.GetDict(property); }
                        }
                        bool hides = Name(2) == "OC" && IsHidden(layer);
                        string? actual = given?.GetText("ActualText");
                        marked.Push(new(mark, hides, actual, Letters.Count, _codes, isReversed, _isBeside));
                        isReversed |= Name(2) == "ReversedChars";
                        _isBeside |= Name(2) == "Artifact";
                        if (hides) hidden++;
                        if (actual is not null) { if (inActual == 0) _drawn = null; inActual++; Work(4L * actual.Length); }
                        if (marks && given?.Get("MCID") is PdfNumber number) mark = number.AsInt;
                        break;
                    }
                    case 'E' | 'M' << 8 | 'C' << 16: if (deeper > 0) deeper--; else if (marked.TryPop(out var last)) End(last); break;
                }
                operands.Clear();
                bytes.Clear();
            }
        }
        while (marked.TryPop(out var open)) End(open);
    }

    /// <summary>How long a dictionary in the content is, or how far it was looked at, less than 0, where it does not end, is too large or has more in one another than a real one.</summary>
    private static int DictionaryLength(byte[] d, int from)
    {
        int nest = 0, i = from, end = Math.Min(d.Length, from + MostInDictionary);
        while (i < end)
        {
            byte c = d[i];
            bool twice = i + 1 < end && d[i + 1] == c;
            if (c == '<' && twice || c == '[') { if (++nest > 40) break; i += c == '<' ? 2 : 1; }
            else if (c == '>' && twice || c == ']') { i += c == '>' ? 2 : 1; if (--nest <= 0) return i - from; }
            else if (c == '(')
            {
                int open = 1;
                for (i++; i < end && open > 0; i++) if (d[i] == '\\') i++; else if (d[i] == '(') open++; else if (d[i] == ')') open--;
            }
            else i++;
        }
        return from - i;
    }

    private ReadFont Font(PdfDictionary font)
    {
        Work(20);
        return _fonts.Of(font, _work);
    }

    public bool IsHidden(PdfObject? layer)
    {
        if (layer is null || _hiddenLayers.Count == 0) return false;
        var its = layer.Resolve();
        if (_hiddenLayers.Contains(its)) return true;
        if (its is not PdfDictionary dict || dict.GetName("Type") != "OCMD") return false;
        var of = dict.Get("OCGs");
        if (of is PdfArray several) Work(several.Count);
        return of is PdfArray { Count: > 0 } many ? many.All(one => _hiddenLayers.Contains(one.Resolve())) : of is not null && _hiddenLayers.Contains(of);
    }

    private void Picture(in State s)
    {
        var on = Around(s.E, s.F, s.A, s.B, s.C, s.D, 0, 1, 0, 1);
        Drawn(on);
        double width = Math.Min(on.Right, _width) - Math.Max(0, on.X), height = Math.Min(on.Bottom, _height) - Math.Max(0, on.Y);
        if (width > 0 && height > 0) PictureShare += width * height / (_width * _height);
    }

    // The rectangle around a box that is turned or slanted.
    private static PdfRect Around(double x, double y, double a, double b, double c, double d, double left, double right, double low, double high)
    {
        double x1 = a * left + c * low, x2 = a * right + c * low, x3 = a * left + c * high, x4 = a * right + c * high;
        double y1 = b * left + d * low, y2 = b * right + d * low, y3 = b * left + d * high, y4 = b * right + d * high;
        double minX = Math.Min(Math.Min(x1, x2), Math.Min(x3, x4)), maxX = Math.Max(Math.Max(x1, x2), Math.Max(x3, x4)), minY = Math.Min(Math.Min(y1, y2), Math.Min(y3, y4)), maxY = Math.Max(Math.Max(y1, y2), Math.Max(y3, y4));
        return new PdfRect(x + minX, y + minY, maxX - minX, maxY - minY);
    }

    private void Drawn(PdfRect on)
    {
        if (double.IsFinite(on.X + on.Y + on.Width + on.Height)) _drawn = _drawn is { } so ? PageLines.Around(so, on) : on;
    }

    private void Drawn(in State s, double x, double y, double width, double height) => Drawn(Around(s.E, s.F, s.A, s.B, s.C, s.D, Math.Min(x, x + width), Math.Max(x, x + width), Math.Min(y, y + height), Math.Max(y, y + height)));

    // One letter that has the place of what is drawn, on the page only. Where nothing is drawn there is no place, and nothing that somebody sees.
    private void InPlaceOf(string actual, int mark)
    {
        if (_drawn is not { } on || string.IsNullOrWhiteSpace(actual)) return;
        double x = Math.Max(0, on.X), y = Math.Max(0, on.Y), right = Math.Min(_width, on.Right), bottom = Math.Min(_height, on.Bottom);
        if (right < x || bottom < y || bottom - y < 0.01 && right - x < 0.01) return;
        if (Letters.Count >= MostLetters) throw _work.TooMuch();
        Letters.Add(new ShownLetter { Text = "", X = x, Y = bottom, EndX = right, EndY = bottom, NextX = right, NextY = bottom, Size = Math.Max(bottom - y, 1), Area = new PdfRect(x, y, right - x, bottom - y), Mark = mark, Order = Letters.Count, IsBeside = _isBeside });
    }

    // The letters from one place on are these: one each where there are as many, and else shared out among them.
    private void Replace(int from, string actual)
    {
        int count = Letters.Count - from;
        if (count == 0) return;
        Work(count);
        if ((_characters += actual.Length) > MostCharacters) throw _work.TooMuch();
        if (WithTheirMarks(from, actual)) return;
        for (int k = 0; k < count; k++)
        {
            var one = Letters[from + k];
            int a = (int)((long)actual.Length * k / count), b = (int)((long)actual.Length * (k + 1) / count);
            // Not in the middle of a character of two units.
            if (a < actual.Length && a > 0 && char.IsLowSurrogate(actual[a])) a--;
            if (b < actual.Length && b > 0 && char.IsLowSurrogate(actual[b])) b--;
            one.Text = actual[a..b];
            Letters[from + k] = one;
        }
    }

    // The same for a text that has marks on its letters. A mark is drawn above or beneath the line, where it would be a line of its own, so it goes with its letter. Gives false where the
    // text has none, or where the glyphs do not say which letter each belongs to.
    private bool WithTheirMarks(int from, string actual)
    {
        if (!actual.Skip(1).Any(LetterWithMarks.Takes)) return false;
        var texts = new List<int>();     // where each letter starts in the text
        var glyphs = new List<int>();    // and in the list
        for (int i = 0; i < actual.Length; i++) if (i == 0 || !IsMark(actual[i]) && !char.IsLowSurrogate(actual[i])) texts.Add(i);
        for (int i = from; i < Letters.Count; i++) if (i == from || !(Letters[i].Text is { Length: > 0 } its && its.All(IsMark))) glyphs.Add(i);
        if (texts.Count != glyphs.Count)
        {
            // One letter whatever it is drawn with.
            if (!actual.Skip(char.IsSurrogatePair(actual, 0) ? 2 : 1).All(LetterWithMarks.Takes)) return false;
            texts = [0];
            glyphs = [from];
        }
        for (int k = 0; k < glyphs.Count; k++)
        {
            int end = k + 1 < glyphs.Count ? glyphs[k + 1] : Letters.Count;
            var one = Letters[glyphs[k]];
            double along = one.EndX - one.X, across = one.EndY - one.Y;
            for (int i = glyphs[k] + 1; i < end; i++)
            {
                var other = Letters[i];
                // On the line of the letter, also for a mark above it: from where a letter starts to where it ends is the way the text runs.
                double on = ((other.EndX - one.EndX) * along + (other.EndY - one.EndY) * across) / (along * along + across * across);
                if (on > 0 && double.IsFinite(on)) (one.EndX, one.EndY) = (one.EndX + on * along, one.EndY + on * across);
                one.Area = PageLines.Around(one.Area, other.Area);
            }
            (one.NextX, one.NextY) = (Letters[end - 1].NextX, Letters[end - 1].NextY);
            // Behind the letter, also where a mark in the middle of it is drawn last.
            if ((one.EndX - one.NextX) * along + (one.EndY - one.NextY) * across > 0) (one.NextX, one.NextY) = (one.EndX, one.EndY);
            // The text says whether there is a space, so none is seen in the way from a mark to the letter after it, or between letters that are set apart.
            if (end < Letters.Count && Letters[end] is var then && Math.Abs(then.X - one.NextX) + Math.Abs(then.Y - one.NextY) < one.Size) (one.NextX, one.NextY) = (then.X, then.Y);
            one.Text = actual[texts[k]..(k + 1 < texts.Count ? texts[k + 1] : actual.Length)];
            // The number of its new place: what is drawn next gets the one after the last that stays.
            one.Order = from + k;
            Letters[from + k] = one;
        }
        Letters.RemoveRange(from + glyphs.Count, Letters.Count - from - glyphs.Count);
        return true;

        // U+0E33 of Thai and U+0EB3 of Lao have a vowel after the letter, with a glyph of its own.
        static bool IsMark(char c) => c is not ('\u0E33' or '\u0EB3') && LetterWithMarks.Takes(c);
    }

    private static double Number(ReadOnlySpan<byte> word)
    {
        if (Utf8Parser.TryParse(word, out double value, out int used) && used == word.Length) return value;
        // "--5" and "12.3-4", as some programs write.
        string text = System.Text.Encoding.ASCII.GetString(word);
        int minus = text.LastIndexOf('-');
        if (minus > 0) text = text[..minus].Trim('-') is { Length: > 0 } before ? before : text[minus..];
        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) ? value : 0;
    }

    private static void Literal(byte[] d, ref int i, List<byte> to)
    {
        int nest = 1;
        for (i++; i < d.Length; i++)
        {
            byte c = d[i];
            if (c == '(') nest++;
            else if (c == ')') { if (--nest == 0) { i++; return; } }
            else if (c == '\\')
            {
                if (++i >= d.Length) return;
                c = d[i];
                if (c is >= (byte)'0' and <= (byte)'7')
                {
                    int value = c - '0';
                    for (int digits = 1; digits < 3 && i + 1 < d.Length && d[i + 1] is >= (byte)'0' and <= (byte)'7'; digits++) value = value * 8 + d[++i] - '0';
                    to.Add((byte)value);
                    continue;
                }
                if (c == '\r') { if (i + 1 < d.Length && d[i + 1] == '\n') i++; continue; }
                if (c == '\n') continue;
                c = c switch { (byte)'n' => 10, (byte)'r' => 13, (byte)'t' => 9, (byte)'b' => 8, (byte)'f' => 12, _ => c };
            }
            else if (c == '\r') { if (i + 1 < d.Length && d[i + 1] == '\n') i++; c = 10; }
            to.Add(c);
        }
    }

    private static void Hex(byte[] d, ref int i, List<byte> to)
    {
        int half = -1;
        for (i++; i < d.Length; i++)
        {
            int b = d[i];
            if (b == '>') { i++; break; }
            if (!char.IsAsciiHexDigit((char)b)) continue;
            int v = b <= '9' ? b - '0' : (b | 0x20) - 'a' + 10;
            if (half < 0) half = v; else { to.Add((byte)(half << 4 | v)); half = -1; }
        }
        if (half >= 0) to.Add((byte)(half << 4));
    }

    // Behind the EI that ends a picture in the content: one between white space, with nothing behind it that only a picture can have.
    private static int AfterImage(byte[] d, int i)
    {
        int data = d.AsSpan(i).IndexOf("ID"u8);
        if (data < 0) return d.Length;
        for (int at = i + data + 2; at + 1 < d.Length; at++)
        {
            int next = d.AsSpan(at).IndexOf("EI"u8);
            if (next < 0) return d.Length;
            at += next;
            if (!PdfParser.IsWs(d[at - 1]) || at + 2 < d.Length && !PdfParser.IsWs(d[at + 2])) continue;
            bool text = true;
            for (int k = at + 2; k < Math.Min(d.Length, at + 12); k++) if (d[k] is > 126 or < 9 and > 0) text = false;
            if (text) return at + 2;
        }
        return d.Length;
    }
}
