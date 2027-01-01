using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Text;
using NuxPdf.Objects;
using static NuxPdf.PdfWarningLog;

namespace NuxPdf.IO;

/// <summary>Tokenizer and object parser over an in-memory PDF.</summary>
internal sealed class PdfParser
{
    private readonly byte[] _d;
    private readonly PdfReader? _file;
    // 0 when the bytes are the file itself, or the number of the object stream whose unpacked data they are.
    private readonly int _objectStream;
    public int Pos;

    /// <summary>The number of the object that is being read, for messages, or 0 when it is not known.</summary>
    public int ObjectNumber;

    // pos is where to start. It must lie within the data: the caller checks what a file says.
    public PdfParser(byte[] data, PdfReader? file, int pos = 0, int objectStream = 0) { _d = data; _file = file; Pos = pos; _objectStream = objectStream; Secret = objectStream != 0 && file is { Encrypted: true }; }

    internal static bool IsWs(byte b) => b is 0 or 9 or 10 or 12 or 13 or 32;
    internal static bool IsDelim(byte b) => b is (byte)'(' or (byte)')' or (byte)'<' or (byte)'>' or (byte)'[' or (byte)']' or (byte)'{' or (byte)'}' or (byte)'/' or (byte)'%';
    private bool Eof => Pos >= _d.Length;

    // ---- messages --------------------------------------------------------------------------

    /// <summary>A place in the bytes that are read, for a message.</summary>
    private string At(int pos) => _objectStream == 0 ? Say($"byte {pos}") : Say($"byte {pos} of the unpacked data of object stream {_objectStream}");

    private string InObject => ObjectNumber > 0 ? Say($" in object {ObjectNumber}") : "";

    /// <summary>
    /// Whether the bytes are protected in the file and stand here decrypted. Nothing of them goes into a message then: a program that
    /// logs its warnings would log what the protection is for.
    /// </summary>
    public bool Secret;

    /// <summary>What stands somewhere, for a message: quoted, or only named where it is secret.</summary>
    private string Quoted(string text, string name) => Secret ? name : Say($"'{Shown(text)}'");

    /// <summary>Bytes of the file as they can stand in a message: plain characters, and not too many of them.</summary>
    internal static string Shown(string text)
    {
        var sb = new StringBuilder(Math.Min(text.Length, 43));
        foreach (char c in text)
        {
            if (sb.Length == 40) { sb.Append("..."); break; }
            sb.Append(c is >= ' ' and <= '~' ? c : '?');
        }
        return sb.ToString();
    }

    private void Repaired(string message, int at) =>
        _file?.Warn(PdfWarningKind.ObjectRepaired, message, ObjectNumber > 0 ? ObjectNumber : null, _objectStream == 0 ? at : null);

    // ---- tokens ----------------------------------------------------------------------------

    public void SkipWs()
    {
        while (Pos < _d.Length)
        {
            byte b = _d[Pos];
            if (IsWs(b)) Pos++;
            else if (b == '%') { while (Pos < _d.Length && _d[Pos] != '\n' && _d[Pos] != '\r') Pos++; }
            else break;
        }
    }

    public bool Match(string keyword)
    {
        if (Pos + keyword.Length > _d.Length) return false;
        for (int i = 0; i < keyword.Length; i++) if (_d[Pos + i] != keyword[i]) return false;
        Pos += keyword.Length;
        return true;
    }

    public string ReadKeyword()
    {
        int start = Pos;
        while (Pos < _d.Length && !IsWs(_d[Pos]) && !IsDelim(_d[Pos])) Pos++;
        return Encoding.Latin1.GetString(_d, start, Pos - start);
    }

    public long ReadLong()
    {
        if (TryReadLong(out long v)) return v;
        // Of what stands there instead, no more is taken than a message shows.
        int start = Pos, end = start;
        while (end < _d.Length && end - start <= 40 && !IsWs(_d[end]) && !IsDelim(_d[end])) end++;
        string k = Encoding.Latin1.GetString(_d, start, end - start);
        throw new PdfFormatException(k.Length == 0
            ? Say($"A whole number should stand at {At(start)}, and none does.")
            : Say($"A whole number should stand at {At(start)}, and {Quoted(k, "something else")} does."));
    }

    /// <summary>
    /// Reads a whole number after white space. Where none stands, the position is left at what stands there
    /// instead, and nothing is thrown.
    /// </summary>
    private bool TryReadLong(out long value)
    {
        SkipWs();
        int start = Pos, end = start;
        while (end < _d.Length && !IsWs(_d[end]) && !IsDelim(_d[end])) end++;
        if (!long.TryParse(_d.AsSpan(start, end - start), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value)) return false;
        Pos = end;
        return true;
    }

    /// <summary>
    /// Whether an object with this number starts at the current position: its number, its generation and the
    /// word 'obj', as <see cref="ParseIndirect"/> reads them. Nothing is thrown and nothing is reported.
    /// </summary>
    /// <summary>Whether an object starts at the current position, whatever its number. Nothing is thrown.</summary>
    public bool StartsAnObject() => TryReadObjectStart(out _, out _);

    public bool StartsObject(int number) =>
        TryReadObjectStart(out long num, out _) && num == number;

    private bool TryReadObjectStart(out long num, out long gen)
    {
        gen = 0;
        if (!TryReadLong(out num) || !TryReadLong(out gen)) return false;
        SkipWs();
        return Match("obj");
    }

    // Deeply nested arrays or dictionaries do not occur in real files; refusing them keeps a
    // hostile file from exhausting the stack, which could not be caught.
    private const int MaxNesting = PdfObject.MaxNesting;
    private int _depth;

    /// <summary>Where reading stops, as at something that cannot be read, when it gets beyond that.</summary>
    public long StopAt = long.MaxValue;

    /// <summary>How many values were read so far, those in arrays and dictionaries counted, and how many may be: one more is refused.</summary>
    public long Values, MostValues = long.MaxValue;

    private PdfFormatException TooManyValues() => PdfFormatException.Refusal(
        Say($"The object streams of the file, which hold its objects in packed form, hold more values than NuxPdf reads from a file of that size: object stream {_objectStream} went past that. It stops there, because a file can be made to use up time and memory this way."), null);

    /// <summary>How deep the arrays and dictionaries that were read so far are nested.</summary>
    public int Deepest { get; private set; }

    // Out of the way of what runs for every value: with it there, an exception from deep inside costs half as much again.
    private PdfFormatException TooMuch()
    {
        if (_depth <= MaxNesting) return new(Say($"The object that {At(Pos)} belongs to is too large to be read."));
        var tooDeep = new PdfFormatException(Say($"Arrays and dictionaries are nested more than {MaxNesting} deep at {At(Pos)}{InObject}, which no real file does. NuxPdf does not read such a value."));
        if (_file != null) _file.NestedTooDeep ??= tooDeep;
        return tooDeep;
    }

    public PdfObject ParseObject()
    {
        if (++_depth > Deepest) Deepest = _depth;
        if (_depth > MaxNesting || Pos > StopAt) throw TooMuch();
        if (_depth > StackLeft.NotAskedUpTo) StackLeft.IsEnough();
        if (++Values > MostValues) throw TooManyValues();
        try { return ParseObjectCore(); }
        finally { _depth--; }
    }

    private PdfObject ParseObjectCore()
    {
        SkipWs();
        if (Eof) throw new PdfFormatException(Say($"The data ends at {At(Pos)}{InObject}, where a value should stand: the file is cut off or the object is damaged."));
        byte c = _d[Pos];
        switch (c)
        {
            case (byte)'/': Pos++; return new PdfName(ReadName());
            case (byte)'(': Pos++; return new PdfString(ReadLiteralString());
            case (byte)'[':
            {
                int start = Pos++;
                var arr = new PdfArray();
                while (true)
                {
                    SkipWs();
                    if (Eof) throw new PdfFormatException(Say($"The array that starts at {At(start)}{InObject} has no closing ']' before the end of the data."));
                    if (_d[Pos] == ']') { Pos++; return arr; }
                    arr.Add(ParseObject());
                }
            }
            case (byte)'<':
                if (Pos + 1 < _d.Length && _d[Pos + 1] == '<') { Pos += 2; return Mends ? ReadMended() : ReadDictionary(); }
                Pos++;
                return new PdfString(ReadHexString(), hex: true);
        }
        if ((c >= '0' && c <= '9') || c == '+' || c == '-' || c == '.') return ReadNumberOrRef();
        int at = Pos;
        var kw = ReadKeyword();
        return kw switch
        {
            "true" => PdfBool.True,
            "false" => PdfBool.False,
            "null" => PdfNull.Instance,
            "" => throw new PdfFormatException(Say($"{(Secret ? "A character" : $"The character {Quoted(((char)c).ToString(), "")}")} at {At(at)}{InObject} cannot start a value.")),
            _ => throw new PdfFormatException(Say($"{(Secret ? "A word" : $"The word {Quoted(kw, "")}")} at {At(at)}{InObject} is not a value a PDF can hold.")),
        };
    }

