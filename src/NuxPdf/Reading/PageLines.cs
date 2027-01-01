using System.Text;

namespace NuxPdf.Reading;

/// <summary>Puts the letters of a page into words and lines, in the order in which they are read.</summary>
internal static class PageLines
{
    // All in shares of the font size. A gap that is wider ends a word; the space between two words is a quarter in most fonts and gets as narrow as a seventh in a tight line. Tried from 0.08 to 0.2: up to 0.12 hardly differs, and 0.17 loses words.
    private const double WordGap = 0.1;
    private const double Apart = 1.0, SameLine = 0.25;
    // How far beneath a text another one is a line of its own. What is raised and what is lowered at the same letter are nearer to each other.
    private const double LineBeneath = 0.97;
    // How many letters a line of running text has at least, for text beside text to be columns and not the cells of a table.
    private const int RunningText = 18;

    // Letters that follow one another on one baseline, along (U) and across (V) the direction they run in.
    private sealed class Chunk
    {
        public required List<ShownLetter> Of;
        // Its letters are those of the list from one place on.
        public int From, Letters;
        public double U0, U1, V, Size;
        // For text that is drawn twice: the one before with the same letters, or -1.
        public int Before = -1;
        // Where chunks were put together: all that there were, without the spaces around each, and which of them this one has.
        public (int From, int Letters)[]? Pieces;
        public int FirstPiece, LastPiece;
        public IEnumerable<ShownLetter> All()
        {
            if (Pieces is null) { for (int i = From; i < From + Letters; i++) yield return Of[i]; }
            else for (int p = FirstPiece; p <= LastPiece; p++) for (int i = Pieces[p].From; i < Pieces[p].From + Pieces[p].Letters; i++) yield return Of[i];
        }
        public int Mark, Order, Count;
        // The first of those that are one piece of a line but for being raised, such as a price with raised cents and what follows it, by its number.
        public int Run;
        // For such a piece as a whole: all of them.
        public List<Chunk>? Parts;
        // How many of its characters the tags have no part in.
        public int Beside;
        public bool IsRight;
        // How many more of its letters run from right to left than from left to right.
        public int Lean;
        public bool IsMostlyRight => Lean > 0;
        // Whether it has marks alone, such as the points of Hebrew.
        public bool IsMarks;
    }

    private sealed class Line
    {
        public List<Chunk> Chunks { get; private set; } = [];
        // The fewer to the more, so that none is moved over and over.
        public void Take(Line other)
        {
            var (few, many) = other.Chunks.Count > Chunks.Count ? (Chunks, other.Chunks) : (other.Chunks, Chunks);
            many.AddRange(few);
            Chunks = many;
            IsRight |= other.IsRight;
            (_high, _low) = (Math.Min(_high, other._high), Math.Max(_low, other._low));
        }
        public double U0 = double.MaxValue, U1 = double.MinValue, V, Size;
        // The highest and the lowest of the baselines of its letters.
        private double _high = double.MaxValue, _low = double.MinValue;
        // Whether it has letters that run from right to left.
        public bool IsRight;
        public void Add(Chunk one)
        {
            Chunks.Add(one);
            IsRight |= one.IsRight;
            // The baseline is that of the largest letters.
            if (one.Size > Size * 1.01) (V, Size) = (one.V, one.Size);
            (U0, U1) = (Math.Min(U0, one.U0), Math.Max(U1, one.U1));
            if (!one.IsMarks) (_high, _low) = (Math.Min(_high, one.V), Math.Max(_low, one.V));
        }
        // Whether one text of the two stands right beneath another, as lines of a text do: a large word beside both does not make one line of them.
        public bool HasBeneath(Line other, ReadingWork work)
        {
            var (few, many) = other.Chunks.Count > Chunks.Count ? (this, other) : (other, this);
            work.Take(few.Chunks.Count);
            return few.Chunks.Exists(one => many.HasBeneath(one, work));
        }
        public bool HasBeneath(Chunk one, ReadingWork work)
        {
            if (one.IsMarks || Math.Max(one.V - _high, _low - one.V) < one.Size * LineBeneath) return false;
            work.Take(Chunks.Count);
            return Chunks.Exists(its => !its.IsMarks && Math.Abs(its.V - one.V) >= Math.Max(its.Size, one.Size) * LineBeneath && Math.Min(its.U1, one.U1) - Math.Max(its.U0, one.U0) > Math.Min(its.Size, one.Size) * 0.1);
        }
    }

    public static List<PdfTextLine> Of(List<ShownLetter> letters, Dictionary<int, int>? tagOrder, bool isRight, ReadingWork work)
    {
        // What follows goes through the letters several times.
        work.Take(10L * letters.Count);
        var turns = new Dictionary<int, List<ShownLetter>>();
        int before = 0;
        static int TurnOf(in ShownLetter one, int before)
        {
            double dx = one.EndX - one.X, dy = one.EndY - one.Y;
            return Math.Abs(dx) + Math.Abs(dy) > 1e-6 ? Turn(dx, dy) : before;
        }
        // Nearly always all of it runs one way, and then the list need not be copied.
        int only = letters.Count == 0 ? 0 : TurnOf(letters[0], 0);
        before = only;
        if (letters.TrueForAll(one => TurnOf(one, only) == only)) turns[only] = letters;
        else foreach (var one in letters)
        {
            before = TurnOf(one, before);
            if (!turns.TryGetValue(before, out var list)) turns[before] = list = [];
            list.Add(one);
        }
        var lines = new List<PdfTextLine>();
        // The way most of the text runs comes first.
        foreach (var (turn, its) in turns.OrderByDescending(one => one.Value.Count))
        {
            double cos = Math.Cos(turn * Math.PI / 180), sin = Math.Sin(turn * Math.PI / 180);
            var chunks = Chunks(its, cos, sin);
            FindRuns(chunks, cos, sin);
            foreach (var line in InOrder(chunks, tagOrder, isRight, work))
                if (Read(line, cos, sin, tagOrder, isRight, work) is { } read) lines.Add(read);
        }
        return lines;
    }

