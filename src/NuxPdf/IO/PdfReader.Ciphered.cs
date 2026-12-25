using System.Runtime.InteropServices;
using NuxPdf.Objects;
using static NuxPdf.PdfWarningLog;

namespace NuxPdf.IO;

// NUXPDF-109. A protected file that lost its trailer no longer says that it is protected: what said so was in
// the trailer, the file identifier beside it. Its objects are found all the same, because only strings and the
// data of streams are encrypted. Read as a plain file, its text and streams would be handed out as they stand,
// which is noise, and saving would write that noise into a file without protection.
//
// What is left to go by is the encryption itself. It went over every string and every stream of the file, so
// none of them is what its place says it must be. A plain file that lost its end is the opposite: cutting a
// file short changes nothing in what comes before the cut. So the strings and streams that can be judged by
// their first bytes are looked at: a date, a text of the document information, the start of packed data.
//
//   - None of them is noise: the file is plain, and is read as before.
//   - Nearly all the strings are noise, or nearly all the streams, and the other kind has nothing sound or more
//     noise than sound: the file is protected, and is refused. Strings and streams are counted apart, because a
//     file can encrypt the one and not the other.
//   - Most are noise and some are not, or the one kind is noise beside sound ones of the other, or one object is
//     all the noise there is: nothing is certain, and a warning says that the file may be protected. Refusing a
//     good file is worse than a warning: writers put into a title what no rule here foresees.
//   - Some are noise, at least as many are not: that is damage in a plain file, which is read as before.
internal sealed partial class PdfReader
{
    /// <summary>What a rebuild saw of the strings or of the data of one object: whether it is what it must be.</summary>
    /// <param name="At">Where the object starts.</param>
    /// <param name="Kind">One of the values below.</param>
    /// <param name="Data">Where the data of the stream starts, for <see cref="FlateWithoutItsStart"/>.</param>
    /// <param name="Length">How long that data is.</param>
    private readonly record struct Seen(int At, byte Kind, int Data, int Length);

    private const byte SoundStrings = 0, NoiseStrings = 1, SoundStream = 2, NoiseStream = 3;
    // Data that says it is packed with Flate and does not begin with the two bytes that such data begins with. Some
    // writers leave them out or get them wrong, so it is noise only if it does not unpack without them either.
    // That is tried when it is needed: see LooksProtected.
    private const byte FlateWithoutItsStart = 4;
    // The same in a stream that the file is cut off in. Its data stops where the file does, so it is noise only
    // if something in it is wrong, and not if nothing comes out of the little that is left.
    private const byte CutFlateWithoutItsStart = 5;
    // Data that says it is packed with Flate and begins with the two bytes that such data begins with. One stream
    // of noise in two thousand does so too, so where the file has noise, the first of these are unpacked on trial.
    private const byte FlateWithItsStart = 6;

    // How many streams are unpacked on trial. The rest are taken to be what nearly all of those were.
    private const int MostTrials = 64;
    // How much of a stream is unpacked on trial. Noise passes for 512 bytes of packed data less than once in a hundred times.
    private const int TrialBytes = 512;

