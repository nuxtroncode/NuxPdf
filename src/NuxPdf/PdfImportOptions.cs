namespace NuxPdf;

/// <summary>
/// What comes along with imported pages besides the pages themselves, for
/// <see cref="PdfDocument.ImportPages(PdfDocument, PdfImportOptions, int, int)"/> and <see cref="PdfDocument.Merge(PdfImportOptions, PdfDocument[])"/>.
/// Page labels, the numbers such as "iv" that a viewer shows for the pages, and the tags for screen readers come in any case.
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

    /// <summary>
    /// Whether the files that are attached to the source as a whole come along. False by default: they stay behind, and
    /// <see cref="PdfDocument.Warnings"/> says so with the kind <see cref="PdfWarningKind.AttachmentsNotImported"/>. They come only when all pages of the source are imported in one call.
    /// </summary>
    /// <remarks>
    /// <para>No page shows these files and NuxPdf does not look into them, so a file from somebody you do not know can bring anything along, which you then pass on. Leave this false for uploads.</para>
    /// <para>A file whose name is taken becomes name_2, as in <c>list_2.csv</c>. Its description, its dates and what kind of file it is come too. What the file is to the document
    /// comes as well, but for <see cref="PdfAttachmentRelationship.Alternative"/>, which becomes <see cref="PdfAttachmentRelationship.Unspecified"/>: the file does not say the same as a document that has other pages too.</para>
    /// <para>So merged electronic invoices are no electronic invoice. A document saved as PDF/A-2 takes no such files, and one saved as PDF/A-3 takes any.</para>
    /// </remarks>
    public bool AttachedFiles { get; init; }
}
