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
    private long _held;

    public ReadFont Of(PdfDictionary font, ReadingWork work)
    {
        if (_fonts.TryGetValue(font, out var known)) return known;
        var read = new ReadFont(font, work, this);
        _fonts[font] = read;
        return read;
    }

    /// <summary>A font holds this many bytes more.</summary>
    public void Holds(long bytes) => _held += bytes;

    /// <summary>Between two pages, so that no font is read twice for one.</summary>
    public void LetGo() { if (_held > MostHeld) { _fonts.Clear(); _held = 0; } }
}