    /// <summary>
    /// Looks at the strings and at the data of an object that a rebuild has read, and notes whether they are what
    /// their place requires. Only what stands in the object itself is looked at, and nothing is loaded.
    /// </summary>
    /// <param name="obj">The object.</param>
    /// <param name="dict">Its dictionary.</param>
    /// <param name="at">Where it starts.</param>
    /// <param name="seen">What is noted.</param>
    /// <param name="cut">Whether the object is a stream that the file is cut off in: its data is all that follows.</param>
    private static void Judge(PdfObject obj, PdfDictionary dict, int at, List<Seen> seen, bool cut = false)
    {
        // The strings whose keys say what they have to be. An object counts once, by what its strings agree on:
        // one sound string shows that the strings of the object are not encrypted.
        int sound = 0, noise = 0;
        foreach (var (key, value) in dict.Entries)
        {
            if (value is not PdfString said) continue;
            int reads = key switch
            {
                "CreationDate" or "ModDate" => ReadsAsText(said.Bytes, date: true),
                "Title" or "Author" or "Subject" or "Keywords" or "Creator" or "Producer" => ReadsAsText(said.Bytes, date: false),
                _ => 0,
            };
            if (reads > 0) sound++;
            else if (reads < 0) noise++;
        }
        if (sound > 0) seen.Add(new Seen(at, SoundStrings, 0, 0));
        else if (noise > 0) seen.Add(new Seen(at, NoiseStrings, 0, 0));

        if (obj is not PdfStream stream) return;
        string? type = (dict["Type"] as PdfName)?.Value;
        // A cross-reference stream is never encrypted, and one that lost its type still has its field widths.
        if (type == "XRef" || dict["W"] is PdfArray) return;
        // The filter that the data as it stands in the file was packed with last: encryption comes after it.
        var filter = dict["Filter"];
        if (filter is PdfArray { Count: > 0 } several) filter = several[0];
        if (filter is PdfArray or PdfRef) return;
        var data = stream.RawData.Span;
        // What encryption makes of data does not read as text. Where the first bytes do, the data is not encrypted,
        // whatever else is wrong with it.
        bool text = data.Length >= 8;
        for (int i = 0; text && i < Math.Min(data.Length, 16); i++) text = data[i] is >= 0x20 and <= 0x7E or 9 or 10 or 13;
        byte kind;
        switch ((filter as PdfName)?.Value)
        {
            // Not packed: the content of a page, an object stream, anything that is text. Pictures and fonts say nothing.
            case null when filter is null && !(type == "Metadata" && dict["Subtype"] is PdfName { Value: "XML" }):
                if (!text) return;
                kind = SoundStream;
                break;
            case null when filter is null:
            {
                if (data.Length < 8 || text) return;
                // A byte order mark, white space or the zero bytes of UTF-16, and then the '<' that XML begins with.
                int i = 0;
                while (i < 8 && data[i] is 0xEF or 0xBB or 0xBF or 0xFE or 0xFF or 0 or 9 or 10 or 13 or 32) i++;
                // One byte in 256 of noise is a '<' too: what follows it has to read as text, with the zero bytes of UTF-16.
                bool xml = i < 8 && data[i] == '<';
                for (int k = i + 1; xml && k < Math.Min(data.Length, i + 8); k++) xml = data[k] is >= 0x20 and <= 0x7E or 0 or 9 or 10 or 13;
                if (xml) return;
                kind = NoiseStream;
                break;
            }
            case "FlateDecode" or "Fl":
                if (data.Length < 2) return;
                // The method is 8, the window is 32 KB at most, the two bytes are a multiple of 31 and no dictionary is named.
                // Some writers put a space or a line end too many between the word 'stream' and the data.
                int from = 0;
                while (from < 4 && data.Length - from > 2 && data[from] is 0 or 9 or 10 or 12 or 13 or 32) from++;
                if ((data[from] & 0x0F) == 8 && data[from] >> 4 <= 7 && (data[from] << 8 | data[from + 1]) % 31 == 0 && (data[from + 1] & 0x20) == 0)
                {
                    if (type == "Metadata") return;
                    int begins = (MemoryMarshal.TryGetArray(stream.RawData, out var bytes) ? bytes.Offset : 0) + from;
                    seen.Add(new Seen(at, FlateWithItsStart, begins, data.Length - from));
                    return;
                }
                else if (text) return;
                else kind = cut ? CutFlateWithoutItsStart : FlateWithoutItsStart;
                break;
            case "DCTDecode" or "DCT":
                if (data.Length < 2) return;
                if (data[0] == 0xFF && data[1] == 0xD8) kind = SoundStream;
                else if (text) return;
                else kind = NoiseStream;
                break;
            // Packed as text.
            case "ASCII85Decode" or "A85":
            case "ASCIIHexDecode" or "AHx":
                if (data.Length < 8) return;
                kind = text ? SoundStream : NoiseStream;
                break;
            default:
                return;
        }
        // A file can leave its metadata readable and encrypt everything else, so sound metadata says nothing.
        if (kind == SoundStream && type == "Metadata") return;
        int start = MemoryMarshal.TryGetArray(stream.RawData, out var whole) ? whole.Offset : 0;
        seen.Add(new Seen(at, kind, start, data.Length));
    }

