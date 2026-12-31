using System.Globalization;

namespace NuxPdf.Layout;

public partial class BlockContainer
{
    /// <summary>
    /// Adds a text that is written in Markdown, such as a clause of a contract from a database, a text that somebody typed, or the answer of an AI assistant. Its headings,
    /// lists, tables, links, bold and italic text become what <see cref="AddHeading"/>, <see cref="AddBullet"/>, <see cref="AddTable()"/> and the others make, in the
    /// styles of the document.
    /// </summary>
    /// <remarks>
    /// <para>What is read is CommonMark, and tables, text struck out and points with a checkbox. The tags of HTML are left out and the words between them stay (a "span" with a "lang" says the language of its words), a picture that <paramref name="images"/> does not give is its description, and a link that leads elsewhere
    /// than to an address with http, https or mailto is its words. <see cref="Document.Warnings"/> says so (<see cref="LayoutWarningKind.MarkdownLeftOut"/>). Nothing is
    /// loaded from a file or a network, and no text makes this throw.</para>
    /// <para>A quotation and a block of code have the styles "Quote" and "Code" where the document has styles with these names by then, and else a look of their own.</para>
    /// </remarks>
    /// <param name="markdown">The text. There is no limit to its length, and 100,000 characters can be more than 1,000 pages: look at the length of a text from somebody else first.</param>
    /// <param name="headingLevel">The level that the highest headings of the text get, 1 to 6: one more than that of the heading above. The others follow without leaving a level
    /// out. Other numbers count as the nearest of these.</param>
    /// <param name="images">Gives the picture for an address in the text, or null for none. It is asked once for each address, and what it throws comes out of this method, which has added
    /// nothing then. Null, the default, leaves all pictures out.</param>
    /// <returns>The blocks that were added, in their order, to change them: each <see cref="Table"/> among them, for example.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="markdown"/> is null.</exception>
    /// <example>
    /// <code>
    /// // using NuxPdf.Layout;
    /// var doc = new Document();
    /// var section = doc.AddSection();
    /// section.AddHeading("Summary");
    /// section.AddMarkdown("""
    ///     Sales grew in **all three** regions:
    ///
    ///     | Region | Sales |
    ///     |--------|------:|
    ///     | North  | 1,200 |
    ///     | South  |   950 |
    ///     """, headingLevel: 2);
    /// doc.Save("summary.pdf");
    /// </code>
    /// </example>
    public IReadOnlyList<Block> AddMarkdown(string markdown, int headingLevel = 1, Func<string, PdfImage?>? images = null)
    {
        ArgumentNullException.ThrowIfNull(markdown);
        var made = new MarkdownBlocks(this, markdown, Math.Clamp(headingLevel, 1, ParagraphStyleCollection.HeadingLevels), images).Made;
        foreach (var block in made) Add(block);
        return made.AsReadOnly();
    }
}

/// <summary>What a Markdown text had that is not in the document, for a warning where the paragraph is drawn that holds this.</summary>
internal sealed record MarkdownLeftOut(BlockContainer Source, string Message);

/// <summary>Makes the blocks of a document from those of a Markdown text. They are in no container yet.</summary>
internal sealed class MarkdownBlocks
{
    /// <summary>The room at the left for a level of a list, as <see cref="BlockContainer.AddBullet"/> has it, and for a quotation; and the most there is, whatever the numbers of the lists.</summary>
    private const double Step = 18, QuoteStep = 12, MostIndent = 360;
    /// <summary>The longest address of a link, and how long all are together. A text can define an address once and use it many times, so a short one could make a large file.</summary>
    private const int LongestAddress = 2000, MostOfAddresses = 1_000_000;

    public readonly List<Block> Made = [];

    private readonly BlockContainer _into;
    private readonly MarkdownReader _read;
    private readonly int _top;
    private readonly Func<string, PdfImage?>? _images;
    private readonly Dictionary<string, PdfImage?> _pictures = [];
    private readonly Dictionary<string, string?> _allowed = [];
    private readonly Stack<int> _levels = new();
    private readonly ParagraphStyle? _quote, _code;
    private int _ofAddresses;

    // What was left out: how often, the first of it, and the paragraph that this was in or that came next.
    private enum Left { Tag, Hidden, Link, Definition, Picture, Depth, Table }
    private readonly SortedDictionary<Left, (int Count, string First, Paragraph? At)> _left = [];
    private Paragraph? _latest;

