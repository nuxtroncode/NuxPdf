using System.Globalization;
using System.Text;

namespace NuxPdf.Layout;

internal enum MarkdownKind { Text, Quote, List, Item, Paragraph, Heading, Code, Html, Rule, Table }

/// <summary>A block of a Markdown text.</summary>
internal sealed class MarkdownNode(MarkdownKind kind, MarkdownNode? parent, int line)
{
    public MarkdownKind Kind = kind;
    public readonly MarkdownNode? Parent = parent;
    public readonly List<MarkdownNode> Children = [];
    /// <summary>How many quotes and list items it is in.</summary>
    public int Depth = parent is null ? 0 : parent.Depth + (kind is MarkdownKind.Quote or MarkdownKind.Item ? 1 : 0);
    /// <summary>The lines of its text, without their ends.</summary>
    public List<string> Lines = [];
    public string Text => string.Join('\n', Lines);
    /// <summary>Its first line, and the last one that has something of it.</summary>
    public int First = line, Last = line;
    public bool Open = true;
    /// <summary>The level of a heading. For a list, the number it starts with, and -1 for one with bullets. For HTML, which of the three ends it has.</summary>
    public int Number;
    /// <summary>The character a list has after its numbers or as its bullet, and that of a fence; 0 for code that is indented.</summary>
    public char Mark;
    /// <summary>The length of a fence and how far it is indented; for an item, how far its content is; for HTML, 1 when its end was found.</summary>
    public int Length, Indent;
    /// <summary>The rows of a table, the first of them its head, and the alignments of its columns.</summary>
    public List<string[]>? Rows;
    public TextAlignment[]? Columns;
    /// <summary>The definitions of links that were at its start, and are not in its lines.</summary>
    public List<MarkdownDefinition>? Definitions;
    /// <summary>Its words as they are read, or those of the cells of a table.</summary>
    public List<MarkdownPiece> Pieces = [];
    public List<MarkdownPiece>[][] Cells = [];

    public int End => Children.Count > 0 ? Math.Max(Last, Children[^1].End) : Last;
    /// <summary>Whether no blank line is between the items of a list, or between the blocks in one of them.</summary>
    public bool IsTight()
    {
        for (int i = 0; i < Children.Count; i++)
        {
            if (i > 0 && Children[i].First - Children[i - 1].End > 1) return false;
            var blocks = Children[i].Children;
            for (int k = 1; k < blocks.Count; k++) if (blocks[k].First - blocks[k - 1].End > 1) return false;
        }
        return true;
    }
}

/// <summary>A definition such as "[label]: address". "First" is whether it is the one that counts for its label.</summary>
internal sealed record MarkdownDefinition(string Label, string Url, string Text, bool First);

/// <summary>
/// Reads the blocks of a Markdown text. Written from the CommonMark specification 0.31.2 and, for tables, from the section "Tables" of the
/// GitHub Flavored Markdown specification; from nobody's code. The time it takes grows with the length of the text and no faster: blocks are at most
/// <see cref="MostDepth"/> deep in one another, and a table has at most <see cref="MostColumns"/> columns.
/// No words are lost where the specification loses them: see <see cref="LongHtml"/>, <see cref="AddRow"/> and <see cref="MarkdownNode.Definitions"/>.
/// </summary>
internal sealed class MarkdownReader
{
    public const int MostDepth = 20, MostColumns = 40;

    public readonly MarkdownNode Root = new(MarkdownKind.Text, null, 0);
    /// <summary>The addresses that the text defines, by their labels.</summary>
    public readonly Dictionary<string, string> Links = new(StringComparer.Ordinal);
    /// <summary>Whether something was deeper than <see cref="MostDepth"/>, and is text instead.</summary>
    public bool TooDeep;
    /// <summary>How many tables have more columns than <see cref="MostColumns"/>, and are text instead.</summary>
    public int TooWide;

    private readonly List<string> _lines;
    private readonly int?[] _lastEnds = new int?[3];
    private MarkdownNode _tip;
    private string _line = "";
    private int _number, _at, _column, _next, _nextColumn;
    private bool _inTab, _blank;
    private int Indent => _nextColumn - _column;

    public MarkdownReader(string text)
    {
        _tip = Root;
        _lines = [.. LinesOf(text)];
        foreach (string line in _lines) { _number++; Read(line); }
        while (_tip != Root) Close(_tip);
    }

