using System.Collections.Frozen;
using System.Text;
using NuxPdf.Fonts;

namespace NuxPdf.Layout;

// Text from right to left (NUXPDF-248). A paragraph is laid out in the order it is read in, with its places counted from the side its lines begin at.
// Only when a line is drawn does each part of it get the place it is seen at, so all that fills and rewrites lines goes by one order.
internal static partial class LayoutEngine
{
    // The languages that are written from right to left where their tag names no script, and the scripts that are.
    private static readonly FrozenSet<string> RightToLeftLanguages = FrozenSet.ToFrozenSet(
        ["he", "iw", "yi", "ji", "ar", "fa", "ur", "ps", "sd", "ug", "ckb", "dv", "syr", "arc", "nqo", "pnb", "azb", "glk", "mzn", "lrc", "bal", "skr", "prs", "rhg", "sam", "heb", "ara", "fas", "per", "urd", "yid"],
        StringComparer.OrdinalIgnoreCase);
    private static readonly FrozenSet<string> RightToLeftScripts = FrozenSet.ToFrozenSet(
        ["Hebr", "Arab", "Aran", "Syrc", "Thaa", "Nkoo", "Adlm", "Rohg", "Mand", "Samr"], StringComparer.OrdinalIgnoreCase);

    /// <summary>Whether a language is written from right to left: by the script its tag names, or else by the language.</summary>
    internal static bool IsRightToLeft(string? language)
    {
        if (string.IsNullOrEmpty(language)) return false;
        // Also as a computer names it: "he_IL.UTF-8".
        var parts = language.Split('.', '@')[0].Trim().Split('-', '_');
        for (int i = 1; i < parts.Length; i++) if (parts[i].Length == 4 && char.IsLetter(parts[i][0])) return RightToLeftScripts.Contains(parts[i]);
        return RightToLeftLanguages.Contains(parts[0]);
    }

    /// <summary>Whether a paragraph has letters that run from right to left.</summary>
    internal static bool MayTurn(Paragraph p)
    {
        var inlines = p.Inlines;
        for (int i = 0; i < inlines.Count; i++) if (Bidi.Needs(inlines[i].Text)) return true;
        return false;
    }

    /// <summary>
    /// The direction that the order of a paragraph starts from. In a document from right to left it is that one, but for a paragraph with
    /// letters from left to right alone, such as "C#". Elsewhere the letters decide, where nothing says a direction.
    /// </summary>
    private static int DirectionOf(Paragraph p, bool fromRight, bool said)
    {
        var text = new StringBuilder();
        foreach (var inline in p.Inlines) text.Append(inline.Text);
        var (right, left) = Bidi.Letters(text.ToString());
        return fromRight ? right == 0 && left > 0 ? 0 : 1 : !said && right > left ? 1 : 0;
    }