    public MarkdownBlocks(BlockContainer into, string text, int top, Func<string, PdfImage?>? images)
    {
        (_into, _top, _images) = (into, top, images);
        var styles = into.DocumentStyles();
        (_quote, _code) = (styles?.Find("Quote"), styles?.Find("Code"));
        _read = new MarkdownReader(text);
        ReadWords();
        foreach (var block in _read.Root.Children) Add(block, new Place(0, 0, null));
        if (_read.TooDeep) Leave(Left.Depth, "", null);
        if (_read.TooWide > 0) _left[Left.Table] = (_read.TooWide, "", null);
        if (_left.Count == 0) return;
        // A warning is given where its paragraph is drawn. A text of which no paragraph is left has an empty one for that.
        if (_latest is null) Made.Add(_latest = new Paragraph { LineHeight = 0.01, SpaceBefore = 0, SpaceAfter = 0 });
        foreach (var (what, (count, first, at)) in _left) ((at ?? _latest).LeftOut ??= []).Add(new(_into, Message(what, count, first)));
    }

    private static string Message(Left what, int count, string first)
    {
        string text = PdfForm.Cut(first), more = count == 1 ? "" : string.Create(CultureInfo.InvariantCulture, $", the first of {count}");
        return what switch
        {
            Left.Tag => $"HTML in a Markdown text was left out: \"{text}\"{more}. The words between such tags are there.",
            Left.Hidden => $"A comment, a script or a style in a Markdown text was left out with all that is in it: \"{text}\"{more}.",
            Left.Link => $"A link in a Markdown text leads to \"{text}\"{more}. Its words are there without the link: only addresses with http, https and mailto are linked, "
                + "of 2,000 characters at most and of a million together.",
            Left.Definition => $"The address of a link in a Markdown text was left out, as nothing there refers to it: \"{text}\"{more}.",
            Left.Picture => $"A picture in a Markdown text was left out: \"{text}\"{more}. If it has a description, that is there in its place. A picture is shown when the \"images\" "
                + $"of {nameof(BlockContainer.AddMarkdown)} gives it and it stands in a paragraph of its own.",
            Left.Table => string.Create(CultureInfo.InvariantCulture, $"{(count == 1 ? "A table" : $"{count} tables")} in a Markdown text {(count == 1 ? "has" : "have")} more than {MarkdownReader.MostColumns} columns and ")
                + (count == 1 ? "is" : "are") + " there as text, with the marks between the cells. Divide such a table into several, or make it with AddTable.",
            _ => $"Lists or quotations in a Markdown text are more than {MarkdownReader.MostDepth} deep in one another. Those that are deeper are there as text, with their marks.",
        };
    }

    private void Leave(Left what, string text, Paragraph? at) =>
        _left[what] = _left.TryGetValue(what, out var before) ? before with { Count = before.Count + 1 } : (1, text.ReplaceLineEndings(" ").Trim(), at);

    /// <summary>Notes a paragraph that was made. What was left out right before it is told of where it is.</summary>
    private void Note(Paragraph paragraph)
    {
        _latest = paragraph;
        for (var what = Left.Tag; what <= Left.Depth; what++)
            if (_left.TryGetValue(what, out var left) && left.At is null) _left[what] = left with { At = paragraph };
    }

    private void Keep(Block block, Place place)
    {
        block.Group = place.Group;
        Made.Add(block);
    }