    private PdfObject ReadNumberOrRef()
    {
        int start = Pos;
        var text = ReadKeyword();
        bool isInt = true;
        foreach (char ch in text) if (ch < '0' || ch > '9') { isInt = false; break; }
        if (isInt && long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out long num))
        {
            int save = Pos;
            SkipWs();
            if (!Eof && _d[Pos] >= '0' && _d[Pos] <= '9')
            {
                var genText = ReadKeyword();
                SkipWs();
                if (int.TryParse(genText, NumberStyles.None, CultureInfo.InvariantCulture, out int generation) && !Eof && _d[Pos] == 'R' && (Pos + 1 >= _d.Length || IsWs(_d[Pos + 1]) || IsDelim(_d[Pos + 1])))
                {
                    Pos++;
                    // No file has an object with a number beyond this. A reference to an object that is not
                    // there is null by the rules of the format, so nothing is repaired here.
                    return _file is null || num > int.MaxValue ? PdfNull.Instance : _file.GetRef((int)num, generation);
                }
            }
            Pos = save;
            return new PdfNumber(num);
        }
        if (long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long signed)) return new PdfNumber(signed);
        // "Infinity" and "NaN" parse as a double and are no numbers of a PDF.
        // So does a number that is more than a double holds, as 1e400 is: it is read as 0, as it always was.
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double dv) && double.IsFinite(dv))
        {
            // What the format allows is read as it is and said nothing about: a whole number, and a real number
            // up to the largest that ISO 32000-1 (annex C) names, 3.403 times 10 to the power of 38. A bounding
            // box that is to hold everything is written with such a number. Anything else keeps its value as far
            // as a 32-bit float goes, so that nothing that was shown is lost, and is saved as a number the format
            // allows and every program reads.
            bool exponent = text.AsSpan().IndexOfAny('e', 'E') >= 0, whole = !exponent && !text.Contains('.');
            bool beyond = Math.Abs(dv) > PdfNumber.LargestReal;
            if (beyond) dv = Math.CopySign(PdfNumber.LargestFloat, dv);
            if (exponent || whole || beyond)
            {
                const string Limit = "the largest real number that a PDF may hold, 3403 followed by 35 noughts either way";
                const string Largest = "the largest number that 32 bits hold, 340282346638528859811704183484516925440, and saved as that";
                string what = exponent ? "is written with an exponent, which PDF does not have"
                    : whole ? "is beyond the whole numbers that NuxPdf and other programs hold, -9,223,372,036,854,775,808 to 9,223,372,036,854,775,807"
                    : "is beyond " + Limit;
                string read = beyond && (exponent || whole) ? "The number it stands for is beyond " + Limit + ", so it is read as " + Largest + "."
                    : beyond ? "It is read as " + Largest + "."
                    : exponent ? "It is read as the number it stands for, and saved without the exponent."
                    : "It is read as a real number, and saved as one, with a decimal point.";
                Repaired(Say($"{(Secret ? "A number" : $"The number {Quoted(text, "")}")} at {At(start)}{InObject} {what}. {read}"), start);
            }
            return new PdfNumber(dv);
        }
        Repaired(Say($"{Quoted(text, "What stands")} at {At(start)}{InObject} starts like a number and is none. It is read as 0."), start);
        return new PdfNumber(0L);
    }

    private string ReadName()
    {
        // Most names have no '#', and are the bytes as they are.
        int start = Pos, end = start;
        while (end < _d.Length && _d[end] != '#' && !IsWs(_d[end]) && !IsDelim(_d[end])) end++;
        if (end == _d.Length || _d[end] != '#')
        {
            Pos = end;
            return NameText.Decode(_d.AsSpan(start, end - start));
        }
        var bytes = new List<byte>();
        while (Pos < _d.Length && !IsWs(_d[Pos]) && !IsDelim(_d[Pos]))
        {
            byte b = _d[Pos++];
            // A "#" that is not followed by two hexadecimal digits is kept as the character it is. Nothing is
            // lost by that: the name is written back with the same bytes.
            if (b == '#' && Pos + 1 < _d.Length && Uri.IsHexDigit((char)_d[Pos]) && Uri.IsHexDigit((char)_d[Pos + 1]))
            {
                b = Convert.ToByte(Encoding.ASCII.GetString(_d, Pos, 2), 16);
                Pos += 2;
            }
            bytes.Add(b);
        }
        // Not Encoding.UTF8: it replaces every byte that is not UTF-8 with the same character, and the name can
        // then no longer be written back as it was.
        return NameText.Decode(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(bytes));
    }

    private byte[] ReadLiteralString()
    {
        int start = Pos - 1;
        // Most strings have nothing in them that stands for something else, and are the bytes as they are.
        int plain = _d.AsSpan(Pos).IndexOfAny("()\\"u8);
        if (plain >= 0 && _d[Pos + plain] == ')')
        {
            Pos += plain + 1;
            return _d.AsSpan(Pos - plain - 1, plain).ToArray();
        }
        var o = new List<byte>();
        int depth = 1;
        bool closed = false;
        while (Pos < _d.Length)
        {
            byte b = _d[Pos++];
            if (b == '\\' && Pos < _d.Length)
            {
                byte e = _d[Pos++];
                switch (e)
                {
                    case (byte)'n': o.Add(10); break;
                    case (byte)'r': o.Add(13); break;
                    case (byte)'t': o.Add(9); break;
                    case (byte)'b': o.Add(8); break;
                    case (byte)'f': o.Add(12); break;
                    case (byte)'\r': if (Pos < _d.Length && _d[Pos] == '\n') Pos++; break;
                    case (byte)'\n': break;
                    default:
                        if (e >= '0' && e <= '7')
                        {
                            int v = e - '0';
                            for (int i = 0; i < 2 && Pos < _d.Length && _d[Pos] >= '0' && _d[Pos] <= '7'; i++) v = v * 8 + (_d[Pos++] - '0');
                            o.Add((byte)v);
                        }
                        else o.Add(e);
                        break;
                }
            }
            else if (b == '(') { depth++; o.Add(b); }
            else if (b == ')') { if (--depth == 0) { closed = true; break; } o.Add(b); }
            else o.Add(b);
        }
        if (!closed) Repaired(Say($"The string that starts at {At(start)}{InObject} has no closing ')' before the end of the data. It is read up to that end."), start);
        return o.ToArray();
    }

    private byte[] ReadHexString()
    {
        int start = Pos - 1;
        var o = new List<byte>();
        int hi = -1;
        bool closed = false, strange = false;
        while (Pos < _d.Length)
        {
            byte b = _d[Pos++];
            if (b == '>') { closed = true; break; }
            if (!Uri.IsHexDigit((char)b)) { strange |= !IsWs(b); continue; }
            int v = (b & 0xF) + (b > '9' ? 9 : 0);
            if (hi < 0) hi = v; else { o.Add((byte)(hi << 4 | v)); hi = -1; }
        }
        if (hi >= 0) o.Add((byte)(hi << 4));
        if (!closed) Repaired(Say($"The hexadecimal string that starts at {At(start)}{InObject} has no closing '>' before the end of the data. It is read up to that end."), start);
        else if (strange) Repaired(Say($"The hexadecimal string that starts at {At(start)}{InObject} holds characters that are not hexadecimal digits. They were left out."), start);
        return o.ToArray();
    }

    private PdfDictionary ReadDictionary()
    {
        int start = Pos - 2;
        var dict = new PdfDictionary();
        // One takes some 200 bytes with its first entry, as much as three other values.
        Values += 2;
        while (true)
        {
            SkipWs();
            if (Eof) throw new PdfFormatException(Say($"The dictionary that starts at {At(start)}{InObject} has no closing '>>' before the end of the data."));
            if (_d[Pos] == '>' && Pos + 1 < _d.Length && _d[Pos + 1] == '>') { Pos += 2; return dict; }
            if (_d[Pos] != '/')
                throw new PdfFormatException(Say($"The dictionary that starts at {At(start)}{InObject} should have a name as its next key at {At(Pos)}, and has {Quoted(((char)_d[Pos]).ToString(), "another character")} there."));
            Pos++;
            string key = ReadName();
            // A key that is there twice keeps its last value, as other readers have it.
            if (_file?.KeysTwice is { } twice && dict.ContainsKey(key)) twice[dict] = key;
            dict[key] = ParseObject();
        }
    }

    // ---- a dictionary with an entry that cannot be read (NUXPDF-140) ---------------------------------

    /// <summary>
    /// Whether a dictionary with an entry that cannot be read is read without that entry. The reader sets this to
    /// read an object a second time that could not be read: one damaged byte in the dictionary of a page lost the
    /// whole page. What was left out is in <see cref="Mended"/>, and <see cref="ParseIndirect"/> then takes only a
    /// dictionary that ends as an object does.
    /// </summary>
    public bool Mends;

    /// <summary>
    /// What was left out, and where, or null when nothing was. NUXPDF-210: with it the dictionary that the entry was
    /// left out of, and the names the entry can have had: one name as it stands, or what is left of one that lost
    /// its '/' or ran into the number after it. Two names where the entry before went too. This is kept here and
    /// not in a field of its own, so that a parser that mends nothing is no larger for it.
    /// </summary>
    public List<(string Message, int At, PdfDictionary In, string[] Names)>? Mended { get; private set; }

    // One damaged byte makes one fault. A second one says that the first was taken for something it is not, as
    // where the name of the next entry was read as a value: the object is then not read at all.
    private const int MostMended = 1;

    // What is passed over is shown in the warning, whole, so that every entry that is lost is named there. More
    // than this is not passed over.
    private const int MostPassedOver = 80;

    private bool MayMend => (Mended?.Count ?? 0) < MostMended;

    private void Mend(string message, int at, PdfDictionary dict, params string?[] names)
    {
        (Mended ??= new()).Add((message, at, dict, names.Where(name => name != null).Select(name => name!).ToArray()));
    }

    /// <summary>
    /// The name of an entry whose first number ran into it, because the byte between them is no longer what parted
    /// them: without those digits, where that byte became a digit, or without the digits and the byte before them.
    /// </summary>
    private static string? BeforeItsNumber(string name, bool andTheByteBefore)
    {
        int end = name.Length;
        while (end > 0 && name[end - 1] is >= '0' and <= '9') end--;
        if (end == name.Length) return null;
        if (andTheByteBefore) end--;
        return end > 0 ? name[..end] : null;
    }

    /// <summary>In a name that <see cref="Mended"/> gives: one character that is not known. See <see cref="NameInTwo"/>.</summary>
    internal const char AnyOne = '\0';

    /// <summary>
    /// What a name was that a changed byte cut in two, as /Acro orm or /Ann&gt;ts, or cut short, as /Name&gt;: the
    /// part that was read as the name, one character that is not known, and the part after it.
    /// </summary>
    private static string? NameInTwo(string first, string? second) => second is null ? null : first + AnyOne + second;

    /// <summary>The regular characters that stand from a place on: what a name goes on with after one byte that ended it.</summary>
    private string RegularFrom(int from)
    {
        int end = from;
        while (end < _d.Length && end - from < 64 && !IsWs(_d[end]) && !IsDelim(_d[end])) end++;
        return Encoding.Latin1.GetString(_d[from..end]);
    }

    /// <summary>What stands from a place to the position, as a message can show it, or null when it is too much to show whole.</summary>
    private string? TextPassedOver(int from)
    {
        int end = Pos;
        while (end > from && IsWs(_d[end - 1])) end--;
        if (end - from > MostPassedOver) return null;
        var sb = new StringBuilder(end - from);
        for (int i = from; i < end; i++) sb.Append(_d[i] is >= (byte)' ' and <= (byte)'~' ? (char)_d[i] : '?');
        return sb.ToString();
    }

    /// <summary><see cref="ReadDictionary"/> for <see cref="Mends"/>.</summary>
    private PdfDictionary ReadMended()
    {
        int start = Pos - 2;
        var dict = new PdfDictionary();
        Values += 2;
        string? last = null;
        while (true)
        {
            SkipWs();
            if (Eof) throw new PdfFormatException(Unclosed(start));
            if (_d[Pos] == '>' && Pos + 1 < _d.Length && _d[Pos + 1] == '>') { Pos += 2; return dict; }
            int at = Pos;
            if (_d[Pos] != '/')
            {
                var noKey = new PdfFormatException(WithoutAName(start));
                if (!MayMend) throw noKey;
                bool delimiter = IsDelim(_d[Pos]);
                bool value = StartsAValue(out bool number);
                // A value where a name should stand, after an entry whose value is a name: the names may have been
                // read one off, each value as the name of the next entry, since a place that showed no fault. And
                // one '>' is what is left of the end of the dictionary, or of a string that took entries with it.
                // Which entries are lost cannot be told then, so nothing is left out and the object is not read.
                bool afterName = last != null && dict[last] is PdfName;
                if (_d[Pos] == '>' || (value && (afterName || !(number || delimiter)))) throw noKey;
                if (number || delimiter)
                {
                    // What is no name of an entry and can be the rest of the value before it: the entry before it goes too.
                    // After a name only what closes a string or an array can be that: the value was one that lost its beginning.
                    string? before = afterName && !(_d[Pos] is (byte)')' or (byte)']' or (byte)'}') ? null : last;
                    if (!SkipToTheNextKey(at) || TextPassedOver(at) is not { } passed) throw noKey;
                    if (before != null) dict.Remove(before);
                    Mend(HasPassedOver(start, at, passed, before), at, dict, before,
                        // A name whose '/' became a digit or a point, as 0MediaBox: the word after that byte.
                        at + 1 < _d.Length && RegularFrom(at + 1) is { Length: > 0 } word ? word : null);
                }
                else
                {
                    string word = ReadKeyword();
                    if (word == "R" && last is { Length: > 0 } && dict[last] is PdfNumber)
                    {
                        // The end of a reference. What follows it is the next entry, and is read as that.
                        dict.Remove(last);
                        Mend(HasTheEndOfAReference(start, at, last), at, dict, last, BeforeItsNumber(last, false), BeforeItsNumber(last, true));
                    }
                    else
                    {
                        // A name that lost its '/'. The value after it is that of the entry.
                        ParseObject();
                        if (TextPassedOver(at) is not { } passed) throw noKey;
                        Mend(HasAWordForAName(start, at, word, passed), at, dict, word, word.Length > 1 ? word[1..] : null);
                    }
                }
                last = null;
                continue;
            }
            Pos++;
            string key = ReadName();
            int valueAt = Pos;
            string? alsoLost = null, skipped = null;
            try
            {
                dict[key] = ParseObject();
                last = key;
            }
            // All that is asked is asked before the exception is caught. A dictionary inside 200 others that caught it
            // only to throw it again used up the stack: on Windows, each time takes many kilobytes of it.
            catch (PdfFormatException e) when (!e.IsRefusal && MayMend && CanLeaveOut(dict, last, at, valueAt, out alsoLost, out skipped))
            {
                if (alsoLost != null) dict.Remove(alsoLost);
                Mend(HasAValueThatCannotBeRead(start, key, e.Message, skipped!, alsoLost), at, dict, key, alsoLost, NameInTwo(key, valueAt + 1 < _d.Length ? RegularFrom(valueAt + 1) : null));
                last = null;
            }
        }
    }

    // The messages of ReadMended. It calls itself for a dictionary inside another, up to 200 deep, and what it takes of
    // the stack for texts like these would be taken 200 times: some 1,400 kilobytes, as much as many threads have.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private string Unclosed(int start) => Say($"The dictionary that starts at {At(start)}{InObject} has no closing '>>' before the end of the data.");

    [MethodImpl(MethodImplOptions.NoInlining)]
    private string WithoutAName(int start) => Say($"The dictionary that starts at {At(start)}{InObject} should have a name as its next key at {At(Pos)}, and has {Quoted(((char)_d[Pos]).ToString(), "another character")} there.");

    [MethodImpl(MethodImplOptions.NoInlining)]
    private string HasPassedOver(int start, int at, string passed, string? before) => Say($"The dictionary that starts at {At(start)}{InObject} has '{passed}' at {At(at)}, where the name of an entry or the end of the dictionary should stand. It was passed over, up to {At(Pos)}") + (before != null
        ? Say($", and the entry before it, /{Shown(before)}, was left out, because what was passed over can be the rest of its value. The other entries are read.")
        : ". The other entries are read.");

    [MethodImpl(MethodImplOptions.NoInlining)]
    private string HasTheEndOfAReference(int start, int at, string last) => Say($"The dictionary that starts at {At(start)}{InObject} has the word 'R' at {At(at)}, where the name of an entry should stand: the end of a reference whose beginning was not read as one. The entry before it, /{Shown(last)}, was left out. The other entries are read.");

    [MethodImpl(MethodImplOptions.NoInlining)]
    private string HasAWordForAName(int start, int at, string word, string passed) => Say($"The dictionary that starts at {At(start)}{InObject} has the word '{Shown(word)}' at {At(at)}, where the name of an entry should stand. The entry was left out, with its value: '{passed}', up to {At(Pos)}. The other entries are read.");

    [MethodImpl(MethodImplOptions.NoInlining)]
    private string HasAValueThatCannotBeRead(int start, string key, string why, string passed, string? before) => Say($"The entry /{Shown(key)} of the dictionary that starts at {At(start)}{InObject} has a value that cannot be read: ") + why + Say($" The entry was left out: '{passed}', up to {At(Pos)}.") + (before != null
        ? Say($" The entry before it, /{Shown(before)}, was left out too, because its value is the beginning of the reference that 'R' ends. The other entries are read.")
        : " The other entries are read.");

    /// <summary>
    /// Whether a dictionary is read without the entry that begins at <paramref name="at"/>, whose value could not be read. The position is then
    /// behind what is passed over, which is given as a message shows it, with the entry before it where that one goes too.
    /// </summary>
    private bool CanLeaveOut(PdfDictionary dict, string? last, int at, int valueAt, out string? before, out string? passed)
    {
        before = passed = null;
        Pos = valueAt;
        SkipWs();
        // The dictionary ends where the value should stand: an entry too few, and it need not be this one.
        if (Pos + 1 < _d.Length && _d[Pos] == '>' && _d[Pos + 1] == '>') return false;
        // What closes a string or an array, where the value should stand: the rest of a value that lost its
        // beginning, and what was read since then as entries is that value.
        if (Pos < _d.Length && _d[Pos] is (byte)')' or (byte)']' or (byte)'}') return false;
        // The word 'R' as a value is the end of a reference, and the entry before it has the beginning: a number.
        before = last != null && dict[last] is PdfNumber && Match("R") ? last : null;
        Pos = valueAt;
        if (SkipToTheNextKey(at)) passed = TextPassedOver(at);
        return passed != null;
    }

    /// <summary>Whether what stands at the position is a value as a sound file has one, or the beginning of one: a number, a word that is a value, or what opens a string, an array or a dictionary.</summary>
    /// <param name="number">Whether it starts as a number does, sound or not.</param>
    private bool StartsAValue(out bool number)
    {
        byte b = _d[Pos];
        number = b is (>= (byte)'0' and <= (byte)'9') or (byte)'+' or (byte)'-' or (byte)'.';
        if (b is (byte)'[' or (byte)'(' or (byte)'<') return true;
        int end = Pos;
        while (end < _d.Length && !IsWs(_d[end]) && !IsDelim(_d[end])) end++;
        var token = _d.AsSpan(Pos, end - Pos);
        if (!number) return token.SequenceEqual("true"u8) || token.SequenceEqual("false"u8) || token.SequenceEqual("null"u8);
        bool digit = false;
        for (int i = 0; i < token.Length; i++)
        {
            if (token[i] is >= (byte)'0' and <= (byte)'9') digit = true;
            else if (!(token[i] == '.' || (i == 0 && token[i] is (byte)'+' or (byte)'-'))) return false;
        }
        return digit;
    }

    /// <summary>
    /// Passes over what stands at the position, up to the next name or '>>' that is not inside an array or a
    /// dictionary that starts on the way. Nothing is read as a value. False at the end of the data and at a word
    /// that ends an object or starts a stream: what was looked for is not in this object. False too where more was
    /// passed over than <see cref="TextPassedOver"/> takes. Without that, a value nested too deep has each of the
    /// hundreds of dictionaries around it go through the rest of the file.
    /// </summary>
    /// <param name="from">Where what is passed over begins.</param>
    private bool SkipToTheNextKey(int from)
    {
        int depth = 0;
        bool TooFar() => Pos - from > MostPassedOver;
        for (bool first = true; ; first = false)
        {
            // Asked where something ends, and not after the white space that follows it, which does not count.
            if (!first && TooFar()) return false;
            SkipWs();
            if (Eof) return false;
            byte b = _d[Pos];
            bool pair = Pos + 1 < _d.Length && _d[Pos + 1] == b;
            if (b == '/')
            {
                if (depth == 0 && !first) return true;
                Pos++;
                while (Pos < _d.Length && !IsWs(_d[Pos]) && !IsDelim(_d[Pos])) Pos++;
            }
            else if (b == '>' && pair)
            {
                if (depth == 0) return true;
                depth--;
                Pos += 2;
            }
            else if (b == '<' && pair) { depth++; Pos += 2; }
            else if (b == '<')
            {
                // A string of hexadecimal digits. With anything else in it, it is not known where it ends.
                for (Pos++; Pos < _d.Length && _d[Pos] != '>' && !TooFar(); Pos++)
                    if (!IsWs(_d[Pos]) && !Uri.IsHexDigit((char)_d[Pos])) return false;
                Pos++;
            }
            else if (b == '(')
            {
                int open = 0;
                for (; Pos < _d.Length && !TooFar(); Pos++)
                {
                    if (_d[Pos] == '\\') Pos++;
                    else if (_d[Pos] == '(') open++;
                    else if (_d[Pos] == ')' && --open == 0) { Pos++; break; }
                }
            }
            else if (b == '[') { depth++; Pos++; }
            else if (b == ']') { if (depth > 0) depth--; Pos++; }
            else if (IsDelim(b)) Pos++;
            else
            {
                int word = Pos;
                while (Pos < _d.Length && !IsWs(_d[Pos]) && !IsDelim(_d[Pos])) Pos++;
                var text = _d.AsSpan(word, Pos - word);
                if (text.SequenceEqual("endobj"u8) || text.SequenceEqual("obj"u8) || text.SequenceEqual("stream"u8) || text.SequenceEqual("endstream"u8)) return false;
            }
        }
    }

    /// <summary>
    /// The generation of the object most recently read by <see cref="ParseIndirect"/>, as the key of an
    /// encrypted object takes it: its low 16 bits.
    /// </summary>
    public int LastGeneration;

    /// <summary>The generation of that object as the file has it, to compare with what references to it give.</summary>
    public long Generation;

    /// <summary>
    /// Where the data of the stream most recently read by <see cref="ParseIndirect"/> starts and ends, when it
    /// ends where its /Length says. Null for any other object, and where the end had to be looked for.
    /// </summary>
    public (int Start, int End)? Data { get; private set; }

    /// <summary>How much of what <see cref="ParseIndirect"/> went over most recently is the data of a stream, which it does not read.</summary>
    public int PassedOver { get; private set; }

    /// <summary>
    /// The dictionary of the stream that <see cref="ParseIndirect"/> could not read last because its data has no
    /// end: the file is cut off in it, most often. Null after anything else.
    /// </summary>
    public PdfDictionary? WithoutEnd { get; private set; }

    /// <summary>Where the data of that stream starts.</summary>
    public int WithoutEndFrom { get; private set; }

    /// <summary>Parses "n g obj ... endobj" at the current position. Returns the object number.</summary>
    /// <param name="value">The object.</param>
    /// <param name="withData">
    /// False to read no further than the dictionary of a stream, which is then the value: its data is not
    /// looked for, so no other object is read to learn how long it is.
    /// </param>
    public int ParseIndirect(out PdfObject value, bool withData = true)
    {
        Data = null;
        PassedOver = 0;
        WithoutEnd = null;
        SkipWs();
        int at = Pos;
        if (!TryReadObjectStart(out long num, out long gen))
        {
            // Read once more, to say which of the three is not there.
            Pos = at;
            ReadLong();
            ReadLong();
            throw new PdfFormatException(Say($"An object should start at {At(at)} with its number, its generation and the word 'obj', and that word is not there."));
        }
        // A number that no object can have is given back as -1: whoever asked for a certain object then finds
        // that this is not it, and whoever only wants what stands here can still have it.
        int number = num is >= 0 and <= int.MaxValue ? (int)num : -1;
        string Who() => number > 0 ? Say($"object {number}") : "an object";
        ObjectNumber = Math.Max(0, number);
        // The key of an encrypted object takes the low 16 bits of the generation, which is all the format has.
        // A generation beyond 65,535 is read like any other: the object is used, and a reference that gives
        // another generation for it, as every reference then does, is reported when the two are compared.
        LastGeneration = (int)(gen & 0xFFFF);
        Generation = gen;
        value = ParseObject();
        SkipWs();
        // What was read without an entry is taken only where it is a dictionary and the object ends after it: the
        // dictionary of a stream may have lost what says how its data is packed, and damage to a bracket moves the end.
        if (Mended != null)
        {
            if (!(value is PdfDictionary && Match("endobj")))
                throw new PdfFormatException(Say($"{Who()} is not a dictionary that ends where it should once what cannot be read in it is left out."));
            // The object has ended. The word 'stream' right after its 'endobj' makes it no stream: it is the
            // dictionary that it is when nothing in it is left out.
            return number;
        }
        if (withData && value is PdfDictionary dict && Match("stream"))
        {
            if (Pos < _d.Length && _d[Pos] == '\r') Pos++;
            if (Pos < _d.Length && _d[Pos] == '\n') Pos++;
            int start = Pos;
            var stated = dict.Get("Length") as PdfNumber;
            long len = stated is null ? -1 : stated.AsLong;
            int end = -1;
            if (len >= 0 && len <= _d.Length - start)
            {
                Pos = start + (int)len;
                SkipWs();
                if (Match("endstream")) { end = start + (int)len; Data = (start, end); }
            }
            if (end < 0)
            {
                // /Length is missing or wrong: look for the keyword instead.
                int idx = _file is null ? IndexOf(_d, "endstream", start) : _file.EndOfStreamAfter(start);
                if (idx < 0)
                {
                    WithoutEnd = dict;
                    WithoutEndFrom = start;
                    throw new PdfFormatException(Say($"The stream of {Who()}, whose data starts at {At(start)}, has no 'endstream' after it: the file is cut off or the stream is damaged."));
                }
                end = idx;
                if (end > start && _d[end - 1] == '\n') end--;
                if (end > start && _d[end - 1] == '\r') end--;
                Pos = idx + 9;
                string wrong = stated is null
                    ? Say($"The stream of {Who()} does not say how long it is: it has no usable /Length.")
                    : Say($"The stream of {Who()} does not end where its /Length of {len} says.");
                _file?.Warn(PdfWarningKind.StreamLengthRepaired,
                    wrong + Say($" Its end was taken to be the next 'endstream', at byte {idx}, which makes it {end - start} bytes long. If its data holds that word, it is cut short there."),
                    number > 0 ? number : null, start);
            }
            PassedOver = end - start;
            value = new PdfStream(dict, new ReadOnlyMemory<byte>(_d, start, end - start)) { Origin = _file, OriginNumber = Math.Max(0, number) };
        }
        // Whether "endobj" follows is not looked at. An object without the word is whole all the same, so
        // nothing is lost and nothing is reported.
        return number;
    }

    internal static int IndexOf(byte[] d, string keyword, int from)
    {
        var k = Encoding.ASCII.GetBytes(keyword);
        int i = d.AsSpan(Math.Min(from, d.Length)).IndexOf(k);
        return i < 0 ? -1 : i + from;
    }

    internal static int LastIndexOf(byte[] d, string keyword)
    {
        return d.AsSpan().LastIndexOf(Encoding.ASCII.GetBytes(keyword));
    }
}

/// <summary>Reads the cross-reference data of a PDF and loads indirect objects on demand.</summary>
/// <remarks>
/// <para><b>Errors.</b> What a file says is checked where it is read, and what cannot be right is thrown as a
/// <see cref="PdfFormatException"/> that says what and where. The reader catches nothing else from itself:
/// an <see cref="IndexOutOfRangeException"/> or an <see cref="InvalidCastException"/> out of this code is a
/// defect of this code and reaches the caller as what it is.</para>
/// <para><b>Repairs.</b> Where the reader goes on in spite of damage, by rebuilding the cross-reference table
/// or by treating an object as null, it says so through <see cref="Warn"/>. In strict mode that throws.</para>
/// </remarks>
internal sealed partial class PdfReader
{
    /// <summary>What is said where there are no bytes at all to open.</summary>
    internal const string NothingInIt = "This is not a PDF file: there is nothing in it, not a single byte.";

    private struct Entry { public byte Type; public long A; public int B; }

    /// <summary>How often what a reference to an object of this file holds was set.</summary>
    internal long Replaced;

    /// <summary>A warning that waits for the object it is about to be asked for.</summary>
    private readonly record struct Held(PdfWarningKind Kind, string Message, int? ObjectNumber, long? Offset, Exception? Cause);

    /// <summary>
    /// The objects of an object stream. All of them are read when the first is asked for, because the stream
    /// is unpacked as a whole. What is wrong with one of them is told when that one is asked for.
    /// </summary>
    private sealed class ObjectStream
    {
        public PdfObject[] Objects = Array.Empty<PdfObject>();
        /// <summary>The number the stream gives for each of them, or -1 for a number no object can have.</summary>
        public int[] Numbers = Array.Empty<int>();
        /// <summary>By the place of the object in the stream: what reading it had to report.</summary>
        public Dictionary<int, List<Held>>? Held;
    }

    /// <summary>
    /// How much the data of one stream of the file may unpack to, and the object streams of the file taken
    /// together: <see cref="PdfOpenOptions.MaxDecodedSize"/>.
    /// </summary>
    public long MaxDecodedSize { get; }

