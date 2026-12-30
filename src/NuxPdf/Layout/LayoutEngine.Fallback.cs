using System.Text;
using NuxPdf.Fonts;

namespace NuxPdf.Layout;

// Text in a font that has others for the characters it lacks (NUXPDF-194). A paragraph that needs none of these never comes further than NeedsFallback.
internal static partial class LayoutEngine
{
    /// <summary>
    /// Whether any text of a paragraph is in a font family that has others for the characters it lacks, and may need them. Most text needs
    /// none, and is then laid out as fast as without them.
    /// </summary>
    private static bool NeedsFallback(Paragraph p, ResolvedStyle baseStyle)
    {
        foreach (var inline in p.Inlines)
        {
            if ((inline.Style?.Font ?? baseStyle.Font).Fallback is null || inline.Kind is InlineKind.LineBreak or InlineKind.Tab or InlineKind.Field) continue;
            // What a number or the mark of a note will be is not known here. A mark can belong to the letter of the text before it.
            if (inline.Kind != InlineKind.Text || JoinedCharacters.HasMarks(inline.Text)
                || !FaceOf(inline.Style?.ApplyTo(baseStyle) ?? baseStyle).HasItself(inline.Text)) return true;
        }
        return false;
    }

    /// <summary>
    /// The words of a paragraph, each divided where another font has the characters. A part in another font has the style of its
    /// word with that font's family, so the layout treats it as text that was given that font, but for the height of the line, which
    /// <see cref="PdfFontFamily.Asked"/> decides.
    /// </summary>
    private static IEnumerable<Token> InFontsThatHaveIt(Paragraph p, LayoutContext ctx, ResolvedStyle baseStyle, bool turns)
    {
        // Words and spaces that follow one another in one family: what is between two of them depends on both.
        var together = new List<Token>();
        foreach (var t in Words(p, ctx, baseStyle, divided: true, turns))
        {
            bool isText = t.Kind is TokenKind.Word or TokenKind.Space && t.Field == InlineKind.Text && t.Style.Font.Fallback is not null;
            if (together.Count > 0 && !(isText && ReferenceEquals(t.Style.Font, together[0].Style.Font)))
            {
                foreach (var part in Divided(together, turns)) yield return part;
                together.Clear();
            }
            if (isText) together.Add(t);
            else if (t.Kind != TokenKind.Word) yield return t;
            // Also a word in a font without others comes here with what shows nothing still in it.
            else if (Shown(t.Style.Font.Fallback is null ? t : InOneFont(t), turns) is { Text.Length: > 0 } shown) yield return shown;
        }
        foreach (var part in Divided(together, turns)) yield return part;
    }

    // A page number, a page count or the mark of a footnote is one piece, which the last pass may write again.
    private static Token InOneFont(Token t)
    {
        if (!FaceOf(t.Style).CanDisplay(t.Text))
            foreach (var family in t.Style.Font.Fallback!)
                if (FaceOf(t.Style with { Font = family }).CanDisplay(t.Text)) return t with { Style = t.Style with { Font = family } };
        return t;
    }

    private static PdfFontFace FaceOf(ResolvedStyle style) => style.Font.Get(style.Bold, style.Italic);

    private static IEnumerable<Token> Divided(List<Token> together, bool turns)
    {
        if (together.TrueForAll(static t => FaceOf(t.Style).HasItself(t.Text)))
        {
            foreach (var t in together)
                if (Shown(t, turns) is { Text.Length: > 0 } shown) yield return shown;
            yield break;
        }
        var all = new StringBuilder();
        foreach (var t in together) all.Append(t.Text);
        // The word that each character is in.
        var wordOf = new int[all.Length];
        for (int n = 0, at = 0; n < together.Count; at += together[n++].Text.Length) Array.Fill(wordOf, n, at, together[n].Text.Length);
        var others = together[0].Style.Font.Fallback!;
        var taken = FontRuns.Divide(all.ToString(), others.Length + 1, (at, k) =>
        {
            var style = together[wordOf[at]].Style;
            return (k == 0 ? style.Font : others[k - 1]).Get(style.Bold, style.Italic);
        });
        int start = 0;
        foreach (var t in together)
        {
            int end = start + t.Text.Length;
            for (int from = start, to; from < end; from = to)
            {
                to = Math.Min(end, FontRuns.End(taken, from));
                var part = t with { Text = t.Text[(from - start)..(to - start)] };
                if (taken[from] > 0) part = part with { Style = t.Style with { Font = others[taken[from] - 1] } };
                if (Shown(part, turns) is { Text.Length: > 0 } shown) yield return shown;
            }
            start = end;
        }
    }

    // What shows nothing was kept until now, as it can hold an emoji together.
    private static Token Shown(Token t, bool turns) => t.Kind == TokenKind.Word ? t with { Text = LineBreaks.WithoutHidden(t.Text, keepSteering: turns) } : t;
}