    private static int Turn(double dx, double dy)
    {
        double degrees = Math.Atan2(dy, dx) * 180 / Math.PI, quarter = Math.Round(degrees / 90) * 90;
        int turn = (int)(Math.Abs(degrees - quarter) < 2 ? quarter : Math.Round(degrees));
        return (turn + 360) % 360;
    }

    private static List<Chunk> Chunks(List<ShownLetter> letters, double cos, double sin)
    {
        var all = new List<Chunk>();
        // Where the last text with the same letters is, by a number made of them.
        var known = new Dictionary<int, int>();
        int start = 0;
        double nextU = 0, v = 0, size = 0;
        int mark = -1;
        void Close(int end)
        {
            int first = start, last = end - 1;
            while (first <= last && string.IsNullOrWhiteSpace(letters[first].Text)) first++;
            while (last >= first && string.IsNullOrWhiteSpace(letters[last].Text)) last--;
            if (first > last) return;
            double u0 = double.MaxValue, u1 = double.MinValue;
            int count = 0, beside = 0, lean = 0;
            bool right = false, marks = true;
            var hash = new HashCode();
            for (int i = first; i <= last; i++)
            {
                var one = letters[i];
                double a = one.X * cos + one.Y * sin, b = one.EndX * cos + one.EndY * sin;
                (u0, u1) = (Math.Min(u0, Math.Min(a, b)), Math.Max(u1, Math.Max(a, b)));
                count += one.Text.Length;
                if (one.IsBeside) beside += one.Text.Length;
                if (IsRightToLeft(one)) (right, lean) = (true, lean + 1);
                else if (one.Text.Length > 0 && char.IsLetter(one.Text, 0)) lean--;
                marks &= IsMark(one.Text);
                hash.Add(one.Text);
            }
            var chunk = new Chunk { Of = letters, From = first, Letters = last - first + 1, U0 = u0, U1 = u1, V = v, Size = size, Mark = mark, Order = letters[first].Order, Count = count, Beside = beside, IsRight = right, Lean = lean, IsMarks = marks };
            // Bold text and shadows that are made by drawing the same twice, a little beside.
            int key = hash.ToHashCode();
            if (known.TryGetValue(key, out int same))
            {
                chunk.Before = same;
                for (int tries = 0; same >= 0 && tries < 50; tries++, same = all[same].Before)
                    if (Math.Abs(all[same].U0 - u0) < size * 0.2 && Math.Abs(all[same].V - v) < size * 0.2 && SameText(all[same], chunk)) return;
            }
            known[key] = all.Count;
            all.Add(chunk);
        }
        for (int i = 0; i < letters.Count; i++)
        {
            var one = letters[i];
            double u = one.X * cos + one.Y * sin, across = one.Y * cos - one.X * sin, gap = u - nextU, em = Math.Max(one.Size, size);
            if (i > start && (one.Mark != mark || Math.Abs(across - v) > em * 0.05 || Math.Abs(one.Size - size) > em * 0.1 || gap > em * Apart || gap < em * -0.3)) { Close(i); start = i; }
            if (i == start) (v, size, mark) = (across, one.Size, one.Mark);
            nextU = one.NextX * cos + one.NextY * sin;
        }
        if (start < letters.Count) Close(letters.Count);
        return all.Exists(one => one.IsRight) ? Joined(all) : all;
    }

    // Hebrew is drawn in pieces that go back to the left, or from the left in pieces of one style, with the points of the letters in between. What touches is one text:
    // or a line over the whole page would seem to have room for the space between two columns.
    private static List<Chunk> Joined(List<Chunk> chunks)
    {
        var all = new List<Chunk>(chunks.Count);
        var pieces = chunks.Select(one => (one.From, one.Letters)).ToArray();
        for (int i = 0; i < chunks.Count; i++)
        {
            (chunks[i].Pieces, chunks[i].FirstPiece, chunks[i].LastPiece) = (pieces, i, i);
            all.Add(chunks[i]);
            // The first part of a word can be too far from the word before it, and touches it with its last part.
            while (all.Count > 1 && Joins(all[^2], all[^1])) all.RemoveAt(all.Count - 1);
        }
        return all;
    }