    // What each object stream took, by its number, and the sums. A stream that is read again, after a rebuild for
    // one, counts once.
    private Dictionary<int, long>? _unpackedByStream;
    private long _objectStreamBytes;
    // What the object streams take besides the bytes they unpack to: see Charge.
    private long _objectStreamWork;
    private long MostObjectStreamWork => Math.Max(MaxDecodedSize, PdfOpenOptions.DefaultMaxDecodedSize) + 4L * _d.Length;
    // How many values the objects in the object streams may be made of, taken together. Two bytes can be a value, and in memory
    // it takes some 70 (a dictionary counts as three), so the bytes they unpack to say little of what they take. A value takes six bytes or more in real
    // files, and what holds many packs to about a tenth of its size: that is two for each byte of the file, and twice that is read.
    private long MostPackedValues => Math.Max(4L << 20, MaxDecodedSize / 64) + 4L * _d.Length;
    // What each object stream has of them, by its number, and the sum. One that is read again counts once.
    private Dictionary<int, long>? _valuesByStream;
    private long _packedValues;
    // What an object that cannot be read counts for. Saying what is wrong with one takes about as long as reading
    // a thousand bytes, and an object that is broken can be a single byte.
    private const int BrokenObject = 1024;
    // What each level that it is nested counts for besides: the exception leaves them one by one.
    private const int BrokenNesting = 128;
    // What a byte of an object counts for when it is read again. The bytes that are unpacked are counted by
    // themselves, and reading objects takes longer than unpacking them.
    private const int ReadAgain = 16;

    // To read an object, another may have to be read first: the length of a stream can be an object of its
    // own, and an object in an object stream needs that stream. In real files that goes two or three deep. A
    // file can be written so that it goes on for as many objects as it has, each a call inside the last, until
    // the stack is used up, which ends the process. So it stops here.
    private const int DeepestLoad = 32;

    private readonly byte[] _d;
    /// <summary>How long the file is.</summary>
    internal int Length => _d.Length;
    private readonly Dictionary<int, Entry> _xref = new(ByNumber.Instance);
    private readonly Dictionary<int, PdfRef> _refs = new(ByNumber.Instance);
    private readonly Dictionary<int, ObjectStream> _objStreams = new(ByNumber.Instance);
    // The object streams that are being read at this moment. One can need an object that is stored in itself.
    private readonly HashSet<int> _objStreamsInProgress = new(ByNumber.Instance);
    private bool _rebuilt;
    // How often the objects were found by reading through the file, and the objects that are being read at this moment.
    private int _rebuilds;
    // Set when the file has no catalog of its own that can be read, and a PDF in the data of one of its streams is
    // read instead: where that data is.
    private (int Start, int End)? _attached;
    private int _attachedTimes;
    // How much may still be read to find out what the objects are: one sum for the whole file, however often it is
    // read through. Objects do not run into each other, so reading them all reads the file once. A string that has
    // no end is read up to the end of the file, and a file can be nothing but the starts of such strings.
    private long _scanLeft;
    // Where something stands that cannot be read, in whatever way it is looked at: nothing looks at it again.
    private readonly HashSet<int> _broken = new();
    // Where the objects were looked for: the object that the file is cut off in, and where the version of it before that one is.
    private (int Number, int At, int Before)? _beforeTheCut;
    // NUXPDF-210. The objects that were read without an entry: the dictionary the entry was left out of, which is
    // the object or a dictionary inside it, the names the entry can have had, and the warning that told of it.
    // Whoever knows what that dictionary is asks: see EntryLost.
    private Dictionary<int, (PdfDictionary Dictionary, string[] Names, Held Said)>? _leftOut;

    // The objects that have come to _leftOut since the form was last asked whether it is looked through for them.
    private List<int>? _leftOutSince;

    /// <summary>
    /// Whether a name that an entry can have had is this one. A name that a changed byte cut in two has one
    /// character that is not known, and is taken only for a name of which three characters are.
    /// </summary>
    private static bool CanBe(string had, string name)
    {
        if (had == name) return true;
        if (had.Length != name.Length || name.Length < 4 || had.IndexOf(PdfParser.AnyOne) < 0) return false;
        for (int i = 0; i < name.Length; i++) if (had[i] != name[i] && had[i] != PdfParser.AnyOne) return false;
        return true;
    }

    private static string? Lost(string[] had, string[] names) => Array.Find(names, name => Array.Exists(had, one => CanBe(one, name)));

    /// <summary>Whether any object was read without an entry and has not been told of as one that lost it.</summary>
    internal bool AnEntryWasLeftOut => _leftOut is { Count: > 0 };

    /// <summary>
    /// Whether an object was read since this was last asked without an entry that can be one of these, and is not
    /// yet told of as one that lost it: the form is then looked through for it, once. False for every file with
    /// nothing left out, and for an entry that no form has.
    /// </summary>
    internal bool TakeLeftOutSince(string[] names)
    {
        if (_leftOutSince is not { Count: > 0 } since) return false;
        bool any = since.Exists(number => _leftOut!.TryGetValue(number, out var lost) && Lost(lost.Names, names) != null);
        since.Clear();
        return any;
    }

    /// <summary>
    /// NUXPDF-210. Says that an entry which was left out of an object is one that changes what the document shows
    /// or holds, where it is one of those that are given: the warning that told of the entry as a repair of the
    /// object is taken back, and one of the kind <see cref="PdfWarningKind.EntryLost"/> is given in its place.
    /// </summary>
    /// <param name="reference">What names the object.</param>
    /// <param name="dictionary">The object.</param>
    /// <param name="names">The entries that matter in an object of this kind.</param>
    /// <param name="more">What to add to the message, for the name of the entry.</param>
    internal void EntryLost(PdfObject? reference, PdfDictionary dictionary, string[] names, Func<string, string> more)
    {
        if (_leftOut is null || reference is not PdfRef { Number: > 0 } named || !_leftOut.TryGetValue(named.Number, out var lost) || !ReferenceEquals(lost.Dictionary, dictionary)) return;
        if (Lost(lost.Names, names) is not { } name) return;
        _leftOut.Remove(named.Number);
        _log.Withdraw(lost.Said.Kind, lost.Said.Message, lost.Said.ObjectNumber, lost.Said.Offset);
        _log.Add(PdfWarningKind.EntryLost, lost.Said.Message + " " + more(name), lost.Said.ObjectNumber, lost.Said.Offset);
    }
    // The objects that only another PDF has, one in the data of a stream for one, that is protected in its own way.
    private Dictionary<int, int>? _withheld;
    // The objects that were loaded while a rebuild reads through the file, before it knows where everything is.
    private List<int>? _loadedInScan;
    private readonly HashSet<int> _loading = new(ByNumber.Instance);
    // What was warned of where the table and an object stream did not agree, while the reader is being made.
    private List<(string Message, int Number)>? _saidOfTheTable;
    private int _loadDepth;

    private readonly PdfWarningLog _log;
    // Above zero while a rebuild only looks at what the objects of the file are. What it reads then is thrown
    // away, and is read again, and reported, when something asks for the object.
    private int _probing;
    // Set while an object of an object stream is read ahead of being asked for: what there is to report about
    // it is held here until it is.
    private List<Held>? _holding;
    // The first thing the file needed that NuxPdf cannot do, such as a filter it does not have.
    private PdfNotSupportedException? _unsupported;

    /// <summary>The first value that was not read because it is nested too deep: it can be why the file has no catalog.</summary>
    internal PdfFormatException? NestedTooDeep;

    // Set when a rebuild found no trailer, and when it found object streams it could not read.
    private bool _trailerLost, _objectStreamsLost;
    // Set when a rebuild found no trailer and the strings and streams of the file are those of an encrypted file, and
    // what it found of that, also where it is not certain: see LooksProtected.
    private bool _isProtected;
    private string? _saysOfProtection;

    public PdfDictionary Trailer { get; private set; } = new();

    /// <summary>Where the warnings of the file go. The document that is opened from the file has the same one.</summary>
    public PdfWarningLog Log => _log;

    /// <summary>
    /// Reports a repair or a loss: adds a warning, or in strict mode throws it as a
    /// <see cref="PdfFormatException"/>.
    /// </summary>
    internal void Warn(PdfWarningKind kind, string message, int? objectNumber = null, long? offset = null, Exception? cause = null)
    {
        if (_probing > 0) return;
        if (_holding != null) { _holding.Add(new Held(kind, message, objectNumber, offset, cause)); return; }
        _log.Add(kind, message, objectNumber, offset, cause);
    }

    private readonly string _password;
    // For the tests: see PdfOpenOptions.AsInABrowser.
    private readonly bool _asInABrowser;
    private Decryptor? _decryptor;
    // Whether the file is encrypted, and how, is decided once, while the reader is being made. A rebuild that
    // happens later, when an object turns out to be unreadable, must not decide it again.
    private bool _encryptionSettled;
    private bool _settingUpEncryption;
    // Set when the file's own encryption dictionary was read and cannot be used: a security handler, version or
    // filter this library does not have, a malformed dictionary, or a wrong password. Rebuilding the
    // cross-reference table cannot change what that dictionary says, so the error is final.
    private bool _encryptionRefused;

    public bool Encrypted => _decryptor != null;
    /// <summary>The protection of the file, which saving writes back; null for a file that is not protected.</summary>
    internal Decryptor? Decryptor => _decryptor;
    public bool OwnerAccess => _decryptor?.OwnerAccess ?? true;
    public PdfPermissions Permissions => _decryptor?.Permissions ?? PdfPermissions.All;

    // Must run before any object other than the encryption dictionary is loaded, because loaded objects are cached.
    // A file that says it is encrypted is never read as if it were plain: this makes a decryptor or throws. Reading
    // such a file without one gives text and streams that are noise, and saving it destroys the document.
    private void SetupEncryption()
    {
        // Resolving the encryption dictionary can itself start a rebuild, which calls this again.
        if (_encryptionSettled || _settingUpEncryption || _decryptor != null) return;
        _settingUpEncryption = true;
        try
        {
            var entry = Trailer["Encrypt"];
            if (entry is null or PdfNull) return;
            if (entry.Resolve() is not PdfDictionary enc)
                throw new PdfFormatException("The file says it is encrypted (its trailer has /Encrypt), but its encryption dictionary, which says how, is missing or damaged. The file cannot be decrypted.");
            var id = (Trailer.GetArray("ID") is { Count: > 0 } ids ? ids[0] as PdfString : null)?.Bytes ?? Array.Empty<byte>();
            try { _decryptor = new Decryptor(enc, id, _password, _asInABrowser); }
            // Thrown by the constructor of Decryptor where the password fits neither of the entries it is
            // checked against. Where the parser had to repair the dictionary, a string with characters that are
            // no digits for one, those entries may be what was damaged, and then a right password does not fit
            // either: that is told as well. It stays an error about the password, for the damage may be in
            // another entry, and then the file opens with the right one.
            catch (PdfPasswordException wrong) when (_password.Length > 0 && entry is PdfRef named && _log.Snapshot().Any(w => w.Kind == PdfWarningKind.ObjectRepaired && w.ObjectNumber == named.Number && w.Offset != null))
            {
                _encryptionRefused = true;
                throw new PdfPasswordException(wrong.Message + " The file's encryption dictionary, which passwords are checked against, was damaged and had to be repaired, so the password may be right all the same.");
            }
            catch { _encryptionRefused = true; throw; }
            // What the encryption dictionary leaves out or contradicts. In strict mode the first of these throws.
            foreach (string fault in _decryptor.Faults) Warn(PdfWarningKind.ObjectRepaired, fault);
        }
        finally { _settingUpEncryption = false; }
    }

    private bool _findingDocumentMetadata;

    /// <summary>
    /// Whether this object is the metadata of the document: the stream that the document catalog names as its
    /// /Metadata. It is the one stream that /EncryptMetadata false leaves in the clear. An object that is met while
    /// the catalog itself is being read is not it.
    /// </summary>
    internal bool IsDocumentMetadata(int num)
    {
        if (_findingDocumentMetadata) return false;
        _findingDocumentMetadata = true;
        try { return Trailer["Root"]?.Resolve() is PdfDictionary catalog && catalog["Metadata"] is PdfRef named && named.Number == num; }
        finally { _findingDocumentMetadata = false; }
    }

    /// <summary>
    /// The same bytes read once more, with the same password and limit: the file as it is before anything was done
    /// to the document. Saving compares with it where the file was opened without its owner password (NUXPDF-142).
    /// </summary>
    internal PdfReader Again() => new(_d, _password, new PdfWarningLog(_log.Strict), MaxDecodedSize);

    /// <summary>The SHA-256 of the bytes as they are now, which are the caller's where the file was opened from an array.</summary>
    internal byte[] HashOfTheBytes() => System.Security.Cryptography.SHA256.HashData(_d);

    public PdfReader(byte[] data, string password = "", PdfWarningLog? log = null, long maxDecodedSize = PdfOpenOptions.DefaultMaxDecodedSize, bool noteKeysTwice = false, bool asInABrowser = false)
    {
        _asInABrowser = asInABrowser;
        if (noteKeysTwice) KeysTwice = new(ReferenceEqualityComparer.Instance);
        _d = data;
        _password = password;
        _log = log ?? new PdfWarningLog(strict: false);
        MaxDecodedSize = maxDecodedSize;
        _scanLeft = PdfOpenOptions.DefaultMaxDecodedSize + 32L * data.Length;
        int header = PdfParser.IndexOf(data, "%PDF-", 0);
        if (data.Length == 0)
            throw new PdfFormatException(NothingInIt);
        if (header is < 0 or > 1024)
            throw new PdfFormatException("This is not a PDF file: the header '%PDF-', which a PDF starts with, is not within its first 1,024 bytes.");
        if (header > 0)
        {
            _placesFrom = WherePlacesAreCountedFrom(header);
            Warn(PdfWarningKind.HeaderMisplaced,
                Say($"The file does not start with the PDF header: {header} bytes come before '%PDF-'. They were passed over.") + (_placesFrom > 0
                    ? " The places the file gives for its table and its objects are counted from the header, as they were before those bytes were put in front."
                    : " The places the file gives for its table and its objects are counted from its first byte, as the file has them."),
                offset: 0);
        }

        // Why the cross-reference table cannot be used, when it cannot.
        string? reason = null;
        Exception? cause = null;
        try
        {
            LoadXref();
            SetupEncryption();
            if (Trailer.Get("Root") is not PdfDictionary catalog) reason = "The trailer it leads to does not name the document catalog (/Root).";
            else ReadTheStreamOfALastTableThatIsCutOff(catalog);
        }
        catch (PdfFormatException e) when (!_encryptionRefused && !e.IsRefusal) { reason = e.Message; cause = e; }
        // A cross-reference stream, or the object stream that holds the catalog, is packed in a way NuxPdf cannot unpack.
        catch (PdfNotSupportedException e) when (!_encryptionRefused) { reason = e.Message; cause = e; _unsupported = e; }
        if (reason != null)
        {
            Warn(PdfWarningKind.CrossReferenceRebuilt,
                "The cross-reference table of the file, which says where each object is, could not be used: " + reason + " The objects were found by reading through the whole file instead.", cause: cause);
            // Rebuild finds the objects by reading the whole file and, unless a decryptor exists already, sets
            // the encryption up from what it finds. What that throws is final.
            Rebuild();
        }
        // What a rebuild leaves to be said of a later save, it has said itself.
        if (_laterSave is { } save) Warn(save.Kind, save.Message, offset: save.At);
        _encryptionSettled = true;
        if (Trailer.Get("Root") is not PdfDictionary)
        {
            if (_unsupported != null)
                throw new PdfNotSupportedException("The document catalog of the file, which leads to its pages, cannot be read: " + _unsupported.Message, _unsupported);
            if (NestedTooDeep != null)
                throw new PdfFormatException("The file has no document catalog that can be read, which is what leads to its pages. A value in the file was not read, and the catalog can be what holds it: " + NestedTooDeep.Message, NestedTooDeep);
            throw new PdfFormatException("The file has no document catalog, which is what leads to its pages: none is named by its trailer, and none was found among its objects. The file is damaged beyond repair, or most of it is missing."
                // What says how a file is encrypted is often in the trailer itself, and object streams are encrypted as a whole.
                + (_trailerLost && _objectStreamsLost ? " It has object streams, which hold its objects in packed form, and they could not be read. The file may be protected with a password: the trailer that would say so is missing, and without it a protected file cannot be opened." : ""));
        }
        // The file would open, and its text and streams would be handed out as they stand in it.
        if (_isProtected)
            throw new PdfFormatException("The file has lost its trailer, which says whether a file is protected with a password, and what is left of it shows that it is: "
                + _saysOfProtection + ". That is what encryption leaves of them. What is needed to decrypt the file was in the trailer, so the file cannot be opened, with its password or without.");
        if (_saysOfProtection != null)
            Warn(PdfWarningKind.TrailerRepaired, "The file may be protected with a password. It has lost its trailer, which would say so, and "
                + _saysOfProtection + ", as encryption leaves them. If the file is protected, its text and the data of its streams are noise, and it cannot be read without its trailer.");
        // The trailer has to name the catalog and the document information as objects of their own. Where it
        // holds one of them itself, that is made an object here: saving writes it as one, with everything it
        // leads to.
        foreach (var (key, what) in new[] { ("Root", "the document catalog"), ("Info", "the document information") })
        {
            if (Trailer[key] is not PdfDictionary inPlace) continue;
            Warn(PdfWarningKind.TrailerRepaired,
                Say($"The trailer of the file holds {what} itself, where it has to name the object that holds it: its /{key} is a dictionary written in place, not a reference. It was made an object of its own, and is saved as one."));
            Trailer[key] = new PdfRef(inPlace);
        }
    }

    // Only direct values are looked at: nothing may be loaded through a reference before the encryption is set up.
    private static bool LooksLikeAnEncryptionDictionary(PdfObject obj) =>
        obj is PdfDictionary d && d["O"] is PdfString && d["U"] is PdfString && d["P"] is PdfNumber
        && (d["Filter"] is PdfName || d["V"] is PdfNumber);

    // The numbers of the objects that a file specification names as its embedded files, once they were looked
    // for. A rebuild finds the objects in other places, so it starts this over.
    private HashSet<int>? _embeddedFiles;
    private bool _findingEmbeddedFiles;

    /// <summary>
    /// Whether a file specification names this object as an embedded file: in its /EF, or in its /RF, which lists
    /// the files that go with one. Such a stream may leave out its /Type, and then nothing in it says what it is.
    /// Only a file that encrypts its attachments in another way than its other streams (/EFF) asks this. The
    /// first time, the whole file is read through for the answer: see <see cref="FindEmbeddedFiles"/>.
    /// </summary>
    internal bool IsEmbeddedFile(int num)
    {
        // What the search itself makes the reader load, the length of an object stream for one, is no attachment.
        if (_findingEmbeddedFiles) return false;
        if (_embeddedFiles is null)
        {
            _findingEmbeddedFiles = true;
            try
            {
                // The search can come upon an object that makes the reader rebuild. Then it starts over, once.
                HashSet<int> found;
                bool rebuilt;
                do { rebuilt = _rebuilt; found = FindEmbeddedFiles(); } while (rebuilt != _rebuilt);
                _embeddedFiles = found;
            }
            finally { _findingEmbeddedFiles = false; }
        }
        return _embeddedFiles.Contains(num);
    }

