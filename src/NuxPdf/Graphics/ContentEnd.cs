namespace NuxPdf;

/// <summary>
/// How the content of a page ends: what it leaves open, which would reach whatever is drawn after it, and where it
/// restores the graphics state more often than it saved it.
/// </summary>
/// <param name="Unclosed">How many saved graphics states (q) are not restored.</param>
/// <param name="Closing">
/// The operators that close everything else, in order, each with a space after it; empty for content that closes what
/// it opens. They end a string, an array, a dictionary or an inline image that the content breaks off in, marked
/// content (which a hidden layer is), a text object, and a path that is neither painted nor given up: such a path
/// would be painted, or clip, with the next one.
/// </param>
/// <param name="ExtraRestores">
/// Where each restore (Q) stands that has no saved state left, from the start of the content. Those that may
/// be data of an inline image are left out, with two exceptions that are not noticed: data that holds a complete
/// second image by chance (BI, ID and EI), and data in which a comment or a string begins that has the EI of the image
/// in it and ends after it.
/// </param>
/// <param name="BehindImage">
/// Which of these follow the end of an inline image with only white space between, in order. It can hold places that
/// are not among <paramref name="ExtraRestores"/> any more.
/// </param>
/// <param name="Doubtful">
/// How many restores stand where one viewer runs an operator and another does not: inside an array or a dictionary,
/// joined to a number, or behind an inline image whose end is not certain. As many saved states in front keep the one
/// that matters, and <paramref name="Unclosed"/> counts them. For every other such operator <paramref name="Closing"/> has what closes
/// it, which does nothing where there is nothing to close.
/// </param>
internal sealed record ContentEnd(int Unclosed, byte[] Closing, List<int> ExtraRestores, List<int> BehindImage, int Doubtful)
{
    /// <summary>
    /// Where each /Artifact stands that marks content as decoration, from the start of the content, behind the slash. Not
    /// one that may be data of an inline image, and not the second operand of BDC: that is a name in the resources, of a layer for one.
    /// </summary>
    public List<int> Artifacts { get; private init; } = [];

    /// <summary>
    /// Where each number of marked content (/MCID) stands: from its slash, and as far as the end of the number. It is one in the dictionary
    /// right before BDC or DP, and not in a dictionary within that. Not one that may be data of an inline image: see <see cref="NumbersInDoubt"/>.
    /// </summary>
    public List<(int From, int To)> Numbers { get; private init; } = [];

    /// <summary>Whether there are numbers, or what looks like them, that are not among the <see cref="Numbers"/>, as they may be data of an inline image.</summary>
    public bool NumbersInDoubt { get; private init; }

    /// <summary>Puts white space in the place of the <see cref="Numbers"/>, in as many bytes: every other place stays what it was.</summary>
    public void TakeNumbersOut(Span<byte> content)
    {
        foreach (var (from, to) in Numbers) content[from..to].Fill((byte)' ');
    }

    /// <summary>
    /// Whether what comes after the content is read as if it stood alone, apart from saved states: nothing but those is
    /// open, nothing is in doubt, no operand waits for its operator, and it does not end with an inline image.
    /// </summary>
    public bool Settled { get; private init; }

    /// <summary>
    /// Whether the content says something that makes a reader doubt where an inline image before it ends, in this content
    /// or in content that comes before it.
    /// </summary>
    public bool DoubtsImages { get; private init; }

    // What holds objects in the content. A dictionary, or that of an inline image, is odd between a key and its value:
    // one that breaks off there needs a value before it can end. What stands for a key and is no name is passed over.
    private const byte Array = 0, Dictionary = 2, Image = 4, Odd = 1;

    // What each byte is, looked up as every byte of the content is asked for: white space, a delimiter or neither (0).
    private const byte White = 1, Delimiter = 2;
    private static readonly byte[] Kinds = [.. Enumerable.Range(0, 256).Select(b => IO.PdfParser.IsWs((byte)b) ? White : IO.PdfParser.IsDelim((byte)b) ? Delimiter : (byte)0)];

    /// <summary>
    /// Changes nothing, and begins with a number. Behind the EI of an inline image a viewer may read on as in the data
    /// of the image unless a number or one of a few operators comes next: Q and EMC are among them, q and n are not.
    /// </summary>
    public static ReadOnlySpan<byte> AfterImageEnd => "1 0 0 1 0 0 cm "u8;