    // Adds a chunk to the one that the file draws before it, where they touch.
    private static bool Joins(Chunk last, Chunk one)
    {
        if (last.Mark != one.Mark || !(last.IsRight || one.IsRight)) return false;
        bool marks = one.IsMarks || last.IsMarks;
        double em = Math.Max(one.Size, last.Size), across = Math.Abs(one.V - last.V), gap = Math.Max(one.U0 - last.U1, last.U0 - one.U1);
        if (Math.Abs(one.Size - last.Size) > em * 0.1 || across > em * (marks ? 1 : 0.05) || gap > em * (marks ? 0.3 : Apart) || !FollowsWithSpaces(last, one)) return false;
        // The baseline is that of the letters.
        if (last.IsMarks) (last.V, last.Size) = (one.V, one.Size);
        last.LastPiece = one.LastPiece;
        last.Letters = one.From + one.Letters - last.From;
        (last.U0, last.U1) = (Math.Min(last.U0, one.U0), Math.Max(last.U1, one.U1));
        (last.Order, last.Count, last.Beside) = (Math.Min(last.Order, one.Order), last.Count + one.Count, last.Beside + one.Beside);
        (last.IsRight, last.Lean, last.IsMarks) = (true, last.Lean + one.Lean, last.IsMarks && one.IsMarks);
        return true;
    }

    // Whether nothing but spaces was left out between the two, as text that is drawn twice is.
    private static bool FollowsWithSpaces(Chunk one, Chunk next)
    {
        if (next.From - one.From - one.Letters > 100) return false;
        for (int i = one.From + one.Letters; i < next.From; i++) if (!string.IsNullOrWhiteSpace(one.Of[i].Text)) return false;
        return true;
    }

    // What is raised or lowered belongs to the text that it touches, and so does what goes on behind it on the same line.
    private static void FindRuns(List<Chunk> chunks, double cos, double sin)
    {
        Chunk? text = null;
        // Where lines of text begin, in half points, and how many.
        var starts = chunks.Where(one => one.Count >= 10).CountBy(one => (int)Math.Round(one.U0 * 2)).ToDictionary();
        for (int i = 0; i < chunks.Count; i++)
        {
            var one = chunks[i];
            one.Run = i;
            if (i == 0) { text = one; continue; }
            var last = chunks[i - 1];
            double gap = one.U0 - last.U1;
            if (IsRaisedAt(one, text!, gap)) one.Run = last.Run;
            else
            {
                bool goesOn = last != text && Math.Abs(one.V - text!.V) <= text.Size * 0.05 && Math.Abs(one.Size - text.Size) <= text.Size * 0.1 && gap > text.Size * -0.3
                    && gap < text.Size * Apart && !IsOfNextColumn(chunks, i, starts, cos, sin);
                if (goesOn || last == text && IsRaisedAt(last, one, gap)) one.Run = last.Run;
                text = one;
            }
        }
    }

    // Whether this is a price of its own in the next column, not the next word: raised figures follow it, and it stands far off, or where lines of text begin.
    private static bool IsOfNextColumn(List<Chunk> chunks, int at, Dictionary<int, int> starts, double cos, double sin)
    {
        Chunk last = chunks[at - 1], one = chunks[at];
        if (at + 1 == chunks.Count || !IsRaisedAt(chunks[at + 1], one, chunks[at + 1].U0 - one.U1)) return false;
        double gap = one.U0 - last.U1;
        if (one.From > last.From + last.Letters && FollowsWithSpaces(last, one))
        {
            // Behind a space that the file draws, the same text goes on, also where the line is filled up to its end.
            var space = one.Of[one.From - 1];
            return one.U0 - space.NextX * cos - space.NextY * sin > one.Size * 0.6;
        }
        if (gap > one.Size * 0.6) return true;
        int start = (int)Math.Round(one.U0 * 2);
        return gap > one.Size * WordGap && starts.GetValueOrDefault(start - 1) + starts.GetValueOrDefault(start) + starts.GetValueOrDefault(start + 1) >= 2;
    }

    // Figures, or a letter or two as in 5th. Small text beside a large one is a text of its own.
    private static bool IsRaisedAt(Chunk one, Chunk text, double gap)
    {
        if (one.Count > 5) return false;
        for (int i = one.From; i < one.From + one.Letters; i++)
            foreach (char c in one.Of[i].Text) if (!char.IsAsciiDigit(c) && !(one.Count <= 2 && char.IsLetter(c)) && c != ',') return false;
        double middle = one.V - one.Size * 0.35;
        return one.Size < text.Size * 0.85 && Math.Abs(gap) < text.Size * 0.3 && middle > text.V - text.Size * 0.95 && middle < text.V + text.Size * 0.2;
    }

    private static int Pieces(List<Chunk> all, int from, int to)
    {
        int count = 0;
        for (int i = from; i < to && count < 6; i++) count += all[i].Parts?.Count ?? 1;
        return count;
    }

    // Each run as one piece, with the place and size of its largest text. The same list where nothing is raised.
    private static List<Chunk> Runs(List<Chunk> chunks)
    {
        var parts = new Dictionary<int, List<Chunk>>(chunks.Count);
        foreach (var one in chunks)
            if (parts.TryGetValue(one.Run, out var its)) its.Add(one);
            else parts[one.Run] = [one];
        if (parts.Count == chunks.Count) return chunks;
        var runs = new List<Chunk>(parts.Count);
        foreach (var its in parts.Values)
        {
            if (its.Count == 1) { runs.Add(its[0]); continue; }
            var text = its.MaxBy(one => one.Size)!;
            runs.Add(new Chunk
            {
                Of = text.Of, From = its.Min(one => one.From), Letters = its.Sum(one => one.Letters), Count = its.Sum(one => one.Count), Order = its.Min(one => one.Order),
                U0 = its.Min(one => one.U0), U1 = its.Max(one => one.U1), V = text.V, Size = text.Size, Mark = text.Mark, Parts = its, IsRight = its.Exists(one => one.IsRight), Lean = its.Sum(one => one.Lean),
            });
        }
        return runs;
    }