    /// <summary>
    /// Reads every object of the file once, as the file has it, and collects what the /EF and /RF entries of its
    /// dictionaries name. Nothing that is read is kept, decrypted for anyone else or reported: the data of streams
    /// is not touched, each object stream that holds objects is unpacked and its objects are let go again.
    /// </summary>
    /// <exception cref="PdfFormatException">The object streams unpack to more than <see cref="MaxDecodedSize"/>.</exception>
    private HashSet<int> FindEmbeddedFiles()
    {
        var files = new HashSet<int>(ByNumber.Instance);
        // An /EF, an /RF or a list in an /RF can be an object of its own. Such an object is read once the others
        // were: here with the number of steps that may lie between it and the streams.
        var holders = new Dictionary<int, int>(ByNumber.Instance);
        void Named(PdfObject value, int steps)
        {
            if (value is not PdfRef named) { Inside(value, steps); return; }
            files.Add(named.Number);
            if (steps > 0) holders[named.Number] = steps;
        }
        void Inside(PdfObject value, int steps)
        {
            if (steps > 0 && value is PdfDictionary d) foreach (var item in d.Entries.Values) Named(item, steps - 1);
            else if (steps > 0 && value is PdfArray a) foreach (var item in a.Items) Named(item, steps - 1);
        }
        // Only a file specification has attachments. A dictionary is one when its /Type says so, or when it has no
        // /Type and gives the name of a file. Any other dictionary may use the keys /EF and /RF for what it likes.
        // A name that is an object of its own is taken for one: reading it here would load an object.
        static bool IsFileSpecification(PdfDictionary d) => d["Type"] is { } type
            ? type is PdfName { Value: "Filespec" }
            : new[] { "F", "UF", "DOS", "Mac", "Unix" }.Any(key => d[key] is PdfString or PdfRef);
        // /EF holds the streams. /RF holds lists, and each list holds names and streams in turn.
        void Look(PdfObject value)
        {
            if (value is PdfArray a) foreach (var item in a.Items) Look(item);
            if (value is not PdfDictionary d) return;
            bool fileSpecification = IsFileSpecification(d);
            foreach (var (key, item) in d.Entries)
            {
                if (fileSpecification && key == "EF") Named(item, 1); else if (fileSpecification && key == "RF") Named(item, 2);
                Look(item);
            }
        }
        // The objects of an object stream. None when it cannot be read: then nothing else can read them either.
        PdfObject[] Packed(int num)
        {
            if (!_xref.TryGetValue(num, out var e) || e.Type != 1 || e.A <= 0 || e.A >= _d.Length) return [];
            try
            {
                var p = new PdfParser(_d, this, (int)e.A);
                if (p.ParseIndirect(out var obj) != num) return [];
                return _decryptor!.DecryptObject(obj, num, p.LastGeneration, this) is PdfStream s ? ParseObjectStream(s, num, letGo: true).Objects : [];
            }
            catch (PdfFormatException failure) when (!failure.IsRefusal) { return []; }
            catch (PdfNotSupportedException) { return []; }
        }
        // The objects with their numbers, an object stream after the other so that each is unpacked once.
        IEnumerable<(int Number, PdfObject Value)> Read(IEnumerable<KeyValuePair<int, Entry>> entries)
        {
            long from = 0;
            PdfObject[] packed = [];
            foreach (var (num, e) in entries.OrderBy(entry => entry.Value.Type == 2 ? entry.Value.A : 0))
            {
                if (e.Type == 1 && e.A > 0 && e.A < _d.Length)
                {
                    PdfObject? value = null;
                    try { if (new PdfParser(_d, this, (int)e.A).ParseIndirect(out var read, withData: false) == num) value = read; }
                    catch (PdfFormatException failure) when (!failure.IsRefusal) { }
                    if (value != null) yield return (num, value);
                }
                else if (e.Type == 2 && e.A is > 0 and <= int.MaxValue)
                {
                    if (e.A != from) packed = Packed((int)(from = e.A));
                    if (e.B >= 0 && e.B < packed.Length) yield return (num, packed[e.B]);
                }
            }
        }

        _probing++;
        try
        {
            foreach (var (_, value) in Read(_xref.ToArray())) Look(value);
            // A dictionary that is an object of its own, and then a list that is: two rounds at the most.
            for (int round = 0; round < 2 && holders.Count > 0; round++)
            {
                var open = new Dictionary<int, int>(holders, ByNumber.Instance);
                holders.Clear();
                foreach (var (num, value) in Read(_xref.Where(entry => open.ContainsKey(entry.Key)).ToArray())) Inside(value, open[num]);
            }
        }
        finally { _probing--; }
        return files;
    }

    public PdfRef GetRef(int num)
    {
        if (!_refs.TryGetValue(num, out var r)) _refs[num] = r = new PdfRef(() => Load(num), num, this);
        return r;
    }

    /// <summary>
    /// What <see cref="PdfObject.Resolve"/> gives for an object of this file that leads to no object: it is only a
    /// reference to another object, and so is that one, round in a circle or for more of them in a row than are
    /// followed. Reported as a warning, and the object is null from then on, so that it is saved as null. In
    /// strict mode it is thrown, each time the object is asked for.
    /// </summary>
    /// <param name="start">The reference that was followed, which is one of this file.</param>
    internal PdfObject EndOfChain(PdfRef start)
    {
        // What a rebuild reads while it only looks around is thrown away: nothing is reported and nothing changed.
        if (_probing > 0) return PdfNull.Instance;
        // The objects on the way, as far as they are followed. One that comes a second time closes a circle.
        var way = new List<PdfRef> { start };
        bool circle = false;
        while (!circle && way.Count < PdfObject.LongestChain && way[^1].Value is PdfRef next)
        {
            circle = way.Exists(passed => ReferenceEquals(passed, next));
            if (!circle) way.Add(next);
        }
        static string Name(PdfRef r) => r.Number > 0 ? Say($"object {r.Number}") : "an object made here";
        string from = start.Number > 0 ? Say($"Object {start.Number}") : "An object";
        Warn(PdfWarningKind.ObjectUnreadable, circle
            ? Say($"{from} is treated as null, so what it stood for is missing from the document: it is only a reference to another object, and following such references leads round in a circle ({string.Join(", then ", way.Take(8).Select(Name))}{(way.Count > 8 ? " and so on" : "")}), so there is no object at the end. The others in the circle are treated as null too.")
            : Say($"{from} is treated as null, so what it stood for is missing from the document: it is only a reference to another object, which is one again, and so on through {PdfObject.LongestChain} objects or more. No real file has that, and NuxPdf does not follow them further."),
            start.Number > 0 ? start.Number : null);
        // In a circle no object leads anywhere. In a row, the ones further on may be near enough to its end.
        foreach (var r in circle ? way : [start])
            if (ReferenceEquals(r.File, this)) r.Value = PdfNull.Instance;
        return PdfNull.Instance;
    }

    // Asked for by a reference that the file wrote, which gives a generation. The object has one too, and
    // the two have to agree: a reference with another generation leads to nothing by the rules of the format.
    // The reader follows it all the same, as other readers do, and says so. Whichever of the two is read
    // first, the reference or the object, the comparison is made when the second one is.
    public PdfRef GetRef(int num, int generation)
    {
        var r = GetRef(num);
        // What a rebuild reads while it only looks around is thrown away, old versions of objects included.
        if (_probing > 0) return r;
        if (r.Generation == PdfRef.Loaded)
        {
            long actual = _generations != null && _generations.TryGetValue(num, out long known) ? known : 0;
            if (actual != NoObject && actual != generation) WarnOfGeneration(num, generation, actual);
        }
        else if (r.Generation == PdfRef.NotAsked) r.Generation = generation;
        else if (r.Generation != generation)
        {
            // References that give different generations for one object: every one of them is compared.
            if (!(_alsoAsked ??= new Dictionary<int, List<int>>(ByNumber.Instance)).TryGetValue(num, out var others)) _alsoAsked[num] = others = new List<int>();
            if (!others.Contains(generation)) others.Add(generation);
        }
        return r;
    }

    // Stands for the generation of an object the file does not have, or that could not be read.
    private const long NoObject = long.MinValue;
    // The generation of each object that was read, where it is not 0, which it is in nearly every file.
    private Dictionary<int, long>? _generations;
    private Dictionary<int, List<int>>? _alsoAsked;

    private void WarnOfGeneration(int num, long asked, long actual) =>
        Warn(PdfWarningKind.ObjectRepaired,
            Say($"A reference in the file asks for object {num} with generation {asked}, and the file has that object with generation {actual}. By the rules of the format such a reference leads to nothing. NuxPdf follows it to the object all the same."), num);

    // The object was read: its generation is compared with what the references that were read before it give.
    private void NoteGeneration(int num, long actual)
    {
        if (!_refs.TryGetValue(num, out var r)) return;
        if (actual != NoObject)
        {
            // In strict mode the first of these throws, and nothing below is noted: whoever asks for the object
            // again is refused again.
            if (r.Generation >= 0 && r.Generation != actual) WarnOfGeneration(num, r.Generation, actual);
            if (_alsoAsked != null && _alsoAsked.TryGetValue(num, out var others))
                foreach (int other in others)
                    if (other != actual) WarnOfGeneration(num, other, actual);
        }
        _alsoAsked?.Remove(num);
        r.Generation = PdfRef.Loaded;
        if (actual != 0) (_generations ??= new Dictionary<int, long>(ByNumber.Instance))[num] = actual;
    }

    private PdfObject Load(int num)
    {
        if (_loadDepth >= DeepestLoad)
        {
            Warn(PdfWarningKind.ObjectUnreadable,
                Say($"Object {num} could not be read and is treated as null: to read it, more than {DeepestLoad} other objects would have to be read first, each for the one before it, which no real file needs."), num);
            NoteGeneration(num, NoObject);
            return PdfNull.Instance;
        }
        if (_loadDepth > StackLeft.NotAskedUpTo) StackLeft.IsEnough();
        // What is loaded here is kept, so it is read in earnest, and what is wrong with it is reported, also
        // when a rebuild that is only looking around, or the reading of an object stream, is what asked for it.
        int probing = _probing;
        var holding = _holding;
        _probing = 0;
        _holding = null;
        _loadDepth++;
        bool outermost = _loading.Add(num);
        _loadedInScan?.Add(num);
        try
        {
            var value = LoadAndReport(num, out long generation);
            NoteGeneration(num, generation);
            return value;
        }
        finally
        {
            _probing = probing; _holding = holding; _loadDepth--;
            if (outermost) _loading.Remove(num);
        }
    }

    private PdfObject LoadAndReport(int num, out long generation)
    {
        PdfFormatException failure;
        int rebuilds = _rebuilds;
        try
        {
            var value = LoadCore(num, out generation);
            // Reading it needed another object, and that one made the reader set the table aside. Where this
            // object is was taken from that table, so while the reader is being made it is read again, from
            // where it was found now. Later the object stays as it is: see Rebuild.
            if (rebuilds == _rebuilds || _encryptionSettled) return value;
            return LoadCore(num, out generation);
        }
        catch (PdfFormatException e) when (!e.IsRefusal) { failure = e; }
        if (!_rebuilt)
        {
            Warn(PdfWarningKind.CrossReferenceRebuilt,
                Say($"Object {num} could not be read from the place the cross-reference table gives for it: {failure.Message} The table was set aside, and the objects were found by reading through the whole file instead."),
                num, cause: failure);
            try { Rebuild(); return LoadCore(num, out generation); }
            catch (PdfFormatException e) when (!e.IsRefusal) { failure = e; }
        }
        if (EarlierVersion(num, failure, out generation) is { } earlier) return earlier;
        Warn(PdfWarningKind.ObjectUnreadable, Unreadable(num, "", failure.Message), num, cause: failure);
        generation = NoObject;
        return PdfNull.Instance;
    }

    private static string Unreadable(int num, string where, string reason) =>
        Say($"Object {num}{where} could not be read and is treated as null, so what it held is missing from the document: {reason}");

    // Throws when the cross-reference entry does not lead to the object, or the object cannot be read.
    /// <param name="num">The number of the object.</param>
    /// <param name="generation">The generation the file has it with, or <see cref="NoObject"/> when the file does not have it.</param>
    private PdfObject LoadCore(int num, out long generation)
    {
        generation = NoObject;
        // An object that the file does not have, or has given up, is null by the rules of the format.
        bool known = _xref.TryGetValue(num, out var e);
        if (!known || e.Type == 0)
        {
            if (!known && _withheld != null && _withheld.TryGetValue(num, out int there))
                Warn(PdfWarningKind.ObjectUnreadable,
                    Say($"Object {num} is missing from the document. An object with that number is at byte {there}, but it belongs to another PDF, which is attached to this one or has it attached, and which is protected in its own way: without that protection it cannot be read."), num, there);
            return PdfNull.Instance;
        }
        if (e.Type == 1)
        {
            if (e.A <= 0 || e.A >= _d.Length)
                throw new PdfFormatException(Say($"The table gives byte {(e.A > 0 ? e.A - _placesFrom : e.A)} for it{FromTheHeader}, and the file has {_d.Length} bytes."));
            var p = new PdfParser(_d, this, (int)e.A);
            int actual;
            PdfObject value;
            List<Held>? mended = null;
            (PdfDictionary In, string[] Names)? leftOut = null;
            PdfFormatException? unread = null;
            try { actual = p.ParseIndirect(out value); }
            // What says how the file is encrypted is used whole or not at all.
            catch (PdfFormatException failure) when (!failure.IsRefusal && !_settingUpEncryption) { (unread, actual, value) = (failure, -1, PdfNull.Instance); }
            // Not in the catch: what the first reading took of the stack is given back only behind it.
            if (unread != null)
            {
                if (ReadMended((int)e.A, out p, out mended, out leftOut) is not { } read) { ExceptionDispatchInfo.Throw(unread); throw unread; }
                (actual, value) = (p.ObjectNumber == num ? num : -1, read);
            }
            if (actual != num)
                throw new PdfFormatException(actual < 0
                    ? Say($"At byte {e.A}, where the table has it, the file has an object with a number that no object can have.")
                    : Say($"At byte {e.A}, where the table has it, the file has object {actual}."));
            if (mended != null) foreach (var w in mended) Warn(w.Kind, w.Message, w.ObjectNumber, w.Offset, w.Cause);
            generation = p.Generation;
            if (_decryptor != null) value = _decryptor.DecryptObject(value, num, p.LastGeneration, this);
            // Decrypting changes the strings of a dictionary and keeps the dictionary, so it is still the one.
            if (leftOut is { } lost) { (_leftOut ??= new(ByNumber.Instance))[num] = (lost.In, lost.Names, mended![^1]); (_leftOutSince ??= new()).Add(num); }
            return value;
        }
        if (e.A <= 0 || e.A > int.MaxValue)
            throw new PdfFormatException(Say($"The table has it in object stream {e.A}, a number no object can have."));
        int streamNum = (int)e.A;
        if (!_objStreams.TryGetValue(streamNum, out var stream))
        {
            if (!_objStreamsInProgress.Add(streamNum))
            {
                // The stream is being read at this moment, and needs this object for it: its own length, say.
                // No other place in the file has the object, so nothing is rebuilt for this.
                Warn(PdfWarningKind.ObjectUnreadable,
                    Unreadable(num, "", Say($"It is stored in object stream {streamNum}, and that stream cannot be read without it.")), num);
                return PdfNull.Instance;
            }
            try
            {
                // Read past the reference to it. A reference stays what it was resolved to once the program has
                // the document, and the program has not seen what only the reader asked for: a stream the table
                // does not have would stay null after the table is set aside. And what the program did see, or
                // put there, need not be this stream.
                if (Load(streamNum) is not PdfStream s)
                    throw new PdfFormatException(Say($"Object {streamNum}, which the table has as the object stream that holds it, is not a stream."));
                _objStreams[streamNum] = stream = ParseObjectStream(s, streamNum);
            }
            finally { _objStreamsInProgress.Remove(streamNum); }
        }
        if (e.B < 0 || e.B >= stream.Objects.Length)
            throw new PdfFormatException(Say($"The table has it as entry {e.B} of object stream {streamNum}, counted from 0, and that stream holds {stream.Objects.Length} objects."));
        // What reading the object had to report is told now that the object is asked for. The object is asked
        // for once: the reference to it keeps what it gets.
        if (stream.Held != null && stream.Held.TryGetValue(e.B, out var held))
        {
            // Taken off the list only once it has been told: in strict mode the first of them throws, and
            // whoever asks for the object again is refused again.
            foreach (var w in held)
            {
                // For an object that could not be read, what is held is the reason. Reading through the file
                // would find the same bytes again, so nothing is rebuilt for it.
                if (w.Kind == PdfWarningKind.ObjectUnreadable)
                    Warn(w.Kind, Unreadable(num, Say($", which is stored in object stream {streamNum},"), w.Message), num, cause: w.Cause);
                else Warn(w.Kind, w.Message, w.ObjectNumber ?? num, w.Offset, w.Cause);
            }
            stream.Held.Remove(e.B);
        }
        // The stream gives a number for each of its objects, and it has to be the one the table has the object
        // under. Where it is not, one of the two is wrong, and the object is used all the same.
        if (stream.Numbers[e.B] != num)
        {
            string said = Say($"The cross-reference table has object {num} as entry {e.B} of object stream {streamNum}, counted from 0, and the stream gives {(stream.Numbers[e.B] < 0 ? "a number that no object can have" : Say($"the number {stream.Numbers[e.B]}"))} for that entry. It is used as object {num} all the same.");
            Warn(PdfWarningKind.ObjectRepaired, said, num);
            // If the table is set aside while the reader is being made, the object is read again and this is no longer so.
            if (!_encryptionSettled && _probing == 0) (_saidOfTheTable ??= new()).Add((said, num));
        }
        // An object in an object stream has generation 0: there is nowhere to write another.
        generation = 0;
        return stream.Objects[e.B];
    }

    /// <summary>
    /// NUXPDF-140. Reads an object that could not be read a second time, as a dictionary without the entries that
    /// cannot be read: one or two, as one damaged byte makes them. An object in an object stream is not read so.
    /// This takes as long again as the first reading did, once for each time the object is read.
    /// </summary>
    /// <param name="at">Where the object is.</param>
    /// <param name="p">What read it.</param>
    /// <param name="said">What there is to report: what was left out, last, and what else reading it had to say.</param>
    /// <param name="leftOut">The names the entry can have had, where it was one of the object's own dictionary and not of one inside it.</param>
    /// <returns>The dictionary, or null when the object cannot be read so either.</returns>
    private PdfDictionary? ReadMended(int at, out PdfParser p, out List<Held> said, out (PdfDictionary In, string[] Names)? leftOut)
    {
        leftOut = null;
        p = new PdfParser(_d, this, at) { Mends = true };
        var outer = _holding;
        _holding = said = new List<Held>();
        try
        {
            p.ParseIndirect(out var value);
            if (p.Mended is null) return null;
            // Without what leads to the pages, the document would open as one that has none. Such a file is not read so.
            if (value is not PdfDictionary read) return null;
            if (read["Type"] is PdfName { Value: "Catalog" } && !read.ContainsKey("Pages") || read["Type"] is PdfName { Value: "Pages" } && !read.ContainsKey("Kids")) return null;
            foreach (var (message, where, _, _) in p.Mended) said.Add(new Held(PdfWarningKind.ObjectRepaired, message, p.ObjectNumber > 0 ? p.ObjectNumber : null, where, null));
            // A name that the dictionary has an entry of is not lost: /TU cut short to /T, beside the /T of the field.
            if (p.Mended is [.., var lost] && Array.FindAll(lost.Names, name => !lost.In.Entries.Keys.Any(key => CanBe(name, key))) is { Length: > 0 } names) leftOut = (lost.In, names);
            return read;
        }
        catch (PdfFormatException e) when (!e.IsRefusal) { return null; }
        finally { _holding = outer; }
    }