    private void FindNext()
    {
        (_next, _nextColumn) = (_at, _column);
        for (; _next < _line.Length; _next++)
            if (_line[_next] == ' ') _nextColumn++;
            else if (_line[_next] == '\t') _nextColumn += 4 - _nextColumn % 4;
            else break;
        _blank = _next == _line.Length;
    }

    private void GoToNext() => (_at, _column, _inTab) = (_next, _nextColumn, false);

    // Goes on by columns, which can end inside a tab.
    private void Skip(int columns)
    {
        while (columns > 0 && _at < _line.Length)
        {
            if (_line[_at] == '\t')
            {
                int width = 4 - _column % 4, taken = Math.Min(columns, width);
                _column += taken;
                columns -= taken;
                _inTab = taken < width;
                if (!_inTab) _at++;
            }
            else { (_at, _column, _inTab) = (_at + 1, _column + 1, false); columns--; }
        }
        FindNext();
    }

    private void Read(string line)
    {
        _line = line.Contains('\0') ? line.Replace('\0', '\uFFFD') : line;
        (_at, _column, _inTab) = (0, 0, false);
        var block = Root;
        while (block.Children.Count > 0 && block.Children[^1] is { Open: true } inner)
        {
            FindNext();
            if (inner.Kind == MarkdownKind.Code && inner.Mark != 0 && IsFenceEnd(inner)) { inner.Last = _number; Close(inner); return; }
            if (!GoesOn(inner)) break;
            block = inner;
        }
        var matched = block;
        FindNext();
        while (block.Kind is not (MarkdownKind.Code or MarkdownKind.Html) && Start(ref block, matched)) FindNext();
        // A line that begins nothing goes on with the paragraph before it, also without the marks of the quote or the indent of the item that is in.
        if (block == matched && _tip != matched && !_blank && _tip.Kind == MarkdownKind.Paragraph) { AddLine(_tip); return; }
        if (block == matched) CloseTo(matched);
        switch (block.Kind)
        {
            case MarkdownKind.Code: AddLine(block, asIs: true); break;
            case MarkdownKind.Html: AddHtml(block); break;
            case MarkdownKind.Table: AddRow(block); break;
            case MarkdownKind.Paragraph: AddLine(block); break;
            case MarkdownKind.Heading or MarkdownKind.Rule: break;
            default: if (!_blank) AddLine(Add(block, MarkdownKind.Paragraph)); break;
        }
    }

    private void AddLine(MarkdownNode block, bool asIs = false)
    {
        if (!asIs) GoToNext();
        // What is left of a tab that was taken in part.
        string rest = asIs && _inTab ? new string(' ', 4 - _column % 4) + _line[(_at + 1)..] : _line[_at..];
        if (!(asIs && _blank && block.Mark == 0)) block.Last = _number;
        block.Lines.Add(rest);
    }

    private MarkdownNode Add(MarkdownNode parent, MarkdownKind kind)
    {
        CloseTo(parent);
        while (kind != MarkdownKind.Item && parent.Kind is not (MarkdownKind.Text or MarkdownKind.Quote or MarkdownKind.Item)) { var up = parent.Parent!; Close(parent); parent = up; }
        var block = new MarkdownNode(kind, parent, _number);
        parent.Children.Add(block);
        return _tip = block;
    }

    private void CloseTo(MarkdownNode block) { while (_tip != block && _tip != Root) Close(_tip); }

    private void Close(MarkdownNode block)
    {
        block.Open = false;
        _tip = block.Parent!;
        if (block.Kind == MarkdownKind.Paragraph) TakeDefinitions(block);
        if (block is { Kind: MarkdownKind.Html, Length: 0 }) MakeText(block);
        // The blank lines at the end of indented code are not part of it.
        if (block.Kind == MarkdownKind.Code && block.Mark == 0)
            while (block.Lines is [.., var last] && last.AsSpan().Trim(" \t").IsEmpty) block.Lines.RemoveAt(block.Lines.Count - 1);
    }

    private void TakeDefinitions(MarkdownNode block)
    {
        if (block.Lines is not [['[', ..], ..]) return;
        string text = block.Text;
        int at = 0;
        while (at < text.Length && text[at] == '[' && MarkdownText.Definition(text, at) is { } found)
        {
            (block.Definitions ??= []).Add(new(found.Label, found.Url, text[at..found.End].TrimEnd('\n'), Links.TryAdd(found.Label, found.Url)));
            at = found.End;
        }
        if (at > 0) block.Lines = at < text.Length ? [.. text[at..].Split('\n')] : [];
    }