    private static bool SameText(Chunk one, Chunk other)
    {
        if (one.Letters != other.Letters || one.Count != other.Count) return false;
        for (int i = 0; i < one.Letters; i++) if (one.Of[one.From + i].Text != other.Of[other.From + i].Text) return false;
        return true;
    }

    private static bool OnOneLine(Chunk one, Line line)
    {
        if (Math.Abs(one.V - line.V) <= SameLine * Math.Min(one.Size, line.Size)) return true;
        // Raised or lowered, and right beside it.
        double gap = Math.Max(one.U0 - line.U1, line.U0 - one.U1), large = Math.Max(one.Size, line.Size);
        if (gap > large * 0.4 || gap < large * -0.3 && !(one.U0 >= line.U0 && one.U1 <= line.U1)) return false;
        var (v, size, small, its) = one.Size > line.Size ? (one.V, one.Size, line.V, line.Size) : (line.V, line.Size, one.V, one.Size);
        double middle = small - its * 0.35;
        return its < size * 0.85 && middle > v - size * 0.95 && middle < v + size * 0.2;
    }

    private static List<Line> InOrder(List<Chunk> chunks, Dictionary<int, int>? tagOrder, bool isRight, ReadingWork work)
    {
        var lines = new List<Line>();
        // A page can have spaces only.
        if (chunks.Count == 0) return lines;
        // Tags that leave out most of what they should have tell little. Headers, footers and what form fields show are not among them in any file, and can be more than the rest of a short page.
        int inTags = tagOrder is null ? 0 : chunks.Sum(one => tagOrder.ContainsKey(one.Mark) ? one.Count : 0);
        int missing = tagOrder is null ? 0 : chunks.Sum(one => tagOrder.ContainsKey(one.Mark) ? 0 : one.Count - one.Beside);
        if (tagOrder is null || inTags == 0 || inTags < missing) { Region(chunks, lines, 0, isRight, work); return lines; }
        var tagged = chunks.Where(one => tagOrder.ContainsKey(one.Mark)).OrderBy(one => tagOrder[one.Mark]).ThenBy(one => one.Order);
        // A page in a script from right to left has lines of numbers alone, which run so too: a row of a table. Elsewhere on a page with such letters, what follows stands close.
        int fromRight = chunks.Sum(one => one.IsRight ? one.Count : 0);
        bool any = isRight || fromRight > 0, mostly = isRight || fromRight * 2 > chunks.Sum(one => one.Count);
        bool Follows(Chunk one, Line last) => one.U0 >= last.U1 - one.Size * 0.5 || any && (one.IsRight || last.IsRight || mostly || one.U1 >= last.U0 - one.Size);
        foreach (var one in tagged)
        {
            if (lines.Count == 0 || lines[^1] is var last && !(OnOneLine(one, last) && Follows(one, last))) lines.Add(new());
            lines[^1].Add(one);
        }
        var others = new List<Line>();
        Region(chunks.Where(one => !tagOrder.ContainsKey(one.Mark)).ToList(), others, 0, isRight, work);
        // Each is looked for among all lines, which a real page has a few hundred of.
        if ((long)others.Count * (lines.Count + others.Count) > 20_000_000) { lines.AddRange(others); return lines; }
        work.Take((long)others.Count * (lines.Count + others.Count));
        double lowest = lines.Max(line => line.V);
        // What comes before the first line, and after each. These have their order already, columns too, so that they are compared with the lines of the tags only.
        var after = new List<Line>?[lines.Count + 1];
        int place = -1;
        foreach (var other in others)
        {
            // What a form field shows belongs to the words before it.
            var beside = lines.Where(line => line.U1 <= other.U0 + other.Size * 0.5 && Math.Abs(line.V - other.V) <= SameLine * Math.Min(line.Size, other.Size)).MaxBy(line => line.U1);
            if (beside is not null && other.U0 - beside.U1 < 10 * other.Size) { other.Chunks.ForEach(beside.Add); continue; }
            // What stands in a gap of a line belongs to it: the dots between a heading and its page in a table of contents, which are decoration.
            var around = lines.Find(line => line.U0 <= other.U0 && line.U1 >= other.U1 && Math.Abs(line.V - other.V) <= SameLine * Math.Min(line.Size, other.Size) && HasRoom(line, other, work));
            if (around is not null) { other.Chunks.ForEach(around.Add); continue; }
            int above = other.V > lowest ? lines.Count - 1 : lines.FindLastIndex(line => line.V <= other.V && line.U0 < other.U1 && line.U1 > other.U0);
            // Beneath nothing: with the one before it, such as the left one of two columns.
            if (above < 0) above = place;
            place = above;
            (after[above + 1] ??= []).Add(other);
        }
        var all = new List<Line>(lines.Count + others.Count);
        for (int i = 0; i < after.Length; i++)
        {
            if (i > 0) all.Add(lines[i - 1]);
            if (after[i] is { } its) all.AddRange(its);
        }
        return all;
    }

    // Whether all of the other text stands in gaps of the line.
    private static bool HasRoom(Line line, Line other, ReadingWork work)
    {
        if (line.Chunks.Count > 200 || other.Chunks.Count > 200) return false;
        work.Take(line.Chunks.Count * other.Chunks.Count);
        return !line.Chunks.Exists(one => other.Chunks.Exists(its => Math.Min(one.U1, its.U1) - Math.Max(one.U0, its.U0) > 0.1 * other.Size));
    }

