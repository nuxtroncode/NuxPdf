using System.Runtime.CompilerServices;
using NuxPdf.IO;
using NuxPdf.Objects;

namespace NuxPdf;

/// <summary>
/// The texts of the values of a form that are long: any number of fields can have one value, from the field above them or
/// as one object of the file, and each is made into text once.
/// </summary>
internal sealed class FieldTexts
{
    // One that is shorter is read anew each time it is asked for, and nothing of it is kept.
    private const int Long = 1_000;

    // Kept as long as the string is part of anything.
    private ConditionalWeakTable<PdfString, string> _ofStrings = new();
    // With what the text was made of: a program can give a stream other data.
    private readonly Dictionary<PdfStream, (ReadOnlyMemory<byte> Data, PdfObject? Filter, string Text)> _ofStreams = new(ReferenceEqualityComparer.Instance);
    private long _unpacked;

    /// <summary>The text of a value that is a string or a stream, or null for any other.</summary>
    /// <exception cref="PdfFormatException">
    /// The values of the form that are streams unpack to more together than one stream of the file may
    /// (<see cref="PdfOpenOptions.MaxDecodedSize"/>).
    /// </exception>
    public string? Of(PdfObject? value)
    {
        if (value is PdfStream stream) return Of(stream);
        if (value is not PdfString s) return null;
        if (s.Bytes.Length < Long) return s.ToText();
        if (!_ofStrings.TryGetValue(s, out string? text)) _ofStrings.Add(s, text = s.ToText());
        return text;
    }

    private string Of(PdfStream stream)
    {
        var filter = stream.Dictionary.Get("Filter");
        if (_ofStreams.TryGetValue(stream, out var known) && known.Data.Equals(stream.RawData) && ReferenceEquals(known.Filter, filter)) return known.Text;
        byte[] data;
        // What is not packed takes no more than it does in the file.
        if (filter is null) data = stream.Decode();
        else
        {
            long most = stream.Origin?.MaxDecodedSize ?? PdfOpenOptions.DefaultMaxDecodedSize;
            data = Filters.Decode(stream, _unpacked == 0 ? null : new DecodeLimit(Math.Max(0, most - _unpacked), () => PdfFormatException.Refusal(
                PdfWarningLog.Say($"The values of the fields that are stored as streams unpack to more than {most:N0} bytes taken together. NuxPdf stops there, because a file can be made to use up memory this way. That is the most they unpack to together ({nameof(PdfOpenOptions)}.{nameof(PdfOpenOptions.MaxDecodedSize)}). To read a file you trust that holds this much, open it with a larger {nameof(PdfOpenOptions.MaxDecodedSize)}."), null)));
            _unpacked += data.Length;
        }
        string text = TextString.Decode(data);
        _ofStreams[stream] = (stream.RawData, filter, text);
        return text;
    }

    /// <summary>Everything is read anew when it is next asked for.</summary>
    public void Forget()
    {
        _ofStrings = new();
        _ofStreams.Clear();
        _unpacked = 0;
    }
}

/// <summary>The texts of the strings of a list, where one string can be named any number of times: each long one is made into text once.</summary>
internal sealed class TextsOnce(FieldTexts texts)
{
    // A shorter one costs no more than the entry of the list that names it.
    public const int Long = 100;
    private Dictionary<PdfString, string>? _long;

    /// <summary>Whether a long one was asked for again.</summary>
    public bool Repeats { get; private set; }
    /// <summary>The characters of all texts made.</summary>
    public long Length { get; private set; }

    public string Of(PdfString s)
    {
        if (s.Bytes.Length <= Long) return Made(s);
        if ((_long ??= new(ReferenceEqualityComparer.Instance)).TryGetValue(s, out string? text)) { Repeats = true; return text; }
        return _long[s] = Made(s);
    }

    private string Made(PdfString s)
    {
        // One that is very long is the same text in every list of the form that names it.
        string text = texts.Of(s)!;
        Length += text.Length;
        return text;
    }
}