    /// <summary>
    /// Reads the words of all blocks, before any is made: only then is it known which definitions nothing refers to. "[Note]: important" is one by the rules of
    /// Markdown, and is meant as a text by whoever wrote it, so it stays.
    /// </summary>
    private void ReadWords()
    {
        var used = new HashSet<string>();
        var defined = new List<MarkdownNode>();
        Walk(_read.Root);
        foreach (var block in defined)
        {
            block.Definitions!.RemoveAll(one => one.First && used.Contains(one.Label));
            // One that leads to an address is no text, nor is one to "#" or "<>", which is a way to write a comment: these are told of.
            var texts = block.Definitions.Where(one => !IsNoText(one)).ToList();
            if (texts.Count == 0) continue;
            foreach (var one in texts) if (one.First) _read.Links.Remove(one.Label);
            block.Definitions.RemoveAll(one => !IsNoText(one));
            block.Lines.InsertRange(0, texts.Select(one => one.Text));
        }
        foreach (var block in defined) block.Pieces = MarkdownText.Read(block.Text, _read.Links);

        bool IsNoText(MarkdownDefinition one) => one.Url is "" or "#" || Address(one.Url) != null;
        void Walk(MarkdownNode block)
        {
            if (block.Kind is MarkdownKind.Paragraph or MarkdownKind.Heading) block.Pieces = MarkdownText.Read(block.Text, _read.Links, used);
            if (block.Kind == MarkdownKind.Table) block.Cells = [.. block.Rows!.Select(row => row.Select(cell => MarkdownText.Read(cell, _read.Links, used)).ToArray())];
            if (block.Definitions != null) defined.Add(block);
            foreach (var inner in block.Children) Walk(inner);
        }
    }

    // ---- blocks -------------------------------------------------------------------------------

    /// <summary>Where a block is: how far from the left, in how many quotations, and in which item or quotation.</summary>
    private readonly record struct Place(double Indent, int Quotes, BlockGroup? Group)
    {
        public Place Inside(double step, bool quote, object? list) => new(Math.Min(Indent + step, MostIndent), Quotes + (quote ? 1 : 0), new BlockGroup(Group, list));
    }

    /// <summary>Adds a block. "marker" is what stands before it where it is the first in an item, and "tight" whether its list has no space between its items.</summary>
    private void Add(MarkdownNode block, Place place, string? marker = null, bool tight = false)
    {
        // An item that begins with something else than text has a line of its own for its marker.
        if (marker != null && block.Kind is not (MarkdownKind.Paragraph or MarkdownKind.Heading or MarkdownKind.Quote)) { AddMarker(place, marker, alone: false); marker = null; }
        foreach (var one in block.Definitions ?? []) Leave(Left.Definition, one.Text, null);
        switch (block.Kind)
        {
            case MarkdownKind.Quote:
                var quoted = place.Inside(QuoteStep, quote: true, null);
                if (block.Children.Count == 0 && marker != null) AddMarker(place, marker, alone: true);
                foreach (var inner in block.Children) { Add(inner, quoted, marker); marker = null; }
                break;
            case MarkdownKind.List: AddList(block, place); break;
            case MarkdownKind.Paragraph: AddText(block.Pieces, place, marker, tight); break;
            case MarkdownKind.Heading: AddHeading(block, place, marker); break;
            case MarkdownKind.Code: AddCode(block, place); break;
            case MarkdownKind.Html: Leave(Left.Hidden, block.Text, null); break;
            case MarkdownKind.Rule: Keep(new HorizontalLine(), place); break;
            case MarkdownKind.Table: AddTable(block, place); break;
        }
    }

    private void AddMarker(Place place, string marker, bool alone)
    {
        var line = new Paragraph { ListMarker = marker, LeftIndent = place.Indent, SpaceAfter = 3, KeepWithNext = !alone };
        Note(line);
        Keep(line, place);
    }

    private const string Bullet = "\u2022";

    private void AddList(MarkdownNode list, Place place)
    {
        bool tight = list.IsTight();
        var same = new object(); // stands for the list in the groups of its items
        // Wide enough for the widest number.
        double step = list.Number < 0 ? Step : Step + 6 * (Number(list.Children.Count - 1).Length - 2);
        for (int i = 0; i < list.Children.Count; i++)
        {
            string? marker = list.Number < 0 ? Bullet : Number(i);
            var item = place.Inside(step, quote: false, same);
            var blocks = list.Children[i].Children;
            if (blocks.Count == 0) AddMarker(item, marker, alone: true);
            foreach (var block in blocks)
            {
                // After the last line of the whole list there is the space of a paragraph.
                bool last = i == list.Children.Count - 1 && block == blocks[^1] && list.Parent!.Kind != MarkdownKind.Item;
                Add(block, item, marker, tight && !last);
                marker = null;
            }
        }

        string Number(int item) => ((long)list.Number + item).ToString(CultureInfo.InvariantCulture) + list.Mark;
    }

