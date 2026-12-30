using System.Collections.Frozen;
using System.Globalization;
using System.Net;
using System.Text;

namespace NuxPdf.Layout;

internal enum MarkdownPart { Text, Code, SoftBreak, HardBreak, Html, LinkStart, LinkEnd, PictureStart, PictureEnd }

/// <summary>What stands for a tag of HTML that is left out: nothing, a space or the end of the line.</summary>
internal enum MarkdownGap { None, Space, Line }

/// <summary>
/// A piece of the text of a block. "Opens" and "Closes" are the emphasis that begins behind its text and ends before it: <see cref="MarkdownText.Italic"/>,
/// <see cref="MarkdownText.Bold"/> or <see cref="MarkdownText.Struck"/>.
/// </summary>
internal sealed class MarkdownPiece(MarkdownPart part, string text)
{
    public MarkdownPart Part = part;
    public string Text = text;
    /// <summary>Of a link or a picture.</summary>
    public string Url = "";
    public List<int>? Opens, Closes;
}

/// <summary>
/// Reads the text of one block of Markdown: emphasis, code, links, pictures. Written from the CommonMark specification 0.31.2 and, for text that is struck
/// out, from that of GitHub Flavored Markdown; from nobody's code.
/// </summary>
internal sealed class MarkdownText
{
    /// <summary>The longest label of a definition, as the specification has it, and the longest address that is a link by being in angle brackets.</summary>
    private const int LongestLabel = 999, LongestInBrackets = 2000;

    public const int Italic = 1, Bold = 2, Struck = 3;

    private readonly string _text;
    private readonly Dictionary<string, string> _links;
    private readonly HashSet<string>? _used;
    private readonly List<MarkdownPiece> _pieces = [];
    private readonly StringBuilder _plain = new();
    private int _at;

    private sealed class Mark
    {
        public required int Piece;
        public char Of;
        public int Count, Length, Place;
        public bool Opens, Closes;
        public Mark? Before, After;
    }
    private sealed class Bracket
    {
        public required int Piece, At;
        public bool Picture, Followed;
        public Mark? Above;
    }
    private Mark? _last;
    private int _places;
    private readonly List<Bracket> _brackets = [];
    /// <summary>How many of the first of them begin no link any more, as one ended behind them: no link is in a link.</summary>
    private int _spent;
    // The places of the runs of backticks, by their length, and from where on an end of HTML is not in the text.
    private Dictionary<int, List<int>>? _ticks;
    private readonly int[] _without = [int.MaxValue, int.MaxValue, int.MaxValue];

    private MarkdownText(string text, Dictionary<string, string> links, HashSet<string>? used) => (_text, _links, _used) = (text, links, used);

    /// <summary>Reads a text. The labels of the definitions it refers to are added to "used".</summary>
    public static List<MarkdownPiece> Read(string text, Dictionary<string, string> links, HashSet<string>? used = null)
    {
        var reader = new MarkdownText(text.Trim(' ', '\t', '\n'), links, used);
        reader.Read();
        return reader._pieces;
    }

    private MarkdownPiece Add(MarkdownPart part, string text)
    {
        Flush();
        var piece = new MarkdownPiece(part, text);
        _pieces.Add(piece);
        return piece;
    }

    private void Flush()
    {
        if (_plain.Length == 0) return;
        _pieces.Add(new MarkdownPiece(MarkdownPart.Text, _plain.ToString()));
        _plain.Clear();
    }

    private static readonly System.Buffers.SearchValues<char> Special = System.Buffers.SearchValues.Create("\\`*_~[]!<&\n");

    private void Read()
    {
        while (_at < _text.Length)
        {
            int plain = _text.AsSpan(_at).IndexOfAny(Special);
            if (plain < 0) plain = _text.Length - _at;
            _plain.Append(_text, _at, plain);
            _at += plain;
            if (_at == _text.Length) break;
            char c = _text[_at];
            char next = _at + 1 < _text.Length ? _text[_at + 1] : '\0';
            switch (c)
            {
                case '\\' when next == '\n': Break(true, 2); break;
                case '\\' when char.IsAscii(next) && (char.IsPunctuation(next) || char.IsSymbol(next)): _plain.Append(next); _at += 2; break;
                case '\n':
                {
                    int spaces = 0;
                    while (spaces < _plain.Length && _plain[^(spaces + 1)] == ' ') spaces++;
                    _plain.Length -= spaces;
                    Break(spaces >= 2, 1);
                    break;
                }
                case '`': Code(); break;
                case '*' or '_' or '~': Emphasis(c); break;
                case '!' when next == '[': Open(true); break;
                case '[': Open(false); break;
                case ']': CloseBracket(); break;
                case '<': Angle(); break;
                case '&': _plain.Append(Entity(_text, ref _at)); break;
                default: _plain.Append(c); _at++; break;
            }
        }
        Flush();
        Match(null);
    }