    /// <summary>
    /// The objects of an object stream. One that cannot be read is null, and that is among what is held for
    /// it: whether it matters is known only when something asks for the object.
    /// </summary>
    /// <param name="s">The object stream.</param>
    /// <param name="streamNum">Its object number, for messages.</param>
    /// <param name="letGo">Whether the objects are only looked at. They count beside those that are kept, of the same stream too, while they are read.</param>
    /// <exception cref="PdfFormatException">
    /// The stream cannot be read, or it brings what the object streams of the file unpack to beyond
    /// <see cref="MaxDecodedSize"/>; that one is a refusal, which nothing here catches.
    /// </exception>
    private ObjectStream ParseObjectStream(PdfStream s, int streamNum, bool letGo = false)
    {
        var from = Unpack(s, streamNum);
        int n = from.Numbers.Length;
        var result = new ObjectStream { Objects = new PdfObject[n], Numbers = from.Numbers };
        var outer = _holding;
        var held = new List<Held>();
        _holding = held;
        _valuesByStream ??= new Dictionary<int, long>(ByNumber.Instance);
        if (!letGo && _valuesByStream.Remove(streamNum, out long before)) _packedValues -= before;
        // Whether each object so far starts where the one before it ends, as the objects of a sound stream do.
        bool inARow = true;
        int ends = from.First;
        try
        {
            for (int i = 0; i < n; i++)
            {
                held.Clear();
                result.Objects[i] = ReadPacked(from, i, this, out var broken, out int end) ?? PdfNull.Instance;
                if (broken != null)
                {
                    held.Clear();
                    held.Add(new Held(PdfWarningKind.ObjectUnreadable, broken.Message, null, null, broken));
                }
                if (held.Count > 0) (result.Held ??= new Dictionary<int, List<Held>>())[i] = new List<Held>(held);
                inARow = inARow && broken is null && AfterSpace(from.Data, ends) == AfterSpace(from.Data, from.First + (int)from.Offsets[i]);
                ends = end;
            }
            if (!inARow) LeaveOutWhatStartsElsewhere(from, result);
        }
        finally
        {
            _holding = outer;
            // Reading one of its objects can make the reader read another object stream, which counts for itself.
            if (letGo) _packedValues -= from.Values; else _valuesByStream[streamNum] = from.Values;
        }
        return result;
    }

    /// <summary>An object stream as it was unpacked: its data, and which objects it says are where in it.</summary>
    private sealed record PackedObjects(int StreamNumber, byte[] Data, int First, int[] Numbers, long[] Offsets)
    {
        /// <summary>How many bytes the objects that were read so far took together, and how many values those have that were read to be kept.</summary>
        public long Read, Values;
    }

    /// <summary>Unpacks an object stream and reads the list it starts with, but none of its objects.</summary>
    /// <exception cref="PdfFormatException">As for <see cref="ParseObjectStream"/>.</exception>
    private PackedObjects Unpack(PdfStream s, int streamNum)
    {
        (_unpackedByStream ??= new Dictionary<int, long>(ByNumber.Instance)).TryGetValue(streamNum, out long before);
        Charge(streamNum, s.RawData.Length);
        // All the object streams together may unpack to as much as one stream may. This one gets what the
        // others have left, and unpacking stops there. Data that is not packed is not held to the limit, so the
        // others can have more than all of it.
        long others = _objectStreamBytes - before;
        var limit = DecodeLimit.ForObjectStreams(s, streamNum, Math.Max(0, MaxDecodedSize - others), MaxDecodedSize);
        byte[] data;
        try { data = Filters.Decode(s, limit); }
        // What was unpacked before it turned out that the rest cannot be counts too: otherwise many such streams
        // could each take as much as all of them may.
        catch (PdfFormatException e) when (!e.IsRefusal) { Unpacked(limit.Made); throw; }
        catch (PdfNotSupportedException) { Unpacked(limit.Made); throw; }
        // The same goes for what was unpacked on the way, for a stream that is packed several times.
        Unpacked(Math.Max(data.Length, limit.Between));
        void Unpacked(long bytes) { _unpackedByStream[streamNum] = bytes; _objectStreamBytes = others + bytes; }

        int n = s.Dictionary.GetInt("N", -1), first = s.Dictionary.GetInt("First", -1);
        // Each entry needs at least a few bytes, so a count beyond the data size is bogus.
        if (n < 0 || n > data.Length || first < 0 || first > data.Length)
            throw new PdfFormatException(Say($"Object stream {streamNum} says it holds {n} objects (/N) that start at byte {first} of its data (/First), and it has {data.Length} bytes of data. A number of -1 here stands for an entry that is missing."));
        var header = new PdfParser(data, this, 0, streamNum);
        // An entry is two numbers with white space between them, four bytes with the space that follows. The data
        // ends before a count that has no room for that, and reading it says so: no room is made for the rest.
        int room = (int)Math.Min(n, (data.Length + 1L) / 4);
        var numbers = new int[room];
        var offsets = new long[room];
        try
        {
            for (int i = 0; i < n; i++)
            {
                long number = header.ReadLong();
                offsets[i] = header.ReadLong();
                numbers[i] = number is >= 0 and <= int.MaxValue ? (int)number : -1;
            }
        }
        // Something in the list is no number. Where the list still has two entries for each object, and the
        // objects stand where the other entries say, those are what they were, and only the object with the
        // damaged entry is lost.
        catch (PdfFormatException e) when (!e.IsRefusal)
        {
            if (!ReadListAround(data.AsSpan(0, first), n, numbers, offsets) || !StandOneAfterTheOther(data, first, offsets, streamNum)) throw;
        }
        return new PackedObjects(streamNum, data, first, numbers, offsets);
    }

    // For an object of an object stream whose place in the list of the stream is no number.
    private const long NoPlace = long.MinValue;

    /// <summary>
    /// Reads the list of an object stream that has something in it that is no number: a number for each object
    /// and where it starts. Each is taken as what stands between white space, so one that is damaged takes the
    /// place of one number and no more. That holds only when the list has exactly two for each object: with one
    /// too few or too many, nothing says which belongs to which object, and nothing is read.
    /// </summary>
    private static bool ReadListAround(ReadOnlySpan<byte> list, int n, int[] numbers, long[] offsets)
    {
        long entries = 0;
        for (int at = 0; at < list.Length; entries++)
        {
            while (at < list.Length && PdfParser.IsWs(list[at])) at++;
            if (at == list.Length) break;
            while (at < list.Length && !PdfParser.IsWs(list[at])) at++;
        }
        if (entries != 2L * n) return false;
        for (int at = 0, k = 0; k < 2 * n; k++)
        {
            while (PdfParser.IsWs(list[at])) at++;
            int start = at;
            while (at < list.Length && !PdfParser.IsWs(list[at])) at++;
            bool sound = long.TryParse(list[start..at], NumberStyles.None, CultureInfo.InvariantCulture, out long value);
            if (k % 2 == 0) numbers[k / 2] = sound && value <= int.MaxValue ? (int)value : -1;
            else offsets[k / 2] = sound ? value : NoPlace;
        }
        return true;
    }

    /// <summary>
    /// Whether the objects of an object stream whose list is damaged stand where the rest of the list says: one
    /// after the other with white space between them, each at its place, from the first byte after the list to
    /// the end of the data. Damage that moved the data, a byte too many or too few, moves every object after it
    /// away from its place: then an entry leads into the middle of an object, and what is read there is something
    /// else than was saved. Nothing of such a stream is used. The data is read once for this, each time the
    /// stream is unpacked: that is in proportion to what unpacking it took, which has its limit.
    /// </summary>
    private bool StandOneAfterTheOther(byte[] data, int first, long[] offsets, int streamNum)
    {
        int at = first;
        foreach (long place in offsets)
        {
            while (at < data.Length && PdfParser.IsWs(data[at])) at++;
            if (at == data.Length || place != NoPlace && place != at - first) return false;
            var p = new PdfParser(data, null, at, streamNum) { MostValues = MostPackedValues, Secret = _decryptor != null };
            try { p.ParseObject(); }
            catch (PdfFormatException e) when (!e.IsRefusal) { return false; }
            if (p.Pos <= at) return false;
            at = (int)p.Pos;
        }
        while (at < data.Length && PdfParser.IsWs(data[at])) at++;
        return at == data.Length;
    }

    /// <summary>Where the next thing starts at a place or after it, past white space and comments.</summary>
    private static int AfterSpace(byte[] data, int at)
    {
        while (at < data.Length)
        {
            if (PdfParser.IsWs(data[at])) at++;
            else if (data[at] == '%') { while (at < data.Length && data[at] != '\n' && data[at] != '\r') at++; }
            else break;
        }
        return at;
    }

    /// <summary>
    /// NUXPDF-139. The list of an object stream can have a wrong digit that is still a digit. The object is then read
    /// from a place where it does not start: from the middle of another, or from the start of another, and what is
    /// read there can be a value like any other. This is looked at only where the objects of a stream were not found
    /// one after the other, which they are in a sound stream.
    ///
    /// The data is then read once from the first object on. Where it is as many objects as the list has, one after
    /// the other up to the end of the data, those are the places where objects start. A list that names each of them
    /// once, in whatever order, is used as it is. In any other, an object whose entry does not name the place that
    /// its turn in the list gives it is not used: it is null, and a warning says so when it is asked for. In a list
    /// of another order nothing gives an object its turn: there an object is not used whose entry names a place
    /// where none starts, or a place that another entry names too (NUXPDF-199). Where the
    /// data does not read so, for one because an object in it is damaged too, nothing shows which place is wrong, and
    /// the stream is used as it always was. This takes no longer than reading the objects of the stream did.
    /// </summary>
    private void LeaveOutWhatStartsElsewhere(PackedObjects from, ObjectStream result)
    {
        int n = from.Numbers.Length, at = from.First;
        var starts = new int[n];
        try
        {
            for (int i = 0; i < n; i++)
            {
                starts[i] = at = AfterSpace(from.Data, at);
                if (at == from.Data.Length) return;
                var p = new PdfParser(from.Data, null, at, from.StreamNumber) { MostValues = MostPackedValues, Secret = _decryptor != null };
                p.ParseObject();
                at = p.Pos;
            }
        }
        // One that goes past what may be read is no reason to refuse the file here: reading it in earnest is.
        catch (PdfFormatException) { return; }
        if (AfterSpace(from.Data, at) != from.Data.Length) return;
        long room = from.Data.Length - from.First;
        var named = new int[n];
        for (int i = 0; i < n; i++) named[i] = from.Offsets[i] >= 0 && from.Offsets[i] <= room ? AfterSpace(from.Data, from.First + (int)from.Offsets[i]) : -1;
        var inOrder = (int[])named.Clone();
        Array.Sort(inOrder);
        if (inOrder.AsSpan().SequenceEqual(starts)) return;
        // Where at least half of the entries name the start of their own object, the list is in the order of the
        // objects, and an entry that names another place is wrong. Otherwise the list has another order, which
        // it may have: then only a place where no object starts shows a fault.
        int own = 0;
        for (int i = 0; i < n; i++) if (named[i] == starts[i]) own++;
        bool byTurn = own * 2 >= n;
        // NUXPDF-199. In a list of another order, a place that two entries name is the start of one of them at
        // most: the other would be read as an object that it is not. Nothing in the list tells the two apart, so
        // neither is used, but for the document catalog and a group of pages, which the file names elsewhere:
        // without them the file cannot be opened at all, or has no pages.
        int catalog = byTurn ? -1 : TheCatalogOfTwoEntriesForOnePlace(from, result, named, inOrder, starts);
        if (!byTurn && catalog < 0) catalog = TheGroupOfPagesOfTwoEntriesForOnePlace(from, result, named, inOrder, starts);
        for (int i = 0; i < n; i++)
        {
            int same = byTurn || i == catalog ? -1 : Array.BinarySearch(inOrder, named[i]);
            bool twice = same > 0 && inOrder[same - 1] == named[i] || same >= 0 && same + 1 < n && inOrder[same + 1] == named[i];
            // One that could not be read has been told of.
            if (byTurn ? named[i] == starts[i] : !twice && Array.BinarySearch(starts, named[i]) >= 0) continue;
            if (result.Held != null && result.Held.TryGetValue(i, out var said) && said.Exists(w => w.Kind == PdfWarningKind.ObjectUnreadable)) continue;
            var wrong = new PdfFormatException(Say($"The list of object stream {from.StreamNumber}, which says where each of its objects starts, gives byte {from.Offsets[i]} of its objects for this one. The objects of the stream stand one after the other, and ") + (byTurn
                ? Say($"by them this one starts at byte {starts[i] - from.First}: a digit of the list is wrong. Which of the two is right cannot be told, so neither is used.")
                : twice && Array.BinarySearch(starts, named[i]) >= 0
                ? catalog >= 0 && named[catalog] == named[i]
                    ? Say($"the list gives that place for object {from.Numbers[catalog]} too: a digit of the list is wrong. The list is not in the order of the objects, so which of the two starts there cannot be told, and this one is not used.")
                    : "the list gives that place for another of them too: a digit of the list is wrong. The list is not in the order of the objects, so which of the two starts there cannot be told, and neither is used."
                : "none of them starts there: a digit of the list is wrong. The list is not in the order of the objects, so where this one starts cannot be told, and it is not used."));
            result.Objects[i] = PdfNull.Instance;
            (result.Held ??= new Dictionary<int, List<Held>>())[i] = [new Held(PdfWarningKind.ObjectUnreadable, wrong.Message, null, null, wrong)];
        }
    }

    /// <summary>
    /// NUXPDF-199. Of two entries that name one place neither is used, and where one of them is a group of pages,
    /// the document has no pages, which it had while both were used. A group of pages lists its pages, and each
    /// of those names the group it is in, by its number. So where the object at the place says it is a group of
    /// pages, and the pages it lists that are in this stream name one of the two as their group and never the
    /// other, that one is used. A page does not say its number so, and nothing tells two pages apart.
    /// </summary>
    /// <param name="from">The object stream.</param>
    /// <param name="result">Its objects.</param>
    /// <param name="named">The place each entry names, or -1.</param>
    /// <param name="inOrder">Those places in their order.</param>
    /// <param name="starts">Where the objects start, in their order.</param>
    /// <returns>The entry of the group of pages, or -1 when the object at the place is none, or its pages do not tell.</returns>
    private int TheGroupOfPagesOfTwoEntriesForOnePlace(PackedObjects from, ObjectStream result, int[] named, int[] inOrder, int[] starts)
    {
        int n = named.Length, twice = -1;
        for (int k = 1; k < n; k++)
        {
            if (inOrder[k] != inOrder[k - 1]) continue;
            if (twice >= 0) return -1;
            twice = inOrder[k];
        }
        if (twice < 0 || Array.BinarySearch(starts, twice) < 0) return -1;
        int first = Array.IndexOf(named, twice), second = Array.LastIndexOf(named, twice), entry = -1;
        if (from.Numbers[first] == from.Numbers[second] || from.Numbers[first] <= 0 || from.Numbers[second] <= 0) return -1;
        if (result.Objects[first] is not PdfDictionary group || group["Type"] is not PdfName { Value: "Pages" } || group["Kids"] is not PdfArray kids) return -1;
        if (result.Held != null && result.Held.TryGetValue(first, out var said) && said.Exists(w => w.Kind == PdfWarningKind.ObjectUnreadable)) return -1;
        // The first entry of each number, looked up once: a group can list very many pages.
        var entries = new Dictionary<int, int>(n, ByNumber.Instance);
        for (int k = 0; k < n; k++) entries.TryAdd(from.Numbers[k], k);
        foreach (var kid in kids.Items)
        {
            // Only a page whose own entry names a place where an object starts.
            if (kid is not PdfRef page || !entries.TryGetValue(page.Number, out int k) || Array.BinarySearch(starts, named[k]) < 0) continue;
            if (result.Objects[k] is not PdfDictionary child || child["Parent"] is not PdfRef parent) continue;
            int says = parent.Number == from.Numbers[first] ? first : parent.Number == from.Numbers[second] ? second : -1;
            if (says < 0) continue;
            if (entry >= 0 && entry != says) return -1;
            entry = says;
        }
        if (entry < 0) return -1;
        result.Held ??= new Dictionary<int, List<Held>>();
        if (!result.Held.TryGetValue(entry, out var of)) result.Held[entry] = of = new List<Held>();
        of.Add(new Held(PdfWarningKind.ObjectRepaired, Say($"The list of object stream {from.StreamNumber}, which says where each of its objects starts, gives byte {from.Offsets[entry]} of its objects for object {from.Numbers[entry]} and for another object: a digit of the list is wrong, and which of the two starts there cannot be told by the list. The object that starts there says it is a group of pages (/Type /Pages), and the pages it lists name object {from.Numbers[entry]} as the group they are in (/Parent), so it is used as that object."), from.Numbers[entry], null, null));
        return entry;
    }

    /// <summary>
    /// NUXPDF-199. Of two entries that name one place neither is used, and where one of them is the object that the
    /// trailer names as the document catalog, the file would be refused, which it was not while both were used. So
    /// that one is used where the object says what the trailer says: where the object at the place says it is a
    /// catalog, and otherwise where the object at the one start that no entry names says so, which is where the
    /// object of one of the two is. A warning says which was taken.
    /// </summary>
    /// <param name="from">The object stream.</param>
    /// <param name="result">Its objects, of which the catalog is set.</param>
    /// <param name="named">The place each entry names, or -1.</param>
    /// <param name="inOrder">Those places in their order.</param>
    /// <param name="starts">Where the objects start, in their order.</param>
    /// <returns>The entry of the catalog, or -1 when it is none of two that name one place, or no object says it is one.</returns>
    private int TheCatalogOfTwoEntriesForOnePlace(PackedObjects from, ObjectStream result, int[] named, int[] inOrder, int[] starts)
    {
        if (Trailer["Root"] is not PdfRef root) return -1;
        int n = named.Length, twice = -1, free = -1, entry = -1;
        for (int k = 1; k < n; k++)
        {
            if (inOrder[k] != inOrder[k - 1]) continue;
            // More than two entries for one place, or two such places, is more than one wrong digit makes.
            if (twice >= 0) return -1;
            twice = inOrder[k];
        }
        if (twice < 0 || Array.BinarySearch(starts, twice) < 0) return -1;
        for (int i = 0; i < n; i++)
        {
            if (named[i] != twice || from.Numbers[i] != root.Number) continue;
            if (entry >= 0) return -1;
            entry = i;
        }
        if (entry < 0 || result.Held != null && result.Held.TryGetValue(entry, out var said) && said.Exists(w => w.Kind == PdfWarningKind.ObjectUnreadable)) return -1;
        static bool SaysCatalog(PdfObject? value) => value is PdfDictionary d && d["Type"] is PdfName { Value: "Catalog" };
        string start = Say($"The list of object stream {from.StreamNumber}, which says where each of its objects starts, gives byte {from.Offsets[entry]} of its objects for object {root.Number} and for another object: a digit of the list is wrong, and which of the two starts there cannot be told. The trailer names object {root.Number} as the document catalog, and ");
        if (SaysCatalog(result.Objects[entry]))
        {
            result.Held ??= new Dictionary<int, List<Held>>();
            if (!result.Held.TryGetValue(entry, out var of)) result.Held[entry] = of = new List<Held>();
            of.Add(new Held(PdfWarningKind.TrailerRepaired, start + "the object that starts there says it is a catalog (/Type /Catalog), so it is used as that object.", root.Number, null, null));
            return entry;
        }
        foreach (int place in starts)
        {
            if (Array.BinarySearch(inOrder, place) >= 0) continue;
            if (free >= 0) return -1;
            free = place;
        }
        if (free < 0) return -1;
        // The object of one of the two starts where no entry says that one does.
        long stated = from.Offsets[entry];
        var told = _holding!;
        told.Clear();
        PdfObject? there;
        PdfFormatException? broken;
        from.Offsets[entry] = free - from.First;
        try { there = ReadPacked(from, entry, this, out broken); }
        finally { from.Offsets[entry] = stated; }
        if (broken != null || !SaysCatalog(there)) { told.Clear(); return -1; }
        result.Objects[entry] = there!;
        (result.Held ??= new Dictionary<int, List<Held>>())[entry] = [.. told, new Held(PdfWarningKind.TrailerRepaired, start + Say($"the object that starts at byte {free - from.First}, the one place in the stream that the list gives for no object, says it is a catalog (/Type /Catalog): that one is used as object {root.Number}."), root.Number, null, null)];
        told.Clear();
        return entry;
    }

    /// <summary>Reads one object of an object stream, or returns null and says why it cannot be read.</summary>
    /// <param name="from">The object stream.</param>
    /// <param name="i">Which of its objects, counted from 0.</param>
    /// <param name="file">This reader, or null to only look at the object: its references are then null, and nothing is reported.</param>
    /// <param name="broken">What is wrong with the object, or null.</param>
    /// <exception cref="PdfFormatException">Reading it goes past what <see cref="Charge"/> allows.</exception>
    private PdfObject? ReadPacked(PackedObjects from, int i, PdfReader? file, out PdfFormatException? broken) => ReadPacked(from, i, file, out broken, out _);

