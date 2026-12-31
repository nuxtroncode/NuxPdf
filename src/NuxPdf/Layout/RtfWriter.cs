using System.Globalization;
using System.Text;
using NuxPdf.Barcodes;

namespace NuxPdf.Layout;

/// <summary>Writes a flow document as Rich Text Format for word processors.</summary>
internal sealed partial class RtfWriter
{
    private readonly Document _doc;
    private readonly List<string> _fonts = new();
    private readonly Dictionary<string, string> _fontSubstitutes = new(); // family name -> font to use when it is missing
    private readonly List<PdfColor> _colors = new();
    private readonly Dictionary<string, int> _fontNumbers = new();   // where each name is in the list of fonts
    private readonly Dictionary<PdfColor, int> _colorNumbers = new(); // and each colour in that of colours
    private readonly Dictionary<object, string> _bookmarks = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<string, string> _namedBookmarks = new();
    private readonly Dictionary<string, Paragraph> _bookmarked = new(); // the paragraph that links to a bookmark lead to
    private readonly HashSet<string> _bookmarksWritten = new();
    // The paragraphs of the headers and footers, and whether each is in the text as well, where its bookmarks then are.
    private readonly Dictionary<Paragraph, bool> _repeated = new();
    private readonly Dictionary<Footnote, Paragraph> _notes = new(); // each footnote as the paragraph it is written as
    private bool _inText; // what is written is the text of a section, and not a header or a footer

    public RtfWriter(Document doc) => _doc = doc;

    /// <summary>
    /// The text of the file while it is written. A whole number appended to it is written in ASCII digits with
    /// an ASCII minus sign, whatever the culture of the thread. A StringBuilder writes the minus sign of the
    /// current culture, which in some cultures is U+2212, and a word processor does not read that as part of
    /// the number. Text, a character and a whole number are all that can be appended: every method that writes
    /// to the file takes this type, so a number cannot reach the file in the form of a culture by oversight.
    /// </summary>
    private sealed class RtfText
    {
        private readonly StringBuilder _text = new();

        public RtfText Append(string? text) { _text.Append(text); return this; }
        public RtfText Append(char character) { _text.Append(character); return this; }
        public RtfText Append(string text, int start, int count) { _text.Append(text, start, count); return this; }
        public RtfText Append(RtfText text) { _text.Append(text._text); return this; }
        public RtfText Append(int number)
        {
            Span<char> digits = stackalloc char[11];   // room for -2147483648
            number.TryFormat(digits, out int written, default, CultureInfo.InvariantCulture);
            _text.Append(digits[..written]);
            return this;
        }
        public int Length => _text.Length;
        public bool IsEmpty => _text.Length == 0;
        public override string ToString() => _text.ToString();
    }

    /// <summary>The most a word processor takes for a measure, 22 inches, in twips. No page is taller there either.</summary>
    private const int Most = 31_680;

    private static int Twips(double points) => double.IsInfinity(points) ? Math.Sign(points) * Most : (int)Math.Round(points * 20);

    /// <summary>The height of a line that is set to so many points, in twips. Blank space is written as such a line too.</summary>
    private static int ExactLine(double points) => Math.Clamp(Twips(points), 1, Most);

    private int Font(PdfFontFamily f)
    {
        if (!_fontNumbers.TryGetValue(f.Name, out int i))
        {
            _fontNumbers[f.Name] = i = _fonts.Count;
            _fonts.Add(f.Name);
            if (f.RtfSubstitute != null) _fontSubstitutes[f.Name] = f.RtfSubstitute;
        }
        return i;
    }

    // The highest number of a colour is 32,767, as of all that is counted in RTF, and the automatic one is among them.
    private const int MostColors = 32_766, Steps = 16;

    private int Color(PdfColor c)
    {
        if (!_colorNumbers.TryGetValue(c, out int i))
        {
            // The last places are for colours of 16 steps of each part, one of which is near to any colour: they never run out.
            if (_colors.Count >= MostColors - Steps * Steps * Steps)
            {
                static double Near(double part) => Math.Round(part * (Steps - 1)) / (Steps - 1);
                var near = new PdfColor(Near(c.R), Near(c.G), Near(c.B));
                if (!_colorNumbers.TryGetValue(near, out i)) { _colorNumbers[near] = i = _colors.Count; _colors.Add(near); }
                _colorNumbers[c] = i;
            }
            else { _colorNumbers[c] = i = _colors.Count; _colors.Add(c); }
        }
        return i + 1; // index 0 is the "automatic" colour
    }

    // RTF bookmark names are limited to letters, digits and underscores.
    private string BookmarkFor(object target)
    {
        if (target is string name)
        {
            if (!_namedBookmarks.TryGetValue(name, out var id))
                _namedBookmarks[name] = id = "bm_" + new string(name.Select(c => char.IsAsciiLetterOrDigit(c) ? c : '_').ToArray()) + "_" + _namedBookmarks.Count.ToString(CultureInfo.InvariantCulture);
            return id;
        }
        if (!_bookmarks.TryGetValue(target, out var auto)) _bookmarks[target] = auto = "_Toc" + (_bookmarks.Count + 1).ToString("D6", CultureInfo.InvariantCulture);
        return auto;
    }

    /// <summary>
    /// Finds the paragraph of each bookmark by the rule of the PDF: the last one in the text, and one in a header or
    /// a footer only where the text has none. The headers and footers are looked at first.
    /// </summary>
    private void FindBookmarks(IEnumerable<Block> blocks, bool inText)
    {
        foreach (var block in blocks)
        {
            if (block is Paragraph p)
            {
                if (!inText) _repeated[p] = false; else if (_repeated.ContainsKey(p)) _repeated[p] = true;
                if (inText && _prefix.Length > 0) _prefixes[p] = _prefix;
                if (p.Anchor is { } name && (inText || !_bookmarked.ContainsKey(name))) _bookmarked[name] = p;
                if (p.HasFootnote)
                    foreach (var note in p.Inlines.Select(inline => inline.Target).OfType<Footnote>())
                    {
                        var shown = _notes[note] = note.Text.AsFootnote("", _doc.FontSize * Footnote.Scale, digits: 3, _doc.Styles.LanguageOf(note.Text, p));
                        if (shown.Anchor is { } its) _bookmarked[its] = shown;
                    }
            }
            else if (block is TextFrame frame) FindBookmarks(frame.Content.BlockList, inText);
            else if (block is SideBySide side) foreach (var box in side.BoxList) FindBookmarks(box.BlockList, inText);
            else if (block is KeptBlocks kept) FindBookmarks(kept.Content.BlockList, inText);
            else if (block is ColumnsBlock columns) FindBookmarks(columns.Content.BlockList, inText);
            else if (block is Table table)
                foreach (var row in table.RowList)
                    foreach (var cell in row.CellList) FindBookmarks(cell.BlockList, inText);
        }
    }