    private void Break(bool hard, int length)
    {
        Add(hard ? MarkdownPart.HardBreak : MarkdownPart.SoftBreak, "");
        _at += length;
        while (_at < _text.Length && _text[_at] is ' ' or '\t') _at++;
    }

    private void Code()
    {
        if (_ticks is null)
        {
            _ticks = [];
            for (int i = 0; i < _text.Length; i++)
            {
                if (_text[i] != '`') continue;
                int start = i;
                while (i < _text.Length && _text[i] == '`') i++;
                if (!_ticks.TryGetValue(i - start, out var places)) _ticks[i - start] = places = [];
                places.Add(start);
            }
        }
        int from = _at;
        while (_at < _text.Length && _text[_at] == '`') _at++;
        int length = _at - from, end = -1;
        // A run can begin after a backslash, in the middle of one that was noted.
        if (_ticks.TryGetValue(length, out var runs))
        {
            int index = runs.BinarySearch(_at);
            if (index < 0) index = ~index;
            if (index < runs.Count) end = runs[index];
        }
        if (end < 0) { _plain.Append('`', length); return; }
        string code = _text[_at..end].Replace('\n', ' ');
        if (code.Length > 1 && code[0] == ' ' && code[^1] == ' ' && code.AsSpan().IndexOfAnyExcept(' ') >= 0) code = code[1..^1];
        Add(MarkdownPart.Code, code);
        _at = end + length;
    }

    // ---- emphasis -----------------------------------------------------------------------------

    private static bool IsSpace(Rune c) => c.Value == '\n' || c.Value == 0 || Rune.IsWhiteSpace(c);
    private static bool IsMark(Rune c) => Rune.IsPunctuation(c) || Rune.IsSymbol(c);

    private void Emphasis(char c)
    {
        int from = _at;
        while (_at < _text.Length && _text[_at] == c) _at++;
        // Two of them strike text out. One is often "about", as in "~5 kg", and three are a fence.
        if (c == '~' && _at - from != 2) { _plain.Append(c, _at - from); return; }
        Rune before = default, after = default;
        if (from > 0) Rune.DecodeLastFromUtf16(_text.AsSpan(0, from), out before, out _);
        if (_at < _text.Length) Rune.DecodeFromUtf16(_text.AsSpan(_at), out after, out _);
        bool left = !IsSpace(after) && (!IsMark(after) || IsSpace(before) || IsMark(before));
        bool right = !IsSpace(before) && (!IsMark(before) || IsSpace(after) || IsMark(after));
        Add(MarkdownPart.Text, new string(c, _at - from));
        var mark = new Mark
        {
            Piece = _pieces.Count - 1, Of = c, Count = _at - from, Length = _at - from, Before = _last, Place = ++_places,
            Opens = c != '_' ? left : left && (!right || IsMark(before)), Closes = c != '_' ? right : right && (!left || IsMark(after)),
        };
        if (_last != null) _last.After = mark;
        _last = mark;
    }

    // Every mark ends here: what is left of its characters is text.
    private void Remove(Mark mark)
    {
        if (mark.Count < mark.Length) _pieces[mark.Piece].Text = new string(mark.Of, mark.Count);
        if (mark.Before != null) mark.Before.After = mark.After;
        if (mark.After != null) mark.After.Before = mark.Before; else _last = mark.Before;
    }