    private bool GoesOn(MarkdownNode block)
    {
        switch (block.Kind)
        {
            case MarkdownKind.List: return true;
            case MarkdownKind.Quote:
                if (Indent > 3 || _blank || _line[_next] != '>') return false;
                TakeQuoteMark();
                block.Last = _number;
                return true;
            case MarkdownKind.Item:
                if (_blank) { if (block.Children.Count == 0) return false; GoToNext(); return true; }
                if (Indent < block.Indent) return false;
                Skip(block.Indent);
                return true;
            case MarkdownKind.Code when block.Mark == 0:
                if (Indent >= 4) Skip(4); else if (_blank) GoToNext(); else return false;
                return true;
            case MarkdownKind.Code:
                Skip(Math.Min(Indent, block.Indent));
                return true;
            case MarkdownKind.Html: return true;
            case MarkdownKind.Paragraph or MarkdownKind.Table: return !_blank;
            default: return false;
        }
    }

    private void TakeQuoteMark()
    {
        GoToNext();
        Skip(1);
        if (_at < _line.Length && _line[_at] is ' ' or '\t') Skip(1);
    }

    private bool IsFenceEnd(MarkdownNode block)
    {
        if (Indent > 3 || _blank) return false;
        int end = _next;
        while (end < _line.Length && _line[end] == block.Mark) end++;
        return end - _next >= block.Length && _line.AsSpan(end).Trim(" \t").Length == 0;
    }

    /// <summary>Begins a block where the line does so at its next character. "block" is then what the rest of the line belongs to.</summary>
    private bool Start(ref MarkdownNode block, MarkdownNode matched)
    {
        if (_blank) return false;
        if (Indent >= 4)
        {
            if (_tip.Kind == MarkdownKind.Paragraph && block == matched || block.Kind is MarkdownKind.Paragraph or MarkdownKind.Table) return false;
            Skip(4);
            block = Add(block, MarkdownKind.Code);
            return false;
        }
        var rest = _line.AsSpan(_next);
        char c = rest[0];
        bool inText = block.Kind == MarkdownKind.Paragraph;
        if (c == '>')
        {
            if (IsTooDeep(block)) return false;
            block = Add(block, MarkdownKind.Quote);
            TakeQuoteMark();
            return true;
        }
        if (c == '#')
        {
            int level = rest.IndexOfAnyExcept('#');
            if (level < 0) level = rest.Length;
            if (level <= 6 && (level == rest.Length || rest[level] is ' ' or '\t'))
            {
                var title = rest[level..].Trim(" \t");
                int closing = title.LastIndexOfAnyExcept('#') + 1;
                if (closing == 0 || title[closing - 1] is ' ' or '\t') title = title[..closing].TrimEnd(" \t");
                block = Add(block, MarkdownKind.Heading);
                block.Number = level;
                block.Lines.Add(title.ToString());
                return false;
            }
        }
        if (c is '`' or '~')
        {
            int length = rest.IndexOfAnyExcept(c);
            if (length < 0) length = rest.Length;
            if (length >= 3 && !(c == '`' && rest[length..].Contains('`')))
            {
                int indent = Indent;
                block = Add(block, MarkdownKind.Code);
                (block.Mark, block.Length, block.Indent) = (c, length, indent);
                // The fence is no line of the code. It is closed by the next lines.
                _tip = block;
                block = new MarkdownNode(MarkdownKind.Rule, block.Parent, _number);
                return false;
            }
        }
        if (c == '<')
        {
            if (LongHtml(rest) is >= 0 and var kind)
            {
                block = Add(block, MarkdownKind.Html);
                block.Number = kind;
                return false;
            }
            // A line that begins with a tag such as "<p>" or "</div>" begins another paragraph.
            if (MarkdownText.Gap(rest) != MarkdownGap.None) { block = Add(block, MarkdownKind.Paragraph); return false; }
        }
        if (inText && c is '=' or '-' && rest.TrimEnd(" \t").IndexOfAnyExcept(c) < 0)
        {
            TakeDefinitions(block);
            if (block.Lines.Count > 0)
            {
                (block.Kind, block.Number, block.Last) = (MarkdownKind.Heading, c == '=' ? 1 : 2, _number);
                Close(block);
                block = new MarkdownNode(MarkdownKind.Rule, block.Parent, _number);
                return false;
            }
        }
        if (inText && StartsTable(block, rest) is { } table) { block = table; return false; }
        if (c is '*' or '-' or '_' && IsRule(rest, c)) { block = Add(block, MarkdownKind.Rule); return false; }
        return StartItem(ref block, rest, inText);
    }

