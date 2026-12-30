using System.Collections.Concurrent;
using System.Text;

namespace NuxPdf.Fonts;

// Letters with marks that are glyphs of their own (NUXPDF-279).
internal sealed partial class TrueTypeFontFace
{
    private MarkLookups? _lookups;
    private MarkLookups Lookups => _lookups ??= new(_data, Table("GPOS"), Table("GSUB"), Table("GDEF"), _weight);
    private (int Offset, int Length) Table(string tag) => _tables.GetValueOrDefault(tag);

    // What was made for a letter with its marks. A text has few different ones, and a face lives as long as the program. So there are two lists: when the new one is full, it becomes
    // the old one, and what nobody asked for since the time before is let go.
    internal const int MostKept = 4096;
    private Kept _kept = new([]);

    private sealed class Kept(ConcurrentDictionary<string, LetterWithMarks?> before)
    {
        public readonly ConcurrentDictionary<string, LetterWithMarks?> Now = new(), Before = before;
        // How many there are in the new list: its own Count locks all of it.
        public int Count;
    }

    internal override LetterWithMarks? WithMarks(string letterAndMarks)
    {
        var kept = Volatile.Read(ref _kept);
        if (kept.Now.TryGetValue(letterAndMarks, out var known)) return known;
        if (!kept.Before.TryGetValue(letterAndMarks, out var made)) made = Make(letterAndMarks);
        if (kept.Now.TryAdd(letterAndMarks, made) && Interlocked.Increment(ref kept.Count) == MostKept) Volatile.Write(ref _kept, new(kept.Now));
        return made;
    }

    /// <summary>How many letters with marks are kept, for the tests.</summary>
    internal int LettersKept => _kept.Now.Count + _kept.Before.Count;

    private LetterWithMarks? Make(string text)
    {
        var characters = text.EnumerateRunes().Select(rune => rune.Value).ToList();
        uint script = LetterWithMarks.ScriptOf(characters[0]);
        if (script == 0) return null;
        // What is not drawn has no place: a joiner between two marks, for example.
        var given = new List<MarkLookups.One>();
        var drawn = characters.ConvertAll(Printable);
        drawn.RemoveAll(static c => c < 0);
        for (int i = 0; i < drawn.Count; i++)
        {
            int c = drawn[i];
            if (GlyphFor(c) == 0) return null;
            // U+0E33 of Thai and U+0EB3 of Lao are a ring above the letter and a vowel after it. The ring goes under a tone mark, which the text has before it, and
            // beside the end of a tall letter. What is given can be more than the characters: such a vowel before this one is two.
            int block = c - 0x33;
            if (c is 0xE33 or 0xEB3 && GlyphFor(block + 0x4D) != 0 && GlyphFor(block + 0x32) != 0 && (i > 1 || LetterWithMarks.IsTall(drawn[0])))
            {
                int at = given.Count;
                while (at > 1 && drawn[given[at - 1].From] - block is 0x31 or (>= 0x34 and <= 0x37) or (>= 0x47 and <= 0x4E)) at--;
                given.Insert(at, new() { Glyph = GlyphFor(block + 0x4D), From = i, To = i, Mark = true });
                given.Add(new() { Glyph = GlyphFor(block + 0x32), From = i, To = i });
            }
            else given.Add(new() { Glyph = GlyphFor(c), From = i, To = i, Mark = i > 0 && c is not (0xE33 or 0xEB3) });
        }
        if (given.Count < 2) return null;

        var all = Lookups.Of(script, System.Runtime.InteropServices.CollectionsMarshal.AsSpan(given), shapes: true, GlyphAdvanceUnits);
        if (all.Exists(one => one.Glyph <= 0 || one.Glyph >= _numGlyphs)) return null;
        bool placed = Stack(all, drawn);
        bool same = all.Count == given.Count && !all.Exists(one => one.Placed);
        for (int i = 0; same && i < all.Count; i++) same = all[i].Glyph == given[i].Glyph;
        if (same) return null;

        // Each glyph stands for its own character where it has one, else for those it is drawn for.
        var glyphs = new List<LetterWithMarks.Glyph>(all.Count);
        for (int i = 0; i < all.Count; i++)
        {
            var one = all[i];
            glyphs.Add(new(one.Glyph, CharacterOf(one.Glyph, drawn) ?? string.Concat(drawn.Skip(one.From).Take(one.To - one.From + 1).Select(char.ConvertFromUtf32)),
                (double)one.X / _unitsPerEm, (double)one.Y / _unitsPerEm, WidthInFile(one.Glyph) / 1000));
        }
        return new(glyphs, placed);
    }