    private static void Region(List<Chunk> chunks, List<Line> to, int depth, bool isRight, ReadingWork work)
    {
        work.Take((chunks.Count <= 10_000 ? 400L : 40L) * chunks.Count);
        if (chunks.Count is >= 6 and <= 10_000 && depth < 20 && WholeColumns(chunks, isRight) is { } found)
        {
            foreach (var part in found) if (part.Count > 0) Region(part, to, depth + 1, isRight, work);
            return;
        }
        int first = to.Count;
        foreach (var one in chunks.OrderBy(one => one.V).ThenBy(one => one.U0))
        {
            Line? its = null;
            for (int i = to.Count - 1, seen = 0; i >= first && seen < 200; i--, seen++)
            {
                if (!OnOneLine(one, to[i]) || (its is null ? to[i].HasBeneath(one, work) : its.HasBeneath(to[i], work))) continue;
                if (its is null) { its = to[i]; its.Add(one); }
                else { its.Take(to[i]); (its.U0, its.U1) = (Math.Min(its.U0, to[i].U0), Math.Max(its.U1, to[i].U1)); to.RemoveAt(i); }
            }
            if (its is null) { to.Add(its = new()); its.Add(one); }
        }
    }

    // Raised figures break the lines of a text into pieces, and the spaces between those can look like the space between two columns, or hide it.
    // So what tears a price from its cents is no answer: then each is one piece with what it touches.
    private static List<Chunk>[]? WholeColumns(List<Chunk> chunks, bool isRight)
    {
        if (Columns(chunks, isRight) is not { } found) return null;
        var of = new Dictionary<int, int>();
        bool isTorn = false;
        for (int i = 0; i < found.Length && !isTorn; i++)
            foreach (var one in found[i])
                if (!of.TryAdd(one.Run, i) && of[one.Run] != i) { isTorn = true; break; }
        if (!isTorn) return found;
        return Columns(Runs(chunks), isRight) is { } whole ? Array.ConvertAll(whole, part => part.SelectMany(one => one.Parts ?? [one]).ToList()) : null;
    }

    // What is above two columns of running text, the left one, the right one and what is beneath them. Null when there are none. The right one comes first in Hebrew, where the file has it first too.
    private static List<Chunk>[]? Columns(List<Chunk> chunks, bool isRight)
    {
        var down = chunks.OrderBy(one => one.V).ThenBy(one => one.U0).ToList();
        // Where the space between two texts that stand beside each other lies, most often first: columns can be centered, or aligned to the right.
        var places = new Dictionary<int, (int Count, double Edge)>();
        for (int i = 0; i < down.Count; i++)
            for (int k = i + 1; k < Math.Min(down.Count, i + 12) && down[k].V - down[i].V < down[i].Size; k++)
            {
                var (one, other) = down[i].U0 < down[k].U0 ? (down[i], down[k]) : (down[k], down[i]);
                if (other.U0 - one.U1 < Math.Min(one.Size, other.Size) * 0.7) continue;
                double middle = (one.U1 + other.U0) / 2;
                int place = (int)Math.Round(middle / 4);
                places[place] = (places.GetValueOrDefault(place).Count + 1, middle);
            }
        var edges = places.Values.OrderByDescending(one => one.Count).Take(16).Select(one => one.Edge).ToList();
        (int From, int To, double Edge, int Letters) best = default;
        foreach (double edge in edges)
        {
            int from = 0;
            for (int i = 0; i <= down.Count; i++)
            {
                if (i < down.Count && !(down[i].U0 < edge && down[i].U1 > edge)) continue;
                int to = i;
                if (i < down.Count) while (to > from && GoesOn(down[to - 1], down[to])) to--;
                if (Pieces(down, from, to) >= 6)
                {
                    var (first, last, count) = Block(down, from, WithoutRows(down, from, to, edge), edge);
                    if (count > best.Letters) best = (first, last, edge, count);
                }
                from = i + 1;
                while (from < down.Count && GoesOn(down[from - 1], down[from])) from++;
            }
        }
        if (best.Letters == 0) return null;
        var run = down.GetRange(best.From, best.To - best.From);
        var parts = new List<List<Chunk>> { down[..best.From] };
        // Two texts in columns, one beneath the other: the file has the right column of the first before the left one of the second.
        var written = run.OrderBy(one => one.Order).ToList();
        var lowest = new double[written.Count + 1];
        lowest[^1] = double.MaxValue;
        for (int i = written.Count - 1; i >= 0; i--) lowest[i] = Math.Min(lowest[i + 1], written[i].V);
        double deepest = double.MinValue;
        // Hebrew in a document that runs from the left has its first column at the left, and which way that is, only the order in the file says.
        bool fromRight = (isRight || run.Sum(one => one.Lean) > 0) && written[0].U0 >= best.Edge;
        bool IsFirst(Chunk one) => one.U0 < best.Edge != fromRight;
        int start = 0;
        for (int i = 0; i <= written.Count; i++)
        {
            if (i == written.Count || i > start && IsFirst(written[i]) && !IsFirst(written[i - 1]) && lowest[i] > deepest)
            {
                var part = written.GetRange(start, i - start);
                parts.Add(part.Where(IsFirst).ToList());
                parts.Add(part.Where(one => !IsFirst(one)).ToList());
                start = i;
            }
            if (i < written.Count) deepest = Math.Max(deepest, written[i].V);
        }
        parts.Add(down[best.To..]);
        return [.. parts];
    }

