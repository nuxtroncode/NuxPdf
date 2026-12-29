using System.Globalization;
using System.Text;

namespace NuxPdf.Imaging.Vector;

/// <summary>A path in the coordinates of its element, with lines and curves only, written from the W3C specification of SVG 1.1 (8.3 and F.6) and SVG 2 (9.3).</summary>
internal sealed class SvgPath
{
    // For each step its letter (m, l, c or h) and its numbers in a list of their own.
    private readonly List<char> _steps = [];
    private readonly List<double> _numbers = [];
    private double _x, _y, _startX, _startY;

    public int Steps => _steps.Count;
    public bool IsEmpty => _steps.Count == 0;

    public void Move(double x, double y) { Add('m', x, y); (_startX, _startY) = (x, y); }
    public void Line(double x, double y) => Add('l', x, y);
    public void Curve(double x1, double y1, double x2, double y2, double x, double y)
    {
        _numbers.AddRange([x1, y1, x2, y2]);
        Add('c', x, y);
    }
    public void Close() { _steps.Add('h'); (_x, _y) = (_startX, _startY); }

    private void Add(char step, double x, double y)
    {
        _steps.Add(step);
        _numbers.Add(x);
        _numbers.Add(y);
        (_x, _y) = (x, y);
    }

    /// <summary>An arc of an ellipse, as curves of at most a quarter each (SVG 1.1, F.6).</summary>
    public void Arc(double rx, double ry, double turn, bool large, bool sweep, double x, double y)
    {
        double x1 = _x, y1 = _y;
        if (x1 == x && y1 == y) return;
        (rx, ry) = (Math.Abs(rx), Math.Abs(ry));
        if (rx == 0 || ry == 0) { Line(x, y); return; }
        double phi = turn % 360 * Math.PI / 180, cos = Math.Cos(phi), sin = Math.Sin(phi);
        double dx = (x1 - x) / 2, dy = (y1 - y) / 2, px = cos * dx + sin * dy, py = -sin * dx + cos * dy;
        double over = px * px / (rx * rx) + py * py / (ry * ry);
        if (over > 1) (rx, ry) = (rx * Math.Sqrt(over), ry * Math.Sqrt(over));
        double below = rx * rx * py * py + ry * ry * px * px;
        double k = below == 0 ? 0 : Math.Sqrt(Math.Max(0, (rx * rx * ry * ry - below) / below)) * (large == sweep ? -1 : 1);
        double cx = k * rx * py / ry, cy = -k * ry * px / rx;
        double from = Math.Atan2((py - cy) / ry, (px - cx) / rx), to = Math.Atan2((-py - cy) / ry, (-px - cx) / rx), all = to - from;
        if (sweep && all < 0) all += 2 * Math.PI;
        if (!sweep && all > 0) all -= 2 * Math.PI;
        if (!double.IsFinite(all)) { Line(x, y); return; }
        int parts = Math.Clamp((int)Math.Ceiling(Math.Abs(all) / (Math.PI / 2) - 1e-9), 1, 4);
        double step = all / parts, reach = 4.0 / 3 * Math.Tan(step / 4), mx = (x1 + x) / 2, my = (y1 + y) / 2;
        for (int i = 0; i < parts; i++)
        {
            double a = from + i * step, b = a + step;
            var (ax, ay) = Point(Math.Cos(a) - reach * Math.Sin(a), Math.Sin(a) + reach * Math.Cos(a));
            var (bx, by) = Point(Math.Cos(b) + reach * Math.Sin(b), Math.Sin(b) - reach * Math.Cos(b));
            var (ex, ey) = i == parts - 1 ? (x, y) : Point(Math.Cos(b), Math.Sin(b));
            Curve(ax, ay, bx, by, ex, ey);
        }

        (double, double) Point(double u, double v)
        {
            double ex = rx * u + cx, ey = ry * v + cy;
            return (cos * ex - sin * ey + mx, sin * ex + cos * ey + my);
        }
    }

    public void Ellipse(double cx, double cy, double rx, double ry)
    {
        Move(cx + rx, cy);
        Arc(rx, ry, 0, false, true, cx, cy + ry);
        Arc(rx, ry, 0, false, true, cx - rx, cy);
        Arc(rx, ry, 0, false, true, cx, cy - ry);
        Arc(rx, ry, 0, false, true, cx + rx, cy);
        Close();
    }