    /// <summary>
    /// A text as RTF holds it. A carriage return is a line break and one with a line feed after it. One that ends the
    /// text is left out: it is the rest of a line end whose line feed the text was divided at, as nearly always, and
    /// what follows it in a paragraph is looked at there.
    /// </summary>
    internal static string Escape(string text)
    {
        var sb = new StringBuilder(text.Length + 8);
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            switch (c)
            {
                case '\\': sb.Append("\\\\"); break;
                case '{': sb.Append("\\{"); break;
                case '}': sb.Append("\\}"); break;
                case '\n' or LineBreaks.LineSeparator or LineBreaks.ParagraphSeparator: sb.Append("\\line "); break;
                case '\r': if (i + 1 < text.Length && text[i + 1] != '\n') sb.Append("\\line "); break;
                case '\t': sb.Append("\\tab "); break;
                case '\v' or '\f': sb.Append(' '); break; // as the PDF draws them
                default:
                    if (c >= 32 && c < 127) sb.Append(c);
                    else sb.Append("\\u").Append(((short)c).ToString(CultureInfo.InvariantCulture)).Append('?');
                    break;
            }
        }
        return sb.ToString();
    }

    /// <summary>A text that is one line, as the title of the document and the marker of a list are: a space stands for each line end.</summary>
    private static string EscapeLine(string text) =>
        Escape(text.Replace("\r\n", " ").Replace('\r', ' ').Replace('\n', ' ').Replace(LineBreaks.LineSeparator, ' ').Replace(LineBreaks.ParagraphSeparator, ' '));

    public string Write()
    {
        ContentNesting.Check(_doc);
        var baseStyle = _doc.BaseTextStyle();
        Font(baseStyle.Font);
        foreach (var section in _doc.SectionList)
        {
            FindBookmarks(section.Header.BlockList, false);
            FindBookmarks(section.Footer.BlockList, false);
            foreach (var own in section.OwnHeaders.Concat(section.OwnFooters)) FindBookmarks(own.BlockList, false);
        }
        PageNumberFormat? numbers = null;
        foreach (var section in _doc.SectionList)
        {
            if (section.StartsAt != null) numbers = section.NumberFormat;
            _prefix = numbers?.Prefix ?? "";
            FindBookmarks(section.BlockList, true);
        }
        // Left and right pages are a setting of the whole file in RTF: every section has its header and its footer twice then.
        bool facing = _doc.SectionList.Exists(section => section.EvenPageHeader.BlockList.Count + section.EvenPageFooter.BlockList.Count > 0);
        numbers = null;
        var body = new RtfText();
        bool anyHeader = false, anyFooter = false; // a section before this one wrote one
        for (int i = 0; i < _doc.SectionList.Count; i++)
        {
            var section = _doc.SectionList[i];
            var setup = (section.OwnPageSetup ?? _doc.PageSetup).In(_doc.Language);
            var size = setup.Effective;
            double width = Math.Max(1, size.Width - setup.Margins.Left - setup.Margins.Right); // as in the PDF, where the margins leave none
            _rightEdge = width;
            _textHeight = size.Height - setup.Margins.Top - setup.Margins.Bottom;
            if (_textHeight <= 0) _textHeight = double.PositiveInfinity;
            if (section.StartsAt != null) numbers = section.NumberFormat;
            _prefix = numbers?.Prefix ?? "";
            _pageCount = PageCountOf(i) + numbers?.Kind switch { 'i' => " \\\\* roman", 'I' => " \\\\* ROMAN", 'a' => " \\\\* alphabetic", 'A' => " \\\\* ALPHABETIC", _ => "" };
            // In RTF a section that has no header takes over the one of the section before it. In the PDF it has none,
            // so an empty one is written there, which ends the one before. The same goes for the footer.
            RtfText header = HeaderOrFooter(section.Header, baseStyle, width), footer = HeaderOrFooter(section.Footer, baseStyle, width);
            bool endsHeader = anyHeader && header.IsEmpty, endsFooter = anyFooter && footer.IsEmpty;
            anyHeader |= !header.IsEmpty;
            anyFooter |= !footer.IsEmpty;
            if (i > 0) body.Append("\\sect\n");
            body.Append("\\sectd\\sbkpage\\pgwsxn").Append(Twips(size.Width)).Append("\\pghsxn").Append(Twips(size.Height));
            if (setup.Landscape) body.Append("\\lndscpsxn");
            if (section.StartsAt is { } number) body.Append("\\pgnrestart\\pgnstarts").Append(number);
            if (numbers != null) body.Append(numbers.Kind switch { 'i' => "\\pgnlcrm", 'I' => "\\pgnucrm", 'a' => "\\pgnlcltr", 'A' => "\\pgnucltr", _ => "\\pgndec" });
            bool ownFirst = section.FirstPageHeader.BlockList.Count + section.FirstPageFooter.BlockList.Count > 0;
            if (ownFirst) body.Append("\\titlepg");
            body.Append("\\marglsxn").Append(Twips(setup.Margins.Left)).Append("\\margrsxn").Append(Twips(setup.Margins.Right))
                .Append("\\margtsxn").Append(Twips(setup.Margins.Top)).Append("\\margbsxn").Append(Twips(setup.Margins.Bottom))
                .Append("\\headery").Append(Twips(endsHeader ? DistanceOfNothing(setup.HeaderDistance, setup.Margins.Top) : setup.HeaderDistance))
                .Append("\\footery").Append(Twips(endsFooter ? DistanceOfNothing(setup.FooterDistance, setup.Margins.Bottom) : setup.FooterDistance)).Append('\n');
            if (facing)
            {
                Furniture("headerr", section.Header);
                Furniture("headerl", section.HeaderOn(false, false, even: true));
                Furniture("footerr", section.Footer);
                Furniture("footerl", section.FooterOn(false, false, even: true));
            }
            else if (endsHeader) body.Append("{\\header ").Append(EmptyParagraph).Append("}\n");
            else if (section.Header.BlockList.Count > 0) body.Append("{\\header ").Append(header).Append("}\n");
            if (facing) { }
            else if (endsFooter) body.Append("{\\footer ").Append(EmptyParagraph).Append("}\n");
            else if (section.Footer.BlockList.Count > 0) body.Append("{\\footer ").Append(footer).Append("}\n");
            if (ownFirst)
            {
                Furniture("headerf", section.HeaderOn(true, false, section.StartsAt % 2 == 0));
                Furniture("footerf", section.FooterOn(true, false, section.StartsAt % 2 == 0));
            }
            void Furniture(string word, BlockContainer content)
            {
                var text = HeaderOrFooter(content, baseStyle, width);
                body.Append("{\\").Append(word).Append(' ');
                if (text.IsEmpty) body.Append(EmptyParagraph); else body.Append(text);
                body.Append("}\n");
            }
            _pageIsEmpty = _pagesBreak = true;
            _pageIsFull = false;
            _firstPageIsBlank = i > 0;
            _inText = true;
            int start = body.Length;
            Blocks(body, section.BlockList, baseStyle, width, 0, null);
            // No word processor knows a footer of the last page: it stands beneath the text.
            Blocks(body, section.LastPageFooter.BlockList, baseStyle, width, 0, null);
            ShowFirstPage(body);
            WriteBreak(body);
            _pagesBreak = _inText = false;
            // A section has at least one paragraph in RTF.
            if (body.Length == start) body.Append(ParagraphOfASpace);
        }

        // The styles the document was given, so that a word processor lists them by name and shows each as it
        // looks. An entry holds the formatting of a paragraph that is in the style and sets nothing itself,
        // written as a paragraph writes it. This comes before the tables of fonts and colours are written, for
        // a style can have a font or a colour that no paragraph uses. A tab stop at the right edge is written
        // for the text width of the first section, whose page is the page of the file.
        var first = (_doc.SectionList.FirstOrDefault()?.OwnPageSetup ?? _doc.PageSetup).In(_doc.Language);
        _rightEdge = Math.Max(1, first.Effective.Width - first.Margins.Left - first.Margins.Right);
        var sheet = new RtfText();
        foreach (var added in _doc.Styles.Added)
        {
            var format = _doc.Styles.FormatOf(added, baseStyle);
            sheet.Append("{\\s").Append(ParagraphStyleCollection.RtfNumber(added)).Append("\\sbasedon").Append(ParagraphStyleCollection.RtfNumber(added.BasedOn!));
            if (format.OutlineLevel > 0) sheet.Append("\\outlinelevel").Append(format.OutlineLevel - 1);
            Turn(format, null);
            ParagraphFormat(sheet, format, list: false);
            RunFormat(sheet, format.Text);
            // No name holds a semicolon, which would end it here: a style cannot be added under such a name.
            sheet.Append(Escape(added.Name)).Append(";}");
        }

        var sb = new RtfText();
        sb.Append("{\\rtf1\\ansi\\ansicpg1252\\deff0\\uc1");
        if (_doc.Hyphenates && RtfLanguage(_doc.Language) is { } spoken) sb.Append("\\deflang").Append(spoken);
        if (_doc.TurnsRight && RtfLanguage(_doc.Language) is { } fromRight) sb.Append("\\adeflang").Append(fromRight);
        sb.Append("\n{\\fonttbl");
        for (int i = 0; i < _fonts.Count; i++)
        {
            sb.Append("{\\f").Append(i).Append("\\fnil ").Append(Escape(_fonts[i]));
            // A word processor that does not have the font uses the named alternative, which has the same widths.
            if (_fontSubstitutes.TryGetValue(_fonts[i], out var substitute)) sb.Append("{\\*\\falt ").Append(Escape(substitute)).Append('}');
            sb.Append(";}");
        }
        sb.Append("}\n{\\colortbl;");
        foreach (var c in _colors)
            sb.Append("\\red").Append((int)Math.Round(c.R * 255)).Append("\\green").Append((int)Math.Round(c.G * 255)).Append("\\blue").Append((int)Math.Round(c.B * 255)).Append(';');
        sb.Append("}\n{\\stylesheet{\\s0 Normal;}");
        // The seven styles every document has are written as they always were: by name, and each heading
        // style with the outline level it has, which is that of its number unless the document changed it.
        for (int level = 1; level <= ParagraphStyleCollection.HeadingLevels; level++)
        {
            int outline = _doc.Styles.FormatOf(_doc.Styles.Heading(level), baseStyle).OutlineLevel;
            sb.Append("{\\s").Append(level);
            if (outline > 0) sb.Append("\\outlinelevel").Append(outline - 1);
            sb.Append(' ').Append(ParagraphStyleCollection.RtfHeadingName(level)).Append(";}");
        }
        sb.Append(sheet).Append("}\n{\\info");
        if (_doc.Title != null) sb.Append("{\\title ").Append(EscapeLine(_doc.Title)).Append('}');
        if (_doc.Author != null) sb.Append("{\\author ").Append(EscapeLine(_doc.Author)).Append('}');
        if (_doc.Subject != null) sb.Append("{\\subject ").Append(EscapeLine(_doc.Subject)).Append('}');
        sb.Append("}\n");
        var firstSize = first.Effective;
        sb.Append("\\paperw").Append(Twips(firstSize.Width)).Append("\\paperh").Append(Twips(firstSize.Height));
        // By the specification this word is not used where portrait and landscape sections are mixed: each has its own.
        if (first.Landscape && _doc.SectionList.TrueForAll(section => (section.OwnPageSetup ?? _doc.PageSetup).Landscape)) sb.Append("\\landscape");
        sb.Append("\\margl").Append(Twips(first.Margins.Left)).Append("\\margr").Append(Twips(first.Margins.Right))
          .Append("\\margt").Append(Twips(first.Margins.Top)).Append("\\margb").Append(Twips(first.Margins.Bottom)).Append("\\widowctrl").Append(_notes.Count > 0 ? "\\ftnbj" : "").Append(facing ? "\\facingp\n" : "\n");
        if (Hyphenates) sb.Append("\\hyphauto1\\hyphcaps0\\hyphconsec2\n");
        sb.Append(body).Append("}\n");
        return sb.ToString();
    }

    // What stands before the page numbers of the section being written, and of the one each bookmark is in, where it has any.
    private string _prefix = "";
    private readonly Dictionary<Paragraph, string> _prefixes = new();
    private string _pageCount = "NUMPAGES"; // the field for the page count in the section that is being written

    /// <summary>
    /// The field for the page count in a section: the pages of the section where its numbers start at 1 and end with it.
    /// Word processors have no field for the last number of several sections, so there it is the pages of the document.
    /// </summary>
    private string PageCountOf(int section)
    {
        var all = _doc.SectionList;
        bool alone = all.Count > 1 && (section == 0 || all[section].StartsAt != null) && (section == all.Count - 1 || all[section + 1].StartsAt != null);
        return alone && all[section].StartsAt is null or 1 ? "SECTIONPAGES" : "NUMPAGES";
    }

    private RtfText HeaderOrFooter(BlockContainer content, ResolvedStyle style, double width)
    {
        var text = new RtfText();
        Blocks(text, content.BlockList, style, width, 0, null);
        return text;
    }

    /// <summary>
    /// What an empty header or footer holds: one paragraph, as every header in RTF has at least one, without text and
    /// on a line of exactly one point, so that it takes next to no room.
    /// </summary>
    private const string EmptyParagraph = "\\pard\\plain\\sb0\\sa0\\sl-20\\slmult0\\fs2\\par\n";

    /// <summary>
    /// The same with a character that does not show, a no-break space: LibreOffice does not take note of every paragraph without one.
    /// </summary>
    private const string ParagraphOfASpace = "\\pard\\plain" + LineOfASpace;
    private const string LineOfASpace = "\\sb0\\sa0\\sl-20\\slmult0\\fs2 \\~\\par\n";

    /// <summary>
    /// The distance from the edge of the page to an empty header or footer. A word processor may move the text of a
    /// page away from a header that reaches beyond the margin; this keeps the empty one inside the margin.
    /// </summary>
    private static double DistanceOfNothing(double distance, double margin) => Math.Max(0, Math.Min(distance, margin - 1));

    /// <summary>
    /// What follows \pard and says where a paragraph is: in the text, in a cell, in a table inside a cell, and so on. The
    /// first paragraph of the text after a page break starts the new page itself. What is to stay on one page says so too.
    /// </summary>
    private string Place(int depth)
    {
        string keep = (_keepLines ? "\\keep" : "") + (_keepAll ? "\\keepn" : "");
        if (depth == 0 && _breakIsDue)
        {
            _breakIsDue = false;
            return "\\pagebb" + keep;
        }
        return depth switch { 0 => "", 1 => "\\intbl", _ => "\\intbl\\itap" + depth.ToString(CultureInfo.InvariantCulture) } + keep;
    }

    /// <summary>
    /// The end of a cell. A program that does not know tables inside cells passes over \nestcell and reads the \par
    /// behind it, so it shows each inner cell on a line of its own.
    /// </summary>
    private static string CellEnd(int depth) => depth == 1 ? "\\cell" : "\\nestcell{\\nonesttables\\par}";

    // depth: how many tables the blocks are inside. cellEnd: they fill a table cell, so the last one ends the cell instead of a paragraph.
    private void Blocks(RtfText sb, IReadOnlyList<Block> blocks, ResolvedStyle style, double width, int depth, TextAlignment? align, bool cellEnd = false)
    {
        // Blank space and a rule after a paragraph that is kept with the next are kept with the next too, as in the PDF:
        // where they are no taller than a quarter of the room a page has for text. So is a paragraph without text.
        bool kept = false;
        // RTF has no drawing that every word processor shows: what a screen reader says of a chart, all its values where they are few, stands in its place.
        if (blocks.Any(static block => block is Chart))
            blocks = [.. blocks.Select(block => block is Chart chart
                ? new Paragraph(chart.DescriptionIn(chart.AreaIn(width, style, _doc.Language))) { Language = chart.MarkedIn(_doc.Language), SpaceBefore = chart.SpaceBefore, SpaceAfter = chart.SpaceAfter } : block)];
        // Neither has it one for the shapes of an SVG picture. One without a description is decoration, and says nothing.
        if (blocks.Any(static block => block is ImageBlock { Image.Vector: not null }))
            blocks = [.. blocks.Select(block => block is ImageBlock { Image.Vector: not null } picture
                ? new Paragraph(picture.AltText ?? "") { OwnAlignment = picture.OwnAlignment, SpaceBefore = picture.SpaceBefore, SpaceAfter = picture.SpaceAfter } : block)];
        // A form field is the paragraphs that it is in the PDF.
        if (blocks.Any(static block => block is FormField))
            blocks = blocks.SelectMany(block =>
            {
                if (block is not FormField field) return [block];
                var (label, line) = field.AsParagraphs(field.TextStyle.ApplyTo(style).Size, depth > 0);
                return label is null ? new Block[] { line } : [label, line];
            }).ToList();
        for (int i = 0; i < blocks.Count; i++)
        {
            bool last = cellEnd && i == blocks.Count - 1;
            string end = last ? CellEnd(depth) : "\\par";
            // What the PDF shows behind blank space that fills the page is on the next one.
            if (_pageIsFull && blocks[i] is not (PageBreak or ColumnBreak or Spacer or ColumnsBlock) && IsLaidOut(blocks[i])) BreakPage(sb, depth);
            switch (blocks[i])
            {
                case Paragraph p:
                    _carried = kept && IsEmpty(p);
                    Paragraph(sb, p, style, depth, align, end);
                    _carried = false;
                    break;
                case Table t: Table(sb, t, style, width, depth, end); break;
                case SideBySide side: Table(sb, side.AsTable(), style, width, depth, end); break;
                case TextFrame tf:
                    // RTF output keeps the frame's content in the text flow at the point where it was added.
                    bool pagesBreak = _pagesBreak;
                    _pagesBreak = false;
                    Blocks(sb, tf.Content.BlockList, tf.TextStyle.ApplyTo(style), Math.Max(1, tf.Width ?? width), depth, align, last);
                    _pagesBreak = pagesBreak;
                    break;
                case TableOfContents toc:
                    sb.Append("\\pard").Append(Place(depth)).Append("{\\field\\flddirty{\\*\\fldinst TOC \\\\o \"1-").Append(toc.MaxLevel)
                      .Append("\" \\\\h \\\\u}{\\fldrslt Update this field to build the table of contents.}}").Append(end).Append('\n');
                    break;
                case KeptBlocks keeps:
                {
                    // All lines of its paragraphs stay together, and each block but the last with the next.
                    var (lines, all) = (_keepLines, _keepAll);
                    var inside = keeps.Content.BlockList;
                    for (int k = 0; k < inside.Count; k++)
                    {
                        (_keepLines, _keepAll) = (true, all || k < inside.Count - 1);
                        Blocks(sb, inside.GetRange(k, 1), style, width, depth, align, last && k == inside.Count - 1);
                    }
                    (_keepLines, _keepAll) = (lines, all);
                    if (last && inside.Count == 0) sb.Append("\\pard").Append(Place(depth)).Append(end).Append('\n');
                    break;
                }
                // One column over the full width. RTF has columns, but LibreOffice left out lines of text in several (NUXPDF-243).
                // What has begun on the page and in the section is known from the blocks in them.
                case ColumnsBlock columns:
                    Blocks(sb, columns.Content.BlockList, style, width, depth, align);
                    kept = false;
                    continue;
                case ColumnBreak: continue;
                // RTF has no word for a page break that depends on the room.
                case PageBreak { UnlessRoomFor: not null }:
                    if (last) sb.Append("\\pard").Append(Place(depth)).Append(end).Append('\n');
                    break;
                case PageBreak:
                    BreakPage(sb, depth);
                    if (last) sb.Append("\\pard").Append(Place(depth)).Append(end).Append('\n');
                    break;
                case Spacer s:
                    if (FillsPage(s.Height, depth)) FillPage(sb);
                    else if (!_pageIsFull || !_pagesBreak || depth > 0)
                    {
                        bool withNext = kept && s.Height <= _textHeight / 4;
                        double rest = DivideGap(sb, s.Height, depth, withNext);
                        sb.Append("\\pard").Append(Place(depth)).Append(withNext ? "\\keepn" : "").Append("\\sb0\\sa0\\sl-").Append(GapLine(rest)).Append("\\slmult0\\fs2 ").Append(end).Append('\n');
                    }
                    break;
                case HorizontalLine r:
                    sb.Append("\\pard").Append(Place(depth)).Append(kept && r.SpaceBefore + r.Pen.Width + r.SpaceAfter <= _textHeight / 4 ? "\\keepn" : "").Append("\\sb").Append(Twips(r.SpaceBefore)).Append("\\sa").Append(Twips(r.SpaceAfter))
                      .Append("\\sl-20\\slmult0\\brdrb\\brdrs\\brdrw").Append(PenWidth(r.Pen)).Append("\\brdrcf").Append(Color(r.Pen.Color))
                      .Append("\\fs2 ").Append(end).Append('\n');
                    break;
                case ImageBlock im:
                {
                    var (w, h) = im.SizeIn(width);
                    Picture(sb, depth, im.OwnAlignment, im.SpaceBefore, im.SpaceAfter, im.Image.IsJpeg, im.Image.PixelWidth, im.Image.PixelHeight, w, h, im.Image.ToFile().Span);
                    sb.Append(end).Append('\n');
                    break;
                }
                case QrCodeBlock qr:
                {
                    // Word processors show no drawing that all of them know, so the code is a picture.
                    double size = qr.SizeIn(width);
                    int border = qr.Border, across = qr.Code.Size + 2 * border;
                    var (file, pixels, _) = CodePicture.Png(across, across, (x, y) => qr.Code.IsDark(x - border, y - border));
                    Picture(sb, depth, qr.OwnAlignment, qr.SpaceBefore, qr.SpaceAfter, false, pixels, pixels, size, size, file);
                    sb.Append(end).Append('\n');
                    break;
                }
                case DataMatrixBlock dm:
                {
                    var (w, h) = dm.SizeIn(width);
                    const int border = DataMatrix.QuietZone;
                    var (file, across, down) = CodePicture.Png(dm.Code.Columns + 2 * border, dm.Code.Rows + 2 * border, (x, y) => dm.Code.IsDark(x - border, y - border));
                    Picture(sb, depth, dm.OwnAlignment, dm.SpaceBefore, dm.SpaceAfter, false, across, down, w, h, file);
                    sb.Append(end).Append('\n');
                    break;
                }
                case BarcodeBlock bar:
                {
                    // The bars are a picture, all of one height, and the value is a line of text beneath them.
                    var (w, h) = bar.SizeIn(width);
                    double module = w / bar.Bars.Width, size = bar.ShowText ? bar.Bars.TextSize(module, h) : 0;
                    h -= bar.Bars.TextRoom(size);
                    var dark = new bool[bar.Bars.Width];
                    foreach (var one in bar.Bars.All) Array.Fill(dark, true, one.At, one.Width);
                    var (file, across, down) = CodePicture.Png(dark.Length, 1, (x, _) => dark[x]);
                    Picture(sb, depth, bar.OwnAlignment, bar.SpaceBefore, bar.SpaceAfter, false, across, down, w, h, file);
                    if (bar.ShowText)
                    {
                        sb.Append("\\line{");
                        RunFormat(sb, style with { Size = Math.Max(1, size), Color = PdfColor.Black, Bold = false, Italic = false, Underline = false, Shift = 0, Extras = null });
                        sb.Append(EscapeLine(CodeSize.Shown(bar.Value, bar.Value.Length))).Append('}');
                    }
                    sb.Append(end).Append('\n');
                    break;
                }
            }
            kept = blocks[i] switch
            {
                Paragraph p => p.KeepWithNext || kept && IsEmpty(p),
                Spacer s => kept && s.Height <= _textHeight / 4,
                HorizontalLine r => kept && r.SpaceBefore + r.Pen.Width + r.SpaceAfter <= _textHeight / 4,
                _ => false,
            };
            if (TakesRoom(blocks[i])) _pageIsEmpty = false;
            if (!IsBlank(blocks[i])) _firstPageIsBlank = false;
        }
        if (cellEnd && blocks.Count == 0) sb.Append("\\pard").Append(Place(depth)).Append(CellEnd(depth)).Append('\n');
    }

    /// <summary>Begins a paragraph with a picture in it, given as a PNG or a JPEG file.</summary>
    private void Picture(RtfText sb, int depth, TextAlignment? alignment, double before, double after, bool jpeg, int pixelWidth, int pixelHeight, double width, double height, ReadOnlySpan<byte> file)
    {
        sb.Append("\\pard").Append(Place(depth)).Append(AlignWord(alignment ?? (FromRight ? TextAlignment.Right : TextAlignment.Left))).Append("\\sb").Append(Twips(before)).Append("\\sa").Append(Twips(after))
          .Append("{\\pict").Append(jpeg ? "\\jpegblip" : "\\pngblip")
          .Append("\\picw").Append(pixelWidth).Append("\\pich").Append(pixelHeight)
          .Append("\\picwgoal").Append(Twips(width)).Append("\\pichgoal").Append(Twips(height)).Append('\n');
        var hex = Convert.ToHexString(file);
        for (int k = 0; k < hex.Length; k += 128) sb.Append(hex, k, Math.Min(128, hex.Length - k)).Append('\n');
        sb.Append('}');
    }

    private bool _keepLines, _keepAll; // the block being written is to stay on one page, and with the block after it
    private bool _carried;     // the paragraph being written has no text and follows one that is kept with the next
    private bool _pageIsEmpty; // nothing that takes room was written since the section or the page began
    private bool _firstPageIsBlank; // nothing but blank paragraphs, spacers and lines was written since a section began, for each but the first
    private bool _breakIsDue;  // a new page is to be started, and nothing was written since
    private bool _pagesBreak;  // what is written is the text of a section, and not in a header, a footer or a text frame

    private bool _pageIsFull;  // blank space fills the rest of the page: what follows it is on the next
    private double _textHeight; // the height a page of the section has for its text; no end where its margins leave none

    /// <summary>
    /// Whether blank space is as tall as the text of a page. In the PDF it ends the page: what does not fit is dropped. A
    /// word processor would give it a page of its own, or pass over it.
    /// </summary>
    private bool FillsPage(double height, int depth) => _pagesBreak && depth == 0 && height >= _textHeight - 0.01;

    /// <summary>Ends the page as blank space that fills it does. A page that has nothing else is there all the same.</summary>
    private void FillPage(RtfText sb)
    {
        if (_pageIsEmpty)
        {
            sb.Append("\\pard\\plain").Append(Place(0)).Append(LineOfASpace);
            _firstPageIsBlank = false;
        }
        _pageIsEmpty = false;
        _pageIsFull = true;
    }

    /// <summary>
    /// The height of the line that blank space is written as, in twips. In a cell, a text frame, a header or a footer
    /// one that is taller than the text of a page is a point high: it would make pages that the PDF has not.
    /// </summary>
    private int GapLine(double height) => height > Math.Min(_textHeight, Most / 20) ? 20 : ExactLine(height);

    /// <summary>
    /// Starts a new page, unless the page is still empty. The PDF leaves out a page break there, and one in a table
    /// cell, a text frame, a header or a footer.
    /// </summary>
    private void BreakPage(RtfText sb, int depth)
    {
        if (!_pagesBreak || depth > 0) return;
        if (_pageIsEmpty) return;
        ShowFirstPage(sb);
        WriteBreak(sb);
        _breakIsDue = _pageIsEmpty = true;
        _pageIsFull = false;
    }

    /// <summary>
    /// Called where a page ends. LibreOffice leaves out the first page of a section that has no character, only blank
    /// paragraphs, spacers and lines, though not that of the first section: so such a page is given one.
    /// </summary>
    private void ShowFirstPage(RtfText sb)
    {
        if (_firstPageIsBlank) sb.Append(ParagraphOfASpace);
        _firstPageIsBlank = false;
    }

    /// <summary>
    /// Writes a page break that is due where no paragraph follows that could start the page: before a table, at the
    /// end of a section, and before another page break. It stands in a paragraph a point high.
    /// </summary>
    private void WriteBreak(RtfText sb)
    {
        if (_breakIsDue) sb.Append("\\pard\\plain\\sb0\\sa0\\sl-20\\slmult0\\fs2\\page\\par\n");
        _breakIsDue = false;
    }

    /// <summary>Whether a page is no longer empty for the PDF when it has this block.</summary>
    private static bool TakesRoom(Block block) => block switch
    {
        PageBreak => false,
        KeptBlocks kept => kept.Content.BlockList.Exists(TakesRoom),
        Spacer spacer => spacer.Height > 0.01,
        TextFrame frame => frame.Content.BlockList.Exists(IsLaidOut) || frame.Background != null || frame.Border != null,
        _ => IsLaidOut(block),
    };

    /// <summary>Whether the PDF has anything for this block, be it empty: it has not for a table without a cell.</summary>
    private static bool IsLaidOut(Block block) =>
        block is SideBySide side ? side.BoxList.Count > 0 : block is Table table ? table.RowList.Count > 0 && (table.ColumnList.Count > 0 || table.RowList.Exists(row => row.CellList.Count > 0)) : block != null;

    /// <summary>Whether a block writes no character: a blank paragraph, a spacer, a line or a table without a cell, or a text frame of these.</summary>
    private static bool IsBlank(Block block) => block switch
    {
        PageBreak or Spacer or HorizontalLine => true,
        Paragraph p => string.IsNullOrEmpty(p.ListMarker) && p.Inlines.TrueForAll(inline => inline.Kind == InlineKind.Text && string.IsNullOrWhiteSpace(inline.Text)),
        TextFrame frame => frame.Content.BlockList.TrueForAll(IsBlank),
        KeptBlocks kept => kept.Content.BlockList.TrueForAll(IsBlank),
        Layout.Table or SideBySide => !IsLaidOut(block),
        _ => false,
    };

    /// <summary>A paragraph that shows nothing: no text, no marker and no border lines.</summary>
    private static bool IsEmpty(Paragraph p) => string.IsNullOrEmpty(p.ListMarker) && p.Borders is null && p.Inlines.TrueForAll(inline => inline.Kind == InlineKind.Text && string.IsNullOrEmpty(inline.Text));

    private static string AlignWord(TextAlignment a) => a switch { TextAlignment.Center => "\\qc", TextAlignment.Right => "\\qr", TextAlignment.Justify => "\\qj", _ => "\\ql" };

    // text: what is written in it, for text that may run from right to left.
    private void RunFormat(RtfText sb, ResolvedStyle s, string? text = null)
    {
        if (_mixed) sb.Append("\\ltrch");
        sb.Append("\\f").Append(Font(s.Font)).Append("\\fs").Append((int)Math.Round(s.Size * 2)).Append("\\cf").Append(Color(s.Color));
        if (s.Bold) sb.Append("\\b");
        if (s.Italic) sb.Append("\\i");
        if (s.Underline) sb.Append("\\ul");
        if (s.Extras is { Strikethrough: true }) sb.Append("\\strike");
        // Any color: \highlight knows sixteen.
        if (s.Extras?.Highlight is { } behind) sb.Append("\\chshdng0\\chcbpat").Append(Color(behind));
        if (s.Extras is { LetterSpacing: not 0 and var apart }) sb.Append("\\expnd").Append((int)Math.Round(Math.Clamp(apart, -1000, 1000) * 4)).Append("\\expndtw").Append(Twips(apart));
        if (RtfLanguage(s.Extras?.Language) is { } language) sb.Append("\\lang").Append(language);
        if (s.Shift > 0) sb.Append("\\super"); else if (s.Shift < 0) sb.Append("\\sub");
        if (_mixed) DirectionOfRun(sb, s, text);
        sb.Append(' ');
    }

    private void Paragraph(RtfText sb, Paragraph p, ResolvedStyle inherited, int depth, TextAlignment? alignOverride, string terminator)
    {
        // The formatting with the paragraph's named style filled in. All of it is written with the paragraph.
        var format = _doc.Styles.FormatOf(p, inherited, alignOverride);
        var style = format.Text;
        bool list = p.ListMarker is { Length: > 0 };
        Turn(format, p);
        if (format.PageBreakBefore) BreakPage(sb, depth);
        bool ends = terminator != "\\par"; // the paragraph ends its cell, and nothing is beneath it there
        double beneath = 0;
        if (depth > 0 && !ends && format.SpaceAfter > TallestGapInACell) (beneath, format.SpaceAfter) = (format.SpaceAfter, 0);
        if (depth > 0 && format.SpaceBefore > TallestGapInACell && !double.IsInfinity(format.SpaceBefore)) format.SpaceBefore = DivideGap(sb, format.SpaceBefore, depth, _keepLines);
        sb.Append("\\pard\\plain").Append(Place(depth));
        // The language of the text, by which a word processor chooses its own dictionary, and whether it divides words.
        if (format.Language != null && RtfLanguage(format.Language) is { } language) sb.Append("\\lang").Append(language);
        if (Hyphenates && !(format.Hyphenate && !IsAllCode(p) && _doc.PatternsFor(format.Language) != null && RtfLanguage(format.Language ?? _doc.Language) != null)) sb.Append("\\hyphpar0");
        // The paragraph is written in the style it was given, by the number of that style, and with the
        // outline level it has, which makes it a heading for the word processor. A paragraph that was given
        // its level by hand, or has it from the base style, is written as it always was: in the heading style
        // of that level, and in none without a level.
        int number = format.Style is { } used ? ParagraphStyleCollection.RtfNumber(used) : 0;
        if (number == 0 || (number <= ParagraphStyleCollection.HeadingLevels && p.OwnOutlineLevel != null)) number = format.OutlineLevel;
        // Not in a footnote: LibreOffice then shows it without the font, size and color that are written with it.
        if (number > 0 && p.Inlines is not [{ Kind: InlineKind.NoteNumber }, ..]) sb.Append("\\s").Append(number);
        if (format.OutlineLevel > 0) sb.Append("\\outlinelevel").Append(format.OutlineLevel - 1);
        ParagraphFormat(sb, format, list);
        sb.Append(' ');
        // One that is in a header and in the text has its bookmarks in the text, where links lead in the PDF.
        if ((format.OutlineLevel > 0 || p.Anchor != null) && (_inText || !_repeated.GetValueOrDefault(p)))
        {
            var names = new List<string> { BookmarkFor(p) };
            if (p.Anchor != null && _bookmarked[p.Anchor] == p) names.Add(BookmarkFor(p.Anchor));
            // A paragraph that is in the document twice has its bookmarks where it is first: a name is defined once.
            foreach (var n in names.Where(_bookmarksWritten.Add)) sb.Append("{\\*\\bkmkstart ").Append(n).Append("}{\\*\\bkmkend ").Append(n).Append('}');
        }
        if (list) { sb.Append('{'); RunFormat(sb, style, p.ListMarker); sb.Append(EscapeLine(p.ListMarker!)).Append("\\tab }"); }
        Embed(sb, style, begin: true);
        bool returned = false; // the text before ended with a carriage return, which is not written yet
        var last = BreakAtEnd(p);
        // A word processor breaks the lines itself, and has no such rule: no-break spaces say it.
        var texts = _doc.KeepOneLetterWordsWithNext ? LineBreaks.WithHeldLetters(p.Inlines, format.Language ?? _doc.Language) : null;
        for (int n = 0; n < p.Inlines.Count; n++)
        {
            var inline = p.Inlines[n];
            string text = texts?[n] ?? inline.Text;
            if (n == last.Inline) text = text.Remove(last.At, last.Length);
            var s = inline.Kind == InlineKind.Footnote ? p.StyleOfMark(n, style) : inline.Style?.ApplyTo(style) ?? style;
            if (inline is { Kind: not InlineKind.Text } or { Text.Length: > 0 })
            {
                if (returned && inline.Kind != InlineKind.LineBreak && !(inline.Kind == InlineKind.Text && inline.Text[0] == '\n')) { sb.Append("\\line "); Embed(sb, style, begin: true); }
                returned = inline.Kind == InlineKind.Text && text is [.., '\r'];
            }
            switch (inline.Kind)
            {
                case InlineKind.LineBreak: if (n != last.Inline) { sb.Append("\\line "); Embed(sb, style, begin: true); } break;
                case InlineKind.Tab: sb.Append("\\tab "); break;
                case InlineKind.Field:
                {
                    // As it is on paper: what is filled in, or a line to write on, and the buttons as characters.
                    var field = (FormField)inline.Target!;
                    sb.Append('{');
                    RunFormat(sb, field.TextStyle.ApplyTo(style));
                    sb.Append(Escape(field.InRtf)).Append('}');
                    break;
                }
                case InlineKind.Footnote:
                {
                    // The word processor gives the number and the place.
                    if (n > 0 && p.Inlines[n - 1].Kind == InlineKind.Footnote) { sb.Append('{'); RunFormat(sb, s); sb.Append(",}"); }
                    sb.Append('{');
                    RunFormat(sb, s);
                    sb.Append("\\chftn{\\footnote ");
                    var normal = _doc.BaseTextStyle();
                    var around = (_turned, _mixed, _plain, _embedded, _language);
                    Paragraph(sb, _notes[(Footnote)inline.Target!], normal with { Size = normal.Size * Footnote.Scale }, 0, null, "");
                    (_turned, _mixed, _plain, _embedded, _language) = around;
                    sb.Append("}}");
                    break;
                }
                case InlineKind.NoteNumber:
                    // LibreOffice drops a tab that stands right after the number, so there is a space between them.
                    sb.Append('{');
                    RunFormat(sb, s);
                    sb.Append(p.Inlines[n + 1].Kind == InlineKind.Tab ? "\\chftn  }" : "\\chftn}");
                    break;
                case InlineKind.PageNumber: Before(_prefix, s); Field(sb, "PAGE", "1", s); break;
                case InlineKind.DocumentPageNumber: Field(sb, "PAGE \\\\* Arabic", "1", s); break;
                case InlineKind.DocumentPageCount: Field(sb, "NUMPAGES \\\\* Arabic", "1", s); break;
                case InlineKind.PageCount: Before(_prefix, s); Field(sb, _pageCount, "1", s); break;
                case InlineKind.PageReference:
                    Before((inline.Target is string to ? _bookmarked.GetValueOrDefault(to) : inline.Target as Paragraph) is { } there ? _prefixes.GetValueOrDefault(there, "") : "", s);
                    Field(sb, "PAGEREF " + BookmarkFor(inline.Target!) + " \\\\h", "0", s); break;
                default:
                    // The address stands in quotes in the field instruction. Percent-encoded as a URI, it holds no
                    // quote, backslash or brace that could end the quotes, the instruction or the group.
                    if (inline.Link != null) Field(sb, "HYPERLINK \"" + Escape(Objects.LinkAddress.Encode(inline.Link)) + "\"", Escape(WithSigns(text)), s, text);
                    else if (inline.Target != null) Field(sb, "HYPERLINK \\\\l \"" + BookmarkFor(inline.Target) + "\"", Escape(WithSigns(text)), s, text);
                    else { sb.Append('{'); RunFormat(sb, s, text); sb.Append(Escape(WithSigns(text, inline.IsCode))).Append('}'); }
                    break;
            }
        }
        Embed(sb, style, begin: false);
        sb.Append(terminator).Append('\n');
        if (beneath > 0)
        {
            bool withNext = format.KeepWithNext || _carried;
            double rest = DivideGap(sb, beneath, depth, withNext);
            sb.Append("\\pard").Append(Place(depth)).Append(withNext ? "\\keepn" : "").Append("\\sb0\\sa0\\sl-").Append(GapLine(rest)).Append("\\slmult0\\fs2 \\par\n");
        }

        void Before(string prefix, ResolvedStyle s)
        {
            if (prefix.Length == 0) return;
            sb.Append('{');
            RunFormat(sb, s);
            sb.Append(Escape(prefix)).Append('}');
        }
    }

    /// <summary>
    /// The line break that a paragraph ends with, also where spaces follow it. In the PDF there is no line after it, and a
    /// word processor would show an empty one. The values are the inline it is in, or -1 where there is none, and the
    /// characters to leave out of its text. A carriage return with nothing after it is not among them: it is not written.
    /// </summary>
    private static (int Inline, int At, int Length) BreakAtEnd(Paragraph p)
    {
        bool spaces = false;
        for (int n = p.Inlines.Count - 1; n >= 0; n--)
        {
            string text = p.Inlines[n].Text;
            if (p.Inlines[n].Kind == InlineKind.LineBreak) return (n, 0, 0);
            if (p.Inlines[n].Kind != InlineKind.Text) break;
            int end = text.TrimEnd(' ').Length;
            spaces |= end < text.Length;
            if (end == 0) continue;
            if (text[end - 1] is not ('\n' or '\r' or LineBreaks.LineSeparator or LineBreaks.ParagraphSeparator) || text[end - 1] == '\r' && !spaces) break;
            int length = spaces && end > 1 && text[end - 1] == '\n' && text[end - 2] == '\r' ? 2 : 1;
            return (n, end - length, length);
        }
        return (-1, 0, 0);
    }

    /// <summary>
    /// Writes the formatting of a paragraph, from its alignment to its tab stops: for a paragraph, and for the
    /// entry of a style in the style sheet, which holds what a paragraph in that style has.
    /// </summary>
    /// <param name="sb">The text of the file.</param>
    /// <param name="format">The formatting, with every value decided.</param>
    /// <param name="list">Whether the paragraph has a list marker, which hangs in the indent.</param>
    private void ParagraphFormat(RtfText sb, ParagraphFormat format, bool list)
    {
        if (_turned) sb.Append(_plain ? "\\ltrpar" : "\\rtlpar");
        sb.Append(AlignWord(_turned && !format.AlignmentGiven ? TextAlignment.Right : format.Alignment));
        // A word processor draws the border lines of a paragraph outside its indents, and NuxPdf inside them.
        // With the indents moved in by the room the lines take, lines and text are where the PDF has them.
        var insets = format.BorderInsets(_rightEdge);
        double leftIndent = format.LeftIndent + (insets?.Left ?? 0), rightIndent = format.RightIndent + (insets?.Right ?? 0);
        if (_turned && _plain) (leftIndent, rightIndent) = (rightIndent, leftIndent);
        sb.Append("\\li").Append(Twips(leftIndent)).Append("\\ri").Append(Twips(rightIndent));
        // Where a paragraph runs from right to left, these two say that the indents are counted from where its lines begin and end.
        if (_turned) sb.Append("\\lin").Append(Twips(leftIndent)).Append("\\rin").Append(Twips(rightIndent));
        // A list marker hangs in the indent, followed by a tab to the text position.
        double marker = list ? Math.Min(format.LeftIndent, 18) : 0;
        sb.Append("\\fi").Append(Twips(list ? -marker : _turned && _plain ? 0 : format.FirstLineIndent));
        sb.Append("\\sb").Append(Twips(format.SpaceBefore)).Append("\\sa").Append(Twips(format.SpaceAfter));
        // A negative \sl value means "exactly" in RTF.
        if (format.LineHeight is > 0) sb.Append("\\sl-").Append(ExactLine(format.LineHeight.Value)).Append("\\slmult0");
        else if (Math.Abs(format.LineSpacing - 1) > 0.001) sb.Append("\\sl").Append((int)Math.Round(240 * format.LineSpacing)).Append("\\slmult1");
        if (format.KeepWithNext || _carried) sb.Append("\\keepn");
        sb.Append(format.WidowControl ? "\\widctlpar" : "\\nowidctlpar");
        if (insets is { } inset)
        {
            ParagraphBorder(sb, "t", format.Borders!.Top, inset.Top);
            ParagraphBorder(sb, _turned ? "r" : "l", format.Borders.Left, inset.Left);
            ParagraphBorder(sb, "b", format.Borders.Bottom, inset.Bottom);
            ParagraphBorder(sb, _turned ? "l" : "r", format.Borders.Right, inset.Right);
        }
        if (list) sb.Append("\\tx").Append(Twips(leftIndent));
        foreach (var stop in format.TabStops)
        {
            if (stop.Alignment == TabAlignment.Right) sb.Append("\\tqr");
            else if (stop.Alignment == TabAlignment.Center) sb.Append("\\tqc");
            if (stop.Leader == TabLeader.Dots) sb.Append("\\tldot");
            // A stop at the right edge has no fixed position; a generous one lets the word processor clamp it.
            sb.Append("\\tx").Append(double.IsInfinity(stop.Position) ? Twips(_rightEdge) : Twips(stop.Position));
        }
    }

    private double _rightEdge = 468;

    /// <summary>
    /// Whether the word processor is asked to divide words. Not where RTF has no number for any of the languages with patterns: it would do so by the rules
    /// of whatever language it takes the text for.
    /// </summary>
    private bool Hyphenates => _hyphenates ??= _doc.Hyphenates && _doc.Hyphenation.Any(static patterns => patterns != null && RtfLanguage(patterns.Language) != null);
    private bool? _hyphenates;

    /// <summary>Whether a paragraph is a block of code of a Markdown text. RTF can keep only whole paragraphs from being divided, not a word in one.</summary>
    private static bool IsAllCode(Paragraph p) => p.Inlines.Exists(static inline => inline.IsCode) && p.Inlines.TrueForAll(static inline => inline.IsCode || inline.Kind != InlineKind.Text);

    /// <summary>The number that RTF has for a language, or null where there is none, as in a program without cultures.</summary>
    private static int? RtfLanguage(string? language)
    {
        if (string.IsNullOrEmpty(language)) return null;
        try { return System.Globalization.CultureInfo.CreateSpecificCulture(language).LCID is > 0x7F and not 0x1000 and var number ? number : null; }
        catch (System.Globalization.CultureNotFoundException) { return null; }
    }

    private void Field(RtfText sb, string instruction, string result, ResolvedStyle s, string? text = null)
    {
        sb.Append("{\\field{\\*\\fldinst ").Append(instruction).Append("}{\\fldrslt {");
        RunFormat(sb, s, text);
        sb.Append(result).Append("}}}");
    }

    /// <summary>The width of a line in twips. RTF allows 75 at most.</summary>
    private static int PenWidth(PdfPen pen) => Math.Clamp(Twips(Layout.Paragraph.BorderWidth(pen)), 1, 75);

    /// <summary>Writes one border line of a paragraph. The inset is the width of the line plus its padding.</summary>
    private void ParagraphBorder(RtfText sb, string edge, PdfPen? pen, double inset)
    {
        if (pen is null) return;
        // Word processors allow a space of 31 points at most.
        int space = Math.Clamp(Twips(inset - Layout.Paragraph.BorderWidth(pen)), 0, 620);
        sb.Append("\\brdr").Append(edge).Append("\\brdrs\\brdrw").Append(PenWidth(pen)).Append("\\brsp").Append(space).Append("\\brdrcf").Append(Color(pen.Color));
    }

    private void Border(RtfText sb, string edge, PdfPen? pen)
    {
        if (pen is null) return;
        sb.Append("\\clbrdr").Append(edge).Append("\\brdrs\\brdrw").Append(PenWidth(pen)).Append("\\brdrcf").Append(Color(pen.Color));
    }

    private const double RoomForALetter = 12;

    private bool _nested; // the row of the text that is being written holds a table

    /// <summary>
    /// Writes a table, and the space after it as a paragraph. A row of a table in the text has its definition before
    /// its cells, and one inside a cell after them, in a group of its own, as the specification asks for.
    /// </summary>
    /// <param name="sb">The text of the file.</param>
    /// <param name="t">The table.</param>
    /// <param name="inherited">The formatting of the text around it.</param>
    /// <param name="width">The width there is for it.</param>
    /// <param name="outside">How many tables it is inside.</param>
    /// <param name="end">What the paragraph after it ends with.</param>
    private void Table(RtfText sb, Table t, ResolvedStyle inherited, double width, int outside, string end)
    {
        int depth = outside + 1;
        int columnCount = t.ColumnCount();
        if (columnCount == 0)
        {
            if (end != "\\par") sb.Append("\\pard").Append(Place(outside)).Append(end).Append('\n');
            return;
        }
        var (columns, widths) = Widths(t, columnCount, width);
        var offsets = new double[columnCount + 1];
        for (int i = 0; i < columnCount; i++) offsets[i + 1] = offsets[i] + widths[i];

        int headerRows = Math.Clamp(t.HeaderRowCount, 0, t.RowList.Count);
        var tableStyle = t.TextStyle.ApplyTo(inherited);
        var defaultBorders = t.DefaultBorders();
        // For each column: the cell that started a vertical merge still covering this row, and rows left.
        var mergeLeft = new int[columnCount];
        var mergeSource = new TableCell?[columnCount];
        double savedRight = _rightEdge;
        var direction = _direction;
        _direction = t.RightToLeft ?? _direction;
        bool fromRight = FromRight;
        // At the top of a page there is no space before a table in the PDF, so space that fills the page leaves no page blank.
        bool startsPage = FillsPage(t.SpaceBefore, outside);
        if (startsPage && t.RowList.Count > 0) BreakPage(sb, outside);
        // LibreOffice puts a table that a section begins with on the page before, also behind blank paragraphs, spacers and
        // lines, unless a paragraph with a character is in front of it.
        bool startsSection = outside == 0 && _firstPageIsBlank && t.RowList.Count > 0;
        if (startsSection) _firstPageIsBlank = false;
        if (t.SpaceBefore > 0 && !startsPage) sb.Append("\\pard").Append(Place(outside)).Append("\\sb0\\sa0\\sl-").Append(GapLine(t.SpaceBefore)).Append(startsSection ? "\\slmult0\\fs2 \\~\\par\n" : "\\slmult0\\fs2\\par\n");
        else if (startsSection) sb.Append(ParagraphOfASpace);
        double headerRoom = 0; // of the header rows, which are on each page
        for (int r = 0; r < t.RowList.Count; r++)
        {
            var row = t.RowList[r];
            var rowStyle = row.TextStyle.ApplyTo(tableStyle);
            // Lay the row out on the grid: real cells, continuation cells of vertical merges, and fillers.
            var slots = new List<(int Col, int Span, TableCell? Cell, bool Start, bool Continues)>();
            int col = 0, next = 0;
            while (col < columnCount)
            {
                if (mergeLeft[col] > 0)
                {
                    var src = mergeSource[col]!;
                    int span = 1;
                    while (col + span < columnCount && mergeLeft[col + span] > 0 && ReferenceEquals(mergeSource[col + span], src)) span++;
                    slots.Add((col, span, src, false, true));
                    for (int k = 0; k < span; k++) mergeLeft[col + k]--;
                    col += span;
                    continue;
                }
                var cell = next < row.CellList.Count ? row.CellList[next++] : null;
                int cs = cell is null ? 1 : Math.Max(1, cell.ColumnSpan);
                int fit = 1;
                while (col + fit < columnCount && fit < cs && mergeLeft[col + fit] == 0) fit++;
                int limit = r < headerRows ? headerRows : t.RowList.Count;
                int rs = cell is null ? 1 : Math.Clamp(cell.RowSpan, 1, limit - r);
                if (rs > 1) for (int k = 0; k < fit; k++) { mergeLeft[col + k] = rs - 1; mergeSource[col + k] = cell; }
                slots.Add((col, fit, cell, rs > 1, false));
                col += fit;
            }

            var definition = new RtfText();
            definition.Append("\\trowd").Append(fromRight ? "\\trqr\\rtlrow" : "").Append("\\trgaph").Append(Twips(t.CellPadding)).Append("\\trpaddl").Append(Twips(t.CellPadding)).Append("\\trpaddr").Append(Twips(t.CellPadding))
              .Append("\\trpaddt").Append(Twips(t.CellPadding)).Append("\\trpaddb").Append(Twips(t.CellPadding)).Append("\\trpaddfl3\\trpaddfr3\\trpaddft3\\trpaddfb3");
            if (r < headerRows) definition.Append("\\trhdr");
            // Not a row that may be taller than a page, which the PDF divides.
            bool whole = !t.AllowRowsToSplit || _keepLines;
            if (whole)
            {
                double tallest = row.ExactHeight ?? row.MinHeight;
                if (row.ExactHeight is null)
                    foreach (var slot in slots)
                        if (slot.Cell is { } held && tallest <= MostOfAWholeRow) tallest = Math.Max(tallest, HeightOf(held, t, rowStyle, offsets[slot.Col + slot.Span] - offsets[slot.Col], MostOfAWholeRow));
                if (r < headerRows) headerRoom += tallest;
                whole = tallest + (r < headerRows ? 0 : headerRoom) <= MostOfAWholeRow;
            }
            if (whole) definition.Append("\\trkeep");
            if ((row.KeepWithNext || _keepLines) && r + 1 < t.RowList.Count || _keepAll) definition.Append("\\trkeepfollow");
            // A negative row height is an exact one: the word processor keeps it whatever the content needs.
            if (row.ExactHeight is { } exact) definition.Append("\\trrh").Append(-Math.Max(1, Twips(exact)));
            else if (row.MinHeight > 0) definition.Append("\\trrh").Append(Twips(row.MinHeight));
            definition.Append('\n');
            // Beneath a repeated header row a line at the top of a row is drawn instead of the header's, or over it. The row
            // above has the same line at its bottom, unless a cell of it has borders of its own.
            bool lineAbove = t.RowBorder != null && headerRows > 0 && r > headerRows && !t.RowList[r - 1].CellList.Exists(c => c.Borders != null);
            foreach (var slot in slots)
            {
                if (slot.Start) definition.Append("\\clvmgf");
                else if (slot.Continues) definition.Append("\\clvmrg");
                var cell = slot.Cell;
                definition.Append(cell?.VerticalAlignment switch { VerticalAlignment.Center => "\\clvertalc", VerticalAlignment.Bottom => "\\clvertalb", _ => "\\clvertalt" });
                var borders = cell?.Borders ?? defaultBorders[Layout.Table.BordersOf(r, headerRows)];
                if (borders != null) { if (!lineAbove || cell?.Borders != null) Border(definition, "t", borders.Top); Border(definition, "l", borders.Left); Border(definition, "b", borders.Bottom); Border(definition, "r", borders.Right); }
                if ((cell?.Background ?? row.Background) is { } bg) definition.Append("\\clcbpat").Append(Color(bg));
                if (cell is { OwnPadding: > 0 and var own })
                    foreach (string edge in new[] { "l", "t", "r", "b" }) definition.Append("\\clpad").Append(edge).Append(Twips(own)).Append("\\clpadf").Append(edge).Append("3");
                definition.Append("\\cellx").Append(Twips(offsets[slot.Col + slot.Span])).Append('\n');
            }
            if (outside == 0) { WriteBreak(sb); sb.Append(definition); _nested = false; }
            foreach (var slot in slots)
            {
                if (slot.Cell is null || slot.Continues) { sb.Append("\\pard").Append(Place(depth)).Append(CellEnd(depth)).Append('\n'); continue; }
                double cellWidth = offsets[slot.Col + slot.Span] - offsets[slot.Col];
                cellWidth -= 2 * LayoutEngine.SidePadding(t.CellPadding + slot.Cell.OwnPadding, cellWidth);
                _rightEdge = cellWidth;
                if (t.Boxes is { IsCode: true }) _direction = false;
                Blocks(sb, slot.Cell.BlockList, slot.Cell.TextStyle.ApplyTo(rowStyle), cellWidth, depth, slot.Cell.AlignmentIn(columns[slot.Col], fromRight), cellEnd: true);
                _direction = t.RightToLeft ?? direction;
            }
            if (outside > 0)
            {
                sb.Append("{\\*\\nesttableprops").Append(definition).Append("\\nestrow}\n");
                _nested = true;
            }
            // After an inner table the row is defined once more: the specification's own example does so.
            else (_nested ? sb.Append(definition) : sb).Append("\\row\n");
        }
        _rightEdge = savedRight;
        _direction = direction;
        bool fills = FillsPage(t.SpaceAfter, outside);
        sb.Append("\\pard").Append(Place(outside)).Append("\\sb0\\sa0\\sl-").Append(fills ? 1 : GapLine(t.SpaceAfter)).Append("\\slmult0\\fs2").Append(end).Append('\n');
        if (fills && t.RowList.Count > 0)
        {
            _pageIsEmpty = false;
            FillPage(sb);
        }
    }
}