    private static bool IsRule(ReadOnlySpan<char> rest, char c)
    {
        int count = 0;
        foreach (char other in rest)
            if (other == c) count++;
            else if (other is not (' ' or '\t')) return false;
        return count >= 3;
    }

    private bool IsTooDeep(MarkdownNode block) => block.Depth >= MostDepth && (TooDeep = true);

    private bool StartItem(ref MarkdownNode block, ReadOnlySpan<char> rest, bool inText)
    {
        int digits = 0, number = -1;
        while (digits < rest.Length && char.IsAsciiDigit(rest[digits])) digits++;
        if (digits > 9 || digits >= rest.Length) return false;
        char mark = rest[digits];
        if (digits == 0 ? mark is not ('-' or '+' or '*') : mark is not ('.' or ')')) return false;
        if (digits > 0) number = int.Parse(rest[..digits], CultureInfo.InvariantCulture);
        int after = digits + 1;
        if (after < rest.Length && rest[after] is not (' ' or '\t')) return false;
        bool empty = rest[after..].Trim(" \t").Length == 0;
        // Only a list with something in it, from 1 on, can end a paragraph: "The year was\n1986. What a year" is none.
        if (inText && (empty || number is not (-1 or 1))) return false;
        if (IsTooDeep(block)) return false;
        int indent = Indent;
        GoToNext();
        Skip(after);
        int spaces = Indent;
        if (empty || spaces >= 5) spaces = 1;
        if (!empty) Skip(spaces);
        if (block.Kind != MarkdownKind.List || block.Mark != mark || block.Number < 0 != number < 0)
        {
            if (block.Kind == MarkdownKind.List) { CloseTo(block); var up = block.Parent!; Close(block); block = up; }
            block = Add(block, MarkdownKind.List);
            (block.Mark, block.Number) = (mark, number);
        }
        block = Add(block, MarkdownKind.Item);
        block.Indent = indent + after + spaces;
        return true;
    }

    // ---- tables -------------------------------------------------------------------------------

    private MarkdownNode? StartsTable(MarkdownNode block, ReadOnlySpan<char> rest)
    {
        // Text that was definitions alone is none.
        if (block.Lines.Count == 0 || rest.IndexOfAnyExcept("|-: \t") >= 0 || !rest.Contains('-')) return null;
        var marks = Cells(rest.ToString());
        var columns = new TextAlignment[marks.Length];
        for (int i = 0; i < marks.Length; i++)
        {
            string mark = marks[i];
            if (mark.AsSpan().TrimStart(':').TrimEnd(':') is not { Length: > 0 } dashes || dashes.IndexOfAnyExcept('-') >= 0 || mark.Length - dashes.Length > 2) return null;
            bool left = mark[0] == ':', right = mark[^1] == ':';
            if (mark.Length - dashes.Length == 2 && !(left && right)) return null;
            columns[i] = left && right ? TextAlignment.Center : right ? TextAlignment.Right : TextAlignment.Left;
        }
        // The head is the last line of the text before.
        string head = block.Lines[^1];
        if (!head.Contains('|') && !rest.Contains('|')) return null;
        var cells = Cells(head);
        if (cells.Length != columns.Length) return null;
        if (columns.Length > MostColumns) { TooWide++; return null; }
        block.Lines.RemoveAt(block.Lines.Count - 1);
        block.Last = _number - 2;
        var parent = block.Parent!;
        if (block.Lines.Count == 0 && block.Definitions is null) { block.Open = false; _tip = parent; parent.Children.RemoveAt(parent.Children.Count - 1); }
        var table = Add(parent, MarkdownKind.Table);
        table.First = _number - 1;
        table.Rows = [cells];
        table.Columns = columns;
        return new MarkdownNode(MarkdownKind.Rule, parent, _number);
    }