    /// <summary>Whether a string that has to be a date, or a text, reads as one: 1 when it does, -1 when it is noise, 0 when that cannot be told.</summary>
    private static int ReadsAsText(byte[] s, bool date)
    {
        if (s.Length < 2) return 0;
        // The marks that Unicode text begins with.
        // Two strings of noise in 65,536 begin with such a mark too, so what follows has to be text of that kind
        // to count as text. Where it is not, nothing is said: writers put a zero at the end, a character of a
        // symbol font or a control character of their own after a mark as well.
        if (s[0] == 0xFE && s[1] == 0xFF || s[0] == 0xFF && s[1] == 0xFE) return IsUtf16Text(s.AsSpan(2), bigEndian: s[0] == 0xFE) ? 1 : 0;
        if (s.Length >= 3 && s[0] == 0xEF && s[1] == 0xBB && s[2] == 0xBF) return IsUtf8Text(s.AsSpan(3)) ? 1 : 0;
        // UTF-16 that a writer left without its mark: every other byte is zero, which noise never is.
        if (s.Length >= 4 && s.Length % 2 == 0)
        {
            bool first = true, second = true;
            for (int i = 0; i < s.Length; i++) { if (s[i] != 0) { if (i % 2 == 0) first = false; else second = false; } }
            if (first || second) return 0;
        }
        // Some writers end a string with the zero byte that ends it in their memory.
        int length = s.Length;
        while (length > 0 && s[length - 1] == 0) length--;
        bool ascii = true, control = false, high = false;
        for (int i = 0; i < length; i++)
        {
            byte b = s[i];
            if (b is >= 0x20 and <= 0x7E or 9 or 10 or 13) continue;
            ascii = false;
            // The control characters that no text has, in whatever encoding a writer took: the one for 'escape' is used by some.
            if (b < 0x20 && b != 0x1B) control = true;
            else if (b > 0x7E) high = true;
        }
        // A few characters can be printable by chance.
        if (ascii) return length >= 4 ? 1 : 0;
        // A line break of a heading or another control character can stand in a text that is otherwise plain. Noise
        // has bytes of both kinds: half of its bytes are above the printable ones.
        return date || control && high ? -1 : 0;
    }

    /// <summary>
    /// Whether bytes are UTF-16 as a text has it: whole characters, each half of a pair with its other half, and
    /// none that no text holds: control characters but for tab and line ends, the characters set aside for
    /// private use, and those that are no characters at all.
    /// </summary>
    private static bool IsUtf16Text(ReadOnlySpan<byte> s, bool bigEndian)
    {
        if (s.Length % 2 != 0) return false;
        for (int i = 0; i < s.Length; i += 2)
        {
            int c = bigEndian ? s[i] << 8 | s[i + 1] : s[i + 1] << 8 | s[i];
            if (c is >= 0xD800 and <= 0xDBFF)
            {
                if (i + 3 >= s.Length) return false;
                int low = bigEndian ? s[i + 2] << 8 | s[i + 3] : s[i + 3] << 8 | s[i + 2];
                if (low is < 0xDC00 or > 0xDFFF) return false;
                i += 2;
            }
            else if (!IsTextCharacter(c)) return false;
        }
        return true;
    }

    private static bool IsTextCharacter(int c) =>
        c is not (< 0x20 and not (9 or 10 or 13)) and not (>= 0x7F and <= 0x9F) and not (>= 0xD800 and <= 0xF8FF) and not (>= 0xFDD0 and <= 0xFDEF) and not (0xFFFE or 0xFFFF);

    /// <summary>The same for UTF-8.</summary>
    private static bool IsUtf8Text(ReadOnlySpan<byte> s)
    {
        while (s.Length > 0)
        {
            if (System.Text.Rune.DecodeFromUtf8(s, out var rune, out int used) != System.Buffers.OperationStatus.Done) return false;
            if (rune.Value <= 0xFFFF && !IsTextCharacter(rune.Value)) return false;
            s = s[used..];
        }
        return true;
    }