    private void AddHeading(MarkdownNode block, Place place, string? marker)
    {
        var pieces = block.Pieces;
        // One without words is none, and would leave out a level.
        if (!ShowsText(pieces)) { AddText(pieces, place, marker, tight: false); return; }
        // Beneath a heading of a higher level it is one level deeper, however many the text leaves out.
        while (_levels.Count > 0 && _levels.Peek() >= block.Number) _levels.Pop();
        int level = Math.Min(_top + _levels.Count, ParagraphStyleCollection.HeadingLevels);
        _levels.Push(block.Number);
        var heading = new Paragraph { Style = ParagraphStyleCollection.HeadingName(level), ListMarker = marker };
        if (place.Indent > 0) heading.LeftIndent = place.Indent;
        Fill(heading, pieces);
        Keep(heading, place);
    }

    private void AddText(List<MarkdownPiece> pieces, Place place, string? marker, bool tight)
    {
        if (PictureAlone(pieces) is { } picture)
        {
            if (marker != null) AddMarker(place, marker, alone: false);
            Keep(picture, place);
            return;
        }
        // A paragraph of HTML or of definitions alone is no line of the document.
        if (!ShowsText(pieces))
        {
            foreach (var piece in pieces) IsLeftOut(piece, null);
            if (marker != null) AddMarker(place, marker, alone: true);
            // A "<br>" between two paragraphs is a line with nothing on it.
            else if (pieces.Exists(static piece => piece.Part == MarkdownPart.Html && IsLineBreak(piece.Text))) Keep(new Paragraph { SpaceAfter = 0 }, place);
            return;
        }
        var text = new Paragraph { ListMarker = marker };
        // "- [x] done". A point with a number keeps the number, and the sign as it is written.
        if (marker == Bullet && pieces is [{ Part: MarkdownPart.Text, Text: "[" }, { Part: MarkdownPart.Text, Text: [' ' or 'x' or 'X', ']', ' ' or '\t', ..] } box, ..])
        {
            text.IsCheckbox = true;
            text.ListMarker = box.Text[0] == ' ' ? Paragraph.Unchecked : Paragraph.Checked;
            (pieces[0].Text, box.Text) = ("", box.Text[2..].TrimStart(' ', '\t'));
        }
        if (tight) text.SpaceAfter = 3;
        if (place.Quotes > 0 && _quote != null)
        {
            // Its indent takes the place of that of the innermost quotation.
            text.ParagraphStyle = _quote;
            if (place.Indent > QuoteStep || _quote.LeftIndent is null) text.LeftIndent = place.Indent - QuoteStep + (_quote.LeftIndent ?? QuoteStep);
        }
        else if (place.Indent > 0) text.LeftIndent = place.Indent;
        if (place.Quotes > 0 && _quote is null)
        {
            text.TextStyle.Color = PdfColor.FromHex("#555555");
            if (marker is null) (text.Borders, text.Padding, text.LeftIndent) = (new Borders { Left = new PdfPen(PdfColor.LightGray, 2) }, 8, place.Indent - QuoteStep);
        }
        Fill(text, pieces);
        Keep(text, place);
    }

    private ImageBlock? PictureAlone(List<MarkdownPiece> pieces)
    {
        if (_images is null || pieces is not [{ Part: MarkdownPart.PictureStart, Url: var address }, .., { Part: MarkdownPart.PictureEnd }]
            || pieces.FindIndex(static piece => piece.Part == MarkdownPart.PictureEnd) != pieces.Count - 1) return null;
        if (!_pictures.TryGetValue(address, out var image)) _pictures[address] = image = _images(address);
        if (image is null) return null;
        foreach (var piece in pieces) if (piece.Part != MarkdownPart.PictureStart) IsLeftOut(piece, null);
        return new ImageBlock(image) { AltText = Words(pieces) };
    }

    private void AddCode(MarkdownNode block, Place place)
    {
        string code = block.Text.TrimEnd('\n').Replace("\t", "    ");
        if (code.Length == 0) return;
        var row = new SideBySide { Gap = 0, IsCode = true };
        if (place.Indent > 0) row.AddBox(place.Indent);
        var box = row.AddBox();
        (box.Padding, box.Background) = (8, PdfColor.FromHex("#F3F4F6"));
        var text = box.AddParagraph();
        text.SpaceAfter = 0;
        if (_code != null) text.ParagraphStyle = _code;
        else (text.TextStyle.Font, text.TextStyle.FontSize) = (PdfFontFamily.Cousine, 9);
        foreach (string line in code.Split('\n'))
        {
            if (text.Inlines.Count > 0) text.AddLineBreak();
            text.AddCode(WithoutBreaks(line), null);
        }
        Note(text);
        Keep(row, place);
    }

