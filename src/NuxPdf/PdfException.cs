namespace NuxPdf;

/// <summary>
/// The base of the exceptions that NuxPdf has of its own: <see cref="PdfFormatException"/>,
/// <see cref="PdfPasswordException"/>, <see cref="PdfNotSupportedException"/> and
/// <see cref="PdfFontNotFoundException"/>. They say that a PDF, a font or an image cannot be used as it is, or that a
/// font is missing. One <c>catch (PdfException e)</c> covers all of them, also around a save or an import of pages.
/// </summary>
/// <remarks>
/// Other errors keep the types .NET has for them. A mistake in the call is an <see cref="ArgumentException"/>, or an
/// <see cref="InvalidOperationException"/> where the document is not in a state for it: pages of a protected file were
/// imported, for example, and it is saved before the program said how to protect it. A name that a form or a list of styles does not have is a
/// <see cref="KeyNotFoundException"/>, and a file that cannot be read from the disk or written to it is an
/// <see cref="IOException"/> or an <see cref="UnauthorizedAccessException"/>.
/// </remarks>
/// <example>
/// <code>
/// // using NuxPdf;
/// try
/// {
///     var pdf = PdfDocument.Open("a.pdf");
///     pdf.Save("copy.pdf");
/// }
/// catch (PdfException e)
/// {
///     Console.WriteLine("The file cannot be used: " + e.Message);
/// }
/// </code>
/// </example>
public abstract class PdfException : Exception
{
    // A program can make each of the kinds, as is usual in .NET, so that its tests can throw one. It cannot add a kind.
    private protected PdfException(string message) : base(message) { }
    private protected PdfException(string message, Exception inner) : base(message, inner) { }
}

/// <summary>
/// Thrown when a PDF, a font or an image cannot be used, because it needs something NuxPdf does not have, such as
/// another kind of encryption or a way of packing data. For a font and an image it is also thrown when the file is
/// damaged, is of another kind or is larger than the limits allow. The message says what was found.
/// </summary>
/// <remarks>A damaged PDF is a <see cref="PdfFormatException"/> instead.</remarks>
public sealed class PdfNotSupportedException : PdfException
{
    /// <summary>
    /// Makes the exception with a message. NuxPdf throws it; a program needs this only to throw one itself, as in a
    /// test.
    /// </summary>
    public PdfNotSupportedException(string message) : base(message) { }
    /// <summary>Makes the exception with a message and the exception that was the cause of it.</summary>
    public PdfNotSupportedException(string message, Exception inner) : base(message, inner) { }
}