    /// <summary>Reads one object of an object stream and says where it ends, or returns null and says why it cannot be read.</summary>
    /// <param name="from">The object stream.</param>
    /// <param name="i">Which of its objects, counted from 0.</param>
    /// <param name="file">This reader, or null to only look at the object: its references are then null, and nothing is reported.</param>
    /// <param name="broken">What is wrong with the object, or null.</param>
    /// <param name="end">Where the object ends in the data of the stream, when it was read.</param>
    /// <exception cref="PdfFormatException">Reading it goes past what <see cref="Charge"/> allows.</exception>
    private PdfObject? ReadPacked(PackedObjects from, int i, PdfReader? file, out PdfFormatException? broken, out int end)
    {
        long room = from.Data.Length - from.First;
        PdfObject? value = null;
        broken = null;
        end = 0;
        long deepest = 0;
        if (from.Offsets[i] == NoPlace)
            broken = new PdfFormatException(Say($"The list of object stream {from.StreamNumber}, which says where each of its objects starts, is damaged where it should say that for this one: no number stands there."));
        else if (from.Offsets[i] < 0 || from.Offsets[i] > room)
            broken = new PdfFormatException(Say($"Object stream {from.StreamNumber} gives byte {from.Offsets[i]} of its objects for it, and has {room} bytes of objects."));
        else
        {
            int start = from.First + (int)from.Offsets[i];
            // The objects of a stream stand one after the other, so reading them all reads its data once. Where
            // many entries name one place, or objects run into each other, it is read again and again.
            long before = Math.Max(from.Read, from.Data.Length);
            var p = new PdfParser(from.Data, file, start, from.StreamNumber) { ObjectNumber = Math.Max(0, from.Numbers[i]), Secret = _decryptor != null,
                // Beyond this it is refused below.
                StopAt = start + before - from.Read + Math.Max(0, MostObjectStreamWork - _objectStreamWork) / ReadAgain,
                // What is only looked at is let go again, and is held to the bound by itself.
                MostValues = MostPackedValues - (file is null ? 0 : _packedValues) };
            try { value = p.ParseObject(); }
            catch (PdfFormatException e) when (!e.IsRefusal) { broken = e; }
            deepest = p.Deepest;
            end = p.Pos;
            from.Read += p.Pos - start;
            if (file != null) { from.Values += p.Values; _packedValues += p.Values; }
            if (from.Read > before) Charge(from.StreamNumber, ReadAgain * (from.Read - before));
        }
        if (broken != null) Charge(from.StreamNumber, BrokenObject + BrokenNesting * deepest);
        return value;
    }

    /// <summary>
    /// Counts what reading an object stream takes besides the bytes it unpacks to: its data as the file has it,
    /// what is read of its objects more than once, and the objects that cannot be read. In a file that is in order
    /// that is never more than the size of the file, and damage adds little to it. A file can be made to need far
    /// more: thousands of streams that each reach to the end of the file, or an entry for one large object given
    /// a hundred thousand times. So there is an end to it, as there is to what is unpacked.
    /// </summary>
    /// <exception cref="PdfFormatException">It is more than that: a refusal, which nothing here catches.</exception>
    private void Charge(int streamNum, long amount)
    {
        _objectStreamWork += amount;
        if (_objectStreamWork > MostObjectStreamWork)
            throw PdfFormatException.Refusal(
                Say($"The object streams of the file, which hold its objects in packed form, share their data, or hold so many broken objects that reading them takes far more than the size of the file accounts for: object stream {streamNum} went past what NuxPdf allows. It stops there, because a file can be made to use up time and memory this way."), null);
    }

    // What is added to every place the cross-reference table gives: 0, or for a file that has bytes before
    // its header, and counts from the header, the number of those bytes. It is added once, when the table is
    // read: the table that is kept has every object where it is in the bytes, as a rebuild finds them.
    private int _placesFrom;

    /// <summary>For a message that gives a place as the file states it: from where the file counts, when that is not its first byte.</summary>
    private string FromTheHeader => _placesFrom == 0 ? "" : Say($", counted from the header at byte {_placesFrom}");

    /// <summary>A place as the table states it, as a place in the bytes that were read.</summary>
    private long Placed(long stated) => stated > 0 ? stated + _placesFrom : stated;

    /// <summary>
    /// For a file that has bytes before its header: from where it counts the places it gives. A file that had
    /// bytes put in front of it, a web response saved with its headers for one, still counts from its header;
    /// a file that was written with those bytes counts from its first byte. Which it is, the table shows: it
    /// is read both ways, by the code that reads it in earnest, and each time the objects are counted that
    /// stand where the table then has them. The way that finds more of them is the one the file counts. When
    /// both find as many, which a file built for it can do with two tables, and when neither finds a table,
    /// the file is taken to count from its header.
    /// </summary>
    /// <returns>The number of bytes before the header, or 0.</returns>
    private int WherePlacesAreCountedFrom(int header) =>
        new PdfReader(this, 0).ObjectsWhereTheTableHasThem() > new PdfReader(this, header).ObjectsWhereTheTableHasThem() ? 0 : header;

    /// <summary>
    /// A reader that only reads the table of a file, to see what it leads to when its places are counted from
    /// a certain byte. What it reads and what it would report are thrown away with it, and it rebuilds nothing.
    /// </summary>
    private PdfReader(PdfReader of, int placesFrom)
    {
        _d = of._d;
        _password = "";
        _log = new PdfWarningLog(strict: false);
        MaxDecodedSize = of.MaxDecodedSize;
        _placesFrom = placesFrom;
        _rebuilt = true;
    }

    // How much of the file is looked at for the start of one object. Its number, its generation and the word
    // 'obj' take a dozen bytes; this leaves room for white space before them and keeps a table that points
    // every entry at one long run of white space from costing the length of that run for each.
    private const int ObjectStartWindow = 64;

    /// <summary>
    /// Reads the table and counts the objects that start where it has them. An object in an object stream is
    /// not counted: where it is does not depend on how places are counted.
    /// </summary>
    /// <returns>The count, or -1 when the table cannot be read.</returns>
    private int ObjectsWhereTheTableHasThem()
    {
        try { LoadXref(); }
        catch (PdfFormatException) { return -1; }
        catch (PdfNotSupportedException) { return -1; }
        var window = new byte[ObjectStartWindow];
        var p = new PdfParser(window, null);
        int found = 0;
        foreach (var (num, e) in _xref)
        {
            if (e.Type != 1 || e.A <= 0 || e.A >= _d.Length) continue;
            int length = (int)Math.Min(ObjectStartWindow, _d.Length - e.A);
            Array.Copy(_d, e.A, window, 0, length);
            // What is left of the window is white space, which ends a number as the end of the file does.
            Array.Clear(window, length, ObjectStartWindow - length);
            p.Pos = 0;
            if (p.StartsObject(num)) found++;
        }
        return found;
    }

    private void LoadXref()
    {
        int sx = PdfParser.LastIndexOf(_d, "startxref");
        if (sx < 0) throw new PdfFormatException("The file has no 'startxref' line, which says where the table is: the end of the file is missing or damaged.");
        var line = new PdfParser(_d, this, sx + 9);
        long stated = line.ReadLong();
        long offset = Placed(stated);
        if (offset <= 0 || offset >= _d.Length)
            throw new PdfFormatException(Say($"The 'startxref' line at byte {sx} gives byte {stated} for the table{FromTheHeader}, and the file has {_d.Length} bytes."));
        ReadTablesOfTheLastSave(offset, sx, line.Pos);
        LastTableAt = stated;
        var at = new PdfParser(_d, this, (int)offset);
        at.SkipWs();
        LastTableIsStream = !at.Match("xref");
    }

    /// <summary>For adding to the file: where its last table is, as its last 'startxref' line says, and whether that is a stream.</summary>
    internal long LastTableAt { get; private set; }
    /// <summary>The dictionaries that have a key twice, each with such a key, where that was asked for; else null.</summary>
    internal Dictionary<PdfDictionary, string>? KeysTwice { get; }
    internal bool LastTableIsStream { get; private set; }
    internal ReadOnlyMemory<byte> TheBytes => _d;
    /// <summary>The numbers of the objects that are written at a place in the file or after it.</summary>
    internal IEnumerable<int> WrittenFrom(long at) => _xref.Where(entry => entry.Value.Type == 1 && entry.Value.A >= at).Select(entry => entry.Key);
    /// <summary>The objects that are written by themselves, each with its place in the file.</summary>
    internal IEnumerable<(int Number, long At)> Places => _xref.Where(entry => entry.Value.Type == 1).Select(entry => (entry.Key, entry.Value.A));
    internal bool IsPacked(int number) => _xref.TryGetValue(number, out var entry) && entry.Type == 2;
    /// <summary>An object of the file as it was read, with what the protection of the file hides.</summary>
    internal PdfObject Decrypted(PdfObject value, int number, int generation) => _decryptor is null ? value : _decryptor.DecryptObject(value, number, generation, this);
    /// <summary>The highest number that a table of the file gives an entry.</summary>
    internal int HighestNumber => _xref.Count == 0 ? 0 : _xref.Keys.Max();
    /// <summary>The generation of an object of the file, by the object where it was read and else by the reference to it.</summary>
    internal int GenerationOf(PdfRef r) => r.Generation >= 0 ? r.Generation : _generations is not null && _generations.TryGetValue(r.Number, out long g) ? (int)g : 0;

    /// <summary>Reads the table at a place and the tables before it, each named by the one after it.</summary>
    /// <param name="offset">Where the table is.</param>
    /// <param name="end">Where that table ends: its trailer, or the data of the cross-reference stream.</param>
    /// <returns>Where the tables are that were read.</returns>
    private HashSet<long> ReadTablesFrom(long offset, out int end)
    {
        var visited = new HashSet<long>();
        // The streams that were read because a table names them for new readers (/XRefStm), and what they say.
        var named = new Dictionary<long, PdfDictionary>();
        bool first = true;
        end = 0;
        // A file that was changed after it was made has a table for each change. Each names the one before it.
        // A table that names one that has been read already closes a ring: every table of the ring has been
        // read, so nothing is missing, and the reading stops there.
        while (visited.Add(offset))
        {
            // Such a stream can also be the table before another one (/Prev). Its entries are there already then, and what is left
            // to follow is the table before it: without that, all that only older saves have was lost, and nothing said so (NUXPDF-271).
            HashSet<int>? free = null;
            int ends = 0;
            if (!named.TryGetValue(offset, out var dict)) dict = ReadXrefSection((int)offset, null, out free, out ends);
            if (first) { Trailer = dict; first = false; end = ends; }
            // A file written for readers old and new has, beside a table, a cross-reference stream that the
            // trailer of the table names (/XRefStm). It lists the objects that only new readers can read,
            // those in object streams, and the table has them as free, to hide them from old readers. So
            // for those objects the stream is what counts (ISO 32000-1, 7.5.8.4): an object it has in use
            // takes the place of the free entry of this table. Everything else stays first come, first kept.
            // The stream is looked at before the table that /Prev names. A /Prev of its own counts only where it is that table.
            if (dict.Get("XRefStm") is PdfNumber hybrid && Placed(hybrid.AsLong) is var stream && !visited.Contains(stream) && !named.ContainsKey(stream))
                named.Add(stream, ReadXrefSection(Within(hybrid, "/XRefStm", offset), free, out _, out _));
            if (dict.Get("Prev") is not PdfNumber prev) break;
            offset = Within(prev, "/Prev", offset);
        }
        visited.UnionWith(named.Keys);
        return visited;
    }

    // A place in the file that a cross-reference table gives for another one.
    private int Within(PdfNumber place, string entry, long table)
    {
        long offset = Placed(place.AsLong);
        if (offset <= 0 || offset >= _d.Length)
            throw new PdfFormatException(Say($"The table at byte {table} gives byte {place.AsLong} for an earlier part of it ({entry}){FromTheHeader}, and the file has {_d.Length} bytes."));
        return (int)offset;
    }

    /// <summary>Reads a cross-reference table with its trailer, or a cross-reference stream.</summary>
    /// <param name="offset">Where it is in the file.</param>
    /// <param name="hidden">For the stream that a table names with /XRefStm: the objects that table has as free.</param>
    /// <param name="free">For a table: the objects it added as free, or null when there are none.</param>
    /// <param name="end">Where it ends.</param>
    /// <returns>The trailer, or the dictionary of the stream.</returns>
    private PdfDictionary ReadXrefSection(int offset, HashSet<int>? hidden, out HashSet<int>? free, out int end)
    {
        free = null;
        end = offset;
        var p = new PdfParser(_d, this, offset);
        p.SkipWs();
        if (p.Match("xref"))
        {
            while (true)
            {
                p.SkipWs();
                if (p.Match("trailer")) break;
                int sectionAt = p.Pos;
                long start = p.ReadLong(), count = p.ReadLong();
                if (start < 0 || count < 0 || start + count > int.MaxValue)
                    throw new PdfFormatException(Say($"The table at byte {offset} has a part at byte {sectionAt} for {count} objects from number {start} on, which cannot be right."));
                for (long i = 0; i < count; i++)
                {
                    p.SkipWs();
                    int entryAt = p.Pos;
                    long off = p.ReadLong();
                    p.ReadLong(); // the generation, which this reader has no use for
                    p.SkipWs();
                    string kind = p.ReadKeyword();
                    if (kind is not ("n" or "f"))
                        throw new PdfFormatException(Say($"The table at byte {offset} has an entry at byte {entryAt} that says neither 'n', for an object in use, nor 'f', for a free one."));
                    // A free entry gives no place, and the number it gives is not used: nothing is kept of it.
                    if (_xref.TryAdd((int)(start + i), kind == "n" ? new Entry { Type = 1, A = Placed(off) } : default) && kind == "f")
                        (free ??= new HashSet<int>(ByNumber.Instance)).Add((int)(start + i));
                }
            }
            var trailer = p.ParseObject() as PdfDictionary ?? throw new PdfFormatException(Say($"The trailer of the table at byte {offset} is not a dictionary."));
            end = p.Pos;
            return trailer;
        }

        PdfObject obj;
        try { p.ParseIndirect(out obj); }
        catch (PdfFormatException e) when (!e.IsRefusal)
        {
            throw new PdfFormatException(Say($"Byte {offset}, where the table should be, has neither a table (the word 'xref') nor a cross-reference stream."), e);
        }
        if (obj is not PdfStream s || s.Dictionary.GetName("Type") != "XRef")
            throw new PdfFormatException(Say($"Byte {offset}, where the table should be, has an object that is not a cross-reference stream."));
        ReadXrefStream(s, offset, hidden);
        end = p.Pos;
        return s.Dictionary;
    }

    // How many objects the tables of the file may list in cross-reference streams. An entry there can take no room at all, as a row
    // of the same entries packs to next to nothing, and takes 40 bytes and more here. An object takes several bytes of a file,
    // also where it is packed, so no real file comes near this.
    private long MostListed => Math.Max(1 << 20, _d.Length);
    // A file that was saved many times lists its objects again in each save.
    private const int MostSaves = 16;
    // What the cross-reference streams listed so far, every save counted, and what they unpacked to.
    private long _listed, _listedBytes;

    /// <summary>What the tables and the packed objects that were read so far unpacked to.</summary>
    internal long UnpackedBytes => _listedBytes + _objectStreamBytes;

    private void ReadXrefStream(PdfStream s, int offset, HashSet<int>? hidden)
    {
        var data = Filters.Decode(s);
        PdfFormatException TooMany() => new(Say($"The cross-reference stream at byte {offset} brings the objects that the tables of the file list to more than a file of {_d.Length} bytes can hold."));
        if ((_listedBytes += data.Length) > MostObjectStreamWork) throw TooMany();
        if (s.Dictionary.GetArray("W") is not { Count: >= 3 } w)
            throw new PdfFormatException(Say($"The cross-reference stream at byte {offset} does not say how wide its fields are: it has no /W with three numbers."));
        static int Width(PdfArray w, int i) => w[i] is PdfNumber { Value: >= 0 and <= 8 } n ? (int)n.Value : -1;
        int w0 = Width(w, 0), w1 = Width(w, 1), w2 = Width(w, 2);
        if (w0 < 0 || w1 < 0 || w2 < 0 || w0 + w1 + w2 == 0)
            throw new PdfFormatException(Say($"The cross-reference stream at byte {offset} gives widths for its fields (/W) that cannot be right: each is 0 to 8 bytes, and not all are 0."));

        // Which objects the stream lists: pairs of a first number and a count, or else all from 0 up to /Size.
        PdfArray index;
        if (s.Dictionary.Get("Index") is { } stated)
        {
            if (stated is not PdfArray { Count: > 0 } pairs || pairs.Count % 2 != 0)
                throw new PdfFormatException(Say($"The cross-reference stream at byte {offset} has an /Index that is not pairs of a first object number and a count."));
            index = pairs;
        }
        else if (s.Dictionary.Get("Size") is PdfNumber size) index = new PdfArray(0, size.Value);
        else throw new PdfFormatException(Say($"The cross-reference stream at byte {offset} has neither /Index nor /Size, so it does not say which objects it lists."));

        int width = w0 + w1 + w2, pos = 0;
        for (int k = 0; k + 1 < index.Count; k += 2)
        {
            if (index[k] is not PdfNumber from || index[k + 1] is not PdfNumber counted || !(from.Value >= 0) || !(counted.Value >= 0) || !(from.Value + counted.Value <= int.MaxValue))
                throw new PdfFormatException(Say($"The cross-reference stream at byte {offset} does not say which objects it lists in a way that can be right: its /Index, or its /Size where it has no /Index, is not made of object numbers and counts."));
            int start = from.AsInt, count = counted.AsInt;
            if ((long)count * width > data.Length - pos)
                throw new PdfFormatException(Say($"The cross-reference stream at byte {offset} says it lists {count} objects from number {start} on, and its data ends before the last of them."));
            if (count > MostListed || (_listed += count) > MostSaves * MostListed) throw TooMany();
            for (int i = 0; i < count; i++)
            {
                long type = w0 == 0 ? 1 : Field(data, ref pos, w0);
                long a = Field(data, ref pos, w1);
                long b = Field(data, ref pos, w2);
                // An entry of a type the format does not have is a reference to nothing, as the format asks.
                // The place in an object stream is kept only when it can be one.
                var entry = new Entry { Type = (byte)(type is 1 or 2 ? type : 0), A = type switch { 1 => Placed(a), 2 => a, _ => 0 }, B = b is >= 0 and <= int.MaxValue ? (int)b : -1 };
                if (_xref.TryAdd(start + i, entry)) { if (_xref.Count > MostListed) throw TooMany(); }
                else if (entry.Type != 0 && hidden != null && hidden.Contains(start + i)) _xref[start + i] = entry;
            }
        }
    }

    private static long Field(byte[] d, ref int pos, int width)
    {
        long v = 0;
        for (int i = 0; i < width; i++) v = v << 8 | d[pos++];
        return v;
    }

