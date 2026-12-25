namespace NuxPdf;

/// <summary>
/// Thrown when a file cannot be read as a PDF. For a file that was opened with
/// <see cref="PdfOpenOptions.Strict"/> it is also thrown for damage that would otherwise be repaired and listed
/// in <see cref="PdfDocument.Warnings"/>. The message says what is wrong with the file and where.
/// </summary>
public sealed class PdfFormatException : PdfException
{
    /// <summary>
    /// Makes the exception with a message. NuxPdf throws it; a program needs this only to throw one itself, as in a
    /// test.
    /// </summary>
    public PdfFormatException(string message) : base(message) { }
    /// <summary>Makes the exception with a message and the exception that was the cause of it.</summary>
    public PdfFormatException(string message, Exception inner) : base(message, inner) { }

    /// <summary>
    /// True when this has to reach the caller: strict mode threw it in place of a warning, or the file went
    /// over <see cref="PdfOpenOptions.MaxDecodedSize"/>. Code that repairs a file catches what the parser
    /// throws and goes on; it must let this one pass, or strict mode and the limit would be undone.
    /// </summary>
    internal bool IsRefusal { get; private init; }

    internal static PdfFormatException Refusal(string message, Exception? cause) =>
        cause is null ? new PdfFormatException(message) { IsRefusal = true } : new PdfFormatException(message, cause) { IsRefusal = true };

    /// <summary>
    /// True for the exception types that malformed input can provoke deep inside a font or image reader. Only
    /// the font and image code still uses it (NUXPDF-28). The code that reads PDF files does not: it checks
    /// what it reads and throws <see cref="PdfFormatException"/> itself, so that any other exception from it
    /// is a defect of the library and is seen as one.
    /// </summary>
    internal static bool IsDataError(Exception e) =>
        e is IndexOutOfRangeException or InvalidCastException or NullReferenceException or ArgumentException
            or KeyNotFoundException or ArithmeticException or FormatException or InvalidDataException;
}