    /// <summary>
    /// Reads the content as far as that. The bytes are only looked at, never trusted: every index is checked against
    /// the length.
    /// </summary>
    public static ContentEnd Of(ReadOnlySpan<byte> d)
    {
        var extra = new List<int>();
        var within = new List<byte>();
        var ends = new MemoryStream();
        int depth = 0, marked = 0, markedAtText = 0, i = 0, perhapsSaved = 0, perhapsRestored = 0, perhapsMarked = 0, perhapsUsed = 0;
        // The operands since the last operator, and where the last and the one before it stand if they are /Artifact.
        int operands = 0, before = -1, last = -1;
        // Where the /MCID stands that the next object is the number of.
        int mcid = -1;
        // The numbers in the last operand, and whether the last object is one of them: a number after it makes it part of something else.
        var given = new List<(int From, int To)>();
        bool justGiven = false, numbersInDoubt = false;
        bool inText = false, path = false, lost = false, perhapsText = false, doubtsImages = false;
        void Item(bool name = false)
        {
            mcid = -1;
            justGiven = false;
            if (within.Count == 0) { given.Clear(); operands++; (before, last) = (last, -1); }
            if (within.Count > 0 && (name || (within[^1] & Odd) != 0)) within[^1] ^= Odd;
        }
        // Behind the last EI, and which of the restores too many come right after one.
        int imageEnd = -1;
        var behind = new List<int>();
        // How everything stood behind the last inline image, until its end is known not to be certain.
        (int Extra, int Depth, int Marked, bool InText, bool Path, int Artifacts, int Numbers)? atImage = null;
        var artifacts = new List<int>();
        var numbers = new List<(int From, int To)>();
        // An operator that one viewer runs and another does not.
        void Perhaps(int op)
        {
            switch (op)
            {
                case 'q': perhapsSaved++; break;
                case 'Q': perhapsRestored++; break;
                case 'B' | 'T' << 8 or 'E' | 'T' << 8: perhapsText = true; inText = false; break;
                case 'B' | 'M' << 8 | 'C' << 16 or 'B' | 'D' << 8 | 'C' << 16: perhapsMarked++; break;
                case 'm' or 'l' or 'c' or 'v' or 'y' or 'h' or 'r' | 'e' << 8 or 'W' or 'W' | '*' << 8: path = true; break;
            }
        }
        // What was read since the last image may have been data of it, and nothing is written into that: all of it is
        // only perhaps so, and is counted from where the image was.
        void ImageGoesOn()
        {
            doubtsImages = true;
            if (atImage is not { } was) return;
            perhapsRestored += extra.Count - was.Extra + Math.Max(0, was.Depth - depth);
            perhapsSaved += Math.Max(0, depth - was.Depth);
            extra.RemoveRange(was.Extra, extra.Count - was.Extra);
            artifacts.RemoveRange(was.Artifacts, artifacts.Count - was.Artifacts);
            numbersInDoubt |= numbers.Count > was.Numbers;
            numbers.RemoveRange(was.Numbers, numbers.Count - was.Numbers);
            depth = was.Depth;
            marked = Math.Max(marked, was.Marked);
            if (inText || was.InText) (inText, perhapsText) = (false, true);
            path |= was.Path;
        }
        byte[] kinds = Kinds;
        while (i < d.Length)
        {
            byte c = d[i];
            if (kinds[c] == White) { i++; continue; }
            // A number, which most of the content is.
            if (IsOfNumber(c))
            {
                while (++i < d.Length && IsOfNumber(d[i])) { }
                int numbered = mcid;
                if (justGiven) given.RemoveAt(given.Count - 1);
                Item();
                // "1q" is a number and an operator to one viewer, and a word that means nothing to another.
                int from = i;
                while (i < d.Length && kinds[d[i]] == 0) i++;
                if (i > from) Perhaps(Operator(d[from..i]));
                else if (numbered >= 0) { given.Add((numbered, i)); justGiven = true; }
                continue;
            }
            if (c == '%') { while (i < d.Length && d[i] != '\n' && d[i] != '\r') i++; continue; }
            if (c == '(')
            {
                int nest = 1; i++;
                while (i < d.Length && nest > 0)
                {
                    if (d[i] == '\\') i++;
                    else if (d[i] == '(') nest++;
                    else if (d[i] == ')') nest--;
                    i++;
                }
                if (nest > 0) { ImageGoesOn(); Repeat(ends, ")"u8, nest); ends.WriteByte((byte)' '); }
                Item();
                continue;
            }
            if (c == '<')
            {
                i++;
                if (i < d.Length && d[i] == '<') { i++; Item(); within.Add(Dictionary); continue; }
                while (i < d.Length && d[i] != '>') i++;
                if (i++ >= d.Length) { ImageGoesOn(); ends.Write("> "u8); }
                Item();
                continue;
            }
            if (c == '[') { i++; Item(); within.Add(Array); continue; }
            if (c == ']') { i++; if (within.Count > 0 && (within[^1] & ~Odd) == Array) within.RemoveAt(within.Count - 1); continue; }
            if (c == '>')
            {
                i++;
                if (i < d.Length && d[i] == '>') { i++; if (within.Count > 0 && (within[^1] & ~Odd) == Dictionary) within.RemoveAt(within.Count - 1); }
                continue;
            }
            // A name, which can be that of an operator: /Q is none.
            bool name = c == '/';
            if (name) i++;
            else if (kinds[c] != 0) { i++; continue; }
            int start = i;
            while (i < d.Length && kinds[d[i]] == 0 && (name || !IsOfNumber(d[i]))) i++;
            if (name)
            {
                Item(name: true);
                if (within.Count == 0 && !lost && d[start..i].SequenceEqual("Artifact"u8)) last = start;
                // Behind a key, the dictionary is odd.
                else if (lost) numbersInDoubt |= IsMcid(d[start..i]);
                else if (within.Count == 1 && within[0] == (Dictionary | Odd) && IsMcid(d[start..i])) mcid = start - 1;
                continue;
            }
            // No operator that counts here has more than three characters.
            int op = Operator(d[start..i]);
            // "q1", the same the other way round. What is after the operator is read next.
            if (i < d.Length && IsOfNumber(d[i])) { Item(); Perhaps(op); continue; }
            if (within.Count > 0 && (within[^1] & ~Odd) == Image && op == ('I' | 'D' << 8))
            {
                within.RemoveAt(within.Count - 1);
                if (AfterImage(d, i) is var after and >= 0) { i = imageEnd = after; atImage = (extra.Count, depth, marked, inText, path, artifacts.Count, numbers.Count); }
                // What follows may be data of the image or content. A viewer can take an EI for one only before some
                // operators: EMC is one of them, and does nothing here.
                else { lost = true; ends.Write("EI EMC "u8); }
                continue;
            }
            if (within.Count > 0 || lost)
            {
                Item();
                if (op == ('E' | 'I' << 8) && !lost) ImageGoesOn();
                Perhaps(op);
                continue;
            }
            if (operands > 0)
            {
                int tag = (op, operands) switch { ('B' | 'M' << 8 | 'C' << 16, 1) => last, ('B' | 'D' << 8 | 'C' << 16, 2) => before, _ => -1 };
                if (tag >= 0) artifacts.Add(tag);
                if (op is ('B' | 'D' << 8 | 'C' << 16) or ('D' | 'P' << 8)) numbers.AddRange(given);
                given.Clear();
                justGiven = false;
                (operands, before, last) = (0, -1, -1);
            }
            switch (op)
            {
                case 'q': depth++; break;
                case 'Q':
                    if (depth > 0) depth--;
                    // A viewer that has run the q before has this one's saved state.
                    else if (perhapsSaved > perhapsUsed) { perhapsUsed++; perhapsRestored++; }
                    else
                    {
                        extra.Add(start);
                        if (imageEnd >= 0 && OnlyWhite(d[imageEnd..start])) behind.Add(start);
                    }
                    // Nothing after this is right behind the image.
                    imageEnd = -1;
                    break;
                case 'B' | 'T' << 8: inText = true; markedAtText = marked; break;
                case 'E' | 'T' << 8: inText = perhapsText = false; break;
                case 'B' | 'M' << 8 | 'C' << 16 or 'B' | 'D' << 8 | 'C' << 16: marked++; break;
                case 'E' | 'M' << 8 | 'C' << 16: marked = Math.Max(0, marked - 1); markedAtText = Math.Min(markedAtText, marked); break;
                case 'm' or 'l' or 'c' or 'v' or 'y' or 'h' or 'r' | 'e' << 8 or 'W' or 'W' | '*' << 8: path = true; break;
                case 'f' or 'F' or 'f' | '*' << 8 or 'B' or 'B' | '*' << 8 or 'b' or 'b' | '*' << 8 or 'S' or 's' or 'n': path = false; break;
                case 'B' | 'I' << 8: within.Add(Image); break;
                // An EI by itself: what the image before it holds may go on as far as this.
                case 'E' | 'I' << 8: ImageGoesOn(); imageEnd = i; break;
            }
        }
        // Content that breaks off in an array or the like may be data of an image as well.
        if (within.Count > 0 && !lost) ImageGoesOn();
        bool afterImage = imageEnd >= 0 && OnlyWhite(d[imageEnd..]);
        // The last word can be the end of an image that this reading took for part of a string or an array.
        int ending = d.Length;
        while (ending > 0 && kinds[d[ending - 1]] == White) ending--;
        afterImage |= ending >= 3 && d[ending - 1] == 'I' && d[ending - 2] == 'E' && kinds[d[ending - 3]] == White;
        ends.Capacity = (int)ends.Length + 2 * within.Count + 64;
        for (int at = within.Count - 1; at >= 0; at--)
        {
            byte kind = (byte)(within[at] & ~Odd);
            if (kind != Array && (within[at] & Odd) != 0) ends.Write("null "u8);
            ends.Write(kind switch { Array => "] "u8, Dictionary => ">> "u8, _ => "ID EI EMC "u8 });
            // What has ended is an object of what it is in, which was counted when it began.
        }
        if (inText)
        {
            // Marked content that began in the text object ends in it.
            Repeat(ends, "EMC "u8, marked - markedAtText);
            marked = Math.Min(marked, markedAtText);
            ends.Write("ET "u8);
        }
        // A viewer may fail at the end of a text object that it has not seen begin.
        else if (perhapsText) ends.Write("BT ET "u8);
        if (path) ends.Write("n "u8);
        Repeat(ends, "EMC "u8, marked + perhapsMarked);
        byte[] closing = ends.ToArray();
        if (afterImage && closing.Length > 0 && !closing.AsSpan().StartsWith("EMC"u8)) closing = [.. AfterImageEnd, .. closing];
        return new ContentEnd(depth + perhapsSaved + perhapsRestored, closing, extra, behind, perhapsRestored)
        {
            Artifacts = artifacts,
            Numbers = numbers,
            NumbersInDoubt = numbersInDoubt,
            DoubtsImages = doubtsImages,
            Settled = closing.Length == 0 && perhapsSaved == 0 && perhapsRestored == 0 && operands == 0 && !afterImage && !doubtsImages,
        };
    }