    /// <summary>Recovers from a damaged cross-reference table by scanning the file for objects.</summary>
    private void Rebuild()
    {
        _rebuilt = true;
        _rebuilds++;
        _beforeTheCut = null;
        // What is found from here on is kept as where it is in the bytes, and told so.
        _placesFrom = 0;
        _xref.Clear();
        _objStreams.Clear();
        _embeddedFiles = null;
        // What the table that is set aside led to is let go with it, and is read again when it is asked for.
        // An object the table had as missing or as given up was resolved to null: an object stream, for one,
        // and then nothing in it could be read after the rebuild either (NUXPDF-29). That is done only while the
        // reader is being made, when nobody else has seen any of it yet. Later the document holds the objects,
        // changed perhaps, and they have to stay what they are: also an object the file had given up, which the
        // program saw as null, does not come back. The objects in object streams are found then all the same:
        // see LoadCore. One that is being read at this moment is read again by whoever reads it: see LoadAndReport.
        if (!_encryptionSettled)
        {
            foreach (var (number, reference) in _refs)
            {
                if (_loading.Contains(number)) continue;
                int again = number;
                reference.Forget(() => Load(again));
            }
            _generations?.Clear();
            _alsoAsked?.Clear();
            // What the table had in another place of an object stream than the stream says is read again too.
            foreach (var (message, number) in _saidOfTheTable ?? []) _log.Withdraw(PdfWarningKind.ObjectRepaired, message, number);
        }
        // Every object that stands by itself, in the order of the file, and whether two have the same number.
        var all = new List<(int Number, int At)>();
        bool replaced = false;
        var objKw = "obj"u8;
        int i = 0;
        while (true)
        {
            int rel = _d.AsSpan(i).IndexOf(objKw);
            if (rel < 0) break;
            int at = i + rel;
            i = at + 3;
            if (at + 3 < _d.Length && !PdfParser.IsWs(_d[at + 3]) && !PdfParser.IsDelim(_d[at + 3])) continue;
            int q = at - 1;
            if (q < 0 || !PdfParser.IsWs(_d[q])) continue;
            while (q >= 0 && PdfParser.IsWs(_d[q])) q--;
            int genEnd = q;
            while (q >= 0 && _d[q] >= '0' && _d[q] <= '9') q--;
            if (q == genEnd || q < 0 || !PdfParser.IsWs(_d[q])) continue;
            while (q >= 0 && PdfParser.IsWs(_d[q])) q--;
            int numEnd = q;
            while (q >= 0 && _d[q] >= '0' && _d[q] <= '9') q--;
            if (q == numEnd || (q >= 0 && !PdfParser.IsWs(_d[q]))) continue;
            if (!int.TryParse(Encoding.ASCII.GetString(_d, q + 1, numEnd - q), NumberStyles.None, CultureInfo.InvariantCulture, out int num)) continue;
            var here = new Entry { Type = 1, A = q + 1 };
            all.Add((num, q + 1));
            if (_xref.TryAdd(num, here)) continue;
            replaced = true;
            _xref[num] = here; // later definitions win
        }

        SayWhatARebuildTakesOfALaterSave(all);

        // Find the trailer information first: decryption depends on it.
        PdfDictionary? trailer = null;
        // A trailer whose /Root is missing or damaged. It still says whether the file is encrypted, and holds the
        // file identifier and the document information.
        PdfDictionary? partial = null;
        // What the trailer of an attached file names as its catalog, and where that trailer is.
        PdfRef? foreign = null;
        long foreignAt = -1;
        // The last trailer in the file that names a catalog, and where a protected file is that is not this one.
        PdfDictionary? last = null;
        long secretAt = -1;
        // Where a trailer, a cross-reference stream or an encryption dictionary in the data of a stream says that the
        // file it belongs to is protected, and whether something that may say so was not looked at.
        var protects = new List<int>();
        bool unseen = false;
        PdfDictionary? encryption = null;
        // The objects that say they are a catalog: their numbers, and where the table then has them.
        var catalogs = new List<(int Number, Entry Entry)>();
        var objectStreams = new List<int>();
        // Object streams that have no end, most often because the file is cut off in one.
        List<(int Number, PdfFormatException Failure)>? lost = null;
        // What says how the file is made up, and how it is encrypted.
        var tables = new List<(int Number, long At, PdfDictionary Dictionary)>();
        var encryptions = new List<(int Number, PdfDictionary Dictionary)>();
        // Where the data of streams is.
        var data = new List<(int Start, int End)>();
        Func<long, bool> inside;
        // The objects that only a protected file has. Nothing is said of them before it is known which file is read.
        Dictionary<int, int>? withheld = _withheld = null;
        // The objects that get their number back from one of an attached file.
        Dictionary<int, Entry>? own = null;
        // Whether the strings and streams of the objects are what they must be: see LooksProtected.
        var seen = new List<Seen>();
        _probing++;
        _loadedInScan = new List<int>();
        try
        {
            // Only a look at what each object is. One that cannot be read is passed over here: it is read
            // again, and reported, if something in the document asks for it.
            void Look(int number, Entry entry)
            {
                if (LookAt((int)entry.A, own != null, out var p, out var failure) is not { } obj)
                {
                    if (p.WithoutEnd?["Type"] is PdfName { Value: "ObjStm" }) (lost ??= new()).Add((number, failure!));
                    if (own is null && p.WithoutEnd is { } cut && SaysProtected(cut, false)) protects.Add((int)entry.A);
                    // A stream the file is cut off in still has its strings and the start of its data.
                    if (p.WithoutEnd is { } open) Judge(new PdfStream(open, new ReadOnlyMemory<byte>(_d, p.WithoutEndFrom, _d.Length - p.WithoutEndFrom)), open, (int)entry.A, seen, cut: true);
                    return;
                }
                if (own is null && p.Data is { } range) data.Add(range);
                var dict = obj as PdfDictionary ?? (obj as PdfStream)?.Dictionary;
                string? type = dict?.GetName("Type");
                if (type == "Catalog") catalogs.Add((number, entry));
                if (obj is PdfStream s && type == "XRef") tables.Add((number, entry.A, s.Dictionary));
                if (obj is PdfStream && type == "ObjStm")
                {
                    if (number > 0) objectStreams.Add(number);
                    else (lost ??= new()).Add((number, new PdfFormatException("It has the number 0, which no object can have.")));
                }
                if (LooksLikeAnEncryptionDictionary(obj)) encryptions.Add((number, (PdfDictionary)obj));
                if (own is null && dict != null && SaysProtected(dict, false)) protects.Add((int)entry.A);
                if (dict != null) Judge(obj, dict, (int)entry.A, seen);
            }
            foreach (var kv in _xref.ToArray()) Look(kv.Key, kv.Value);
            inside = InsideStreams(data, replaced ? all : null);
            int t = 0;
            while ((t = PdfParser.IndexOf(_d, "trailer", t)) >= 0)
            {
                t += 7;
                // The word can stand anywhere, in the text of a page for one. What follows it is a trailer only
                // when it reads as a dictionary that has what a trailer has; anything else is not what was looked for.
                if (LookAt(t, false, out _, out _, trailer: true) is not PdfDictionary td) continue;
                if (inside(t))
                {
                    if (SaysProtected(td, true)) protects.Add(t);
                    if (td["Root"] is PdfRef names) (foreign, foreignAt, last) = (names, t, td);
                    continue;
                }
                if (td.ContainsKey("Root")) last = trailer = td;
                else if (td.ContainsKey("Encrypt") || td.ContainsKey("ID") || td.ContainsKey("Info") || td.ContainsKey("Size")) partial = td;
            }
            // An object inside the data of a stream is one of another file, a PDF that is attached without being
            // packed for one, and does not take the place of an object of this file. One of a file that is
            // protected in its own way is not used at all: it would be noise.
            var secret = OfProtectedFiles(data, all, inside, protects, out secretAt, out unseen);
            int Rank(long at) => secret.Contains((int)at) ? 2 : inside(at) ? 1 : 0;
            own = new Dictionary<int, Entry>(ByNumber.Instance);
            if (replaced)
                foreach (var (number, where) in all)
                {
                    bool has = own.TryGetValue(number, out var better);
                    int now = Rank(has ? better.A : _xref[number].A), rank = Rank(where);
                    if (rank < now || rank == now && has) own[number] = new Entry { Type = 1, A = where };
                }
            foreach (int at in secret)
            {
                int number = all[FirstFrom(all, at)].Number;
                if (_xref[number].A == at && !own.ContainsKey(number)) (withheld ??= new(ByNumber.Instance))[number] = at;
            }
            if (own.Count > 0 || withheld != null)
            {
                bool Gone(int number) => own.ContainsKey(number) || withheld != null && withheld.ContainsKey(number);
                objectStreams.RemoveAll(Gone);
                tables.RemoveAll(t => own.ContainsKey(t.Number));
                encryptions.RemoveAll(e => Gone(e.Number));
                lost?.RemoveAll(l => Gone(l.Number));
                foreach (int number in withheld?.Keys.ToArray() ?? []) _xref.Remove(number);
                foreach (var (number, entry) in own) { _xref[number] = entry; Look(number, entry); }
            }
            // NUXPDF-199. The object that the file is cut off in, where it was saved before: see EarlierVersion. No
            // 'endobj' follows it, so it is not an object that is whole and empty, which is null by the format.
            if (replaced && all[^1] is var (cut, cutAt) && _xref.TryGetValue(cut, out var used) && used.Type == 1 && used.A == cutAt && PdfParser.IndexOf(_d, "endobj", cutAt) < 0)
                for (int k = all.Count - 2; k >= 0 && _beforeTheCut is null; k--)
                    // One in the data of a stream is that of another file.
                    if (all[k].Number == cut && Rank(all[k].At) <= Rank(cutAt)) _beforeTheCut = (cut, cutAt, all[k].At);
            // A trailer goes before the cross-reference streams, and of those the last goes first.
            for (int k = tables.Count - 1; k >= 0; k--)
            {
                var (_, at, table) = tables[k];
                if (!inside(at))
                {
                    if (!table.ContainsKey("Root")) partial ??= table;
                    else { trailer ??= table; last ??= table; }
                }
                else if (table["Root"] is PdfRef names)
                {
                    if (foreign is null) (foreign, foreignAt) = (names, at);
                    last ??= table;
                }
            }
            foreach (var (number, dictionary) in encryptions) if (!inside(_xref[number].A)) encryption = dictionary;
        }
        finally { _probing--; }
        var loaded = _loadedInScan;
        _loadedInScan = null;
        Trailer = trailer ?? partial ?? new PdfDictionary();
        _trailerLost = trailer is null && partial is null;
        // A file that lost its trailer, by being cut short for one, no longer says whether it is encrypted. An
        // encryption dictionary among its objects says that it is. Reading on as if it were plain would hand out
        // noise for its text and streams.
        // Only while the reader is being made: a rebuild after that must neither change the decision nor throw.
        if (trailer is null && !Trailer.ContainsKey("Encrypt") && encryption != null && !_encryptionSettled && _decryptor is null)
        {
            // The file identifier went with the trailer, and the key of revisions 2 to 4 is made from it. Any
            // other revision goes to the decryptor, which opens 5 and 6 and refuses the rest by name.
            if (encryption.GetInt("R") is >= 2 and <= 4 && Trailer.GetArray("ID") is not { Count: > 0 })
                throw new PdfFormatException("The file is encrypted, and its end, which holds what is needed to decrypt it, is missing. The file cannot be opened.");
            Trailer["Encrypt"] = encryption;
        }
        // Without a trailer and without an encryption dictionary nothing says that the file is protected. Its
        // strings and streams show it then: see LooksProtected. What follows from that is settled when it is known
        // that the file has a catalog, and which file is read, this one or one that is attached to it.
        _isProtected = false;
        _saysOfProtection = null;
        if (_trailerLost && !Trailer.ContainsKey("Encrypt") && !_encryptionSettled && _decryptor is null)
            _isProtected = LooksProtected(seen, inside, out _saysOfProtection);
        SetupEncryption();

        FindPackedObjects(objectStreams, inside, catalogs);
        // The length of a stream can be an object that is in an object stream, or that was taken from an attached
        // file at first. What was asked for before all that was known is read again; nobody else has seen it.
        foreach (int number in loaded)
            if (!_loading.Contains(number) && _refs.TryGetValue(number, out var early)) early.Forget(() => Load(number));

        // The last trailer in the file is that of a protected PDF that is attached to it. Where the file is not whole
        // without that PDF, most likely that is what somebody wants to read, and it asks for its password.
        bool asks = secretAt >= 0 && !_encryptionSettled && _decryptor is null && (last is null || last.ContainsKey("Encrypt"));
        var rootObject = Trailer.Get("Root") as PdfDictionary;
        bool named = rootObject != null;
        // When it is the catalog that made the reader rebuild, it is being read at this moment, and the reference to
        // it holds nothing yet. In an object stream it is found all the same, by whoever reads it.
        if (!named && Trailer["Root"] is PdfRef root && _loading.Contains(root.Number) && _xref.TryGetValue(root.Number, out var place) && place.Type == 2)
            named = HoldsDictionary(place);
        int? catalogNumber = null;
        // The object the trailer names. Where the catalog that is found is that one, the trailer did lead to it:
        // it only could not be read from where the table had it, which is what the rebuild was for.
        int? namedNumber = (Trailer["Root"] as PdfRef)?.Number;
        string says = "which says it is a catalog";
        bool Current(int number, Entry entry) => _xref.TryGetValue(number, out var now) && now.Type == entry.Type && now.A == entry.A && now.B == entry.B;
        long PlaceOf(Entry e) => e.Type == 2 ? _xref[(int)e.A].A : e.A;
        // A catalog inside the data of a stream is that of another file, which can be protected with a password. It
        // is used only with the trailer and the encryption dictionary that are there with it: see ReadAttached.
        // Once the file is open, its catalog and its protection are what they are.
        bool Attached(Entry e) => !_encryptionSettled && e.Type != 0 && inside(PlaceOf(e));
        long found = -1;
        // The object that is named can be a reference to another one.
        var step = Trailer["Root"] as PdfRef;
        for (int hops = 0; step != null && hops < DeepestLoad; hops++, step = _loading.Contains(step.Number) ? null : step.Value as PdfRef)
        {
            if (named && _xref.TryGetValue(step.Number, out var e) && Attached(e)) { named = false; found = PlaceOf(e); }
            else if (withheld != null && withheld.TryGetValue(step.Number, out int there)) found = there;
        }
        // An object that has neither the type nor the pages of a catalog is none, if it was one before.
        bool noCatalog = named && rootObject != null && !rootObject.ContainsKey("Pages") && rootObject.GetName("Type") != "Catalog";
        if (!named || noCatalog)
        {
            // The newest is used. One that a newer object with its number took the place of is none any more.
            if (!named)
                for (int c = catalogs.Count - 1; c >= 0 && catalogNumber is null; c--)
                    if (Current(catalogs[c].Number, catalogs[c].Entry) && !Attached(catalogs[c].Entry)) catalogNumber = catalogs[c].Number;
            if (catalogNumber is null && !_encryptionSettled)
            {
                // Then every catalog lost its number to a newer object that is none. That is damage, for a file has a
                // catalog: the newest of those is used. The ones that stand by themselves were not looked at yet.
                var known = catalogs.Where(c => c.Entry.Type == 1).Select(c => c.Entry.A).ToHashSet();
                _probing++;
                try
                {
                    for (int k = 0; replaced && k < all.Count; k++)
                    {
                        var (number, at) = all[k];
                        var entry = new Entry { Type = 1, A = at };
                        if (Current(number, entry) || known.Contains(at) || !MaySay("Catalog"u8, all, k)) continue;
                        if (LookAt(at, true, out _, out _, withData: false) is PdfDictionary old && old["Type"] is PdfName { Value: "Catalog" }) catalogs.Add((number, entry));
                    }
                }
                finally { _probing--; }
                var older = catalogs.Where(c => !Attached(c.Entry) && (!named || Trailer["Root"] is PdfRef r && r.Number == c.Number)).OrderBy(c => PlaceOf(c.Entry)).ToList();
                if (older.Count > 0)
                {
                    var (number, entry) = older[^1];
                    var now = _xref[number];
                    _xref[number] = entry;
                    catalogNumber = number;
                    if (!_loading.Contains(number)) GetRef(number).Forget(() => Load(number));
                    Warn(PdfWarningKind.ObjectUnreadable,
                        Say($"Object {number} is the document catalog, and the version of it that was saved last{(now.Type == 2 ? Say($", in object stream {now.A},") : "")} is not a catalog, so it is damaged. An earlier version of it is used, and what was changed in the document since then may be missing."), number);
                }
            }
            if (!named && catalogNumber is null && !_encryptionSettled)
            {
                // No object of the file says it is a catalog. An attached file most often has its catalog under the
                // number that the file has it under, so what its trailer names is better than nothing.
                if (foreign?.Value is PdfDictionary its && its.ContainsKey("Pages") && _xref.TryGetValue(foreign.Number, out var namesake) && !Attached(namesake))
                {
                    catalogNumber = foreign.Number;
                    says = _attached is null ? "which the trailer of an attached file names as one" : "which a trailer outside of it names as one";
                }
                else
                {
                    // An attached file that has a catalog is better than nothing, as when the whole file is in the
                    // data of a stream. One whose objects have the numbers of the file's own was not looked at.
                    if (found < 0 && catalogs.Count > 0) found = PlaceOf(catalogs.OrderBy(c => Current(c.Number, c.Entry)).ThenBy(c => PlaceOf(c.Entry)).Last().Entry);
                    // Its catalog may need its password to be read at all.
                    if (found < 0) found = foreignAt;
                    if (asks) found = last is null ? secretAt : foreignAt;
                    // One that leads to pages of the file itself, which are newer than its own, is used with them.
                    var others = catalogs.Where(c => Current(c.Number, c.Entry)).Select(c => c.Number).ToList();
                    int? other = others.Count == 0 ? null : foreign != null && others.Contains(foreign.Number) ? foreign.Number : others[^1];
                    if (!asks && other is { } theirNumber && GetRef(theirNumber).Value is PdfDictionary theirs && theirs["Pages"] is PdfRef tree && tree.Value is PdfDictionary pages && pages.ContainsKey("Kids")
                        && _xref.TryGetValue(tree.Number, out var top) && !Attached(top) && all.FindLast(o => o.Number == tree.Number).At == top.A) catalogNumber = other;
                    if (catalogNumber is null && ReadAttached(data, all, found, "document catalog")) return;
                    catalogNumber ??= other;
                    if (catalogNumber is null) Trailer.Remove("Root");
                }
            }
            if (catalogNumber is { } newest) Trailer["Root"] = GetRef(newest);
        }
        if (asks && Trailer.Get("Root") is PdfDictionary catalog && !HasPage(catalog) && ReadAttached(data, all, last is null ? secretAt : foreignAt, "page")) return;
        _withheld = withheld;
        // A file can be made so that this is not found out, and then noise must not pass for what the document says.
        if (unseen && _xref.Values.Any(e => e.Type == 1 && inside(e.A)))
            Warn(PdfWarningKind.ObjectUnreadable,
                "Objects that the file does not have itself were taken from a PDF in it, which is attached for one. That PDF may be protected with a password: finding out would take far more than the size of the file accounts for. What was taken from it can be noise.");
        if (!_encryptionSettled)
            foreach (int number in withheld?.Keys.ToArray() ?? [])
                if (!_loading.Contains(number) && _refs.TryGetValue(number, out var early)) early.Forget(() => Load(number));
        if (lost != null)
            foreach (var (number, failure) in lost.Where(stream => _xref[stream.Number].Type == 1))
            {
                _objectStreamsLost = true;
                Warn(PdfWarningKind.ObjectUnreadable, LostObjectStream(number, failure.Message), number, _xref[number].A, failure);
            }
        // Once the file is open, the document has its catalog and its information from the trailer it was
        // opened with. A rebuild after that changes neither, so it has nothing to say about the trailer.
        if (_encryptionSettled) return;
        if (trailer is null && partial is null)
            Warn(PdfWarningKind.TrailerRepaired, catalogNumber is null
                ? "The file has no trailer that could be read, which is where a PDF names its document catalog, and no catalog was found among its objects either."
                : Say($"The file has no trailer that could be read, which is where a PDF names its document catalog. Object {catalogNumber}, {says}, is used. What only the trailer names is not available: the document information (title, author and so on) and the file identifier."),
                catalogNumber);
        else if (catalogNumber != null && catalogNumber != namedNumber)
            Warn(PdfWarningKind.TrailerRepaired,
                Say($"The trailer of the file does not lead to a document catalog (its /Root is missing or damaged). Object {catalogNumber}, {says}, is used."), catalogNumber);
    }