    private void AddTable(MarkdownNode block, Place place)
    {
        var table = new Table();
        var columns = block.Columns!;
        var read = block.Cells;
        for (int c = 0; c < columns.Length; c++)
        {
            var column = table.AddColumn(null, columns[c] == TextAlignment.Left ? null : columns[c]); // :--- is written out of habit, and means no more than ---
            // A column gets room by its longest cell: one of amounts little, and one of sentences much, but not all.
            column.Weight = Math.Clamp(read.Max(row => c < row.Length ? Words(row[c]).Length : 0), 6, 40);
        }
        // Rows may leave out cells at their end. A short text can leave out a million, so after the first thousand one cell takes the place of those a row lacks.
        int filled = 0;
        for (int r = 0; r < read.Length; r++)
        {
            var row = r == 0 ? table.AddHeaderRow() : table.AddRow();
            for (int c = 0; c < columns.Length; c++)
            {
                if (c < read[r].Length) { Fill(row.AddCell().AddParagraph(), read[r][c]); continue; }
                int span = ++filled > 1000 ? columns.Length - c : 1;
                row.AddCell("", span);
                c += span - 1;
            }
        }
        Keep(table, place);
    }

    // ---- text ---------------------------------------------------------------------------------

    private static string Words(IEnumerable<MarkdownPiece> pieces) => string.Concat(pieces.Select(static piece => piece.Part switch
    {
        MarkdownPart.SoftBreak or MarkdownPart.HardBreak => " ",
        MarkdownPart.Html => MarkdownText.Gap(piece.Text) == MarkdownGap.None ? "" : " ",
        _ => piece.Text,
    }));

    /// <summary>Whether there is something to see in it.</summary>
    private static bool ShowsText(IEnumerable<MarkdownPiece> pieces) =>
        Words(pieces).Any(static c => !char.IsWhiteSpace(c) && char.GetUnicodeCategory(c) is not (UnicodeCategory.Format or UnicodeCategory.Control));

    /// <summary>Whether the piece is one that the document does not get, which is noted. Of a link and a picture the words stay.</summary>
    private bool IsLeftOut(MarkdownPiece piece, Paragraph? at)
    {
        if (piece.Part == MarkdownPart.Html && !IsLineBreak(piece.Text)) Leave(MarkdownText.HidesWords(piece.Text) ? Left.Hidden : Left.Tag, piece.Text, at);
        else if (piece.Part == MarkdownPart.LinkStart && Address(piece.Url) is null) Leave(Left.Link, piece.Url, at);
        else if (piece.Part == MarkdownPart.PictureStart) Leave(Left.Picture, piece.Url, at);
        else return false;
        return true;
    }