    // Pairs the marks above one of them. Where no partner was for a kind of mark, none is looked for again beneath that place.
    private void Match(Mark? bottom)
    {
        var none = new Dictionary<(char, bool, int), int>();
        var closer = _last;
        while (closer != null && closer.Before != bottom) closer = closer.Before;
        while (closer != null)
        {
            if (!closer.Closes) { closer = closer.After; continue; }
            var kind = (closer.Of, closer.Opens, closer.Length % 3);
            int least = none.GetValueOrDefault(kind);
            Mark? opener = closer.Before;
            for (; opener != null && opener != bottom && opener.Place > least; opener = opener.Before)
                if (opener.Of == closer.Of && opener.Opens && !((closer.Opens || opener.Closes) && (opener.Length + closer.Length) % 3 == 0 && (opener.Length % 3 != 0 || closer.Length % 3 != 0))) break;
            if (opener is null || opener == bottom || opener.Place <= least)
            {
                none[kind] = closer.Before?.Place ?? 0;
                var next = closer.After;
                if (!closer.Opens) Remove(closer);
                closer = next;
                continue;
            }
            int strength = opener.Count >= 2 && closer.Count >= 2 ? 2 : 1;
            int kindOf = closer.Of == '~' ? Struck : strength;
            (_pieces[opener.Piece].Opens ??= []).Add(kindOf);
            (_pieces[closer.Piece].Closes ??= []).Add(kindOf);
            while (closer.Before != opener) Remove(closer.Before!);
            opener.Count -= strength;
            closer.Count -= strength;
            if (opener.Count == 0) Remove(opener);
            if (closer.Count == 0) { var next = closer.After; Remove(closer); closer = next; }
        }
        while (_last != bottom && _last != null) Remove(_last);
    }

    // ---- links --------------------------------------------------------------------------------

    private void Open(bool picture)
    {
        if (_brackets.Count > 0) _brackets[^1].Followed = true;
        Add(MarkdownPart.Text, picture ? "![" : "[");
        _at += picture ? 2 : 1;
        _brackets.Add(new Bracket { Piece = _pieces.Count - 1, At = _at, Picture = picture, Above = _last });
    }

    private void CloseBracket()
    {
        int end = _at++;
        if (_brackets.Count == 0) { _plain.Append(']'); return; }
        var open = _brackets[^1];
        _brackets.RemoveAt(_brackets.Count - 1);
        bool spent = !open.Picture && _brackets.Count < _spent;
        _spent = Math.Min(_spent, _brackets.Count);
        if (spent || Target(open, end) is not { } target) { _plain.Append(']'); return; }
        Add(open.Picture ? MarkdownPart.PictureEnd : MarkdownPart.LinkEnd, "");
        var start = _pieces[open.Piece];
        (start.Part, start.Text, start.Url) = (open.Picture ? MarkdownPart.PictureStart : MarkdownPart.LinkStart, "", target);
        Match(open.Above);
        if (!open.Picture) _spent = _brackets.Count;
    }

    /// <summary>The address that belongs to the text of a link or a picture, which ends at "end", or null for none.</summary>
    private string? Target(Bracket open, int end)
    {
        if (_at < _text.Length && _text[_at] == '(')
        {
            int at = Spaces(_text, _at + 1);
            if (Destination(_text, ref at) is { } url)
            {
                int behind = Spaces(_text, at);
                if (behind > at && TitleEnd(_text, behind) is > 0 and var title) behind = Spaces(_text, title);
                if (behind < _text.Length && _text[behind] == ')') { _at = behind + 1; return url; }
            }
        }
        int after = _at;
        if (Label(_text, _at) is { } label)
        {
            if (label.Text.Length > 0)
            {
                string? named = Known(label.Text);
                if (named != null) _at = label.End;
                return named;
            }
            after = label.End; // "[text][]" is as "[text]"
        }
        if (open.Followed || end - open.At > LongestLabel || Known(_text.AsSpan(open.At, end - open.At)) is not { } same) return null;
        _at = after;
        return same;
    }

    private string? Known(ReadOnlySpan<char> label)
    {
        string normal = Normal(label);
        if (!_links.TryGetValue(normal, out string? url)) return null;
        _used?.Add(normal);
        return url;
    }

    private static int Spaces(string text, int at)
    {
        while (at < text.Length && text[at] is ' ' or '\t' or '\n') at++;
        return at;
    }