    /// <summary>Gives each part of the lines its level, and divides the words that have more than one.</summary>
    // atStart: whether the lines are placed by where they begin alone, so that one may become a little longer.
    private static void FindLevels(List<LineFragment> lines, int direction, bool fromRight, double width, bool atStart)
    {
        var text = new StringBuilder();
        foreach (var line in lines)
        {
            foreach (var piece in line.Pieces) text.Append(TextOf(piece));
            text.Append(line.EndsWord ? ' ' : '\u200B');
        }
        string all = text.ToString();
        var levels = Bidi.Levels(all, direction);
        int at = 0;
        foreach (var line in lines)
        {
            int start = at, length = line.Pieces.Sum(static piece => TextOf(piece).Length);
            Bidi.AtLineEnd(levels.AsSpan(at, length), i => char.IsLowSurrogate(all[start + i]) ? Bidi.Kind.ON : Bidi.Of(all[start + i]), direction);
            var pieces = new List<Piece>(line.Pieces.Count + 4);
            foreach (var piece in line.Pieces)
            {
                string its = TextOf(piece);
                byte before = pieces.Count > 0 ? pieces[^1].Level : (byte)direction;
                // The hyphen goes with the letters that it follows.
                if (piece.IsHyphen && piece is not ShortenedPiece) { piece.Level = before; pieces.Add(piece); at += its.Length; continue; }
                int from = 0;
                byte level = At(0);
                bool whole = piece.IsTab || piece is FieldPiece or ShortenedPiece || piece.Number != null || piece.OfNumber || piece.Target is Footnote;
                double x = piece.X;
                for (int i = 1; !whole && i < its.Length; i++)
                {
                    byte next = levels[at + i] == Bidi.None ? level : levels[at + i];
                    if (next == level || char.IsLowSurrogate(its[i])) continue;
                    Add(i);
                    (from, level) = (i, next);
                }
                if (from == 0) { piece.Level = level; pieces.Add(piece); }
                else Add(its.Length);
                at += its.Length;

                byte At(int i)
                {
                    for (int k = i; k < its.Length; k++) if (levels[at + k] != Bidi.None) return levels[at + k];
                    return before;
                }
                void Add(int to)
                {
                    // The last part has what is left, so that the line stays as wide as it was made.
                    string part = its[from..to];
                    double wide = to == its.Length ? piece.X + piece.Width - x : piece.Font.MeasureWidth(part);
                    pieces.Add(new Piece { Text = part, Style = piece.Style, Font = piece.Font, LinkOf = piece.LinkOf, IsSpace = piece.IsSpace, Level = level, Width = wide, X = x, Kern = from == 0 ? piece.Kern : 0, BreakAfter = to == its.Length && piece.BreakAfter, Hyphenated = to == its.Length && piece.Hyphenated });
                    x += wide;
                }
            }
            at++;
            // What follows another direction does not stand beside the character it was moved closer to.
            if (atStart && !pieces.Exists(static piece => piece.IsTab))
            {
                double moved = 0;
                for (int k = 1; k < pieces.Count; k++)
                {
                    if (pieces[k].Kern != 0 && pieces[k].Level != pieces[k - 1].Level) (moved, pieces[k].Kern) = (moved - pieces[k].Kern, 0);
                    pieces[k].X += moved;
                }
            }
            line.Pieces = pieces;
            (line.Turned, line.FromRight, line.Across, line.Direction) = (true, fromRight, width, direction);
        }

        // The numbers of pages that are written again later have digits all the same.
        static string TextOf(Piece piece) => piece.IsTab ? "\t" : piece is FieldPiece ? "\uFFFC" : piece.IsHyphen && piece is not ShortenedPiece ? "\u00AD" : piece.Text;
    }

    internal static Borders? Turned(Borders? borders) => borders is null || ReferenceEquals(borders.Left, borders.Right) ? borders
        : new Borders { Left = borders.Right, Right = borders.Left, Top = borders.Top, Bottom = borders.Bottom };
}

internal sealed partial class LineFragment
{
    /// <summary>Whether the parts of the line have levels, so that it is not simply shown from left to right.</summary>
    public bool Turned;
    /// <summary>The places of the line are counted from the right end of what the paragraph is in, which is <see cref="Across"/> wide.</summary>
    public bool FromRight;
    public double Across;
    public int Direction;

    /// <summary>The parts of the line, in the order they are read in, each with the place it is seen at.</summary>
    internal List<Piece> AsSeen()
    {
        if (Pieces.Count == 0) return Pieces;
        var levels = new byte[Pieces.Count];
        double from = Pieces[0].X - Pieces[0].Kern, to = from;
        for (int i = 0; i < levels.Length; i++)
        {
            levels[i] = Pieces[i].Level;
            to += Pieces[i].Kern + Pieces[i].Width;
        }
        double at = FromRight ? Across - to : from;
        var seen = new Piece[levels.Length];
        foreach (int k in Bidi.Order(levels))
        {
            var piece = Pieces[k];
            seen[k] = piece.At(piece.Level % 2 == 1 ? at : at + piece.Kern);
            at += piece.Kern + piece.Width;
        }
        return [.. seen];
    }

    /// <summary>The parts of the line, each with the place it is seen at.</summary>
    internal List<Piece> Placed => Turned ? AsSeen() : Pieces;
    /// <summary>The marker of the line with the place it is seen at.</summary>
    internal Piece? PlacedMarker => FromRight && Marker != null ? Marker.At(Across - Marker.X - Marker.Width) : Marker;

    /// <summary>Where the pieces from one up to another, all of one level, begin at the left.</summary>
    private double LeftOf(int from, int to) => Pieces[Pieces[from].Level % 2 == 0 ? from : to - 1].X;
}
