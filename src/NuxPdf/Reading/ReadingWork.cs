using NuxPdf.IO;
using NuxPdf.Objects;

namespace NuxPdf.Reading;

/// <summary>
/// What reading the text of one page may take. A small file can hold a great deal to go through, packed or by using
/// the same thing again and again, so all of it is counted here in steps. A step is about a byte of content or a
/// character. Beyond the limits reading ends with an exception: half a text would look like a whole one.
/// </summary>
internal sealed class ReadingWork(PdfDocument document, int page, bool counts)
{
    internal const long MostSteps = 100_000_000;
    /// <summary>The most that one stream of content unpacks to. It is held in memory while it is gone through.</summary>
    internal const int MostContent = 64 << 20;

    private long _steps;

    /// <summary>What was taken so far, for the tests.</summary>
    internal long Steps => _steps;

    public void Take(long steps)
    {
        _steps += steps;
        if (counts) document.StepsOfReading += steps;
        if (_steps > MostSteps) throw TooMuch();
        if (counts && document.StepsOfReading > document.MostStepsOfReading)
            throw PdfFormatException.Refusal(PdfWarningLog.Say($"The text of page {page} cannot be read: with the pages that were read before, it takes more to go through than NuxPdf spends on a file of this size. A file can be made to use up time this way."), null);
    }

    public PdfFormatException TooMuch() => PdfFormatException.Refusal(PdfWarningLog.Say(
        $"The text of page {page} cannot be read: what the page draws takes more to go through than NuxPdf spends on one page. A file can be made to use up time and memory this way."), null);

    /// <summary>Says that the page shows text in a font that the file does not have.</summary>
    /// <param name="font">What the page calls the font, or null where it names none.</param>
    public void NoFont(string? font) => document.Log.Add(PdfWarningKind.ObjectUnreadable, PdfWarningLog.Say(
        $"Page {page} has text that is shown with {(font is null ? "no font" : $"the font /{font}, which the resources of the page do not have")}. Which characters it shows cannot be read, so the text of the page is not whole."), repair: false);

    /// <summary>
    /// The data of a stream, or null where it cannot be unpacked. That is reported, or thrown in strict mode, as damage in it is.
    /// </summary>
    /// <param name="stream">The stream.</param>
    /// <param name="most">How many bytes it may unpack to. Beyond that the page is refused.</param>
    /// <param name="what">What it is, for a message: "a font".</param>
    public byte[]? DataOf(PdfStream stream, int most, string what)
    {
        var ofFile = DecodeLimit.Of(stream);
        long left = Math.Min(most, MostSteps - _steps);
        var limit = ofFile.Bytes <= left ? ofFile : new DecodeLimit(left, TooMuch);
        byte[]? data = null;
        Exception? failure = null;
        string On() => PdfWarningLog.Say($"{what} of page {page}");
        try { data = Filters.Decode(stream, limit, document.Log, On, out _); }
        catch (PdfFormatException e) when (!e.IsRefusal) { failure = e; }
        catch (PdfNotSupportedException e) { failure = e; }
        if (failure is not null)
            Filters.Report(stream, document.Log, PdfWarningKind.StreamNotDecoded, PdfWarningLog.Say($"{Filters.Capital(On())} could not be read, so the text of the page may not be whole: {failure.Message}"), cause: failure);
        Take(Math.Max(limit.Made, data?.Length ?? 0));
        return data;
    }
}

/// <summary>The fonts of a file that were read, up to a size: then they are read anew.</summary>
internal sealed class FontsRead
{
    private const long MostHeld = 64 << 20;
    private readonly Dictionary<PdfDictionary, ReadFont> _fonts = new(ReferenceEqualityComparer.Instance);
    // What was made of a stream that several fonts can name, or null where it could not be read.
    private readonly Dictionary<PdfStream, Dictionary<string, object?>> _shared = new(ReferenceEqualityComparer.Instance);
    private readonly PdfDictionary _none = new();
    private long _held;

    /// <summary>For text in a font that the file does not have: how long its codes are and what they stand for is unknown.</summary>
    public ReadFont None(ReadingWork work) => Of(_none, work);
    public bool IsNone(PdfDictionary font) => ReferenceEquals(font, _none);

    /// <summary>What <paramref name="make"/> makes of a stream, once for all fonts. It is for all of them, so none may change it.</summary>
    /// <param name="stream">The stream.</param>
    /// <param name="what">What is made of it: the same stream can be named as things of several kinds, and each is made once.</param>
    /// <param name="make">Makes it, and counts what that takes.</param>
    public T? Shared<T>(PdfStream stream, string what, Func<T?> make) where T : class
    {
        if (!_shared.TryGetValue(stream, out var kinds)) _shared[stream] = kinds = [];
        if (kinds.TryGetValue(what, out object? known)) return (T?)known;
        var made = make();
        kinds[what] = made;
        return made;
    }

    public ReadFont Of(PdfDictionary font, ReadingWork work)
    {
        if (_fonts.TryGetValue(font, out var known)) return known;
        var read = new ReadFont(font, work, this);
        _fonts[font] = read;
        return read;
    }

    internal long Held => _held;

    /// <summary>A font holds this many bytes more.</summary>
    public void Holds(long bytes) => _held += bytes;

    /// <summary>Between two pages, so that no font is read twice for one.</summary>
    public void LetGo() { if (_held > MostHeld) { _fonts.Clear(); _shared.Clear(); _held = 0; } }
}