    /// <summary>The restores too many from one place of the content to before another.</summary>
    public List<int> ExtraRestoresIn(int from, int to)
    {
        int First(int at) => ExtraRestores.BinarySearch(at) is var found && found >= 0 ? found : ~found;
        int first = First(from);
        return ExtraRestores.GetRange(first, First(to) - first);
    }

    /// <summary>
    /// Writes the content from one place to before another, with a saved state put right before each restore too many:
    /// the two together do nothing, as that restore does on a page by itself.
    /// </summary>
    public void WriteBalanced(MemoryStream with, ReadOnlySpan<byte> d, int from, int to)
    {
        foreach (int extra in ExtraRestoresIn(from, to))
        {
            with.Write(d[from..extra]);
            if (BehindImage.BinarySearch(extra) >= 0) with.Write(AfterImageEnd);
            with.Write("q "u8);
            from = extra;
        }
        with.Write(d[from..to]);
    }

    /// <summary>Writes the same bytes a number of times.</summary>
    public static void Repeat(MemoryStream to, ReadOnlySpan<byte> what, int times)
    {
        for (; times > 0; times--) to.Write(what);
    }

    // A name can have any letter as #xx.
    private static bool IsMcid(ReadOnlySpan<byte> name) => name.SequenceEqual("MCID"u8) || (name.Length > 4 && name.Contains((byte)'#') && Objects.NameText.Written(name) == "MCID");