    private void Fill(Paragraph into, List<MarkdownPiece> pieces)
    {
        Note(into);
        int bold = 0, italic = 0, struck = 0, pictures = 0;
        // What a tag that is left out asks for before the next words, and whether the line has none yet.
        var gap = MarkdownGap.None;
        bool atStart = true;
        string? link = null, language = null;
        List<(string? Before, bool Read)>? spans = null;    // the "span" tags that are open
        foreach (var piece in pieces)
        {
            foreach (int kind in piece.Closes ?? []) Change(kind, -1);
            bool ofLanguage = piece.Part == MarkdownPart.Html && IsOfLanguage(piece.Text), leftOut = !ofLanguage && IsLeftOut(piece, into);
            switch (piece.Part)
            {
                case MarkdownPart.Text or MarkdownPart.Code when piece.Text.Length > 0: AddPiece(piece.Text, piece.Part == MarkdownPart.Code); break;
                case MarkdownPart.SoftBreak: AddPiece(" ", isCode: false); break;
                case MarkdownPart.Html when leftOut: gap = (MarkdownGap)Math.Max((int)gap, (int)MarkdownText.Gap(piece.Text)); break;
                case MarkdownPart.Html when ofLanguage: break;
                // A "<br>" is read too: a cell of a table has no other way to a second line.
                case MarkdownPart.HardBreak or MarkdownPart.Html when !leftOut: into.AddLineBreak(); (gap, atStart) = (MarkdownGap.None, true); break;
                case MarkdownPart.LinkStart when !leftOut: link = Address(piece.Url); break;
                case MarkdownPart.LinkEnd: link = null; break;
                case MarkdownPart.PictureStart: pictures++; break;
                case MarkdownPart.PictureEnd: pictures--; break;
            }
            foreach (int kind in piece.Opens ?? []) Change(kind, 1);
        }

        // Whether a tag says where words in another language start or end: <span lang="de">, the one way Markdown has.
        bool IsOfLanguage(string tag)
        {
            var (starts, ends, its) = MarkdownText.Span(tag);
            if (starts) (spans ??= []).Add((language, its != null));
            if (starts) language = its ?? language;
            if (!ends || spans is not [.., var last]) return its != null;
            spans.RemoveAt(spans.Count - 1);
            language = last.Before;
            return last.Read;
        }

        void Change(int kind, int by)
        {
            if (kind == MarkdownText.Bold) bold += by; else if (kind == MarkdownText.Struck) struck += by; else italic += by;
        }

        void AddPiece(string text, bool isCode)
        {
            if (!isCode && (atStart || gap != MarkdownGap.None)) text = text.TrimStart(' ');
            if (text.Length == 0) return;
            if (!atStart && gap == MarkdownGap.Line) into.AddLineBreak(); else if (!atStart && gap == MarkdownGap.Space) into.AddText(" ");
            (gap, atStart) = (MarkdownGap.None, false);
            if (link != null && (_ofAddresses += link.Length) > MostOfAddresses) { Leave(Left.Link, link, into); link = null; }
            TextStyle? style = null;
            if (bold > 0) (style ??= new()).Bold = true;
            // The description of a picture that is not there.
            if (italic > 0 || pictures > 0) (style ??= new()).Italic = true;
            if (struck > 0) (style ??= new()).Strikethrough = true;
            if (isCode) (style ??= new()).Font = _code?.Font ?? PdfFontFamily.Cousine;
            if (link != null) { style ??= new(); (style.Color, style.Underline) = (PdfColor.Blue, true); }
            if (language != null) (style ??= new()).Language = language;
            text = WithoutBreaks(text);
            if (isCode) into.AddCode(text, style, link);
            else if (link != null) into.AddLink(text, link, style);
            else into.AddText(text, style);
        }
    }

    /// <summary>The text with a space for each tab and each kind of line end: they mean something in a paragraph, and nothing in a text of Markdown.</summary>
    private static string WithoutBreaks(string text) => text.AsSpan().IndexOfAny(Breaks) < 0 ? text : string.Concat(text.Select(static c => Breaks.Contains(c) ? ' ' : c));
    private static readonly System.Buffers.SearchValues<char> Breaks = System.Buffers.SearchValues.Create("\t\r\n\v\f\u0085\u2028\u2029");

    private static bool IsLineBreak(string tag) => tag.StartsWith("<br", StringComparison.OrdinalIgnoreCase) && tag[^1] == '>' && tag.AsSpan(3, tag.Length - 4).Trim(" /\t\n").IsEmpty;

    /// <summary>The address as a link may have it, or null where none may lead there. Each is looked at once, however often the text uses it.</summary>
    private string? Address(string url)
    {
        if (_allowed.TryGetValue(url, out string? known)) return known;
        bool allowed = url.Length <= LongestAddress && !url.Any(char.IsControl) && Uri.TryCreate(url, UriKind.Absolute, out var address)
            && address.Scheme is "http" or "https" or "mailto" && url.StartsWith(address.Scheme + ":", StringComparison.OrdinalIgnoreCase);
        return _allowed[url] = !allowed ? null : url.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) ? Mail(url) : url;
    }

    // Some programs for mail take more from a link than a letter, such as a file to attach.
    private static string Mail(string url)
    {
        int query = url.IndexOf('?');
        if (query < 0) return url;
        var kept = url[(query + 1)..].Split('&').Where(static part => part.Split('=')[0].ToLowerInvariant() is "subject" or "body" or "cc" or "bcc").ToList();
        return url[..query] + (kept.Count > 0 ? "?" + string.Join('&', kept) : "");
    }
}