    /// <summary>Reads path data. What stands before a mistake counts, as the specification says; false when there is one.</summary>
    public bool Read(string data, int mostSteps)
    {
        var numbers = new SvgNumbers(data);
        char command = '\0', before = '\0';
        Span<double> v = stackalloc double[7];
        double cx = 0, cy = 0;   // the last control point, for a smooth curve
        while (numbers.SkipToToken())
        {
            if (Steps > mostSteps) return true;   // the caller counts, and refuses it
            if (numbers.Letter() is { } letter) command = letter;
            else if (command is 'Z' or 'z' or '\0') return false;
            else if (command == 'M') command = 'L';
            else if (command == 'm') command = 'l';
            if (IsEmpty && command is not ('M' or 'm')) return false;
            // After a closed shape, whatever does not move starts where that did.
            if (!IsEmpty && _steps[^1] == 'h' && command is not ('M' or 'm' or 'Z' or 'z')) Move(_x, _y);
            bool relative = char.IsLower(command);
            double ox = relative ? _x : 0, oy = relative ? _y : 0;
            char kind = char.ToUpperInvariant(command);
            int count = kind switch { 'M' or 'L' or 'T' => 2, 'H' or 'V' => 1, 'C' => 6, 'S' or 'Q' => 4, 'A' => 7, 'Z' => 0, _ => -1 };
            if (count < 0) return false;
            for (int i = 0; i < count; i++)
            {
                if ((kind == 'A' && i is 3 or 4 ? numbers.Flag() : numbers.Next()) is not { } number) return false;
                v[i] = number;
            }
            double x0 = _x, y0 = _y;
            switch (kind)
            {
                case 'M': Move(v[0] + ox, v[1] + oy); break;
                case 'L': Line(v[0] + ox, v[1] + oy); break;
                case 'H': Line(v[0] + ox, _y); break;
                case 'V': Line(_x, v[0] + oy); break;
                case 'C':
                    (cx, cy) = (v[2] + ox, v[3] + oy);
                    Curve(v[0] + ox, v[1] + oy, cx, cy, v[4] + ox, v[5] + oy);
                    break;
                case 'S':
                {
                    var (x1, y1) = before is 'C' or 'S' ? (2 * x0 - cx, 2 * y0 - cy) : (x0, y0);
                    (cx, cy) = (v[0] + ox, v[1] + oy);
                    Curve(x1, y1, cx, cy, v[2] + ox, v[3] + oy);
                    break;
                }
                case 'Q' or 'T':
                {
                    double x = v[count - 2] + ox, y = v[count - 1] + oy;
                    (cx, cy) = kind == 'Q' ? (v[0] + ox, v[1] + oy) : before is 'Q' or 'T' ? (2 * x0 - cx, 2 * y0 - cy) : (x0, y0);
                    Curve(x0 + 2 * (cx - x0) / 3, y0 + 2 * (cy - y0) / 3, x + 2 * (cx - x) / 3, y + 2 * (cy - y) / 3, x, y);
                    break;
                }
                case 'A': Arc(v[0], v[1], v[2], v[3] != 0, v[4] != 0, v[5] + ox, v[6] + oy); break;
                default: Close(); break;
            }
            before = kind;
        }
        return true;
    }