    // The part of a stretch that is in two columns. A table beneath them can leave the same space free, and a table is written row by
    // row: so it is two pieces of text that the file has one after the other, one on each side.
    private static (int From, int To, int Letters) Block(List<Chunk> down, int from, int to, double edge)
    {
        int whole = AreColumns(down, from, to, edge, 2);
        if (whole > 0) return (from, to, whole);
        (int From, int To, int Letters) best = default;
        var written = down.GetRange(from, to - from).OrderBy(one => one.Order).ToList();
        int before = -1, start = 0;
        for (int i = 1; i <= written.Count; i++)
        {
            if (i < written.Count && written[i].U0 < edge == written[start].U0 < edge) continue;
            if (before >= 0 && Pieces(written, before, i) >= 6)
            {
                double high = double.MaxValue, low = double.MinValue;
                for (int k = before; k < i; k++) (high, low) = (Math.Min(high, written[k].V), Math.Max(low, written[k].V));
                int first = from, last = to;
                while (down[first].V < high) first++;
                while (down[last - 1].V > low) last--;
                if (last - first > best.To - best.From && AreColumns(down, first, last, edge, 2 + (last - first) / 20) is > 0 and int letters && letters > best.Letters) best = (first, last, letters);
            }
            (before, start) = (start, i);
        }
        return best.Letters > 0 ? best : AreColumns(down, from, to, edge, 2 + (to - from) / 10) is > 0 and int count ? (from, to, count) : default;
    }

    // A Hebrew line over both columns in which the style changes, and whose spaces are wide, is one line all the same.
    private static bool GoesOn(Chunk one, Chunk next) => one.IsMostlyRight && next.IsMostlyRight
        && Math.Abs(one.V - next.V) <= SameLine * Math.Min(one.Size, next.Size) && next.U0 >= one.U0 && next.U0 - one.U1 < Apart * 1.5 * Math.Max(one.Size, next.Size);

    // Where a stretch ends without the rows at its end that the file has as rows, one piece right after the other: the first ones of a table beneath the columns.
    private static int WithoutRows(List<Chunk> down, int from, int to, double edge)
    {
        while (to - from > 6)
        {
            Chunk one = down[to - 2], other = down[to - 1];
            bool isRow = one.U0 < edge != other.U0 < edge && Math.Abs(one.V - other.V) <= SameLine * Math.Min(one.Size, other.Size) && Math.Abs(one.Order - other.Order) <= Math.Max(one.Letters, other.Letters) + 2;
            if (!isRow) break;
            to -= 2;
        }
        return to;
    }

    private static int AreColumns(List<Chunk> down, int from, int to, double edge, int mostChanges)
    {
        int left = 0, right = 0, leftRows = 0, rightRows = 0;
        double leftV = double.MinValue, rightV = double.MinValue, leftFrom = double.MaxValue, rightFrom = double.MaxValue;
        for (int i = from; i < to; i++)
        {
            var one = down[i];
            if (one.U0 < edge) { left += one.Count; if (one.V - leftV > one.Size * 0.5) leftRows++; leftV = one.V; leftFrom = Math.Min(leftFrom, one.V); }
            else { right += one.Count; if (one.V - rightV > one.Size * 0.5) rightRows++; rightV = one.V; rightFrom = Math.Min(rightFrom, one.V); }
        }
        // With raised figures in it two lines are enough, where the file has all of one side before the other.
        bool isShort = leftRows < 3 || rightRows < 3;
        if (isShort && (leftRows < 2 || rightRows < 2 || down.FindIndex(from, to - from, one => one.Parts is not null) < 0) || left < leftRows * RunningText || right < rightRows * RunningText) return 0;
        if (Math.Min(leftV, rightV) - Math.Max(leftFrom, rightFrom) < 0.4 * Math.Min(leftV - leftFrom, rightV - rightFrom)) return 0;
        // A table is written row by row, and columns one after the other.
        int changes = 0;
        bool? before = null;
        foreach (var one in down.GetRange(from, to - from).OrderBy(one => one.Order))
        {
            bool side = one.U0 < edge;
            if (before is { } was && was != side) changes++;
            before = side;
        }
        return changes <= (isShort ? 1 : mostChanges) ? left + right : 0;
    }

    private static bool IsRightToLeft(ShownLetter one) => one.Text.Length > 0 && one.Text[0] >= '\u0590' && PdfDocument.IsRightToLeft(char.IsSurrogatePair(one.Text, 0) ? char.ConvertToUtf32(one.Text[0], one.Text[1]) : one.Text[0]);

    // Whether numbers without a letter are read from the right in a document that is: a row of a table, whose cells stand apart, or where the file says so.
    // Numbers with a space between them can be one, such as that of a telephone, and stay as they stand.
    private static bool AreFromTheRight(List<ShownLetter> letters, Func<double, double, double> along)
    {
        bool apart = false;
        double end = double.MaxValue;
        foreach (var one in letters)
        {
            if (string.IsNullOrWhiteSpace(one.Text)) { apart |= one.IsReversed; continue; }
            if (char.IsLetter(one.Text, 0)) return false;
            apart |= one.IsReversed || along(one.X, one.Y) - end > one.Size;
            end = along(one.EndX, one.EndY);
        }
        return apart;
    }