    private static string? Destination(string text, ref int at)
    {
        int from = at;
        if (at < text.Length && text[at] == '<')
        {
            for (int i = at + 1; i < text.Length && text[i] is not ('\n' or '<'); i++)
            {
                if (text[i] == '\\' && i + 1 < text.Length && text[i + 1] != '\n') { i++; continue; }
                if (text[i] != '>') continue;
                at = i + 1;
                return Unescaped(text[(from + 1)..i]);
            }
            return null;
        }
        int depth = 0;
        for (; at < text.Length; at++)
        {
            char c = text[at];
            if (c == '\\' && at + 1 < text.Length && char.IsAscii(text[at + 1]) && !char.IsLetterOrDigit(text[at + 1]) && text[at + 1] > ' ') { at++; continue; }
            if (c <= ' ' || c == '\u007F') break;
            if (c == '(' && ++depth > 32) return null;
            if (c == ')' && --depth < 0) { depth = 0; break; }
        }
        return depth != 0 ? null : Unescaped(text[from..at]);
    }

    /// <summary>The end of a title, which is not in the document, or 0 where there is none.</summary>
    private static int TitleEnd(string text, int at)
    {
        if (at >= text.Length || text[at] is not ('"' or '\'' or '(')) return 0;
        char open = text[at], close = open == '(' ? ')' : open;
        for (int i = at + 1; i < text.Length; i++)
        {
            if (text[i] == '\\') { i++; continue; }
            if (text[i] == close) return i + 1;
            if (open == '(' && text[i] == '(') return 0;
        }
        return 0;
    }

    private static (string Text, int End)? Label(string text, int at)
    {
        if (at >= text.Length || text[at] != '[') return null;
        for (int i = at + 1; i < text.Length && i - at <= LongestLabel + 1; i++)
        {
            if (text[i] == '\\') { i++; continue; }
            if (text[i] == '[') return null;
            if (text[i] == ']') return (text[(at + 1)..i], i + 1);
        }
        return null;
    }

    private static string Normal(ReadOnlySpan<char> label)
    {
        var made = new StringBuilder(label.Length);
        foreach (char c in label.Trim())
            if (!char.IsWhiteSpace(c)) made.Append(c);
            else if (made[^1] != ' ') made.Append(' ');
        return made.ToString().ToLowerInvariant().Replace("\u00DF", "ss").Replace("\u1E9E", "ss").ToUpperInvariant();
    }

    /// <summary>Reads the definition of a link at the start of a paragraph. "End" is where the next line starts. Null where it is none.</summary>
    public static (string Label, string Url, int End)? Definition(string text, int start)
    {
        if (Label(text, start) is not { } label || label.End >= text.Length || text[label.End] != ':' || string.IsNullOrWhiteSpace(label.Text)) return null;
        int at = Spaces(text, label.End + 1), from = at;
        if (Destination(text, ref at) is not { } url || at == from) return null;
        int end = LineEnd(at), behind = Spaces(text, at);
        if (behind > at && TitleEnd(text, behind) is > 0 and var title && LineEnd(title) is > 0 and var after) end = after;
        return end == 0 ? null : (Normal(label.Text), url, end);

        int LineEnd(int i)
        {
            while (i < text.Length && text[i] is ' ' or '\t') i++;
            return i >= text.Length ? text.Length : text[i] == '\n' ? i + 1 : 0;
        }
    }

    /// <summary>A text without its backslashes, and with its entities as the characters they stand for.</summary>
    private static string Unescaped(string text)
    {
        if (text.AsSpan().IndexOfAny('\\', '&') < 0) return text;
        var made = new StringBuilder(text.Length);
        for (int i = 0; i < text.Length;)
            if (text[i] == '\\' && i + 1 < text.Length && char.IsAscii(text[i + 1]) && (char.IsPunctuation(text[i + 1]) || char.IsSymbol(text[i + 1]))) { made.Append(text[i + 1]); i += 2; }
            else if (text[i] == '&') made.Append(Entity(text, ref i));
            else made.Append(text[i++]);
        return made.ToString();
    }

    private static string Entity(string text, ref int at)
    {
        int end = at + 1;
        while (end < text.Length && end - at <= 32 && (char.IsAsciiLetterOrDigit(text[end]) || end == at + 1 && text[end] == '#')) end++;
        if (end < text.Length && text[end] == ';' && end > at + 1)
        {
            string entity = text[at..(end + 1)];
            if (entity[1] == '#')
            {
                bool hex = entity[2] is 'x' or 'X';
                string digits = entity[(hex ? 3 : 2)..^1];
                if (digits.Length > 0 && digits.Length <= (hex ? 6 : 7) && int.TryParse(digits, hex ? NumberStyles.AllowHexSpecifier : NumberStyles.None, CultureInfo.InvariantCulture, out int code))
                {
                    at = end + 1;
                    return code != 0 && Rune.IsValid(code) ? new Rune(code).ToString() : "\uFFFD";
                }
            }
            else if (WebUtility.HtmlDecode(entity) is var decoded && decoded != entity) { at = end + 1; return decoded; }
        }
        at++;
        return "&";
    }