    /// <summary>The smallest rectangle around the path after a transformation, or null for one that draws nothing.</summary>
    public SvgBox? Bounds(SvgMatrix by)
    {
        if (_numbers.Count == 0) return null;
        double left = double.MaxValue, top = double.MaxValue, right = double.MinValue, bottom = double.MinValue, x0 = 0, y0 = 0;
        int at = 0;
        foreach (char step in _steps)
        {
            // A place that is gone to and left again with nothing drawn is no part of the shape.
            if (step == 'm') { (x0, y0) = Next(); continue; }
            Add();
            if (step == 'h') continue;
            if (step == 'c')
            {
                var ((x1, y1), (x2, y2), (x, y)) = (Next(), Next(), Next());
                Extremes(x0, x1, x2, x, ref left, ref right);
                Extremes(y0, y1, y2, y, ref top, ref bottom);
                (x0, y0) = (x, y);
            }
            else (x0, y0) = Next();
            Add();
        }
        return left > right ? null : new(left, top, right - left, bottom - top);

        void Add() => (left, right, top, bottom) = (Math.Min(left, x0), Math.Max(right, x0), Math.Min(top, y0), Math.Max(bottom, y0));
        (double X, double Y) Next() { at += 2; return by.At(_numbers[at - 2], _numbers[at - 1]); }

        static void Extremes(double a, double b, double c, double d, ref double least, ref double most)
        {
            double p = -a + 3 * b - 3 * c + d, q = 2 * (a - 2 * b + c), r = b - a, root = q * q - 4 * p * r;
            Span<double> places = [double.NaN, double.NaN];
            if (Math.Abs(p) < 1e-12 * (Math.Abs(q) + 1e-300)) places[0] = -r / q;
            else if (root >= 0) (places[0], places[1]) = ((-q + Math.Sqrt(root)) / (2 * p), (-q - Math.Sqrt(root)) / (2 * p));
            foreach (double t in places)
            {
                if (!(t > 0 && t < 1)) continue;
                double u = 1 - t, v = u * u * u * a + 3 * u * u * t * b + 3 * u * t * t * c + t * t * t * d;
                (least, most) = (Math.Min(least, v), Math.Max(most, v));
            }
        }
    }

    /// <summary>
    /// Whether there is anything inside the path. A line has nothing in it, but programs that show a PDF paint one as thin as a pixel where it is filled. What is
    /// within a two thousandth of a line, in the coordinates of the picture, is rounded to one.
    /// </summary>
    public bool HasArea(SvgMatrix by)
    {
        int from = 0, at = 0;
        foreach (char step in _steps)
        {
            if (step == 'm')
            {
                if (IsWide(from, at)) return true;
                from = at;
            }
            at += step switch { 'h' => 0, 'c' => 6, _ => 2 };
        }
        return IsWide(from, at);

        bool IsWide(int first, int end)
        {
            if (end - first < 6) return false;
            var (x0, y0) = by.At(_numbers[first], _numbers[first + 1]);
            double dx = 0, dy = 0, most = 0;
            for (int i = first + 2; i < end; i += 2)
            {
                var (x, y) = by.At(_numbers[i], _numbers[i + 1]);
                double far = double.Hypot(x - x0, y - y0);
                if (far > most) (dx, dy, most) = (x - x0, y - y0, far);
            }
            for (int i = first + 2; i < end; i += 2)
            {
                var (x, y) = by.At(_numbers[i], _numbers[i + 1]);
                if (Math.Abs(dx * (y - y0) - dy * (x - x0)) > 0.0005 * most) return true;
            }
            return false;
        }
    }

    /// <summary>How long the path is. Without <paramref name="exact"/> it is that at the most: a curve is no longer than the way over its control points.</summary>
    public double LengthOf(bool exact)
    {
        double all = 0, x0 = 0, y0 = 0, startX = 0, startY = 0;
        int at = 0;
        foreach (char step in _steps)
        {
            if (step == 'h') { all += double.Hypot(startX - x0, startY - y0); (x0, y0) = (startX, startY); continue; }
            if (step == 'c' && exact)
            {
                all += Curve(x0, _numbers[at], _numbers[at + 2], _numbers[at + 4], y0, _numbers[at + 1], _numbers[at + 3], _numbers[at + 5]);
                (x0, y0, at) = (_numbers[at + 4], _numbers[at + 5], at + 6);
                continue;
            }
            for (int n = step == 'c' ? 3 : 1; n > 0; n--, at += 2)
            {
                if (step != 'm') all += double.Hypot(_numbers[at] - x0, _numbers[at + 1] - y0);
                (x0, y0) = (_numbers[at], _numbers[at + 1]);
            }
            if (step == 'm') (startX, startY) = (x0, y0);
        }
        return all;

        // The speed along the curve, added up in eight parts at three places each (Gauss and Legendre).
        static double Curve(double x0, double x1, double x2, double x3, double y0, double y1, double y2, double y3)
        {
            const int parts = 8;
            double sum = 0;
            for (int i = 0; i < parts; i++)
                foreach (var (place, weight) in ((double, double)[])[(0.1127016653792583, 5.0 / 18), (0.5, 8.0 / 18), (0.8872983346207417, 5.0 / 18)])
                {
                    double t = (i + place) / parts, u = 1 - t;
                    double dx = 3 * (u * u * (x1 - x0) + 2 * u * t * (x2 - x1) + t * t * (x3 - x2)), dy = 3 * (u * u * (y1 - y0) + 2 * u * t * (y2 - y1) + t * t * (y3 - y2));
                    sum += weight * double.Hypot(dx, dy) / parts;
                }
            return sum;
        }
    }