    private void AddRow(MarkdownNode table)
    {
        GoToNext();
        var cells = Cells(_line[_at..]);
        int most = table.Columns!.Length, count = cells.Length;
        if (count > most)
        {
            // What is beyond the last column is in its cell, as it was written: such a "|" is often one in code that has no backslash.
            while (count > most && cells[count - 1].Length == 0) count--;
            cells = [.. cells[..(most - 1)], string.Join(" | ", cells[(most - 1)..count])];
        }
        table.Rows!.Add(cells);
        table.Last = _number;
    }

    private static string[] Cells(string line)
    {
        var text = line.AsSpan().Trim(" \t");
        if (text.StartsWith("|")) text = text[1..];
        var cells = new List<string>();
        var cell = new StringBuilder();
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '\\' && i + 1 < text.Length)
            {
                if (text[i + 1] != '|') cell.Append('\\');
                cell.Append(text[++i]);
            }
            else if (text[i] == '|') { cells.Add(cell.ToString().Trim(' ', '\t')); cell.Clear(); if (i == text.Length - 1) return [.. cells]; }
            else cell.Append(text[i]);
        }
        cells.Add(cell.ToString().Trim(' ', '\t'));
        return [.. cells];
    }

    // ---- HTML ---------------------------------------------------------------------------------

    // Comments, scripts and styles are left out as a whole, over many lines too. No other HTML is a block: its words are read as any text.
    private static readonly string[] Ends = ["-->", "</script>", "</style>"];

    // Which of the three starts here and goes on to a later line, or -1. One without an end is text.
    private int LongHtml(ReadOnlySpan<char> rest)
    {
        int kind = rest.StartsWith("<!--") ? 0 : Starts(rest, "<script") ? 1 : Starts(rest, "<style") ? 2 : -1;
        if (kind < 0 || rest[2..].Contains(Ends[kind], StringComparison.OrdinalIgnoreCase)) return -1;
        // Where the last end is, which is looked for once.
        _lastEnds[kind] ??= _lines.FindLastIndex(line => line.Contains(Ends[kind], StringComparison.OrdinalIgnoreCase)) + 1;
        return _lastEnds[kind] > _number ? kind : -1;

        static bool Starts(ReadOnlySpan<char> rest, string tag) => rest.StartsWith(tag, StringComparison.OrdinalIgnoreCase) && (rest.Length == tag.Length || rest[tag.Length] is ' ' or '\t' or '>');
    }

    private void AddHtml(MarkdownNode html)
    {
        int from = Math.Min(_at, _line.Length), end = _line.IndexOf(Ends[html.Number], from, StringComparison.OrdinalIgnoreCase);
        if (end < 0) { AddLine(html, asIs: true); return; }
        end += Ends[html.Number].Length;
        html.Lines.Add(_line[from..end]);
        (html.Last, html.Length) = (_number, 1);
        Close(html);
        (_at, _column, _inTab) = (end, _column + end - from, false);
        FindNext();
        if (!_blank) AddLine(Add(html.Parent!, MarkdownKind.Paragraph));
    }

    // The quotation or the item that it is in ended before it did: its lines are text.
    private static void MakeText(MarkdownNode html)
    {
        var parent = html.Parent!;
        parent.Children.RemoveAt(parent.Children.Count - 1);
        MarkdownNode? text = null;
        for (int i = 0; i < html.Lines.Count; i++)
        {
            string line = html.Lines[i].TrimStart(' ', '\t');
            if (line.Length == 0) { text = null; continue; }
            if (text is null) parent.Children.Add(text = new MarkdownNode(MarkdownKind.Paragraph, parent, html.First + i) { Open = false });
            text.Lines.Add(line);
            text.Last = html.First + i;
        }
    }

    /// <summary>The lines of a text, which end with "\n", "\r" or "\r\n" and nothing else. The last one is given only where it has something.</summary>
    private static IEnumerable<string> LinesOf(string text)
    {
        for (int at = 0; at < text.Length;)
        {
            int length = text.AsSpan(at).IndexOfAny('\r', '\n');
            if (length < 0) { yield return text[at..]; yield break; }
            yield return text.Substring(at, length);
            at += length + (text[at + length] == '\r' && at + length + 1 < text.Length && text[at + length + 1] == '\n' ? 2 : 1);
        }
    }
}