    // Whether the tags have what stands at the right before what stands at the left: a row of a table that runs from right to left, whatever its cells say.
    private static bool GoesBack(Line line, Dictionary<int, int>? tagOrder)
    {
        int before = -1;
        if (tagOrder is not null)
            foreach (var one in line.Chunks.OrderBy(one => one.U0))
            {
                if (!tagOrder.TryGetValue(one.Mark, out int tag)) continue;
                if (tag < before) return true;
                before = tag;
            }
        return false;
    }

    private static readonly Dictionary<char, char> Accents = new()
    {
        ['´'] = '\u0301', ['`'] = '\u0300', ['ˆ'] = '\u0302', ['^'] = '\u0302', ['¨'] = '\u0308', ['˜'] = '\u0303', ['~'] = '\u0303', ['˚'] = '\u030A', ['¸'] = '\u0327', ['ˇ'] = '\u030C', ['˘'] = '\u0306',
        ['¯'] = '\u0304', ['˛'] = '\u0328', ['˙'] = '\u0307', ['˝'] = '\u030B',
    };

    private static PdfTextLine? Read(Line line, double cos, double sin, Dictionary<int, int>? tagOrder, bool isRight, ReadingWork work)
    {
        double U(double x, double y) => x * cos + y * sin;
        var letters = line.Chunks.OrderBy(one => one.U0).ThenBy(one => one.V).SelectMany(one => one.All()).ToList();
        bool backwards = letters.Exists(IsRightToLeft) || isRight && (GoesBack(line, tagOrder) || AreFromTheRight(letters, U));
        if (backwards) letters = RightToLeftLine.WithMarks(letters.OrderBy(one => U(one.X, one.Y)).ToList(), U);

        // An accent that is drawn over its letter. What is kept moves to the front, so that a line of accents takes no longer than one of letters.
        int kept = 0;
        for (int i = 0; i < letters.Count; i++)
        {
            var accent = letters[i];
            bool isOver = false;
            if (accent.Text is { Length: 1 } text && Accents.TryGetValue(text[0], out char mark))
            {
                double middle = (U(accent.X, accent.Y) + U(accent.EndX, accent.EndY)) / 2;
                foreach (int beside in (ReadOnlySpan<int>)[i + 1, kept - 1])
                {
                    if (beside < 0 || beside >= letters.Count || letters[beside] is not { Text.Length: 1 } letter || !char.IsLetter(letter.Text[0]) || U(letter.X, letter.Y) > middle || U(letter.EndX, letter.EndY) < middle) continue;
                    letter.Text = ((letter.Text[0] == 'ı' ? "i" : letter.Text) + mark).Normalize(NormalizationForm.FormC);
                    letter.Area = Around(letter.Area, accent.Area);
                    letters[beside] = letter;
                    isOver = true;
                    break;
                }
            }
            if (!isOver) letters[kept++] = accent;
        }
        letters.RemoveRange(kept, letters.Count - kept);

        var words = new List<PdfWord>();
        var text2 = new StringBuilder();
        var starts = new List<int>();
        var areas = new List<PdfRect>();
        // For a line with letters from right to left.
        var turned = new List<List<RightToLeftLine.Unit>>();
        var units = new List<RightToLeftLine.Unit>();
        // The numbers of notes among them, each behind the number it stands at.
        var notes = new HashSet<int>();
        bool isNote = false;
        void Close()
        {
            if (units.Count > 0) { if (isNote) notes.Add(turned.Count); turned.Add(units); units = []; }
            else if (text2.Length > 0) words.Add(new PdfWord(text2.ToString(), [.. starts], [.. areas]));
            isNote = false;
            text2.Clear(); starts.Clear(); areas.Clear();
        }
        void Add(string text, in ShownLetter one)
        {
            starts.Add(text2.Length);
            text2.Append(text);
            areas.Add(one.Area);
            if (backwards) units.Add(new(Whole(text), one.Area, one.Order, tagOrder is not null && tagOrder.TryGetValue(one.Mark, out int tag) ? tag : -1));
        }
        double nextU = 0, size = 0, before = 0;
        for (int k = 0; k < letters.Count; k++)
        {
            var one = letters[k];
            double gap = U(one.X, one.Y) - nextU;
            // Between letters of two sizes the smaller one has the narrower space.
            if (text2.Length > 0 && gap > WordGap * (size == 0 ? one.Size : Math.Min(size, one.Size)) && !IsMark(one.Text)) Close();
            // The number of a note at a figure is not one more digit of it: 1,204 with note 1 is not 1,2041, and 10% not 10%1.
            else if (text2.Length > 0 && one.Text.Length > 0)
            {
                double across = one.Y * cos - one.X * sin;
                double step = Math.Abs(across - before) / Math.Max(size, one.Size);
                // Two texts beside a large word, one lower than the other. A number does not go on above or beneath itself, also where the lines are very close: 100 above 250 is not 100250.
                if (step >= LineBeneath && !IsMark(one.Text) || step >= 0.5 && gap < -0.3 * size && EndsInANumber(text2) && CanBegin(one.Text[0])) Close();
                else if (char.IsDigit(one.Text[0]) && one.Size < size * 0.85 && before - across > size * 0.15 && (EndsInANumber(text2) || EndsInAYear(text2) && (k + 1 == letters.Count || letters[k + 1].Text is not { Length: > 0 } next || !char.IsDigit(next[0])))) { Close(); isNote = true; }
                // And the number at the start of the note is no part of its first word.
                else if (size < one.Size * 0.85 && across - before > one.Size * 0.15 && (isNote ? char.IsLetterOrDigit(one.Text[0]) : CanBegin(one.Text[0])) && text2.Length <= 9 && int.TryParse(text2.ToString(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out _)) Close();
            }
            if (one.Text.Length == 0) { if (areas.Count > 0) areas[^1] = Around(areas[^1], one.Area); }
            else if (!HasSpace(one.Text)) { if (one.Text[0] != '\0') Add(one.Text, one); }
            else
            {
                // A letter that stands for several words, as a picture with a text of its own does.
                string[] parts = one.Text.Split((char[]?)null);
                for (int i = 0; i < parts.Length; i++)
                {
                    if (i > 0) Close();
                    string part = parts[i].Trim('\u200B');
                    if (part.Length > 0) Add(part, one);
                }
            }
            (nextU, size, before) = (U(one.NextX, one.NextY), one.Size, one.Y * cos - one.X * sin);
        }
        Close();
        if (turned.Count > 0) words = RightToLeftLine.Logical(turned, notes, isRight, work).ConvertAll(Word);
        if (words.Count == 0) return null;
        return new PdfTextLine(words);
    }

    // With what closes it: 10%, 42.50€, (5), 12? Raised figures behind a comma, a point, a hyphen or a stroke are more of the same number, as the cents of a price are.
    private static bool EndsInANumber(StringBuilder word)
    {
        int i = word.Length - 1;
        while (i >= 0 && (word[i] is '%' or '\u2030' or '?' or '!' || char.GetUnicodeCategory(word[i]) is System.Globalization.UnicodeCategory.CurrencySymbol or System.Globalization.UnicodeCategory.ClosePunctuation)) i--;
        return i >= 0 && char.IsDigit(word[i]);
    }

    // A year at the end of a sentence. No price has four figures from 1000 to 2199, a point and a single raised figure.
    private static bool EndsInAYear(StringBuilder word) => word.Length == 5 && word[4] == '.' && (word[0] == '1' || word[0] == '2' && word[1] is ('0' or '1')) && char.IsAsciiDigit(word[1]) && char.IsAsciiDigit(word[2]) && char.IsAsciiDigit(word[3]);

    // What the text of a note, or a figure behind its number, can begin with.
    private static bool CanBegin(char c) => char.IsLetterOrDigit(c) || c is '-' or '+' or '\u2212' || char.GetUnicodeCategory(c) is System.Globalization.UnicodeCategory.CurrencySymbol or System.Globalization.UnicodeCategory.OpenPunctuation or System.Globalization.UnicodeCategory.InitialQuotePunctuation;

    /// <summary>Letters and their accents as one character. Half of a character of two units, and what is no character (U+FFFE), which the map of a font can give, is not explained: it could not be normalized, or written to a file.</summary>
    internal static string Composed(string text)
    {
        text = Whole(text);
        return text.IsNormalized() ? text : text.Normalize();
    }

    internal static string Whole(string text)
    {
        char[]? changed = null;
        for (int i = 0; i < text.Length; i++)
        {
            if (!char.IsSurrogate(text[i]) && text[i] < '\uFFFE') continue;
            if (i + 1 < text.Length && char.IsSurrogatePair(text[i], text[i + 1])) i++;
            else (changed ??= text.ToCharArray())[i] = '\uFFFD';
        }
        return changed is null ? text : new string(changed);
    }

    // The same as what Find takes for white space, or a word could not be found by its own text.
    private static bool HasSpace(string text)
    {
        foreach (char c in text) if (char.IsWhiteSpace(c) || c == '\u200B') return true;
        return false;
    }

    /// <summary>Whether a character is of a script without spaces between words: Chinese, Japanese with its marks, Thai, Lao, Khmer or Burmese. Korean has spaces.</summary>
    internal static bool HasNoSpaces(string text, int at) => text[at] is >= '\u3000' and <= '\u30FF' or >= '\u31F0' and <= '\u31FF' or >= '\u3400' and <= '\u4DBF' or >= '\u4E00' and <= '\u9FFF' or >= '\uF900' and <= '\uFAFF' or >= '\uFF01' and <= '\uFF9F'
        or >= '\u0E01' and <= '\u0EFF' or >= '\u1000' and <= '\u109F' or >= '\u1780' and <= '\u17FF'
        || char.IsSurrogate(text[at]) && char.IsSurrogatePair(text, char.IsLowSurrogate(text[at]) ? Math.Max(0, at - 1) : at) && char.ConvertToUtf32(text, char.IsLowSurrogate(text[at]) ? at - 1 : at) is >= 0x20000 and <= 0x3FFFF;

    private static bool IsMark(string text) => text.Length > 0 && char.GetUnicodeCategory(text[0]) == System.Globalization.UnicodeCategory.NonSpacingMark;

    internal static PdfRect Around(PdfRect one, PdfRect other)
    {
        double x = Math.Min(one.X, other.X), y = Math.Min(one.Y, other.Y);
        return new PdfRect(x, y, Math.Max(one.Right, other.Right) - x, Math.Max(one.Bottom, other.Bottom) - y);
    }

    private static PdfWord Word(List<RightToLeftLine.Unit> units)
    {
        var text = new StringBuilder();
        var starts = new int[units.Count];
        for (int i = 0; i < starts.Length; i++) { starts[i] = text.Length; text.Append(units[i].Text); }
        return new PdfWord(text.ToString(), starts, [.. units.Select(one => one.Area)]);
    }
}