    /// <summary>The path as operators of PDF, moved by a transformation.</summary>
    /// <exception cref="PdfNotSupportedException">A place is too far away for a number of a page.</exception>
    public string Write(SvgMatrix by)
    {
        var to = new StringBuilder(_steps.Count * 14);
        int at = 0;
        foreach (char step in _steps)
        {
            for (int n = step switch { 'h' => 0, 'c' => 3, _ => 1 }; n > 0; n--, at += 2)
            {
                var (x, y) = by.At(_numbers[at], _numbers[at + 1]);
                Number(to, x);
                Number(to, y);
            }
            to.Append(step).Append(' ');
        }
        return to.ToString();
    }

    public static PdfNotSupportedException OutOfReach() => new("The SVG picture has something in it that is thousands of times as large as the picture itself or as far away, or a number that is none. It is damaged, or not made to be shown.");

    /// <summary>Writes a number of a picture that is 1000 wide or high: a thousandth is a millionth of its size. By hand, as there can be millions of them.</summary>
    public static void Number(StringBuilder to, double v)
    {
        if (!(Math.Abs(v) <= 100_000_000)) throw OutOfReach();
        long thousandths = (long)Math.Round(v * 1000);
        if (thousandths < 0) { to.Append('-'); thousandths = -thousandths; }
        var (whole, rest) = Math.DivRem(thousandths, 1000);
        to.Append(whole);
        if (rest > 0)
        {
            to.Append('.').Append((char)('0' + rest / 100));
            if (rest % 100 > 0) to.Append((char)('0' + rest / 10 % 10));
            if (rest % 10 > 0) to.Append((char)('0' + rest % 10));
        }
        to.Append(' ');
    }
}

/// <summary>Takes numbers out of an attribute, as SVG separates them: by blanks, a comma, a sign or a second point.</summary>
internal ref struct SvgNumbers(ReadOnlySpan<char> text)
{
    private readonly ReadOnlySpan<char> _text = text;
    private int _at;

    public bool SkipToToken()
    {
        while (_at < _text.Length && _text[_at] is ' ' or '\t' or '\r' or '\n' or '\f' or ',') _at++;
        return _at < _text.Length;
    }

    public char? Letter() => _at < _text.Length && char.IsAsciiLetter(_text[_at]) ? _text[_at++] : null;

    public double? Flag() => SkipToToken() && _text[_at] is '0' or '1' ? _text[_at++] - '0' : null;

    public double? Next()
    {
        if (!SkipToToken()) return null;
        int start = _at, digits = 0;
        if (_text[_at] is '+' or '-') _at++;
        while (_at < _text.Length && char.IsAsciiDigit(_text[_at])) { _at++; digits++; }
        if (_at < _text.Length && _text[_at] == '.')
        {
            _at++;
            while (_at < _text.Length && char.IsAsciiDigit(_text[_at])) { _at++; digits++; }
        }
        if (digits == 0) { _at = start; return null; }
        // An exponent, and not the unit "em".
        if (_at < _text.Length && _text[_at] is 'e' or 'E')
        {
            int e = _at + 1;
            if (e < _text.Length && _text[e] is '+' or '-') e++;
            if (e < _text.Length && char.IsAsciiDigit(_text[e]))
            {
                while (e < _text.Length && char.IsAsciiDigit(_text[e])) e++;
                _at = e;
            }
        }
        return double.TryParse(_text[start.._at], NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && double.IsFinite(value) ? value : null;
    }

    /// <summary>What stands right behind the last number, such as a unit.</summary>
    public ReadOnlySpan<char> Unit()
    {
        int start = _at;
        while (_at < _text.Length && (char.IsAsciiLetter(_text[_at]) || _text[_at] == '%')) _at++;
        return _text[start.._at];
    }

    /// <summary>Whether what was read last ends with a sign.</summary>
    public bool IsBehind(char sign) => _at > 0 && _text[_at - 1] == sign;

    public ReadOnlySpan<char> Rest => _text[_at..];
}