    /// <summary>
    /// Puts the accents that the font has no place for over or under the letter, by what the outlines lie in, one farther out than the other. Gives whether every mark has
    /// a place then. Marks that go elsewhere stay where the font leaves them: at the right of a letter, over two letters, around it.
    /// </summary>
    private bool Stack(List<MarkLookups.One> all, List<int> characters)
    {
        bool every = true;
        (int XMin, int YMin, int XMax, int YMax)? letter = null;
        var moved = new (int X, int Y)[all.Count];
        for (int i = 0; i < all.Count; i++)
        {
            var one = all[i];
            var box = BoxOf(one.Glyph);
            // The ring of a second U+0E33 stands on the vowel of the first, which is no letter with places for marks, and meets nothing there.
            if (one.Mark && !one.Placed && i > 1 && !all[i - 1].Mark && characters[one.From] is 0xE33 or 0xEB3) continue;
            if (one.Mark && !one.Placed)
            {
                int side = one.From == one.To ? LetterWithMarks.SideOf(characters[one.From]) : 0;
                if (side == 0 || box is not { } its || letter is not { } on) { every = false; continue; }
                // A cedilla and an ogonek touch their letter.
                int gap = characters[one.From] is 0x327 or 0x328 ? 0 : _unitsPerEm / 16;
                // The accent takes the place of a dot.
                if (side > 0 && i > 0 && characters[0] is 'i' or 0x456 or 'j' or 0x458 && all[0].Glyph == GlyphFor(characters[0])
                    && GlyphFor(characters[0] is 'i' or 0x456 ? 0x131 : 0x237) is > 0 and var dotless && BoxOf(dotless) is { } without)
                {
                    all[0] = all[0] with { Glyph = dotless };
                    if (on.YMax == BoxOf(GlyphFor(characters[0]))?.YMax) on.YMax = without.YMax;
                }
                one.X = (on.XMin + on.XMax - its.XMin - its.XMax) / 2;
                one.Y = side > 0 ? on.YMax + gap - its.YMin : on.YMin - gap - its.YMax;
                one.Placed = true;
                moved[i] = (one.X - all[i].X, one.Y - all[i].Y);
                all[i] = one;
            }
            // What the font has placed at a mark goes where that one goes.
            else if (one.On > 0 && moved[one.On] is var with && with != (0, 0))
            {
                (one.X, one.Y, moved[i]) = (one.X + with.X, one.Y + with.Y, with);
                all[i] = one;
            }
            if (box is not { } lies) continue;
            var here = At(lies, one);
            // Some fonts have a place for each mark on the letter and none for one mark over another, so that both lie on one spot.
            if (one is { Mark: true, On: 0 } && one.From == one.To && (LetterWithMarks.SideOf(characters[one.From]) != 0 || characters[one.From] is >= 0xE31 and <= 0xECE))
                for (int k = 1; k < i; k++)
                {
                    if (!all[k].Mark || !all[k].Placed || BoxOf(all[k].Glyph) is not { } its || At(its, all[k]) is var before && !LiesOn(here, before)) continue;
                    var root = BoxOf(all[0].Glyph) ?? before;
                    int up = here.YMin + here.YMax > root.YMin + root.YMax ? before.YMax + _unitsPerEm / 32 - here.YMin : before.YMin - _unitsPerEm / 32 - here.YMax;
                    one.Y += up;
                    moved[i].Y += up;
                    all[i] = one;
                    here = At(lies, one);
                }
            // A mark makes the letter higher and not wider.
            letter = letter is not { } so ? here : (so.XMin, Math.Min(so.YMin, here.YMin), so.XMax, Math.Max(so.YMax, here.YMax));
        }
        return every;

        static (int XMin, int YMin, int XMax, int YMax) At((int XMin, int YMin, int XMax, int YMax) box, MarkLookups.One one) =>
            (box.XMin + one.X, box.YMin + one.Y, box.XMax + one.X, box.YMax + one.Y);
        // Whether most of a mark lies on another one, and not beside it, as an acute accent does at the right of a circumflex.
        static bool LiesOn((int XMin, int YMin, int XMax, int YMax) a, (int XMin, int YMin, int XMax, int YMax) b) =>
            Math.Min(a.XMax, b.XMax) - Math.Max(a.XMin, b.XMin) > 0.8 * Math.Min(a.XMax - a.XMin, b.XMax - b.XMin) && Math.Min(a.YMax, b.YMax) - Math.Max(a.YMin, b.YMin) > 0.5 * Math.Min(a.YMax - a.YMin, b.YMax - b.YMin);
    }

    /// <summary>The character that a glyph is the font's own for, of those that a letter with marks can have; null where it is another form.</summary>
    private string? CharacterOf(int glyph, List<int> characters)
    {
        foreach (int c in characters) if (GlyphFor(c) == glyph) return char.ConvertFromUtf32(c);
        foreach (int c in LetterWithMarks.Parts) if (GlyphFor(c) == glyph) return char.ConvertFromUtf32(c);
        return null;
    }

    // The accents that have a width though they stand on their letter, as in fonts whose characters are all as wide as one another. Found when they are first asked for.
    private int[]? _wide;

    /// <summary>Whether a character is an accent that the font gives a width and that takes none.</summary>
    internal override bool TakesNoRoom(int codePoint)
    {
        _wide ??= [.. Enumerable.Range(0x300, 0x70).Where(c => LetterWithMarks.SideOf(c) != 0 && GlyphFor(c) is > 0 and var glyph && GlyphAdvanceUnits(glyph) > 0 && BoxOf(glyph) is not null)];
        return _wide.Length > 0 && Array.IndexOf(_wide, codePoint) >= 0;
    }
}