    /// <summary>
    /// Says whether a file that has lost its trailer is protected, by what was seen of its strings and streams.
    /// </summary>
    /// <param name="seen">What <see cref="Judge"/> noted.</param>
    /// <param name="inside">Whether a place is inside the data of a stream, where the objects of another file are.</param>
    /// <param name="what">What was found, as part of a sentence; null when the file is plain.</param>
    /// <returns>True when it is, false when it is not or that is not certain: then <paramref name="what"/> says which.</returns>
    private bool LooksProtected(List<Seen> seen, Func<long, bool> inside, out string? what)
    {
        int soundStrings = 0, noiseStrings = 0, soundStreams = 0, noiseStreams = 0, tried = 0, failed = 0, notTried = 0;
        List<Seen>? withStart = null;
        foreach (var one in seen)
        {
            if (inside(one.At)) continue;
            switch (one.Kind)
            {
                case SoundStrings: soundStrings++; break;
                case NoiseStrings: noiseStrings++; break;
                case SoundStream: soundStreams++; break;
                case NoiseStream: noiseStreams++; break;
                case FlateWithItsStart:
                    soundStreams++;
                    if ((withStart ??= new()).Count < MostTrials) withStart.Add(one);
                    break;
                default:
                    if (tried == MostTrials) { notTried++; break; }
                    tried++;
                    int length = Math.Min(one.Length, TrialBytes);
                    var start = new ReadOnlyMemory<byte>(_d, one.Data, length);
                    // Without them, or with two that are wrong.
                    // A stream that is all in the file also has to end where it ends, and not long before.
                    bool whole = one.Kind == FlateWithoutItsStart;
                    int without = Filters.UnpacksWithoutItsStart(start, whole), wrong = without > 0 ? 1 : Filters.UnpacksWithoutItsStart(start[2..], whole);
                    if (without > 0 || wrong > 0) break;
                    // Data that stops with the file and has nothing wrong in it says nothing.
                    if (one.Kind == CutFlateWithoutItsStart && (without == 0 || wrong == 0)) tried--;
                    else failed++;
                    break;
            }
        }
        noiseStreams += failed;
        // Noise begins with the two bytes of packed data once in two thousand times, and then nothing but noise
        // follows them. Where the file has noise, the first streams that begin so are unpacked on trial: data that
        // is wrong after its start is noise as well. In a file without noise nothing is unpacked.
        if (withStart != null && noiseStrings + noiseStreams > 0)
            foreach (var one in withStart)
                if (Filters.UnpacksOnTrial(new ReadOnlyMemory<byte>(_d, one.Data, Math.Min(one.Length, TrialBytes))) < 0) { soundStreams--; noiseStreams++; }
        // What was not tried is what the ones that were tried are, when nearly all of those are the same.
        if (failed * 8 >= tried * 7) noiseStreams += notTried;

        // 2: all of them are noise, but for what looks sound by chance. 1: most are. 0: none, or no more than damage
        // accounts for. It is not certain when the other kind, strings beside streams or streams beside strings, has
        // sound ones and no more noise than those: that can be a plain file whose writer has an encoding of its own
        // as well as a file that encrypts the one and not the other.
        static int Verdict(int noise, int sound, int noiseOthers, int soundOthers) =>
            noise == 0 ? 0 : sound * 16 <= noise && (soundOthers == 0 || noiseOthers > soundOthers) ? 2 : noise > sound ? 1 : 0;
        int strings = Verdict(noiseStrings, soundStrings, noiseStreams, soundStreams), streams = Verdict(noiseStreams, soundStreams, noiseStrings, soundStrings);
        // One object alone, in all of the file, is never certain: damage does that to one object too.
        bool certain = (strings == 2 || streams == 2) && noiseStrings + noiseStreams > 1;
        what = null;
        if (strings == 0 && streams == 0) return false;
        var parts = new List<string>();
        if (strings > 0)
            parts.Add("the dates and document information of " + (soundStrings > 0 ? Say($"{noiseStrings} of the {noiseStrings + soundStrings} objects that have them")
                : noiseStrings == 1 ? "the one object that has them" : noiseStrings == 2 ? "both objects that have them" : Say($"all {noiseStrings} objects that have them")) + " are noise, not text");
        if (streams > 0)
            parts.Add(soundStreams > 0 ? Say($"{noiseStreams} of the {noiseStreams + soundStreams} streams whose first bytes can be judged do not begin as their data must")
                : noiseStreams == 1 ? "the one stream whose first bytes can be judged does not begin as its data must"
                : Say($"none of the {noiseStreams} streams whose first bytes can be judged begins as its data must"));
        what = string.Join(", and ", parts);
        return certain;
    }
}
