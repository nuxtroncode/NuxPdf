namespace NuxPdf;

/// <summary>
/// What comes along with imported pages besides the pages themselves, for
/// <see cref="PdfDocument.ImportPages(PdfDocument, PdfImportOptions, int, int)"/> and <see cref="PdfDocument.Merge(PdfImportOptions, PdfDocument[])"/>.
/// Page labels, the numbers such as "iv" that a viewer shows for the pages, come in any case.
/// </summary>
/// <remarks>
/// The options are set when the object is made, <c>new PdfImportOptions { BookmarkTitle = "Report" }</c>, and do not change after that.
/// So one object can be used for any number of calls, on any number of threads at the same time.
/// </remarks>
public sealed class PdfImportOptions
{
    internal static readonly PdfImportOptions Default = new();

    /// <summary>
    /// The title of a bookmark for the source, which leads to the first of the pages that come and has the bookmarks of the source beneath it. It is made for a
    /// source without bookmarks too, and where <see cref="Bookmarks"/> is false. Null, the default, makes none: the bookmarks of the source follow those that are there.
    /// </summary>
    /// <remarks>Each call makes one. <see cref="PdfDocument.Merge(PdfImportOptions, PdfDocument[])"/> makes one for each document, all with this title: to give each its own, import them one by one.</remarks>
    public string? BookmarkTitle { get; init; }

    /// <summary>
    /// Whether the bookmarks that lead to the imported pages come along. True by default. Set it to false where the program makes bookmarks of its own for these pages.
    /// </summary>
    public bool Bookmarks { get; init; } = true;
}