    /// <summary>
    /// NUXPDF-199. A file that was saved again has an object several times, and where the objects are looked for,
    /// the one that stands last in the file is used. Where the file is cut off in that one, what it held would be
    /// missing: every page of the document, where it is the page, although the version of the save before it is
    /// whole. So the version before it is used, and only for that object: the last of the file, with no end. An
    /// object that is damaged anywhere else is null as it was, and so is one that is whole and empty, by which
    /// a save can give an object up: an earlier version of those would bring back what was taken out.
    /// One version is tried, so this takes no longer than reading one object.
    /// </summary>
    /// <param name="num">The number of the object.</param>
    /// <param name="failure">Why the version that stands last cannot be read.</param>
    /// <param name="generation">The generation of the version that is used.</param>
    /// <returns>The earlier version, or null when there is none that can be read.</returns>
    private PdfObject? EarlierVersion(int num, PdfFormatException failure, out long generation)
    {
        generation = NoObject;
        if (_beforeTheCut is not { } cut || cut.Number != num || !_xref.TryGetValue(num, out var last) || last.Type != 1 || last.A != cut.At) return null;
        _xref[num] = new Entry { Type = 1, A = cut.Before };
        try
        {
            var value = LoadCore(num, out generation);
            Warn(PdfWarningKind.ObjectUnreadable,
                Say($"Object {num} is the last of the file, at byte {cut.At}, and the file is cut off in it: {failure.Message} The object was saved before, and that earlier version of it, at byte {cut.Before}, is used. What the last save changed in it is missing from the document."), num, cut.At, failure);
            return value;
        }
        catch (PdfFormatException e) when (!e.IsRefusal) { _xref[num] = last; generation = NoObject; return null; }
    }

    /// <summary>
    /// Reads a PDF that is in the data of a stream in place of the file around it, which has no catalog that can be
    /// read. That is another file, with a trailer and perhaps a password of its own. So the objects are looked for
    /// again, and those of the attached file are then the file's own; what is outside of it only fills in what it lacks.
    /// </summary>
    /// <param name="data">Where the data of streams is.</param>
    /// <param name="all">Every object that stands by itself, in the order of the file.</param>
    /// <param name="found">Where its catalog is, or -1 when that is not known.</param>
    /// <param name="lacks">What the file around it does not have.</param>
    /// <returns>False when there is none, or this was done too often: files can be attached to each other without end.</returns>
    private bool ReadAttached(List<(int Start, int End)> data, List<(int Number, int At)> all, long found, string lacks)
    {
        // The innermost data that has the catalog. Without one it is the data that comes last and has any object: the
        // catalog can be anywhere in it.
        bool HasObject((int Start, int End) range)
        {
            int next = FirstFrom(all, range.Start);
            return next < all.Count && all[next].At < range.End;
        }
        var around = found >= 0
            ? data.Where(d => d.Start <= found && found < d.End).OrderBy(d => d.End - d.Start)
            : data.Where(d => (_attached is not { } now || d.Start > now.Start && d.End <= now.End) && HasObject(d)).OrderByDescending(d => d.End).ThenBy(d => d.Start);
        if (_attachedTimes >= 2 || around.Take(1).ToList() is not [var range]) return false;
        _attachedTimes++;
        _attached = range;
        // The password is asked for by the attached file, if it has one.
        _decryptor = null;
        Trailer = new PdfDictionary();
        Warn(PdfWarningKind.TrailerRepaired,
            Say($"The file has no {lacks} of its own that could be read. The data of the stream at byte {range.Start} holds the objects of another PDF, and that PDF is read in place of the file."), offset: range.Start);
        Rebuild();
        return true;
    }

    // Which object is the first that starts there or later.
    private static int FirstFrom(List<(int Number, int At)> all, int at)
    {
        int next = all.BinarySearch((0, at), Comparer<(int Number, int At)>.Create((x, y) => x.At.CompareTo(y.At)));
        return next < 0 ? ~next : next;
    }

    private void HasRead(long bytes)
    {
        if ((_scanLeft -= bytes) < 0)
            throw PdfFormatException.Refusal("The objects of the file, which has lost its cross-reference table, run into each other, for one because strings in them have no end: finding out what each of them is takes far more than the size of the file accounts for. NuxPdf stops there, because a file can be made to use up time this way.", null);
    }

    /// <summary>Reads an object, or what follows the word 'trailer', for a look at what it is. Null when it cannot be read.</summary>
    /// <param name="at">Where it starts.</param>
    /// <param name="extra">Whether this is more than one look at each object that is in use. One that is broken counts for the time that takes then.</param>
    /// <param name="p">What read it.</param>
    /// <param name="failure">Why it cannot be read; null as well when that was found out before.</param>
    /// <param name="trailer">Whether it is no object.</param>
    /// <param name="withData">Whether the data of a stream is looked for.</param>
    private PdfObject? LookAt(int at, bool extra, out PdfParser p, out PdfFormatException? failure, bool trailer = false, bool withData = true)
    {
        p = new PdfParser(_d, this, at);
        failure = null;
        if (_broken.Contains(at)) return null;
        PdfObject? found = null;
        try
        {
            if (trailer) found = p.ParseObject();
            else if (p.ParseIndirect(out var obj, withData) >= 0 || withData) found = obj;
        }
        catch (PdfFormatException e) when (!e.IsRefusal) { failure = e; }
        HasRead(p.Pos - at - p.PassedOver);
        if (failure is null) return found;
        // Whether a stream has an end can depend on where its length is found.
        if (p.Data is null && p.WithoutEnd is null) _broken.Add(at);
        if (extra) HasRead(BrokenObject + BrokenNesting * p.Deepest);
        return null;
    }

    // Whether an object may have a word in it, by the text up to the next one. The next one can be in a string of it.
    private bool MaySay(ReadOnlySpan<byte> word, List<(int Number, int At)> all, int k)
    {
        var text = _d.AsSpan(all[k].At, (k + 1 < all.Count ? all[k + 1].At : _d.Length) - all[k].At);
        return text.IndexOf(word) >= 0 || text.IndexOfAny("(%#"u8) >= 0;
    }

    // Whether the page tree leads to any page. A tree that has thousands of nodes and none among them is given up.
    private bool HasPage(PdfDictionary catalog)
    {
        var (seen, open) = (new HashSet<PdfObject>(ReferenceEqualityComparer.Instance), new Stack<PdfObject?>());
        open.Push(catalog["Pages"]);
        for (int looked = 0; open.Count > 0 && looked < 10_000; looked++)
        {
            if (open.Pop()?.Resolve() is not PdfDictionary node || !seen.Add(node)) continue;
            if (node["Kids"]?.Resolve() is PdfArray kids)
                for (int k = Math.Min(kids.Count, 10_000) - 1; k >= 0; k--) open.Push(kids[k]);
            else if (node.GetName("Type") != "Pages") return true;
        }
        return false;
    }

    // Whether a dictionary tells that the file it belongs to is protected.
    private static bool SaysProtected(PdfDictionary d, bool trailer) =>
        (trailer || d["Type"] is PdfName { Value: "XRef" }) && d["Encrypt"] is not (null or PdfNull) || LooksLikeAnEncryptionDictionary(d);

    /// <summary>
    /// The objects of the PDFs in the file that are protected, except for the one that is being read: that one has
    /// its decryptor, and the others would need their own. By where they are.
    /// </summary>
    /// <param name="data">Where the data of streams is.</param>
    /// <param name="all">Every object that stands by itself, in the order of the file.</param>
    /// <param name="inside">Whether a place is inside the data of a stream, or outside of the attached file that is read.</param>
    /// <param name="says">Where trailers and objects that are in use say that the file they belong to is protected.</param>
    /// <param name="at">Where the last file in the data of a stream says that it is protected, or -1.</param>
    /// <param name="unseen">Whether there was too much to look at.</param>
    private HashSet<int> OfProtectedFiles(List<(int Start, int End)> data, List<(int Number, int At)> all, Func<long, bool> inside, List<int> says, out long at, out bool unseen)
    {
        at = -1;
        var result = new HashSet<int>();
        // What the file that is read says of itself is not inside.
        says.RemoveAll(place => !inside(place));
        // An object that is not in use, because another has its number, can say so too. Reading them all takes no longer
        // than the file is long, unless one runs into the next. The bound is its own: no file is refused for it.
        long before = _scanLeft;
        _scanLeft = _d.Length + (16 << 20);
        unseen = false;
        for (int k = 0; k < all.Count; k++)
        {
            int place = all[k].At;
            if (_xref[all[k].Number].A == place || !inside(place)) continue;
            // The text up to the next object. A character of a name can be written as a number, after '#', and the
            // next object can be in a string or a comment of this one.
            var text = _d.AsSpan(place, (k + 1 < all.Count ? all[k + 1].At : _d.Length) - place);
            if (text.IndexOf("/Encrypt"u8) < 0 && text.IndexOf("/Standard"u8) < 0 && text.IndexOfAny("(%#"u8) < 0) continue;
            try { if (LookAt(place, true, out _, out _, withData: false) is PdfDictionary d && SaysProtected(d, false)) says.Add(place); }
            catch (PdfFormatException e) when (e.IsRefusal) { unseen = true; break; }
        }
        _scanLeft = before;
        if (says.Count == 0) return result;
        says.Sort();
        at = says[^1];
        // The data around a place that starts last is that of the file the place belongs to, or none.
        var ranges = data.Distinct().OrderBy(d => d.Start).ThenByDescending(d => d.End).ToList();
        int[] Around(IReadOnlyList<int> places)
        {
            var around = new int[places.Count];
            var open = new Stack<int>();
            for (int i = 0, r = 0; i < around.Length; i++)
            {
                for (; r < ranges.Count && ranges[r].Start <= places[i]; r++) open.Push(r);
                while (open.Count > 0 && ranges[open.Peek()].End <= places[i]) open.Pop();
                around[i] = open.Count > 0 ? open.Peek() : -1;
            }
            return around;
        }
        var files = Around(says).ToHashSet();
        var of = Around(all.ConvertAll(o => o.At));
        for (int i = 0; i < of.Length; i++) if (files.Contains(of[i])) result.Add(all[i].At);
        return result;
    }

    private static string LostObjectStream(int num, string reason) =>
        Say($"Object stream {num}, which holds other objects in packed form, could not be read, so the objects in it are missing from the document, or an earlier version of them is used: {reason}");

    /// <summary>
    /// Finds the objects in the object streams of the file, for a rebuild that has found those that stand by
    /// themselves, and the catalogs among them.
    /// </summary>
    /// <remarks>
    /// <para>What was saved last stands last in the file. So of several objects with one number, the one that is
    /// used is the last, whether it stands by itself or in an object stream, which is as new as its stream.</para>
    /// <para>Two things do not follow that rule. The number of an object stream stays that of the stream, since
    /// no object in a stream can have it by the rules of the format: a number that is given out again gets another
    /// generation than 0, and objects in streams have none. And an object that cannot be read does not take the
    /// place of one that is there.</para>
    /// <para>What this takes is held to the limits for unpacking: see <see cref="Unpack"/> and
    /// <see cref="Charge"/>. Each stream is read once, for the list of what it holds. Its objects are read only
    /// where a catalog may be among them or one of them is in the way of another, and are not kept. The stream
    /// that another one is said to continue (/Extends) is not looked at: every stream is found by itself.</para>
    /// </remarks>
    /// <param name="objectStreams">The numbers of the object streams.</param>
    /// <param name="inside">Whether a place in the file is inside the data of a stream: see <see cref="InsideStreams"/>.</param>
    /// <param name="catalogs">The catalogs that stand by themselves. Those in object streams are added, and all are put in order, the newest last.</param>
    private void FindPackedObjects(List<int> objectStreams, Func<long, bool> inside, List<(int Number, Entry Entry)> catalogs)
    {
        // An object of an attached file counts as older than everything that is not, and only fills in what is missing.
        long Age(long at) => inside(at) ? at - _d.Length : at;
        long AgeOf(Entry e) => Age(e.Type == 2 ? _xref[(int)e.A].A : e.A);

        var streams = new HashSet<int>(objectStreams, ByNumber.Instance);
        foreach (int num in objectStreams.OrderBy(num => inside(_xref[num].A)).ThenBy(num => _xref[num].A))
        {
            // An object of this file has the number: see below.
            if (!streams.Contains(num)) continue;
            Exception? failure = null;
            List<(int Number, PdfFormatException Reason)>? passedOver = null;
            long at = _xref[num].A, age = Age(at);
            // Read to learn which objects the stream holds. The stream is read again when one of them is asked for.
            _probing++;
            try
            {
                if (UnpackAt(num, at) is not { } packed) continue;
                // A name can have any of its characters written as a number, after the character '#'.
                bool mayHoldCatalog = packed.Data.AsSpan().IndexOf("Catalog"u8) >= 0 || packed.Data.AsSpan().Contains((byte)'#');
                for (int k = 0; k < packed.Numbers.Length; k++)
                {
                    int number = packed.Numbers[k];
                    if (number < 0) continue;
                    bool taken = _xref.TryGetValue(number, out var other);
                    if (taken && AgeOf(other) >= age) continue;
                    bool isStream = streams.Contains(number);
                    if (isStream && (age < 0 || !inside(other.A))) continue;
                    PdfFormatException? broken = null;
                    var value = taken || mayHoldCatalog ? ReadPacked(packed, k, null, out broken) : null;
                    if (taken && value is null)
                    {
                        if (age >= 0 && broken != null) (passedOver ??= new()).Add((number, broken));
                        continue;
                    }
                    // The streams of an attached file come last, so nothing was taken from this one yet.
                    if (isStream) streams.Remove(number);
                    var entry = new Entry { Type = 2, A = num, B = k };
                    _xref[number] = entry;
                    if (value is PdfDictionary d && d["Type"] is PdfName { Value: "Catalog" }) catalogs.Add((number, entry));
                }
            }
            catch (PdfFormatException e) when (!e.IsRefusal) { failure = e; }
            catch (PdfNotSupportedException e) { failure = e; _unsupported ??= e; }
            finally { _probing--; }
            foreach (var (number, reason) in passedOver ?? [])
                Warn(PdfWarningKind.ObjectUnreadable,
                    Say($"Object {number} was saved again in object stream {num}, and that version of it could not be read. The earlier version is used, and what was changed in it since then is missing from the document: {reason.Message}"), number, cause: reason);
            // Nothing will ask for the stream itself, and the objects in it are not found any other way.
            if (failure is null) continue;
            _objectStreamsLost = true;
            // One of an attached file is no loss to this one, and is packed or protected in its own way.
            if (age >= 0) Warn(PdfWarningKind.ObjectUnreadable, LostObjectStream(num, failure.Message), num, at, failure);
        }
        // In order of age, and as they were found where that is the same: in one object stream.
        var inOrder = catalogs.OrderBy(c => AgeOf(c.Entry)).ToList();
        catalogs.Clear();
        catalogs.AddRange(inOrder);
    }

    // Where the file has the word, in order.
    private List<int>? _endsOfStreams;

    /// <summary>
    /// The next 'endstream' in the file, or -1. A file can have a hundred thousand streams that are missing
    /// theirs, and looking through the rest of the file for each would take hours: the file is looked through once.
    /// </summary>
    internal int EndOfStreamAfter(int start)
    {
        if (_endsOfStreams is null)
        {
            _endsOfStreams = new List<int>();
            for (int at = 0; (at = PdfParser.IndexOf(_d, "endstream", at)) >= 0; at += 9) _endsOfStreams.Add(at);
        }
        int next = _endsOfStreams.BinarySearch(start);
        if (next < 0) next = ~next;
        return next < _endsOfStreams.Count ? _endsOfStreams[next] : -1;
    }

    // The object stream that starts at this place of the file, read for a look at it; null when it is no stream.
    private PackedObjects? UnpackAt(int num, long at)
    {
        var p = new PdfParser(_d, this, (int)at);
        p.ParseIndirect(out var obj);
        if (_decryptor != null) obj = _decryptor.DecryptObject(obj, num, p.LastGeneration, this);
        return obj is PdfStream s ? Unpack(s, num) : null;
    }

    // Whether an object that the table has in an object stream is a dictionary. Nothing is kept or reported.
    private bool HoldsDictionary(Entry entry)
    {
        _probing++;
        try { return UnpackAt((int)entry.A, _xref[(int)entry.A].A) is { } packed && ReadPacked(packed, entry.B, null, out _) is PdfDictionary; }
        catch (PdfFormatException e) when (!e.IsRefusal) { return false; }
        catch (PdfNotSupportedException) { return false; }
        finally { _probing--; }
    }

    /// <summary>Tells whether a place in the file is inside the data of a stream, so that what stands there is no object of this file.</summary>
    /// <param name="data">Where the data of streams is, as far as it is known. What is found here is added.</param>
    /// <param name="all">Every object that stands by itself, in the order of the file, when some are not used because later ones have their numbers. They can be streams too.</param>
    private Func<long, bool> InsideStreams(List<(int Start, int End)> data, List<(int Number, int At)>? all)
    {
        if (all != null)
        {
            _probing++;
            try
            {
                // Reading them all takes no longer than the file is long, unless one runs into the next. What
                // is not looked at then is taken for no stream.
                long left = 4L * _d.Length + (16 << 20);
                for (int i = 0; i < all.Count && left >= 0; i++)
                {
                    var (number, at) = all[i];
                    // One that ends before the next starts has no other in it.
                    if (_xref[number].A == at || _d.AsSpan(at, (i + 1 < all.Count ? all[i + 1].At : _d.Length) - at).IndexOf("endobj"u8) >= 0) continue;
                    if (!MaySay("stream"u8, all, i)) continue;
                    long before = _scanLeft;
                    LookAt(at, true, out var p, out _);
                    if (p.Data is { } range) data.Add(range);
                    left -= before - _scanLeft;
                }
            }
            finally { _probing--; }
        }
        for (int i = 0; i < data.Count; i++)
        {
            // A /Length can reach past the end of its stream to that of a later one, over objects of the file. In an
            // attached file a stream starts before the first one ends.
            var (start, end) = data[i];
            int first = EndOfStreamAfter(start);
            if (first >= 0 && first < end && _d.AsSpan(start, first - start).IndexOf("stream"u8) < 0 && EndsObject(first + 9)) data[i] = (start, first);
        }
        // Put together where they overlap, so that one search finds the only one that can hold a place.
        var apart = data;
        data = _attached is { } its ? apart.Where(d => d.Start > its.Start && d.End <= its.End).ToList() : apart.ToList();
        data.Sort();
        int kept = 0;
        for (int i = 1; i < data.Count; i++)
        {
            if (data[i].Start < data[kept].End) data[kept] = (data[kept].Start, Math.Max(data[kept].End, data[i].End));
            else data[++kept] = data[i];
        }
        if (data.Count > kept + 1) data.RemoveRange(kept + 1, data.Count - kept - 1);
        return place =>
        {
            if (_attached is { } its && (place < its.Start || place >= its.End)) return true;
            int low = 0, high = data.Count - 1;
            while (low <= high)
            {
                int middle = (low + high) / 2;
                if (place < data[middle].Start) high = middle - 1;
                else if (place >= data[middle].End) low = middle + 1;
                else return true;
            }
            return false;
        };
    }

    // Whether 'endobj' comes next, after white space at most.
    private bool EndsObject(int at)
    {
        while (at < _d.Length && PdfParser.IsWs(_d[at])) at++;
        return _d.AsSpan(at).StartsWith("endobj"u8);
    }
}