    // ---- what is in angle brackets --------------------------------------------------------------

    private void Angle()
    {
        var rest = _text.AsSpan(_at);
        // "<https://example.com>" and "<sales@example.com>".
        int close = rest[1..Math.Min(rest.Length, LongestInBrackets)].IndexOfAny("<> \n") + 1;
        if (close > 1 && rest[close] == '>')
        {
            string inside = rest[1..close].ToString();
            int scheme = inside.IndexOf(':');
            bool address = scheme is >= 2 and <= 32 && char.IsAsciiLetter(inside[0]) && inside.AsSpan(0, scheme).IndexOfAnyExcept(SchemeLetters) < 0;
            if (address || IsMailbox(inside))
            {
                Add(MarkdownPart.LinkStart, "").Url = address ? inside : "mailto:" + inside;
                Add(MarkdownPart.Text, inside);
                Add(MarkdownPart.LinkEnd, "");
                _at += close + 1;
                return;
            }
        }
        // A comment, a script or a style as a whole, where it has an end; else a tag of HTML. "<name>" and "List<T>" are none, and stay.
        int length = rest.StartsWith("<!-->") ? 5 : rest.StartsWith("<!--->") ? 6 : rest.StartsWith("<!--") ? Until("-->", 4, 0) : Elements.Contains(NameOf(rest)) ? Tag(rest) : 0;
        if (length > 0 && rest[1] != '/')
        {
            if (rest[1..].StartsWith("script", StringComparison.OrdinalIgnoreCase)) length = Math.Max(length, Until("</script>", length, 1));
            else if (rest[1..].StartsWith("style", StringComparison.OrdinalIgnoreCase)) length = Math.Max(length, Until("</style>", length, 2));
        }
        if (length <= 0) { _plain.Append('<'); _at++; return; }
        Add(MarkdownPart.Html, rest[..length].ToString());
        _at += length;
    }

    private static readonly System.Buffers.SearchValues<char> SchemeLetters = System.Buffers.SearchValues.Create("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789+.-");

    private static bool IsMailbox(string text)
    {
        int at = text.IndexOf('@');
        if (at < 1 || at == text.Length - 1) return false;
        foreach (char c in text.AsSpan(0, at)) if (!char.IsAsciiLetterOrDigit(c) && !".!#$%&'*+/=?^_`{|}~-".Contains(c)) return false;
        return text[(at + 1)..].Split('.').All(static part => part.Length is >= 1 and <= 63 && part[0] != '-' && part[^1] != '-' && part.All(static c => char.IsAsciiLetterOrDigit(c) || c == '-'));
    }

    // The end of a piece of HTML that goes on to a mark. Where the mark is not in the rest of the text, that is not searched again.
    private int Until(string mark, int from, int kind)
    {
        if (_at >= _without[kind]) return 0;
        int end = _text.IndexOf(mark, _at + from, StringComparison.OrdinalIgnoreCase);
        if (end < 0) { _without[kind] = _at; return 0; }
        return end + mark.Length - _at;
    }

    // The elements that begin a line of their own, and all others that HTML has or had.
    private static readonly FrozenSet<string> BlockElements = Names("address article aside blockquote body caption center dd details dialog dir div dl dt fieldset figcaption figure footer form frameset " +
        "h1 h2 h3 h4 h5 h6 head header hgroup hr html legend li main menu nav ol optgroup option p pre search section summary table tbody tfoot thead title tr ul");
    private static readonly FrozenSet<string> Elements = Names("a abbr acronym applet area audio b base basefont bdi bdo bgsound big blink br button canvas cite code col colgroup data datalist del dfn " +
        "em embed font frame i iframe img input ins kbd keygen label link map mark marquee math menuitem meta meter nobr noembed noframes noscript object output param picture plaintext progress q rb rp rt rtc ruby " +
        "s samp script select slot small source span strike strong style sub sup svg td template textarea th time track tt u var video wbr xmp " + string.Join(' ', BlockElements));