    private static bool OnlyWhite(ReadOnlySpan<byte> d)
    {
        foreach (byte b in d) if (Kinds[b] != White) return false;
        return true;
    }

    // + , - . and the digits. No operator begins with one.
    private static bool IsOfNumber(byte b) => b is >= (byte)'+' and <= (byte)'9' and not (byte)'/';

    private static int Operator(ReadOnlySpan<byte> token) =>
        token.Length switch { 1 => token[0], 2 => token[0] | token[1] << 8, 3 => token[0] | token[1] << 8 | token[2] << 16, _ => 0 };

    /// <summary>
    /// The place after the EI that ends the data of an inline image, or -1 when it is not certain which does. The data
    /// can hold the same bytes by chance, so what comes after EI has to read as content.
    /// </summary>
    private static int AfterImage(ReadOnlySpan<byte> d, int i)
    {
        for (; i + 2 < d.Length; i++)
        {
            if (d[i + 1] != 'E' || d[i + 2] != 'I' || !IO.PdfParser.IsWs(d[i]) || (i + 3 < d.Length && !IO.PdfParser.IsWs(d[i + 3]))) continue;
            int next = i + 3;
            // A zero is white space by the rules, but in the data of an image it is a sample.
            while (next < d.Length && d[next] != 0 && IO.PdfParser.IsWs(d[next])) next++;
            // As far as the next word: a string after it can hold any byte.
            int most = Math.Min(d.Length, next + 32);
            while (next < most && d[next] is > 0x20 and < 0x7F && !IO.PdfParser.IsDelim(d[next])) next++;
            if (next == most || (d[next] != 0 && (IO.PdfParser.IsWs(d[next]) || IO.PdfParser.IsDelim(d[next])))) return i + 3;
        }
        return -1;
    }
}