    private static FrozenSet<string> Names(string names) => names.Split(' ').ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    // The name in what may be a tag. The longest of an element has ten letters.
    private static string NameOf(ReadOnlySpan<char> text)
    {
        var name = text[(text.Length > 1 && text[1] == '/' ? 2 : 1)..];
        int end = 0;
        while (end < name.Length && end <= 10 && char.IsAsciiLetterOrDigit(name[end])) end++;
        return end < name.Length && name[end] == '-' ? "" : name[..end].ToString();
    }

    /// <summary>Whether a piece of HTML is more than a tag: a comment, or a script or a style with all that is in it.</summary>
    public static bool HidesWords(string html) => html.StartsWith("<!--", StringComparison.Ordinal)
        || html[1] != '/' && (html.EndsWith("</script>", StringComparison.OrdinalIgnoreCase) || html.EndsWith("</style>", StringComparison.OrdinalIgnoreCase));

    /// <summary>What stands for the tag that a text starts with, so that the words before and after it do not run together. None too where it starts with no tag.</summary>
    public static MarkdownGap Gap(ReadOnlySpan<char> text)
    {
        string name = NameOf(text);
        return BlockElements.Contains(name) ? Tag(text) > 0 ? MarkdownGap.Line : MarkdownGap.None
            : (name.Equals("td", StringComparison.OrdinalIgnoreCase) || name.Equals("th", StringComparison.OrdinalIgnoreCase)) && Tag(text) > 0 ? MarkdownGap.Space : MarkdownGap.None;
    }

    /// <summary>The length of the HTML tag that a text starts with, or 0.</summary>
    private static int Tag(ReadOnlySpan<char> text) => Tag(text, out _);

    /// <summary>The same, with the language that the tag says its words are in (lang="de"), or null.</summary>
    private static int Tag(ReadOnlySpan<char> text, out string? language)
    {
        language = null;
        int at = 1;
        bool closing = at < text.Length && text[at] == '/';
        if (closing) at++;
        int name = at;
        while (at < text.Length && (char.IsAsciiLetterOrDigit(text[at]) || at > name && text[at] == '-')) at++;
        if (at == name || !char.IsAsciiLetter(text[name])) return 0;
        while (true)
        {
            int spaces = at;
            while (at < text.Length && text[at] is ' ' or '\t' or '\n') at++;
            if (at == text.Length) return 0;
            if (text[at] == '>') return at + 1;
            if (closing) return 0;
            if (text[at] == '/') return at + 1 < text.Length && text[at + 1] == '>' ? at + 2 : 0;
            if (at == spaces || !(char.IsAsciiLetter(text[at]) || text[at] is '_' or ':')) return 0;
            int attribute = at;
            while (at < text.Length && (char.IsAsciiLetterOrDigit(text[at]) || text[at] is '_' or ':' or '.' or '-')) at++;
            // The first counts, as in HTML.
            bool says = language is null && text[attribute..at].Equals("lang", StringComparison.OrdinalIgnoreCase);
            int equals = at;
            while (equals < text.Length && text[equals] is ' ' or '\t' or '\n') equals++;
            if (equals == text.Length || text[equals] != '=') continue;
            at = equals + 1;
            while (at < text.Length && text[at] is ' ' or '\t' or '\n') at++;
            if (at == text.Length) return 0;
            if (text[at] is '"' or '\'')
            {
                int end = text[(at + 1)..].IndexOf(text[at]);
                if (end < 0) return 0;
                if (says) language = text.Slice(at + 1, end).ToString();
                at += end + 2;
                continue;
            }
            int value = at;
            while (at < text.Length && text[at] is not (' ' or '\t' or '\n' or '"' or '\'' or '=' or '<' or '>' or '`')) at++;
            if (at == value) return 0;
            if (says) language = text[value..at].ToString();
        }
    }

    /// <summary>Whether a tag is that of a "span", its end or its start, and the language that this says. A name that no language has is none.</summary>
    public static (bool Starts, bool Ends, string? Language) Span(string html)
    {
        if (!NameOf(html).Equals("span", StringComparison.OrdinalIgnoreCase) || Tag(html, out string? language) == 0) return default;
        return html[1] == '/' ? (false, true, null) : (true, false, language != null && PdfDocument.IsLanguage(language) ? language : null);
    }
}
