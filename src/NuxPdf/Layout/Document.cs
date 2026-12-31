using System.Collections.ObjectModel;

namespace NuxPdf.Layout;

/// <summary>
/// A flow document: describe sections, paragraphs and tables, and the layout engine
/// breaks them into lines and pages when the document is rendered.
/// </summary>
public sealed class Document
{
    /// <summary>
    /// The sections in the order they are laid out, each starting on a new page. Add one with
    /// <see cref="AddSection"/>: in a section put into this list directly, a paragraph is laid out the same but reads
    /// as if the document had no styles of its own.
    /// </summary>
    public Collection<Section> Sections => _sections ?? Interlocked.CompareExchange(ref _sections, new SectionsOf(this), null) ?? _sections;
    private Collection<Section>? _sections;
    internal readonly List<Section> SectionList = new();
    /// <summary>The list as a program has it: a section that is put into it learns the language of the document, by which its paper goes.</summary>
    private sealed class SectionsOf(Document document) : Collection<Section>(document.SectionList)
    {
        protected override void InsertItem(int index, Section item) { base.InsertItem(index, item); if (item != null) item.Spoken = document.Spoken; }
        protected override void SetItem(int index, Section item) { base.SetItem(index, item); if (item != null) item.Spoken = document.Spoken; }
    }
    /// <summary>
    /// Paper size, orientation and margins for every section that has no <see cref="Section.PageSetup"/> of its own.
    /// The default is portrait, with margins of 72 points, on the paper that is usual in the country of <see cref="Language"/>: US Letter for "en-US", which
    /// a document has from the start, and A4 for "en-GB" or "de". See <see cref="Layout.PageSetup.Size"/>.
    /// </summary>
    /// <exception cref="ArgumentNullException">The value is null.</exception>
    public PageSetup PageSetup
    {
        get => _pageSetup.Of(Spoken);
        set
        {
            if (value is null) throw new ArgumentNullException(nameof(PageSetup), $"{nameof(PageSetup)} is null. Give a new {nameof(Layout.PageSetup)} for margins of 72 points and the paper that goes by the language.");
            _pageSetup = value.Of(Spoken);
        }
    }
    private PageSetup _pageSetup = new();
    /// <summary>
    /// The font for text that does not name one. The default is <see cref="PdfFontFamily.Arimo"/>, which comes with
    /// the library and is embedded in the PDF. Set <see cref="PdfFontFamily.Helvetica"/>, <see cref="PdfFontFamily.Times"/>
    /// or <see cref="PdfFontFamily.Courier"/> for the standard PDF fonts, which are not embedded.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// No font was set and NuxPdf.Fonts.dll, which holds the default font, is not deployed with the application.
    /// </exception>
    public PdfFontFamily Font
    {
        // Read on first use, so a document that sets its own font never loads the built-in one.
        get => Styles.Normal.Font ?? PdfFontFamily.Arimo;
        set => Styles.Normal.Font = value ?? throw new ArgumentNullException(nameof(value));
    }
    /// <summary>The size in points of text that does not name one. The default is 11.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not above 0, is larger than 14,400 (200 inches, the longest page that every viewer shows) or is not a number.</exception>
    public double FontSize { get => Styles.Normal.FontSize ?? DefaultFontSize; set => Styles.Normal.FontSize = value; }
    /// <summary>The colour of text that does not name one. The default is black.</summary>
    public PdfColor TextColor { get => Styles.Normal.Color ?? PdfColor.Black; set => Styles.Normal.Color = value; }
    private const double DefaultFontSize = 11;

    /// <summary>
    /// The named styles of the document: formatting that paragraphs share under a name. There is the base
    /// style, <c>Styles.Normal</c>, a style for each level of heading that
    /// <see cref="BlockContainer.AddHeading"/> uses, <c>Styles.Heading1</c> to <c>Styles.Heading6</c>, and the
    /// styles the document was given with <c>Styles.Add("Label")</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <see cref="Font"/>, <see cref="FontSize"/> and <see cref="TextColor"/> are the font, size and colour of
    /// the base style: <c>document.FontSize = 10</c> and <c>document.Styles.Normal.FontSize = 10</c> set the same
    /// value.
    /// </para>
    /// <para>
    /// Styles are read when the document is laid out, so a style can be changed, or added, after the
    /// paragraphs that use it. A paragraph that names a style the document does not have then, or uses the
    /// style of another document, makes <see cref="Render"/>, the Save methods and <see cref="ToRtf"/> throw.
    /// </para>
    /// </remarks>
    public ParagraphStyleCollection Styles { get; } = new();

    /// <summary>
    /// The text formatting that everything in the document starts from: that of the base style, with the
    /// defaults for what it does not set.
    /// </summary>
    internal ResolvedStyle BaseTextStyle()
    {
        var normal = Styles.Normal;
        return new ResolvedStyle(Font, FontSize, TextColor, normal.Bold ?? false, normal.Italic ?? false, normal.Underline ?? false, 0, TextExtras.Over(null, normal.Strikethrough, normal.Highlight, normal.LetterSpacing));
    }
    /// <summary>
    /// The title, written into the document information: a tagged document, as this one is unless
    /// <see cref="Tagged"/> is false, asks viewers to show it in place of the file name. Null, the default, writes
    /// none.
    /// </summary>
    public string? Title { get; set; }
    /// <summary>
    /// The name of the author, written into the document information. Null, the default, writes none.
    /// </summary>
    public string? Author { get; set; }
    /// <summary>
    /// What the document is about, written into the document information. Null, the default, writes none.
    /// </summary>
    public string? Subject { get; set; }
    /// <summary>
    /// Natural language of the text as a BCP 47 tag, such as "en-GB"; screen readers use it to pick a voice. It is "en-US" until it is set. For <see cref="PdfUA"/> it has to be set, also to "en-US".
    /// Where the program sets no size, the paper goes by its country: see <see cref="Layout.PageSetup.Size"/>.
    /// </summary>
    public string? Language { get => Spoken.Tag; set => (Spoken.Tag, _languageGuessed) = (value, false); }
    internal readonly SpokenLanguage Spoken = new();
    /// <summary>
    /// Whether the document runs from right to left. Null, the default: the <see cref="Language"/> says it, so that it does for "he" and not for "en". Text, lists, tables,
    /// text columns, boxes beside one another, indents and tab stops then begin at the right. Left and right alignments that are set stay sides of the paper.
    /// <see cref="Table.RightToLeft"/> says it for one table and <see cref="Paragraph.Language"/> for one paragraph. Hebrew words in any document are written from right to left without it.
    /// </summary>
    /// <remarks>Hebrew comes out right. The letters of Arabic and other scripts that join are put in order, but not joined yet, and a warning says so.</remarks>
    public bool? RightToLeft { get; set; }
    internal bool TurnsRight => RightToLeft ?? Spoken.RightToLeft;
    private bool _languageGuessed = true;
    /// <summary>
    /// The patterns that say where words can be divided at the end of a line, one entry for each language. While it is empty, which it is at the start,
    /// a word is divided only at a soft hyphen (U+00AD). Text is divided by the entry for its language: that of <see cref="Language"/>, or of
    /// <see cref="Paragraph.Language"/>. The package NuxPdf.Hyphenation has patterns of some languages: <c>doc.Hyphenation.Add(LanguagePatterns.For("de"))</c>.
    /// </summary>
    public Collection<HyphenationPatterns> Hyphenation => _hyphenation ??= new();
    private Collection<HyphenationPatterns>? _hyphenation;

    /// <summary>
    /// Whether a word of one letter, such as "w" or "z", goes to the next line with the word after it in Polish, Czech and Slovak text, as readers there
    /// expect. False until it is set. The language is that of <see cref="Language"/>, or of <see cref="Paragraph.Language"/>; other text stays as it is.
    /// An RTF file has no-break spaces there. The titles and names of a chart are not changed.
    /// </summary>
    public bool KeepOneLetterWordsWithNext { get; set; }

    /// <summary>Whether there are patterns at all.</summary>
    internal bool Hyphenates => _hyphenation is { Count: > 0 };

    /// <summary>
    /// The patterns for the text of a paragraph with this <see cref="Paragraph.Language"/>, or null where there are none: those whose name says most of the
    /// language, and of two that say the same the first.
    /// </summary>
    internal HyphenationPatterns? PatternsFor(string? language)
    {
        language ??= Language;
        HyphenationPatterns? best = null;
        foreach (var patterns in _hyphenation!)
            if (patterns != null && patterns.Fits(language) > (best?.Fits(language) ?? 0)) best = patterns;
        return best;
    }

    /// <summary>
    /// Writes the logical structure (headings, paragraphs, lists, tables, figures) that assistive
    /// technology relies on. On by default.
    /// </summary>
    public bool Tagged { get; set; } = true;
    /// <summary>
    /// When false, asks the viewer's print dialog not to shrink or enlarge pages to fit the paper. Turn it
    /// off for output that must print at exact size, such as label sheets.
    /// </summary>
    public bool PrintScaling { get; set; } = true;
    /// <summary>
    /// Saves the PDF as PDF/A, the standard for files that are to be kept. The default is <see cref="PdfALevel.None"/>, an ordinary
    /// PDF. Saving throws <see cref="InvalidOperationException"/> when something is in the way, and names all of it:
    /// <see cref="PdfDocument.PdfA"/> says what can be. An RTF file is the same either way.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is none of <see cref="PdfALevel"/>.</exception>
    public PdfALevel PdfA { get => _pdfA; set => _pdfA = GivenNumber.OneOf(value, "The level of PDF/A", nameof(value)); }
    private PdfALevel _pdfA;

    /// <summary>
    /// Saves the PDF as PDF/UA, the standard for files that people who use a screen reader can read. The default is <see cref="PdfUALevel.None"/>. Saving throws
    /// <see cref="InvalidOperationException"/> and names everything that is in the way: <see cref="PdfDocument.PdfUA"/> says what can be, and what only a person can check. An RTF file is the same either way.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is none of <see cref="PdfUALevel"/>.</exception>
    public PdfUALevel PdfUA { get => _pdfUA; set => _pdfUA = GivenNumber.OneOf(value, "The level of PDF/UA", nameof(value)); }
    private PdfUALevel _pdfUA;

    /// <summary>
    /// The most dots per inch that a picture needs in the saved PDF, at the size it is shown in, such as 200 for a report that is read on a screen and printed in an
    /// office: pictures that are finer, as photos are, are made smaller when the document is saved. Null, the default, leaves every picture as it is.
    /// <see cref="PdfDocument.MaxImageResolution"/> says which pictures are made smaller and which are not. An RTF file gets every picture as it was given, whatever is set here.
    /// </summary>
    /// <remarks>
    /// A damaged photo stays as it is. After a Save method or <see cref="ToArray"/> of this class, <see cref="Warnings"/> says so (<see cref="LayoutWarningKind.ImageIncomplete"/>); after
    /// <see cref="Render"/>, the <see cref="PdfDocument.Warnings"/> of the document it returned, once that is saved.
    /// </remarks>
    /// <example>
    /// <code>
    /// // using NuxPdf; using NuxPdf.Layout;
    /// var doc = new Document { Title = "Site visit", MaxImageResolution = 200 };
    /// doc.AddSection().AddImage(PdfImage.FromFile("photo.jpg"), width: 400, altText: "The north wall");
    /// doc.Save("report.pdf");
    /// </code>
    /// </example>
    /// <exception cref="ArgumentOutOfRangeException">The value is below 36, above 100,000 or not a number.</exception>
    public double? MaxImageResolution { get => _maxImageResolution; set => _maxImageResolution = PdfDocument.CheckResolution(value, nameof(value)); }
    private double? _maxImageResolution;

    /// <summary>
    /// Draws a frame around every block with its name, and one around the room for the text, over the finished pages of the PDF: to see why a page looks as it
    /// does. The default is false. The blocks stand where they stand without it. Set it while you work on a document, not for a file that is sent.
    /// </summary>
    public bool ShowLayout { get; set; }

    /// <summary>
    /// Lays the document out and tells what stands on which page and where, without writing a file: as objects, and as short text
    /// (<see cref="LayoutReport.ToString"/>) for whoever cannot look at the pages, such as an AI assistant. <see cref="Warnings"/> is set as by
    /// <see cref="Render"/>, and the same exceptions are thrown.
    /// </summary>
    public LayoutReport GetLayout()
    {
        var report = new LayoutReport();
        RenderFor(report);
        return report;
    }

    /// <summary>
    /// What went wrong, without stopping it, the last time the document was laid out by <see cref="Render"/>, <see cref="GetLayout"/> or
    /// one of the Save methods: content that was cut off, for one. The list is empty when nothing did, and before
    /// the document has been laid out. The warnings are in the order of the pages. A warning is given once, also
    /// for something that is drawn again on later pages, as a header row is. <see cref="ToRtf"/> does no layout
    /// and leaves the list as it is.
    /// <para>
    /// Each run makes a list of its own and puts it here whole when it ends, also when nothing went wrong. Until
    /// then the list of the run before stays: a run never empties the list while it works, and a list read
    /// earlier is not changed by a later run. A run that fails with an exception leaves an empty list.
    /// </para>
    /// <para>
    /// Runs of a document that is not changed between them give equal lists: the same warnings in the same
    /// order (<see cref="LayoutWarning"/> says when two are equal). So while several threads render one finished
    /// document, a thread that reads this after the first run has ended always gets the warnings of the
    /// document, whichever run ended last.
    /// </para>
    /// </summary>
    public IReadOnlyList<LayoutWarning> Warnings => _warnings;
    // Volatile: a list is written here once, complete, and read by other threads.
    private volatile IReadOnlyList<LayoutWarning> _warnings = Array.Empty<LayoutWarning>();

    /// <summary>
    /// Adds a section, which starts on a new page, and returns it to be filled with paragraphs, tables and images. A
    /// section that is left empty is one page with its header and footer. A document without a section is one empty
    /// page of the size in <see cref="PageSetup"/>.
    /// </summary>
    /// <example>
    /// <code>
    /// // using NuxPdf.Layout;
    /// var doc = new Document { Title = "Report" };
    /// var section = doc.AddSection();
    /// section.AddHeading("Summary");
    /// section.AddParagraph("Text is broken into lines and pages by itself.");
    /// doc.Save("report.pdf");
    /// </code>
    /// </example>
    public Section AddSection()
    {
        var s = new Section { Document = this, Spoken = Spoken };
        SectionList.Add(s);
        return s;
    }

    /// <summary>
    /// Lays the document out and writes it to a PDF file, replacing a file that is there. A layout or a save that
    /// fails leaves that file as it was. <see cref="Warnings"/> then lists what did not fit.
    /// </summary>
    /// <remarks>
    /// The file is written under a temporary name in the same folder and then renamed over the target, as
    /// <see cref="PdfDocument.Save(string)"/> does it. So the folder must allow new files, also when the file is
    /// there already, and on Windows a file that another program has open is not replaced. A pipe or a
    /// device, and <c>/dev/stdout</c> when it leads to a pipe or a terminal, is written straight into.
    /// </remarks>
    /// <param name="path">The file to write. Its folder has to exist.</param>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="path"/> is empty or not a valid path.</exception>
    /// <exception cref="IOException">
    /// The file cannot be written, because its folder does not exist or, on Windows, another program has it open,
    /// for example. Or a font file that was registered in a <see cref="PdfFontCollection"/> is gone, cut short or another
    /// font by the time its font is first used.
    /// </exception>
    /// <exception cref="PdfNotSupportedException">
    /// A font file that was registered in a <see cref="PdfFontCollection"/> is damaged by the time its font is first used.
    /// </exception>
    /// <exception cref="UnauthorizedAccessException">
    /// The file is read-only, <paramref name="path"/> is a folder, or the program may not create a file in the folder.
    /// </exception>
    public void Save(string path) => SaveToFile(path, wrap: null);

    /// <summary><see cref="Save(string)"/>, with a way for the tests to wrap the file.</summary>
    internal void SaveToFile(string path, Func<Stream, Stream>? wrap)
    {
        string fullPath = PdfDocument.FullPath(path);
        PdfDocument.WriteFile(fullPath, RenderToSave().Serialize().Chunks, wrap);
    }

    /// <summary>
    /// Lays the document out and writes the PDF to a stream, which is left open, at the end of what was written. The
    /// writing is synchronous; for the body of a response in ASP.NET Core use
    /// <see cref="SaveAsync(Stream, CancellationToken)"/>.
    /// </summary>
    /// <param name="stream">The stream to write to.</param>
    /// <exception cref="ArgumentNullException"><paramref name="stream"/> is null.</exception>
    /// <exception cref="IOException">
    /// A font file that was registered in a <see cref="PdfFontCollection"/> is gone, cut short or another font by
    /// the time its font is first used.
    /// </exception>
    /// <exception cref="PdfNotSupportedException">
    /// A font file that was registered in a <see cref="PdfFontCollection"/> is damaged by the time its font is first used.
    /// </exception>
    public void Save(Stream stream) => RenderToSave().Save(stream);

    /// <summary>
    /// Lays the document out and returns it as the bytes of a PDF file. <see cref="Warnings"/> then lists what did not
    /// fit.
    /// </summary>
    /// <remarks>
    /// Each call lays the document out again. The whole file is in memory: for a large document use
    /// <see cref="Save(string)"/> or <see cref="Save(Stream)"/>.
    /// </remarks>
    /// <exception cref="InvalidOperationException">The document cannot be laid out as it is: see <see cref="Render"/>.</exception>
    /// <exception cref="KeyNotFoundException">A paragraph names a style the document does not have.</exception>
    /// <exception cref="IOException">
    /// A font file that was registered in a <see cref="PdfFontCollection"/> is gone, cut short or another font by
    /// the time its font is first used.
    /// </exception>
    /// <exception cref="PdfNotSupportedException">
    /// A font file that was registered in a <see cref="PdfFontCollection"/> is damaged by the time its font is first used.
    /// </exception>
    public byte[] ToArray() => RenderToSave().ToArray();

    /// <summary>
    /// Returns the document as Rich Text Format, which word processors open for further editing.
    /// The word processor does its own line and page breaking, so pagination can differ from the PDF.
    /// RTF export is experimental: it has been checked only briefly in Microsoft Word, so what a word processor
    /// shows may differ from the PDF, and the output may change between versions.
    /// </summary>
    public string ToRtf() => new RtfWriter(this).Write();

    /// <summary>
    /// Saves the document as Rich Text Format to a file: the text that <see cref="ToRtf"/> gives.
    /// RTF export is experimental: it has been checked only briefly in Microsoft Word, so what a word processor
    /// shows may differ from the PDF, and the output may change between versions.
    /// </summary>
    /// <remarks>
    /// The file is put in place as <see cref="Save(string)"/> puts it in place, and what is said there holds here: a
    /// save that fails leaves an existing file as it was, the folder must allow new files, and on Windows a file that
    /// another program has open is not replaced.
    /// </remarks>
    /// <param name="path">The file to write. Its folder has to exist.</param>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="path"/> is empty or not a valid path.</exception>
    /// <exception cref="IOException">The file cannot be written.</exception>
    /// <exception cref="UnauthorizedAccessException">
    /// The file is read-only, <paramref name="path"/> is a folder, or the program may not create a file in the folder.
    /// </exception>
    public void SaveRtf(string path) => SaveRtfToFile(path, wrap: null);

    /// <summary><see cref="SaveRtf"/>, with a way for the tests to wrap the file.</summary>
    internal void SaveRtfToFile(string path, Func<Stream, Stream>? wrap)
    {
        string fullPath = PdfDocument.FullPath(path);
        PdfDocument.WriteFile(fullPath, RtfInChunks(), wrap);
    }

    /// <summary>The bytes of <see cref="ToRtf"/>, as a save to a file writes them.</summary>
    private IEnumerable<ReadOnlyMemory<byte>> RtfInChunks()
    {
        var text = new ChunkedBuffer();
        text.Write(System.Text.Encoding.ASCII.GetBytes(ToRtf()));
        return text.Chunks;
    }

    /// <summary>
    /// Lays the document out and saves it to a stream that is written asynchronously, such as the body of a
    /// response in ASP.NET Core, where <see cref="Save(Stream)"/> is refused because it writes synchronously.
    /// </summary>
    /// <remarks>
    /// Layout and the making of the file run on the calling thread, as in <see cref="Save(Stream)"/>: only the
    /// writing is asynchronous. It is done as <see cref="PdfDocument.SaveAsync(Stream, CancellationToken)"/> does
    /// it: in chunks with asynchronous writes, then an asynchronous flush. The stream is left open, positioned at
    /// the end of what was written; the caller disposes of it. <see cref="Warnings"/> is set as by
    /// <see cref="Render"/>.
    /// </remarks>
    /// <param name="stream">The stream to write to. It is not closed.</param>
    /// <param name="cancellationToken">Checked before layout starts and between chunks, and passed to each write.
    /// Cancelled before the call, nothing is written. Cancelled while writing, the writing stops, and the stream
    /// holds the chunks written so far: a part of a file, not a whole one.</param>
    /// <exception cref="ArgumentNullException"><paramref name="stream"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="stream"/> cannot be written to.</exception>
    /// <exception cref="IOException">
    /// A font file that was registered in a <see cref="PdfFontCollection"/> is gone, cut short or another font by
    /// the time its font is first used.
    /// </exception>
    /// <exception cref="PdfNotSupportedException">
    /// A font file that was registered in a <see cref="PdfFontCollection"/> is damaged by the time its font is first used.
    /// </exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public Task SaveAsync(Stream stream, CancellationToken cancellationToken = default)
    {
        PdfDocument.RequireWritable(stream);
        return SaveCoreAsync(stream, cancellationToken);

        async Task SaveCoreAsync(Stream stream, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await RenderToSave().SaveAsync(stream, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Lays the document out and saves it to a file, writing it asynchronously. Layout and the making of the file
    /// run on the calling thread: only the writing is asynchronous.
    /// </summary>
    /// <remarks>
    /// <para>The file is written as <see cref="PdfDocument.SaveAsync(string, CancellationToken)"/> writes it, and
    /// everything said there holds here. In short: the bytes go to a new file beside the target, named
    /// <c>nuxpdf-</c>, 16 hexadecimal digits and <c>.tmp</c>, which is then renamed over the target with one call.
    /// A save that is cancelled or fails leaves an existing file exactly as it was and removes the temporary file.
    /// On Linux the file keeps its group when the account saving it is a member of that group, and then keeps its
    /// permission bits. On macOS, and on Linux when the group cannot be kept, the access of the group and of everyone
    /// else is reduced to what both had, and never widened. On Windows the new file takes over the Hidden and System attributes of the
    /// old one, its creation time and its access rules: the same accounts have access to the file after a save as
    /// before. The owner becomes the account that saves.</para>
    /// <para>The file after a save is a new file under the old name: other hard links to the old file keep the old
    /// content, and alternate data streams are gone. When a file is replaced, the save waits until the new content is
    /// on the disk. On Windows the save
    /// fails with an <see cref="IOException"/> when a program still has the target open after about one second of
    /// tries. <see cref="Save(string)"/> follows the same rule. A relative path is resolved against the current
    /// directory once, when the method is called.</para>
    /// </remarks>
    /// <param name="path">The file to write.</param>
    /// <param name="cancellationToken">Checked before layout starts, between chunks, before the temporary file is
    /// renamed over the target and between the tries of that rename, and passed to each write.</param>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="path"/> is empty or not a valid path. Thrown by the call itself.</exception>
    /// <exception cref="DirectoryNotFoundException">The folder of the file does not exist. The message names
    /// <paramref name="path"/> in full. Found when the temporary file is made, after layout.</exception>
    /// <exception cref="IOException">The file cannot be written; or, on Windows, the file is in use, or its access
    /// rules cannot be read.</exception>
    /// <exception cref="UnauthorizedAccessException">The target is read-only or is a folder; or no file may be
    /// created in its folder: this method needs to create a file beside the target; or, on Windows, the new file
    /// cannot be given the access rules of the old one.</exception>
    /// <exception cref="IOException">
    /// A font file that was registered in a <see cref="PdfFontCollection"/> is gone, cut short or another font by
    /// the time its font is first used.
    /// </exception>
    /// <exception cref="PdfNotSupportedException">
    /// A font file that was registered in a <see cref="PdfFontCollection"/> is damaged by the time its font is first used.
    /// </exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public Task SaveAsync(string path, CancellationToken cancellationToken = default) => SaveToFileAsync(path, cancellationToken, wrap: null);

    /// <summary><see cref="SaveAsync(string, CancellationToken)"/>, with a way for the tests to wrap the file.</summary>
    internal Task SaveToFileAsync(string path, CancellationToken cancellationToken, Func<Stream, Stream>? wrap)
    {
        string fullPath = PdfDocument.FullPath(path);
        return SaveCoreAsync(fullPath, cancellationToken);

        async Task SaveCoreAsync(string fullPath, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var file = RenderToSave().Serialize();
            await PdfDocument.WriteFileAsync(fullPath, file.Chunks, cancellationToken, wrap).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Saves the document as Rich Text Format to a file, writing it asynchronously: the same bytes as
    /// <see cref="SaveRtf"/>. Making the text runs on the calling thread: only the writing is asynchronous.
    /// RTF export is experimental: it has been checked only briefly in Microsoft Word, so what a word processor
    /// shows may differ from the PDF, and the output may change between versions.
    /// </summary>
    /// <remarks>
    /// The file is put in place as <see cref="SaveAsync(string, CancellationToken)"/> puts it in place, and what is
    /// said there and at <see cref="PdfDocument.SaveAsync(string, CancellationToken)"/> holds here: a temporary file
    /// beside the target, named <c>nuxpdf-</c>, 16 hexadecimal digits and <c>.tmp</c>, is renamed over the target
    /// with one call, and a save that is cancelled or fails leaves an existing file exactly as it was.
    /// <see cref="SaveRtf"/> follows the same rule. There is no method that writes RTF to
    /// a stream; <see cref="ToRtf"/> gives the text. A relative path is resolved against the current directory
    /// once, when the method is called.
    /// </remarks>
    /// <param name="path">The file to write.</param>
    /// <param name="cancellationToken">Checked before the text is made, between chunks, before the temporary file
    /// is renamed over the target and between the tries of that rename, and passed to each write.</param>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="path"/> is empty or not a valid path. Thrown by the call itself.</exception>
    /// <exception cref="DirectoryNotFoundException">The folder of the file does not exist. The message names
    /// <paramref name="path"/> in full.</exception>
    /// <exception cref="IOException">The file cannot be written; or, on Windows, the file is in use, or its access
    /// rules cannot be read.</exception>
    /// <exception cref="UnauthorizedAccessException">The target is read-only or is a folder; or no file may be
    /// created in its folder: this method needs to create a file beside the target; or, on Windows, the new file
    /// cannot be given the access rules of the old one.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public Task SaveRtfAsync(string path, CancellationToken cancellationToken = default) => SaveRtfToFileAsync(path, cancellationToken, wrap: null);

    /// <summary><see cref="SaveRtfAsync"/>, with a way for the tests to wrap the file.</summary>
    internal Task SaveRtfToFileAsync(string path, CancellationToken cancellationToken, Func<Stream, Stream>? wrap)
    {
        string fullPath = PdfDocument.FullPath(path);
        return SaveCoreAsync(fullPath, cancellationToken);

        async Task SaveCoreAsync(string fullPath, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await PdfDocument.WriteFileAsync(fullPath, RtfInChunks(), cancellationToken, wrap).ConfigureAwait(false);
        }
    }

    /// <summary>For the tests: called when a pass of the layout starts, with the list its pages go into.</summary>
    internal Action<IReadOnlyList<PageRecord>>? PassStarts;

    internal sealed class PageRecord
    {
        public PageSize Size;
        // The blocks of the header and the footer, each with where its first piece starts. Pages share the pieces of a
        // block that is the same on all of them.
        public List<(List<Fragment> Pieces, double Y, string Artifact)> Furniture = null!;
        public List<(Fragment Fragment, double X, double Y, string? Artifact)> Items = new();
        // What is needed to lay the header and footer out again once the page count is known.
        public Section Section = null!;
        public PageSetup Setup = null!;
        public int PageNumber;
        // The number the page shows, and its run (LayoutContext.Run).
        public PageNo Shown;
        public int Run;
        /// <summary>Whether it is the first or the last page of its section, and where its header and its footer let the text start and end.</summary>
        public bool First, Last;
        public (double Top, double Bottom) Free;
        public double Top, Bottom;
        /// <summary>Where the room for the text ends: at the bottom, or above the footnotes.</summary>
        public double Floor;
        public Squeeze? Squeezed;
        /// <summary>How far the text starts above <see cref="Top"/>, over the header, as it would pass the edge of the paper otherwise.</summary>
        public double Over;
        public Squeeze? TextOverHeader(ResolvedStyle style) => Over == 0 ? null
            : new Squeeze((Top - 4 - Setup.HeaderDistance, Math.Max(0, Top - Over - 4 - Setup.HeaderDistance)), null, Setup, style.ToFont().LineHeight);
        /// <summary>The table that goes on on the next page without its carried forward and brought forward rows, as there is no room for them.</summary>
        public Table? WithoutCarried;

        /// <summary>All that is drawn on the page, the header and the footer first.</summary>
        public IEnumerable<(Fragment Fragment, double X, double Y, string? Artifact)> Drawn()
        {
            foreach (var (pieces, start, artifact) in Furniture.Where(one => one.Artifact != ReadFooter)) foreach (var f in Put(pieces, start, artifact)) yield return f;
            foreach (var item in Items) yield return item;
            // What is read is read after the text of the page.
            foreach (var (pieces, start, artifact) in Furniture.Where(one => one.Artifact == ReadFooter)) foreach (var f in Put(pieces, start, artifact)) yield return f;

            IEnumerable<(Fragment, double, double, string?)> Put(List<Fragment> pieces, double start, string artifact)
            {
                double y = start;
                foreach (var f in pieces) { y += f.TopSpace; yield return (f, Setup.Margins.Left, y, artifact); y += f.Height; }
            }
        }
    }

    // The header of a first page and the footer of a last one, a letterhead and terms, are there once: they are tagged and read as the text is.
    internal const string ReadHeader = "+Header", ReadFooter = "+Footer";

    /// <summary>
    /// The height the text of a section gets on a page with this much room between its margins, where the header and
    /// the footer leave no line for it: a third of the room.
    /// </summary>
    private static double LeastBody(double room) => room > 0 ? room / 3 : room;

    /// <summary>
    /// For a page whose header or footer would leave the text too little: how tall each is and how much of that has
    /// room. Null for one that keeps the room it needs.
    /// </summary>
    internal sealed record Squeeze((double Height, double Room)? Header, (double Height, double Room)? Footer, PageSetup Setup, double Line)
    {
        /// <summary>What the warning says, with what <see cref="Section.PagesOf"/> says of the header and of the footer.</summary>
        public string Message(int section, string headerOf, string footerOf)
        {
            static string Points(double value) => Math.Round(value, 2).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
            static string Of((double Height, double Room) one, double distance) =>
                $"{Points(one.Height)} points tall and starts {Points(distance)} points from the edge of the page, where there is room for {Points(one.Room)} points";
            var margins = Setup.Margins;
            double own = Math.Max(0, Setup.Effective.Height - margins.Top - margins.Bottom);
            if (own < Line - 0.01)
                return $"The margins of section {section} leave its text {Points(own)} points of height, less than the {Points(Line)} of a line, and {(Header is null ? "the footer reaches" : Footer is null ? "the header reaches" : "the header and the footer reach")} into that. The text is drawn over what has no room. Set smaller margins or a larger page.";
            string what = Header is { } header
                ? $"The header of {headerOf}section {section} is too tall: it is {Of(header, Setup.HeaderDistance)}{(Footer is { } both ? $"; and so is the footer{(footerOf == headerOf ? "" : $" of {footerOf}section {section}")}, which is {Of(both, Setup.FooterDistance)}" : "")}."
                : $"The footer of {footerOf}section {section} is too tall: it is {Of(Footer!.Value, Setup.FooterDistance)}.";
            return what + " The text of the section keeps its place and is drawn over what has no room. Make it shorter, or set a smaller distance or a larger page.";
        }
    }

    /// <summary>
    /// Lays out the header and footer of one page and returns where the body may go. While they leave a line of the
    /// base text, as on many labels, that is what they leave. Where they leave less, they are overlapped: the body
    /// gets what <see cref="LeastBody"/> says.
    /// </summary>
    private static (List<(List<Fragment>, double, string)> Furniture, double Top, double Bottom, Squeeze? Squeezed) LayoutFurniture(Section section, PageSetup setup, LayoutContext ctx, ResolvedStyle style, bool first, bool last, PdfStructureElement? root)
    {
        bool even = ctx.PageNumber.Shown % 2 == 0;
        BlockContainer itsHeader = section.HeaderOn(first, last, even), itsFooter = section.FooterOn(first, last, even);
        bool readHeader = root != null && itsHeader == section.FirstPageHeader, readFooter = root != null && itsFooter == section.LastPageFooter;
        var size = setup.Effective;
        ctx.Setup = setup;
        double contentWidth = Math.Max(1, size.Width - setup.Margins.Left - setup.Margins.Right);
        double top = setup.Margins.Top, bottom = size.Height - setup.Margins.Bottom;
        var furniture = new List<(List<Fragment>, double, string)>(itsHeader.BlockList.Count + itsFooter.BlockList.Count);
        ctx.InFurniture = true;

        // Headers and footers are page furniture: they are laid out without structure and drawn as artifacts.
        var header = LayoutFurnitureBlocks(section, itsHeader, contentWidth, ctx, style, readHeader ? root : null);
        double hy = setup.HeaderDistance;
        foreach (var pieces in header) { furniture.Add((pieces, hy, readHeader ? ReadHeader : "Header")); foreach (var f in pieces) { hy += f.TopSpace; hy += f.Height; } }
        if (header.Exists(pieces => pieces.Count > 0)) top = Math.Max(top, hy + 4);

        var footer = LayoutFurnitureBlocks(section, itsFooter, contentWidth, ctx, style, readFooter ? root : null);
        double footerHeight = HeightOf(footer);
        double fy = size.Height - setup.FooterDistance - footerHeight;
        if (footer.Exists(pieces => pieces.Count > 0)) bottom = Math.Min(bottom, fy - 4);
        foreach (var pieces in footer) { furniture.Add((pieces, fy, readFooter ? ReadFooter : "Footer")); foreach (var f in pieces) { fy += f.TopSpace; fy += f.Height; } }

        ctx.InFurniture = false;

        double marginTop = setup.Margins.Top, marginBottom = size.Height - setup.Margins.Bottom, own = marginBottom - marginTop;
        double least = LeastBody(own);
        // A distance that is no number is not less either, and is refused where the header is drawn.
        double line = style.ToFont().LineHeight;
        if (!(bottom - top < least - 0.01) || bottom - top >= line - 0.01) return (furniture, top, bottom, null);

        // What each takes beyond the margins has to fit in what the body can spare. One that takes less than half of
        // that keeps it all, so that a tall header does not cost an ordinary footer its place.
        double above = top - marginTop, below = marginBottom - bottom, spare = own - least;
        double keptBelow = Math.Min(below, Math.Max(spare / 2, spare - above)), keptAbove = Math.Min(above, spare - keptBelow);
        double headerHeight = HeightOf(header);
        ctx.WithoutRoom.Add(section);
        (top, bottom) = (marginTop + keptAbove, marginBottom - keptBelow);
        return (furniture, top, bottom, new Squeeze(
            keptAbove < above - 0.004 ? (headerHeight, Math.Max(0, top - 4 - setup.HeaderDistance)) : null,
            keptBelow < below - 0.004 ? (footerHeight, Math.Max(0, size.Height - bottom - 4 - setup.FooterDistance)) : null, setup, line));

        static double HeightOf(List<List<Fragment>> blocks)
        {
            double height = 0;
            foreach (var pieces in blocks) foreach (var f in pieces) height += f.TopSpace + f.Height;
            return height;
        }
    }

    /// <summary>
    /// Lays out the blocks of a header or a footer. A block that does not show the number of its page is laid out once
    /// and drawn on all pages. In a section where they leave no room for the text they can be longer than the paper:
    /// there each block is one piece, which leaves out the lines that are off the paper.
    /// </summary>
    private static List<List<Fragment>> LayoutFurnitureBlocks(Section section, BlockContainer container, double width, LayoutContext ctx, ResolvedStyle style, PdfStructureElement? root)
    {
        bool stacked = ctx.WithoutRoom.Contains(section);
        var result = new List<List<Fragment>>(container.BlockList.Count);
        for (int i = 0; i < container.BlockList.Count; i++)
        {
            // The one piece is shared by all runs of a section that is listed twice: only where it is drawn first is all of it drawn.
            var key = (container, i, stacked ? 0 : ctx.Run, ctx.PageCount, ctx.FileCount, stacked);
            if (!ctx.SameOnEveryPage.TryGetValue(key, out var pieces))
            {
                ctx.UsedPageNumber = false;
                pieces = LayoutEngine.LayoutBlock(container.BlockList[i], width, ctx, style, root, i > 0 ? container.BlockList[i - 1] : null);
                if (stacked && pieces.Count > 1) pieces = [new StackFragment(pieces)];
                if (!ctx.UsedPageNumber) ctx.SameOnEveryPage[key] = pieces;
            }
            result.Add(pieces);
        }
        return result;
    }

    /// <summary>
    /// How far beneath its top the letters and the pictures of a piece reach. Of a line that is less than its
    /// height, which has the space between lines in it. The page ends as far beneath that top as the room says.
    /// </summary>
    private static double Reach(Fragment f, double room) => f is LineFragment line
        ? line.Pieces.Count == 0 ? line.Marker is { } marker ? line.Baseline + marker.Font.Descent : 0 : line.Baseline + line.Pieces.Max(line.MovedAsAWhole ? piece => piece.Font.Descent - piece.Style.Rise : piece => piece is FieldPiece field ? field.Below : piece.Font.Descent)
        : RowFragment.Reach(f, room);

    /// <summary>
    /// Updates "page X of Y" in headers and footers without repeating the whole layout. Returns false
    /// if a header or footer changed size, in which case the body has to be laid out again.
    /// </summary>
    private static bool RefreshFurniture(List<PageRecord> pages, List<int> counts, LayoutContext ctx, ResolvedStyle style, PdfStructureElement? root)
    {
        foreach (var record in pages)
        {
            (ctx.PageNumber, ctx.Run, ctx.PageCount, ctx.Format, ctx.FileCount) = (record.Shown, record.Run, counts[record.Run], record.Shown.Format, counts[^1]);
            var (furniture, top, bottom, squeezed) = LayoutFurniture(record.Section, record.Setup, ctx, style, record.First, record.Last, root);
            if (Math.Abs(top - record.Free.Top) > 0.01 || Math.Abs(bottom - record.Free.Bottom) > 0.01) return false;
            record.Furniture = furniture;
            record.Squeezed = squeezed;
        }
        return true;
    }

    /// <summary>Lays the document out and returns it as a <see cref="PdfDocument"/>.</summary>
    /// <exception cref="InvalidOperationException">
    /// The document cannot be laid out as it is: a table or a text frame holds itself, directly or through others, or
    /// they are nested more than 100 deep; a paragraph uses a style of another document; a table has more
    /// than 1,000 columns, or a cell without a column; a footnote is in a header, a footer, a text frame or another footnote; a carried value is outside the rows of
    /// <see cref="Table.AddCarriedForwardRow"/> and <see cref="Table.AddBroughtForwardRow"/>, a table with these is not in the text of a section, or a cell of theirs spans rows;
    /// columns of text (<see cref="TextColumns"/>) are not in the text of a section or have no room beside each other; or a section, a block, a column, a row, a cell or a tab stop
    /// in one of its lists is null. The message says which and where. The Save methods,
    /// <see cref="ToArray"/> and <see cref="ToRtf"/> throw it too.
    /// </exception>
    /// <exception cref="KeyNotFoundException">
    /// A paragraph names a style the document does not have. The message says which, and the same methods throw it.
    /// </exception>
    /// <exception cref="IOException">
    /// A font file that was registered in a <see cref="PdfFontCollection"/> is gone, cut short or another font by
    /// the time its font is first used.
    /// </exception>
    /// <exception cref="PdfNotSupportedException">
    /// A font file that was registered in a <see cref="PdfFontCollection"/> is damaged by the time its font is first used.
    /// </exception>
    public PdfDocument Render() => RenderFor(ShowLayout ? new LayoutReport() : null);

    /// <summary><see cref="Render"/> for a method that saves the document itself: nobody sees the warnings of the <see cref="PdfDocument"/>, so those about its pictures go to <see cref="Warnings"/>.</summary>
    private PdfDocument RenderToSave() => RenderFor(ShowLayout ? new LayoutReport() : null, saves: true);

    private PdfDocument RenderFor(LayoutReport? report, bool saves = false)
    {
        // The warnings of this run. They take the place of those of the run before when this one ends, and not
        // before, so that another thread never reads an empty list while this one works.
        IReadOnlyList<LayoutWarning> warnings = Array.Empty<LayoutWarning>();
        try
        {
            return RenderAndCollect(report, saves, out warnings);
        }
        finally
        {
            _warnings = warnings;
            report?.End(warnings);
        }
    }

    private PdfDocument RenderAndCollect(LayoutReport? report, bool saves, out IReadOnlyList<LayoutWarning> warnings)
    {
        warnings = Array.Empty<LayoutWarning>();
        bool notes = ContentNesting.Check(this);
        var pdf = new PdfDocument();
        pdf.Info.Title = Title;
        pdf.Info.Author = Author;
        pdf.Info.Subject = Subject;
        pdf.Language = Language;
        if (!PrintScaling) pdf.PrintScaling = false;
        if (TurnsRight) pdf.ReadFromRight();
        pdf.PdfA = PdfA;
        pdf.PdfUA = PdfUA;
        pdf.MaxImageResolution = MaxImageResolution;
        pdf.LanguageGuessed = _languageGuessed;
        // Where PDF/UA is asked for without them it is refused, with all that is wrong with them.
        bool tagged = Tagged || PdfUA != PdfUALevel.None;
        pdf.TagsUnwanted = !Tagged && tagged;
        var root = tagged ? pdf.Structure.Root : null;
        if (root is not null && TurnsRight) root.OwnAttributes = new Objects.PdfDictionary { ["O"] = new Objects.PdfName("Layout"), ["WritingMode"] = new Objects.PdfName("RlTb") };
        var style = BaseTextStyle();

        // Page counts and page references are only known after layout, so repeat until they settle. There is a count for
        // each run of sections that are numbered on: the number of its last page.
        var guess = SectionList.Where((section, i) => i == 0 || section.StartsAt != null).Select(section => section.StartsAt ?? 1).DefaultIfEmpty(1).ToList();
        guess.Add(guess.Count); // and one for the whole file
        var formats = SectionList.Where((section, i) => i == 0 || section.StartsAt != null).Select(section => section.NumberFormat).DefaultIfEmpty(null).Append(null).ToList();
        // Other numbers than 1, 2, 3 differ much in width, so some documents would never settle: after three passes each number has room for all it was.
        var before = formats.Exists(format => format != null) ? new List<(Dictionary<object, PageNo>, List<int>)>() : null;
        var known = new Dictionary<object, PageNo>();
        Dictionary<object, PageNo> landed;
        List<int> counts;
        List<PageRecord>? pages;
        Dictionary<LineFragment, CutWord>? cutLines;
        bool notInALanguage = false;
        Dictionary<object, KeptGroup>? kept;
        Dictionary<LineFragment, List<MarkdownLeftOut>>? leftOut;
        Dictionary<object, PlacedBlock>? placed;
        for (int attempt = 0; ; attempt++)
        {
            var ctx = new LayoutContext { KnownPages = known, PageCounts = guess, Formats = formats, PassesBefore = before, Document = this, Tagged = tagged, HasNotes = notes, NoteStyle = style with { Size = style.Size * Footnote.Scale } };
            // The pages of the pass before are let go of, and the lines of theirs with cut words, so that only one layout is in memory at a time.
            pages = null;
            // One by one: a tuple would hold them on in a place of its own.
            cutLines = null;
            kept = null;
            leftOut = null;
            ctx.Placed = placed = report is null ? null : new(ReferenceEqualityComparer.Instance);
            pages = Paginate(ctx, guess, style, root, out landed, out counts);
            cutLines = ctx.CutLines;
            notInALanguage = ctx is { MissedPatterns: true, FoundPatterns: false };
            kept = ctx.KeptPieces;
            leftOut = ctx.LeftOut;
            bool guessed = counts.SequenceEqual(guess);
            bool countStable = !ctx.UsedPageCount || guessed;
            // The usual case: only the footer shows the total. Redo just the footers instead of everything.
            if (countStable && ctx.FurnitureUsesPageCount && !guessed && !RefreshFurniture(pages, counts, ctx, style, root)) countStable = false;
            bool refsStable = !ctx.UsedPageReferences || (landed.Count == known.Count && landed.All(kv => known.TryGetValue(kv.Key, out var pg) && pg == kv.Value));
            if (countStable && refsStable) break;
            if (attempt == (before is null ? 5 : 9))
            {
                // Six passes, or ten, and still no rest: the numbers move the pages they are on, back and forth. The numbers
                // this pass came to are written where it put the ones it guessed, so that what is saved says what it
                // is. It guessed the larger of the last two page counts, so the true count has room enough.
                foreach (var (piece, countOf, target, from, to) in ctx.Numbers)
                {
                    string text = countOf is { } run ? new PageNo(counts[run], formats[run], 0).ToString() : target != null && landed.TryGetValue(target, out var page) ? page.ToString() : "0";
                    ctx.Write(piece, text[Math.Min(from, text.Length)..Math.Min(to ?? text.Length, text.Length)]);
                }
                break;
            }
            if (attempt >= 2) before?.Add((known, guess));
            guess = attempt == 4 && before is null ? counts.Zip(guess, Math.Max).ToList() : counts;
            known = landed;
        }

        // Warnings are gathered here, where each fragment is drawn once, and not in the layout passes above.
        var rc = new RenderContext { Pdf = pdf, Tagged = tagged, KnownPages = landed, CutLines = cutLines, KeptPieces = kept, LeftOut = leftOut };
        // Only for this render: what is drawn on the document afterwards is listed in its own warnings alone.
        using var listed = pdf.ListTextWarnings((kind, message) => rc.Warnings.Add(new LayoutWarning(
            kind switch
            {
                PdfWarningKind.ScriptNotSupported => LayoutWarningKind.ScriptNotSupported,
                PdfWarningKind.FontWeightNotDrawn => LayoutWarningKind.FontWeightNotDrawn,
                PdfWarningKind.TextLooksReversed => LayoutWarningKind.TextLooksReversed,
                _ => LayoutWarningKind.MissingCharacter,
            }, message, rc.PageNumber, null)));
        if (notInALanguage)
            rc.Warnings.Add(new LayoutWarning(LayoutWarningKind.NoHyphenation,
                $"No text is in a language that {nameof(Hyphenation)} has patterns for, so no word was divided: the patterns are for {string.Join(" and ", Hyphenation.Where(patterns => patterns != null).Select(patterns => $"\"{patterns.Language}\"").Distinct())}, and the document has {(string.IsNullOrEmpty(Language) ? "no language" : $"the language \"{PdfForm.Cut(Language)}\"")}. Set {nameof(Language)}, or add the patterns of that language: the package NuxPdf.Hyphenation has those of some.", 1, null));
        if (LanguageFit.Problem(this) is { } unfit) rc.Warnings.Add(new LayoutWarning(LayoutWarningKind.LanguageMismatch, unfit, 1, null));
        var tooTall = new HashSet<object>();
        foreach (var record in pages)
        {
            var page = pdf.AddLaidOutPage(record.Size);
            using var g = page.CreateGraphics();
            (rc.PageNumber, rc.ShownNumber, rc.PageCount, rc.FileCount) = (record.PageNumber, record.Shown, new PageNo(counts[record.Run], formats[record.Run], 0).ToString(), counts[^1]);
            rc.PageBottom = record.Floor;
            if ((record.Squeezed ?? record.TextOverHeader(style)) is { } squeezed)
            {
                // One warning for a section, and where pages have headers or footers of their own, one for each of these.
                bool even = record.Shown.Shown % 2 == 0;
                var its = record.Section;
                BlockContainer header = its.HeaderOn(record.First, record.Last, even), footer = its.FooterOn(record.First, record.Last, even);
                if (its.HasOwnPages ? (squeezed.Header != null && tooTall.Add(header)) | (squeezed.Footer != null && tooTall.Add(footer)) : tooTall.Add(its))
                    rc.Warnings.Add(new LayoutWarning(LayoutWarningKind.HeaderOrFooterTooTall, squeezed.Message(SectionList.IndexOf(its) + 1, its.PagesOf(header), its.PagesOf(footer)), record.PageNumber, its));
            }
            if (record.WithoutCarried is { } without)
                rc.Warn(LayoutWarningKind.ContentClipped, without, page => $"A table{(without.FirstText() is { Length: > 0 } text ? $" that begins \"{text}\"" : "")} goes on to the next page without its carried forward or brought forward row, first from page {page}: there is no room for them beside what has to be there. " +
                    "On every page they are given the room that their longest value needs, so shorten a value that takes more lines than the others or give it a wider column. If that is not it, make the header rows or the tall row at that place lower, let rows be divided, or give the page more room.");
            bool beneathRow = false; // whether the piece above is a row of a table and no repeated header row
            var drawn = record.Drawn().ToList();
            for (int i = 0; i < drawn.Count; i++)
            {
                var (fragment, x, y, artifact) = drawn[i];
                if (artifact is null && !beneathRow && fragment is TableRowsFragment rows) rows.StartsPart();
                beneathRow = fragment is TableRowsFragment && (artifact is null || fragment is RowFragment { RowNumber: CarriedRows.Brought });
                rc.ContentEnd = string.IsNullOrEmpty(artifact) && record.Bottom - record.Top > 0.01 ? record.Floor : double.PositiveInfinity;
                bool read = artifact is ReadHeader or ReadFooter;
                if (read) artifact = artifact![1..];
                bool wrap = tagged && artifact != null && !read;
                if (wrap) g.BeginArtifact(artifact!.Length == 0 ? null : artifact);
                rc.Artifact = wrap ? artifact : null;
                rc.Furniture = string.IsNullOrEmpty(artifact) ? null : artifact;
                rc.Repeated = artifact is { Length: 0 };
                // Rows beneath repeated header rows belong to them; those of a header or a footer do not belong to the text.
                if (fragment is TableRowsFragment { Seen: false })
                    TableRowsFragment.DrawBackgrounds(drawn.Skip(i).TakeWhile(next => (next.Artifact ?? "") == (artifact ?? "")).Select(next => (next.Fragment, next.X, next.Y)), g, rc);
                rc.SeeKept(fragment);
                fragment.Draw(g, x, y, rc);
                if (wrap) g.EndMarkedContent();
            }
            if (report?.Add(record, placed!, this) is { } shown && ShowLayout) report.Draw(g, shown, tagged);
        }
        // Headers and footers are decoration, and their text has no tag. A link must have one all the same (ISO 14289-1, 7.18.5),
        // so the links follow the content of the document, each once for all the pages it is on: nobody hears them on every page.
        if (rc.FurnitureLinks.Count > 0)
        {
            var paragraph = root!.AddChild("P");
            var tags = new Dictionary<(string?, object?, string), PdfStructureElement>();
            foreach (var (same, page, annot) in rc.FurnitureLinks)
            {
                if (!tags.TryGetValue(same, out var tag)) tags[same] = tag = paragraph.AddChild("Link");
                tag.AddAnnotation(page, annot);
            }
        }
        // So must a form field, and each place of one has an element of its own.
        if (rc.FurnitureFields.Count > 0)
        {
            var paragraph = root!.AddChild("P");
            foreach (var (page, widget) in rc.FurnitureFields) paragraph.AddChild("Form").AddAnnotation(page, widget);
        }
        // What a viewer shows as the number of a page: only where that is not its place in the file.
        if (pages.Exists(page => page.Shown.Shown != page.PageNumber || page.Shown.Format is not null and not { Kind: '1', Prefix: "" }))
        {
            var ranges = new Objects.PdfArray();
            foreach (var first in pages.DistinctBy(page => (page.Run, page.Shown.Format?.Reaches(page.Shown.Shown))))
            {
                var numbers = new Objects.PdfDictionary();
                numbers.Set("S", first.Shown.Format is { } format && format.Reaches(first.Shown.Shown) ? format.Kind switch { 'i' => "r", 'I' => "R", 'a' => "a", 'A' => "A", _ => "D" } : "D");
                if (first.Shown.Format is { Prefix.Length: > 0 } with) numbers["P"] = Objects.PdfString.FromText(with.Prefix);
                if (first.Shown.Shown != 1) numbers.Set("St", (long)first.Shown.Shown);
                ranges.Add(new Objects.PdfNumber(first.PageNumber - 1));
                ranges.Add(numbers);
            }
            var labels = new Objects.PdfDictionary();
            labels["Nums"] = ranges;
            pdf.Catalog["PageLabels"] = labels;
        }
        var missing = new HashSet<string>();
        var unknown = new List<LayoutWarning>();
        // What a form field starts with is drawn when all its places are known.
        foreach (var (name, notDrawn) in rc.Fields.Count > 0 ? pdf.NewFields.Finish() : [])
        {
            var (field, onPage) = rc.Fields[name];
            unknown.Add(new LayoutWarning(LayoutWarningKind.ContentClipped, $"The form field \"{PdfForm.Cut(name)}\" on page {onPage} starts with a value that "
                + (notDrawn is null ? $"does not show in full: it has no room for it at the size of its text, and the rest is cut off. Make it wider, give a {nameof(TextField)} more {nameof(TextField.Lines)}, or set a shorter value."
                    : $"cannot be drawn, so it is left to the viewer. {notDrawn}"), onPage, field));
        }
        foreach (var (link, target, onPage) in rc.PendingLinks)
        {
            if (rc.Targets.TryGetValue(target, out var where)) link?.SetTarget(where.Page, Math.Max(0, where.Top - 4));
            else if (target is string name && missing.Add(name))
                unknown.Add(new LayoutWarning(LayoutWarningKind.MissingAnchor,
                    $"Text on page {onPage} refers to the anchor \"{name}\", and no paragraph of the document that is shown has that {nameof(Paragraph.Anchor)}, so a link to it leads nowhere and a page reference shows 0.", onPage, null));
        }
        foreach (var (name, place) in rc.DuplicateBookmarks)
            unknown.Add(new LayoutWarning(LayoutWarningKind.DuplicateAnchor,
                $"More than one paragraph has the anchor \"{name}\": " + (place.Page == place.OtherPage
                    ? $"two of them are on page {place.Page}, and links and page references lead to only one of the two."
                    : $"one is on page {place.OtherPage} and one on page {place.Page}, and links and page references lead to the one on page {place.Page}.")
                + $" Give each paragraph an {nameof(Paragraph.Anchor)} of its own.", place.SecondPage, null));
        if (rc.DuplicateBookmarks.Count > 0 || rc.Fields.Count > 0) unknown = unknown.OrderBy(warning => warning.PageNumber).ToList();
        if (unknown.Count > 0)
        {
            // These are found when every page has been drawn, and listed after the other warnings of their page. Both
            // lists were filled while the pages were drawn in order, so one pass joins them, however many there are.
            var others = rc.Warnings.ToArray();
            rc.Warnings.Clear();
            int next = 0;
            foreach (var warning in unknown)
            {
                while (next < others.Length && others[next].PageNumber <= warning.PageNumber) rc.Warnings.Add(others[next++]);
                rc.Warnings.Add(warning);
            }
            rc.Warnings.AddRange(others[next..]);
        }
        if (saves)
        {
            // The save finds the pictures and the fonts made. Each warning goes behind those of its page.
            void Behind(LayoutWarning late) => rc.Warnings.Insert(rc.Warnings.FindLastIndex(warning => warning.PageNumber <= late.PageNumber) + 1, late);
            foreach (var (image, page, message) in pdf.MakeImagesSmaller().NotRead)
                Behind(new LayoutWarning(LayoutWarningKind.ImageIncomplete, message, page, rc.Images.GetValueOrDefault(image)));
            foreach (var (_, page, message) in pdf.GlyphsLeftAsStored()) Behind(new LayoutWarning(LayoutWarningKind.FontWeightNotDrawn, message, page, null));
        }
        if (rc.Warnings.Count > 0) warnings = rc.Warnings.AsReadOnly();
        // What was handed out so far went to the layout: the program has not had the document yet.
        pdf.HandedOut = false;
        return pdf;
    }

    // Guess: the number of the last page of each run, as the numbers in the text take it. Counts: what it came to.
    private List<PageRecord> Paginate(LayoutContext ctx, List<int> guess, ResolvedStyle style, PdfStructureElement? root, out Dictionary<object, PageNo> landed, out List<int> counts)
    {
        var pages = new List<PageRecord>();
        PassStarts?.Invoke(pages);
        var shown = counts = new List<int>(guess.Count); // the number of the last page so far, for each run
        var landedOn = new Dictionary<object, PageNo>();
        landed = landedOn;
        // A PDF file has at least one page: a document without a section is an empty one of its page setup.
        IReadOnlyList<Section> sections = SectionList.Count > 0 ? SectionList : [new Section()];
        // The page a section ended on, where its text left no room for the footer of a last page and it is laid out again, with where
        // the room for the text ends on that page then; and the last number before the section.
        (int Page, double Bottom)? ending = null;
        int before = 0;
        ctx.FileCount = guess[^1];
        for (int s = 0; s < sections.Count; s++)
        {
            var section = sections[s];
            if (ending is null)
            {
                if (shown.Count == 0 || section.StartsAt != null) shown.Add((section.StartsAt ?? 1) - 1);
                before = shown[^1];
            }
            int startsOn = pages.Count;
            ctx.Run = shown.Count - 1;
            ctx.PageCount = guess[ctx.Run];
            ctx.Format = ctx.Formats[ctx.Run];
            var setup = (section.OwnPageSetup ?? PageSetup).In(Language);
            var size = setup.Effective;
            ctx.Setup = setup;
            double contentWidth = Math.Max(1, size.Width - setup.Margins.Left - setup.Margins.Right);
            double left = setup.Margins.Left;
            PageRecord page = null!;
            // The room of a page is from top to bottom. What is placed on it has to end above its footnotes, at foot.Floor,
            // which is the bottom where there are none.
            double top = 0, bottom = 0, y = 0;
            var foot = new PageFoot(ctx, left, contentWidth);
            ctx.NoteWidth = contentWidth;
            double runEnd = 0; // where what the fragment being placed is kept with ends
            double carriedRoom = 0; // what the row being placed leaves beneath it for a carried forward row
            PlacedBlock? placing = null; // the block being placed, where ctx.Placed asks for it

            // Whether a fragment fills a page because an image in it was made smaller to do so. It is treated as
            // what is taller than a page, which it was: blank space that stands alone above it is dropped, and blank
            // space beneath it is too.
            bool PageTall(Fragment f) => f.MadeSmaller && f.Height - f.TrailingSpace >= bottom - top - 0.01;

            void Place(Fragment f, string? artifact = null)
            {
                double end = y + f.Height - f.TrailingSpace + carriedRoom;
                // What starts a page beneath a header that reaches past its margin, and would pass the edge of the
                // paper there, starts higher, over the header, where the paper is high enough for it.
                if (artifact is null && y <= top + 0.01 && top > setup.Margins.Top + 0.01 && y + Reach(f, foot.Floor - y) - size.Height is > 0.01 and var over && over <= y)
                {
                    y -= over;
                    if (page.Over == 0) page.Over = over;
                }
                if ((f.MadeSmaller || f is ColumnsFragment) && end > foot.Floor + 0.01) RowFragment.EndAt(f, foot.Floor - y);
                page.Items.Add((f, left, y, artifact));
                // A paragraph shows the number of the page it starts on, however it came here (OwnPageNumbers).
                if (artifact is null) ctx.OwnNumbers?.StartsOn(f, page.Shown, ctx);
                if (placing != null) ctx.Placed![f] = placing;
                if (artifact is null && foot.InUse) foot.Add(foot.NotesOf(f), Math.Max(end, runEnd), page.PageNumber);
                if (artifact is null) foreach (var key in f.Anchors) Land(key);
                // A page number in a header row is laid out with room for that of the last page the row is repeated on, the widest.
                else if (artifact.Length == 0 && ctx.NumbersInCells)
                    foreach (var key in f.Anchors) if (key is PageNumberPlace) Land(key);
                y += f.Height;
                // As beneath what runs over the bottom of the page.
                if (artifact is null && PageTall(f)) y = Math.Max(y, bottom + 0.02);
            }

            // What is placed is placed, also where it is taller than the room: notes that are in its way go to the next page.
            void MakeRoomFor(Fragment f)
            {
                if (!foot.InUse) return;
                foot.Clear(f);
                foot.MakeRoom(y + f.Height - f.TrailingSpace + carriedRoom);
            }

            // A page number that is in several places has room for the widest: a run after this one starts with lower ones.
            void Land(object key) => LandOn(key, page);
            void LandOn(object key, PageRecord on) => landedOn[key] = key is PageNumberPlace && landedOn.TryGetValue(key, out var other) ? PageNo.Wider(other, on.Shown, ctx.FontsInCells[key]) : on.Shown;

            // Notes that wait come first on a new page. One that they fill is theirs alone.
            void NewPage()
            {
                do
                {
                    if (page != null)
                    {
                        // The notes of a page that ended sooner stand at its foot all the same.
                        if (page.Bottom < page.Free.Bottom) foot.Move(top, page.Bottom = page.Free.Bottom);
                        foot.Finish(page, Land);
                        if (section.HasOwnLast) LandFurniture();
                    }
                    OpenPage();
                    foot.Open(top, bottom);
                } while (!foot.TakeWaiting());
            }

            // A new page for something of that height, beneath header rows of the other: where the next is too low for it and the one after that is not, that one.
            void NewPageWith(double height, double titles = 0)
            {
                NewPage();
                for (int k = 0; k < 2 && (HasRoomAhead(titles + height) || HasRoomAhead(height)); k++) NewPage();
            }

            void OpenPage()
            {
                page = new PageRecord { Size = size, Section = section, Setup = setup, PageNumber = pages.Count + 1, Shown = new(++shown[^1], ctx.Format, pages.Count + 1), Run = ctx.Run, First = pages.Count == startsOn };
                pages.Add(page);
                ctx.PageNumber = page.Shown;
                var (furniture, bodyTop, bodyBottom, squeezed) = LayoutFurniture(section, setup, ctx, style, page.First, last: false, root);
                page.Free = (bodyTop, bodyBottom);
                if (ending is { } sooner && sooner.Page == page.PageNumber) bodyBottom = Math.Min(bodyBottom, sooner.Bottom);
                page.Furniture = furniture;
                page.Squeezed = squeezed;
                page.Top = top = bodyTop;
                page.Bottom = page.Floor = bottom = bodyBottom;
                y = top;
                ctx.ImageRoom = bottom - top;
                // A header and a footer are the same on every page of the section: a bookmark in one is on the first. Where the last page may
                // get others than it was opened with, those of a page count when the text goes on to the next.
                if (!section.HasOwnLast && (page.First || section.HasOwnPages)) LandFurniture();
            }

            void LandFurniture()
            {
                foreach (var (pieces, _, _) in page.Furniture) foreach (var f in pieces) foreach (var key in f.Anchors) landedOn.TryAdd(key, page.Shown);
            }

            // The room for the text that the next page has, and the one after it. Where pages have headers and footers of their own, one has more than another.
            (double Next, double AfterIt) RoomAhead()
            {
                var number = ctx.PageNumber;
                var room = (RoomOn(1), RoomOn(2));
                ctx.PageNumber = number;
                return room;

                double RoomOn(int ahead)
                {
                    ctx.PageNumber = number with { Shown = number.Shown + ahead, InFile = number.InFile + ahead };
                    var (_, from, to, _) = LayoutFurniture(section, setup, ctx, style, first: false, last: false, root);
                    return to - from;
                }
            }

            // The room that the next page has for lines that go on to it and end there: it is filled before it is known to be the last one, so the
            // lesser of the two. None where its header and footer as the last one are too tall for any page, as they would be on these lines.
            // Nothing of it is drawn, so they have no tags.
            double RoomOnNextAsLast()
            {
                var number = ctx.PageNumber;
                ctx.PageNumber = number with { Shown = number.Shown + 1, InFile = number.InFile + 1 };
                var (_, from, to, _) = LayoutFurniture(section, setup, ctx, style, first: false, last: false, root: null);
                var (_, itsTop, itsBottom, squeezed) = LayoutFurniture(section, setup, ctx, style, first: false, last: true, root: null);
                ctx.PageNumber = number;
                return squeezed is null ? Math.Min(to - from, itsBottom - itsTop) : 0;
            }

            // Whether this page is too low for something of that height, and one of the next two is not: it goes on to that one then.
            // The page that ends sooner for the footer of the last one is as high as it was.
            bool HasRoomAhead(double height) => section.HasOwnPages && height > bottom - top + 0.01 && page.Bottom >= page.Free.Bottom
                && RoomAhead() is var (next, afterIt) && height <= Math.Max(next, afterIt) + 0.01;

            // The most room that blocks which are to stay together can have: on this page, or on one of the next two where these have more.
            double RoomForGroup() => !section.HasOwnPages ? bottom - top
                : RoomAhead() is var (next, afterIt) ? Math.Max(y > top + 0.01 ? foot.Floor - y : page.Free.Bottom - page.Free.Top, Math.Max(next, afterIt)) : 0;

            // Gives the page the text ended on the header and the footer of a last page; the text moves with the header. False where there is no room
            // for both: the section is laid out again, and that page ends a little higher, so that the last lines go on to one more.
            // Where nothing can move, or there is no room on that page either, the footer has a page of its own. So this ends, after three layouts at most.
            bool EndSection()
            {
                while (true)
                {
                    var (furniture, itsTop, itsBottom, squeezed) = LayoutFurniture(section, setup, ctx, style, page.First, last: true, root);
                    double by = itsTop - top, end = double.NegativeInfinity;
                    foreach (var (f, _, at, _) in page.Items) if (f is not (GapFragment or FrameFragment)) end = Math.Max(end, at + f.Height - f.TrailingSpace);
                    // What runs over the bottom of any page does so here too, where this header and footer take no more room than the others.
                    if ((itsBottom < page.Free.Bottom - 0.01 || by > 0.01) && !foot.HasRoom(itsTop, itsBottom, end + by))
                    {
                        if (ending is null)
                        {
                            ending = (page.PageNumber, end + page.Bottom - foot.Floor - 0.05);
                            return false;
                        }
                        // Nothing could move: the text is laid out as it was at first.
                        if (ending is { Bottom: < double.PositiveInfinity } sooner && sooner.Page == page.PageNumber)
                        {
                            ending = (sooner.Page, double.PositiveInfinity);
                            return false;
                        }
                        NewPage();
                        continue;
                    }
                    // Lines of a long note that fill the page and have no room above this footer: the last of them go on to a page more. Not where the
                    // header and the footer are too tall for any page, and are on what stands there anyway, as the warning says.
                    if (squeezed is null && foot.GoOnPast(itsTop, itsBottom, RoomOnNextAsLast))
                    {
                        NewPage();
                        continue;
                    }
                    foot.Move(itsTop, itsBottom);
                    if (by != 0) for (int i = 0; i < page.Items.Count; i++) page.Items[i] = page.Items[i] with { Y = page.Items[i].Y + by };
                    (page.Last, page.Furniture, page.Free) = (true, furniture, (itsTop, itsBottom));
                    page.Squeezed = squeezed;
                    (page.Top, page.Bottom) = (itsTop, itsBottom);
                    LandFurniture();
                    return true;
                }
            }

            NewPage();
            var blocks = section.BlockList;
            bool keeps = blocks.Exists(static block => block is KeptBlocks);
            if (keeps) blocks = [.. blocks]; // a list of this pass, for TakeApart
            // Blocks laid out ahead of where the page is filled, with the page they were laid out on. A block is used
            // as it was laid out ahead when it comes to be placed on that page, so each is laid out once or twice.
            var ahead = new Dictionary<int, (int Page, List<Fragment> Fragments)>();
            // For tables that a heading is kept with: the height kept above their first rows (NextBlocksStart). For
            // images and codes without a width that a heading is kept with: the height kept above them, which they leave room for.
            Dictionary<int, double>? keptAbove = null;
            // Tables and boxes whose first row fits on a page, but not beneath the heading right above it: it is divided there (NextBlocksStart).
            HashSet<int>? dividedBeneath = null;
            // Whether each block, as it was laid out last, ends kept with the next. A block is laid out after the one before it.
            var endsKept = new bool[blocks.Count];
            // The blocks being placed are in a chain of kept text that is longer than a page (NextBlocksStart).
            bool inLongChain = false;

            List<Fragment> Layout(int b, bool keep)
            {
                if (ahead.Remove(b, out var known) && known.Page == pages.Count)
                {
                    if (keep) ahead[b] = known;
                    return known.Fragments;
                }
                if (blocks[b].MakesRoom) ctx.ImageAbove = keptAbove?.GetValueOrDefault(b) ?? 0;
                // A table, or text in columns, is laid out once for all its pages: its pictures have room on the one that has the least, and rows that are kept together on the one with the most.
                double most = bottom - top;
                if (section.HasOwnPages && blocks[b] is Table or SideBySide or ColumnsBlock && RoomAhead() is var (next, afterIt)) (ctx.ImageRoom, most) = (Math.Min(most, Math.Min(next, afterIt)), Math.Max(most, Math.Max(next, afterIt)));
                var fragments = LayoutEngine.LayoutBlock(blocks[b], contentWidth, ctx, style, root, b > 0 ? blocks[b - 1] : null);
                ctx.ImageRoom = bottom - top;
                ctx.ImageAbove = 0;
                if (blocks[b] is KeptBlocks && !LayoutEngine.KeepTogether(fragments, RoomForGroup() - (foot.InUse ? foot.Alone(foot.NotesOf(fragments, 0, fragments.Count - 1)) : 0)))
                {
                    TakeApart(b);
                    return Layout(b, keep);
                }
                LayoutEngine.NoteKept(blocks[b], fragments, ctx);
                if (b > 0 && endsKept[b - 1]) LayoutEngine.Carry(fragments, bottom - top);
                endsKept[b] = fragments.Count > 0 && fragments[^1].KeepWithNext;
                // A row taller than the room an empty page has for it, beneath its header rows, is divided in any
                // case: it starts where it is, as a long paragraph does, and what is kept with it needs only its start.
                // So is a row of a table inside a cell that is taller than the room of an empty page. Where the margins
                // leave no room nothing is divided, and rows joined by a cell stay as they are.
                MarkTall(fragments, divided: bottom - top > 0.01);
                if (blocks[b] is Table) MarkKept(fragments, inCell: false, most, keptAbove?.GetValueOrDefault(b) ?? 0);
                if (dividedBeneath?.Contains(b) == true) DivideFirstRow(fragments);
                if (keep) ahead[b] = (pages.Count, fragments);
                return fragments;
            }

            // Puts the blocks that were to stay together in the place of what keeps them: they are laid out as if nothing had been
            // asked. What was laid out ahead from there on has another place now, and is laid out again.
            void TakeApart(int b)
            {
                var apart = ((KeptBlocks)blocks[b]).Content.BlockList;
                blocks.RemoveAt(b);
                blocks.InsertRange(b, apart);
                if (endsKept.Length < blocks.Count) Array.Resize(ref endsKept, 2 * blocks.Count);
                foreach (int n in ahead.Keys.Where(n => n >= b).ToList()) ahead.Remove(n);
                foreach (int n in keptAbove?.Keys.Where(n => n >= b).ToList() ?? []) keptAbove!.Remove(n);
                dividedBeneath?.RemoveWhere(n => n >= b);
            }

            // The first row beneath the header rows, or, where that is not kept with the next, what the start of the pieces ends with.
            static RowFragment? FirstRow(List<Fragment> fragments)
            {
                if (fragments[Math.Max(0, fragments.FindIndex(static f => f.RepeatOnNewPage != null))] is RowFragment { AskedToKeep: true } asked) return asked;
                Fragment.LeadingKeepHeight(fragments, 0, out var end);
                return end as RowFragment;
            }

            // Lets the first row beneath the header rows be divided between pages though it fits on one. False where it is divided anyway, or cannot be.
            // It is then kept with no other row, as a row that is taller than a page is not.
            bool DivideFirstRow(List<Fragment> fragments)
            {
                if (bottom - top <= 0.01 || FirstRow(fragments) is not { CanSplit: true, SplitEagerly: false } row) return false;
                row.SplitEagerly = true;
                if (row.MinimumHeight < row.Height && row.LeastHeight == 0)
                {
                    row.KeepWithNext = false;
                    return true;
                }
                row.SplitEagerly = false;
                return false;
            }

            // Rows joined by a cell that spans them become one piece that is divided between pages: in the text of a
            // section where they are taller together than the room an empty page has for them beneath their header
            // rows, and in a cell that may be divided in any case, where they stay together as long as they fit.
            // Rows that fit on a page in the text of a section stay as they are, and stay together.
            // Around: what the rows and tables that the fragments are in take of the height of a page.
            void MarkTall(List<Fragment> fragments, bool inCell = false, bool divided = true, double around = 0)
            {
                List<Fragment>? joined = null;
                for (int i = 0; divided && i < fragments.Count; i++)
                {
                    if (fragments[i] is not RowFragment { JoinedToNext: true } first)
                    {
                        joined?.Add(fragments[i]);
                        continue;
                    }
                    int end = LastJoined(fragments, i);
                    double height = 0;
                    bool shrunk = false;
                    for (int k = i; k <= end; k++)
                    {
                        height += fragments[k].Height;
                        shrunk |= fragments[k].MadeSmaller;
                    }
                    // In a cell the header rows are not repeated, so there the rows have all of a page.
                    bool tall = height + CarriedRows.Beneath(fragments[end]) + (foot.InUse ? foot.Alone(foot.NotesOf(fragments, i, end), goesOn: true) : 0) > bottom - top - (inCell ? 0 : HeaderHeight(first)) + 0.01 || shrunk && height >= bottom - top - 0.01;
                    if (inCell || tall)
                    {
                        joined ??= fragments.GetRange(0, i);
                        joined.Add(Joined(fragments, i, end, tall));
                    }
                    else joined?.AddRange(fragments.GetRange(i, end - i + 1));
                    i = end;
                }
                if (joined != null)
                {
                    fragments.Clear();
                    fragments.AddRange(joined);
                }
                foreach (var f in fragments)
                {
                    if (f is SpanGroupFragment group) foreach (var row in group.Rows) Mark(row, inGroup: true);
                    else if (f is RowFragment row) Mark(row, inGroup: false);
                    else if (f is ColumnsFragment columns)
                    {
                        foreach (var part in columns.Parts)
                        {
                            MarkTall(part, inCell: true, divided);
                            MarkKept(part, inCell: true, room: bottom - top);
                        }
                        columns.Measure(section.HasOwnPages && RoomAhead() is var (next, afterIt) ? Math.Max(bottom - top, Math.Max(next, afterIt)) : bottom - top);
                    }
                }

                void Mark(RowFragment row, bool inGroup)
                {
                    if (row is { CanSplit: true, SplitEagerly: false } && (row.Height + CarriedRows.Beneath(row) + foot.Alone(foot.NotesOf(row), goesOn: true) > bottom - top - HeaderHeight(row) + 0.01 || PageTall(row))) row.SplitEagerly = true;
                    // A cell is divided with its row, or, where it spans rows of one piece, between two of them.
                    double inside = around + 2 * row.Padding + (inCell ? 0 : HeaderHeight(row) + CarriedRows.Beneath(row));
                    foreach (var c in row.Cells)
                    {
                        var content = (List<Fragment>)c.Content; // as it was laid out: nothing is divided yet
                        MarkTall(content, inCell: true, divided && (row.CanSplit || inGroup && c.RowSpan > 1), inside + 2 * c.Padding);
                        MarkKept(content, inCell: true, room: bottom - top - inside - 2 * c.Padding);
                    }
                }
            }

            // Decides which rows that were given KeepWithNext are kept with the next row. All of a run of them are where
            // they fit on a page together, beneath the header rows and what is kept above those. Of a longer run only the
            // first two rows and the last two are: the pages are filled, and neither a row that starts a group nor its total
            // is alone. Rows joined by a cell count as one row. A row taller than a page is divided in any case and ends a run
            // with its start: what is left of it is at the top of a page, so the next row is there too where it has room.
            // No run is longer than a page, which bounds what the page breaker looks through for each row of it.
            void MarkKept(List<Fragment> fragments, bool inCell, double room, double above = 0)
            {
                if (!fragments.Exists(static f => f is TableRowsFragment { AskedToKeep: true })) return;
                var links = new List<(int First, int Last)>(); // the rows of the run that are kept with the next, each with the rows it is joined to
                double needed = 0, taken = 0;                  // the height of the run up to its start of the last row; what its first page has above it
                for (int i = 0; i < fragments.Count; i++)
                {
                    if (fragments[i] is not TableRowsFragment first) continue;
                    int end = LastJoined(fragments, i);
                    var last = (TableRowsFragment)fragments[end];
                    bool begins = false; // whether the row starts a run, and the run the table
                    if (links.Count == 0)
                    {
                        // In a cell the header rows are above the first row alone, and are not repeated.
                        begins = i == 0 || fragments[i - 1] is not TableRowsFragment before || !ReferenceEquals(before.RepeatOnNewPage, first.RepeatOnNewPage);
                        taken = (inCell && !begins ? 0 : begins ? TitlesHeight(first) : HeaderHeight(first)) + (begins ? above : 0);
                        needed = taken;
                    }
                    double all = needed;
                    for (int k = i; k <= end; k++) all += (k == i && links.Count == 0 ? 0 : fragments[k].TopSpace) + fragments[k].Height;
                    // A row that is divided in any case. Its height has nothing to do with what is above the first run.
                    bool tall = last.AskedToKeep && (PageTall(last) || i == end && last.Height + CarriedRows.Beneath(last) > room - (inCell ? 0 : begins ? TitlesHeight(last) : HeaderHeight(last)) + 0.01);
                    if (last.AskedToKeep) last.KeepWithNext = !tall;
                    if (last.AskedToKeep && !tall)
                    {
                        needed = all;
                        links.Add((i, end));
                    }
                    else
                    {
                        if (links.Count > 0 && needed + fragments[i].TopSpace + Fragment.LeadingKeepHeight(fragments, i, out _) > room + 0.01) Divide();
                        links.Clear();
                    }
                    i = end;
                }

                void Divide()
                {
                    for (int k = 0; k < links.Count; k++) fragments[links[k].Last].KeepWithNext = links.Count > 2 && k == 0 || k == links.Count - 1;
                    foreach (int k in new[] { 0, links.Count - 1 })
                    {
                        if (fragments[links[k].Last].KeepWithNext && (k == 0 ? taken : inCell ? 0 : HeaderHeight(fragments[links[k].First])) + Fragment.LeadingKeepHeight(fragments, links[k].First, out _) > room + 0.01)
                            fragments[links[k].Last].KeepWithNext = false;
                    }
                }
            }

            // The last of the rows from index first on that cells spanning rows join to the one before.
            static int LastJoined(List<Fragment> fragments, int first)
            {
                int last = first;
                while (last + 1 < fragments.Count && fragments[last] is RowFragment { JoinedToNext: true }) last++;
                return last;
            }

            // The rows from index first to index last, joined by cells that span them, as one piece. Each row may then
            // be divided where it has no exact height; the piece keeps them together.
            static SpanGroupFragment Joined(List<Fragment> fragments, int first, int last, bool tall)
            {
                var rows = new List<RowFragment>(last - first + 1);
                for (int k = first; k <= last; k++)
                {
                    var row = (RowFragment)fragments[k];
                    row.CanSplit = row.ExactHeight is null;
                    rows.Add(row);
                }
                return new SpanGroupFragment(rows) { TopSpace = rows[0].TopSpace, RepeatOnNewPage = rows[0].RepeatOnNewPage, SplitEagerly = tall, KeepWithNext = rows[^1].KeepWithNext, AskedToKeep = rows[^1].AskedToKeep };
            }

            // The rows of a table share one list of header rows. It is added up once, as each header row asks for it.
            (List<Fragment>? Of, double Height) headers = default;
            double TitlesHeight(Fragment f)
            {
                if (f.RepeatOnNewPage is not { } rows) return 0;
                if (!ReferenceEquals(rows, headers.Of)) headers = (rows, rows.Sum(h => h.Height));
                return headers.Height;
            }

            // The height of all that is above the row on a page the table goes on to: with the brought forward row, where it has one.
            double HeaderHeight(Fragment f) => TitlesHeight(f) + (CarriedRows.Of(f)?.BroughtHeight ?? 0);

            // Whether the body of the page holds blank space and nothing else.
            static bool OnlySpace(PageRecord page)
            {
                if (page.Items.Count == 0) return false;
                for (int k = 0; k < page.Items.Count; k++)
                    if (page.Items[k].Fragment is not GapFragment) return false;
                return true;
            }

            // Whether the body of the page holds a text frame that shows something.
            static bool ShowsFrame(PageRecord page)
            {
                for (int k = 0; k < page.Items.Count; k++)
                    if (page.Items[k].Fragment is FrameFragment frame && (frame.Children.Count > 0 || frame.Background != null || frame.Border != null)) return true;
                return false;
            }

            // How much more a run of fragments needs to start than LeadingKeepHeight says, where the row it ends with
            // is as tall as it is by its least height and would not be divided in the room it has there: the room
            // beneath the run, with that of the row's own start. Such a row starts the next page instead, with the
            // rows above it that it is kept with, if it fits on a page beneath its header rows. A taller one starts
            // where it is.
            double MoreForLeastHeight(Fragment? last, double beneath) =>
                last is RowFragment { SplitEagerly: true, CanSplit: true, LeastHeight: > 0 } row && (row.Height + CarriedRows.Beneath(row) <= bottom - top - HeaderHeight(row) + 0.01 || HasRoomAhead(row.Height + CarriedRows.Beneath(row) + HeaderHeight(row)))
                    ? row.MoreToStart(beneath + row.MinimumHeight) : 0;

            // The same, and for a row with a cell that starts with a little blank space, where the first of the text beneath
            // that space has no room: the row would start with its other cells, or its header rows, alone.
            double MoreToStart(Fragment? last, double beneath)
            {
                // Where the run is counted to the end of its table, all of the row has room.
                if (CarriedRows.Of(last) is { } rows && rows.NeedsRest(last!)) return 0;
                double more = MoreForLeastHeight(last, beneath);
                if (more > 0 || last is not RowFragment row) return more;
                double room = bottom - top - HeaderHeight(row) - CarriedRows.Beneath(row), space = row.SpaceToStart(room / 4);
                return space > 0 && row.MinimumHeight + space <= room + 0.01 ? space : 0;
            }

            // Height the blocks after index b need in order to begin on the same page: the start of the next block,
            // and where all of that is kept with the block after it, the start of that one too, and so on, as far
            // as they fit on one page together. The last of the fragments that takes is the second value.
            // Above is the height of what these blocks are kept with, for the rows of a table (TableRow.KeepWithNext). Kept rows
            // that would fit on a page, but not beneath a heading that is kept with them, are divided there, so that the
            // heading is not alone.
            // Links says that one of these blocks is text that is kept with the block after it, as a second heading
            // is, and Long that such a chain is longer than a page.
            // What is carried counts only where something follows that it can be carried to. A chain that ends with
            // it (at a page break, at the end, before something that needs the page for itself) ends with the first
            // carried block, which then counts as it does when nothing keeps it: blank space moves no heading.
            // Notes are the footnotes of what the height is of.
            // Where one block of text is above a text of almost a page, and no page holds even its last lines (lastLines is their
            // height) with that text and the start of what follows, the chain ends with the start of that text: it is then
            // divided for its last lines (textOfHeading), as a longer text is.
            int textOfHeading = -1; // the block that starts beneath its heading, though it is kept with more than a page holds
            // NotesAbove are the footnotes of what these blocks are kept with.
            // AtEnd: of blocks that stay together and are all above, the height of the heading they end with; 0 where they end with something else.
            (double Height, Fragment? Last, bool Links, bool Long, List<LaidOutNote> Notes) NextBlocksStart(int b, double above, List<LaidOutNote> notesAbove, double lastLines, bool heading, double? atEnd = null)
            {
                var notes = new List<LaidOutNote>();
                double total = 0, room = bottom - top, beforeLastText = 0;
                Fragment? last = null;
                bool links = false, cut = false;
                (double Height, Fragment Last)? uncarried = null;
                int n = b + 1;
                double nearest = heading ? atEnd ?? above : 0; // the height of the headings right above the next block, with what is carried between them and it; 0 for none
                for (; n < blocks.Count; n++)
                {
                    var next = Layout(n, keep: true);
                    // Blocks that stay together and have no room on a page with the heading right above them are divided, so that it is not alone.
                    while (nearest > 0 && next.Count > 0 && blocks[n] is KeptBlocks
                        && nearest + next[0].TopSpace + Fragment.LeadingKeepHeight(next, 0, out _) + foot.Alone(foot.NotesOfKept(next, 0), goesOn: true) > RoomForGroup() + 0.01)
                    {
                        TakeApart(n);
                        next = Layout(n, keep: true);
                    }
                    if (next.Count == 0 || next[0].IsPageBreak) break;
                    bool carried = next[0].Carried;
                    if (carried && uncarried is null)
                    {
                        double least = next[0].MinimumHeight;
                        uncarried = (total + next[0].TopSpace + least - (least == next[0].Height ? next[0].TrailingSpace : 0), next[0]);
                    }
                    double start = next[0].TopSpace + Fragment.LeadingKeepHeight(next, 0, out var end);
                    // So is a row, or a row of boxes, that would leave the heading alone, or its footnotes to the page after it; not where even its
                    // start has no room with the heading and the notes of both.
                    // Of rows that are kept together only the first counts: where that has room the table is divided beneath it.
                    if (nearest > 0 && next.Count > 0 && !HasRoom([]) && FirstRow(next) is { } first)
                    {
                        var (whole, keptWithNext, before) = (start, first.KeepWithNext, end);
                        first.KeepWithNext = false;
                        start = next[0].TopSpace + Fragment.LeadingKeepHeight(next, 0, out end);
                        bool divides = !HasRoom([]) && DivideFirstRow(next);
                        if (divides) start = next[0].TopSpace + Fragment.LeadingKeepHeight(next, 0, out end);
                        if (divides && HasRoom([.. notesAbove, .. notes])) (dividedBeneath ??= []).Add(n);
                        else
                        {
                            if (divides) first.SplitEagerly = false;
                            (first.KeepWithNext, start, end) = (keptWithNext, whole, before);
                        }
                    }
                    bool HasRoom(List<LaidOutNote> others) => nearest + start + foot.Alone([.. others, .. foot.NotesOfKept(next, 0)], goesOn: true) <= RoomForGroup() + 0.01;
                    double reach = above + total + start;
                    if (reach > room && above + total < room && blocks[n] is Table && keptAbove?.ContainsKey(n) != true && dividedBeneath?.Contains(n) != true
                        && next.Exists(static f => f is TableRowsFragment { AskedToKeep: true }))
                    {
                        (keptAbove ??= new())[n] = above + total + next[0].TopSpace;
                        MarkKept(next, inCell: false, room, keptAbove[n]);
                        double divided = next[0].TopSpace + Fragment.LeadingKeepHeight(next, 0, out var dividedEnd);
                        if (above + total + divided <= room) (start, end) = (divided, dividedEnd);
                        else
                        {
                            keptAbove.Remove(n);
                            MarkKept(next, inCell: false, room);
                        }
                    }
                    // An image or a code without a width that could never be on a page with what is kept above it is made smaller,
                    // by a quarter at most, so that it can: the heading is not alone on the page before it. So is a chart that is then divided.
                    if (reach > room + 0.01 && blocks[n].MakesRoom && keptAbove?.ContainsKey(n) != true)
                    {
                        (keptAbove ??= new())[n] = above + total + next[0].TopSpace;
                        ahead.Remove(n);
                        var smaller = Layout(n, keep: true);
                        if (smaller[0].Height < next[0].Height - 0.001 || smaller[0].MinimumHeight < next[0].MinimumHeight - 0.001) (next, start) = (smaller, smaller[0].TopSpace + Fragment.LeadingKeepHeight(smaller, 0, out end));
                    }
                    bool text = !carried && end is null;
                    nearest = nearest > 0 && carried || text && next[^1].StartsHeading ? nearest + start : 0;
                    if (n > b + 1 && total + start > room + 0.01)
                    {
                        // More kept text than a page holds is a long chain. So is kept text that fits on a page, but
                        // not with the start of what follows it, where that start fits on a page with the last of the
                        // text. Anything else is what the chain ends before.
                        // Nor does it end before the text of a heading, which only blank space or a rule parts from it.
                        links |= heading && text;
                        cut = links && (end is null || total - beforeLastText + start <= room + 0.01);
                        break;
                    }
                    if (text) beforeLastText = total;
                    // Of the text of a heading its last lines are enough: it is divided for them, so it starts beneath the heading.
                    if (text && heading && !next[^1].StartsHeading) beforeLastText += start - Fragment.StartOfKept(next, 0, next.Count - 1);
                    if (n == b + 2 && end != null && !heading && !(b > 0 && endsKept[b - 1]) && lastLines + total + start > room + 0.01
                        && Layout(b + 1, keep: true) is [BorderedParagraphFragment { StartsHeading: false } only] && only.Height > room * 0.75)
                    {
                        textOfHeading = b + 1;
                        (total, last, notes) = (only.TopSpace + only.MinimumHeight, only, foot.NotesOf(Layout(b + 1, keep: true), 0, 0, start: true));
                        break;
                    }
                    total += start;
                    notes.AddRange(foot.NotesOfKept(next, 0));
                    last = end;
                    if (!carried) uncarried = null;
                    links |= text;
                    if (end != null) break;
                }
                if (uncarried is { } alone && !cut) return (alone.Height, alone.Last, links, links && above + alone.Height > room + 0.01, notes); // what is carried has none
                return (total, last, links, links && (cut || above + total > room + 0.01), notes);
            }

            // Height that a heading in such a long chain needs beneath it, to be on the page where what it is above starts: that
            // of the headings and the carried blocks between the two, and that start. The second value is the block that starts
            // there, where it is text that is itself kept with the next, or else -1. Null where nothing follows, or a page
            // has no room for all of that. Headings beneath one another that have no page together with what they
            // are above fill their pages: only the last of them stays with it (apart). Of text that is divided two lines are enough.
            (double Height, int Text, List<LaidOutNote> Notes)? StartBeneath(int b, double above, ref bool apart, bool divided = false)
            {
                var notes = new List<LaidOutNote>();
                double total = 0, room = bottom - top;
                for (int n = b + 1; n < blocks.Count; n++)
                {
                    var next = Layout(n, keep: true);
                    if (next.Count == 0 || next[0].IsPageBreak) return null;
                    double start = next[0].TopSpace + Fragment.LeadingKeepHeight(next, 0, out var end);
                    bool another = end is null && next[^1].StartsHeading, text = end is null && !another && !next[^1].Carried;
                    if (another && apart) return null;
                    int to = divided ? Math.Min(1, next.Count - 1) : next.Count - 1;
                    if (text) start = next[0].TopSpace + Fragment.StartOfKept(next, 0, to);
                    if (above + total + start > room + 0.01)
                    {
                        apart = true;
                        return null;
                    }
                    notes.AddRange(text ? foot.NotesOf(next, 0, to, start: true) : foot.NotesOfKept(next, 0));
                    if (text || end != null) return (total + start, text ? n : -1, notes);
                    total += start;
                }
                return null;
            }

            // A new page for the fragment, which needs that height to start, with the header rows it repeats. Lines of
            // notes that wait get a page before it where it leaves them no room. Above a row that may be divided the header rows are
            // repeated where they leave room for its start: otherwise the row starts the page without them. Above rows
            // joined by a cell they are repeated where anything of the rows can be shown beneath them, and, as above a
            // row of its own, where the first row has an exact height and runs over the page without them too.
            // Not so where a cell that was divided goes on in that row: its lines would run over the page with it.
            // They are repeated too where no part of the rows fits on a page, as with a least height that is more than
            // the page, and all that is shown of what is placed fits beneath them.
            Fragment? openedFor = null;
            void NewPageFor(Fragment f, double needed)
            {
                var (ending, end, floor) = (page, page.Items.Count, foot.Floor);
                carriedRoom = 0;
                NewPageWith(needed, TitlesHeight(f));
                openedFor = f;
                var brought = CarryOver(f, needed, ending, end, floor);
                bool repeats = f.RepeatOnNewPage != null && (brought.Carries || HeadersLeaveRoom(f));
                if (foot.PutsOff(f, y + (repeats ? TitlesHeight(f) : 0) + (brought.Row?.Height ?? 0) + needed)) NewPageWith(needed, TitlesHeight(f));
                if (!repeats) return;
                var headers = f.RepeatOnNewPage!;
                foreach (var h in headers)
                {
                    MakeRoomFor(h);
                    Place(h, "");
                }
                if (brought.Row is { } row)
                {
                    MakeRoomFor(row);
                    Place(row, "");
                }
                if (brought.Carries) (CarriedRows.Of(f)!.Page, CarriedRows.Of(f)!.End) = (page, y);
                // Their footnotes are repeated with them, where they leave room for the start of what is beneath the rows.
                if (foot.NotesOf(headers, 0, headers.Count - 1) is { Count: > 0 } repeated && foot.Fits(y + needed, [.. repeated, .. foot.NotesOf(f, start: true)]))
                    foot.Add(repeated, y, page.PageNumber, repeated: true);
            }

            // Puts the carried forward row beneath the last row on the page that has ended, before the piece at that place of its items, and returns the
            // brought forward row with the same values for the new page. Neither where one of them has no room: a reader looks for the other then.
            (bool Carries, RowFragment? Row) CarryOver(Fragment f, double needed, PageRecord ending, int at, double floor)
            {
                if (CarriedRows.Of(f) is not { } rows || rows.Page != ending) return default;
                var (forward, brought) = rows.Now();
                double room = bottom - top - TitlesHeight(f) - (brought?.Height ?? 0), beneath = room - rows.ForwardHeight;
                rows.Page = null;
                if (rows.End + (forward?.Height ?? 0) > floor + 0.01 || rows.Rest(f) > room + 0.01 && (needed > room + 0.01 || !HasRoomIn(f, beneath)))
                {
                    ending.WithoutCarried ??= rows.Table;
                    return default;
                }
                if (forward != null)
                {
                    ending.Items.Insert(at, (forward, left, rows.End, ""));
                    if (ctx.NumbersInCells) foreach (var key in forward.Anchors) if (key is PageNumberPlace) LandOn(key, ending);
                }
                return (true, brought);
            }

            // Whether the header rows of a fragment are repeated above it on a new page, as said above.
            bool HeadersLeaveRoom(Fragment f)
            {
                double room = bottom - top, beneath = room - TitlesHeight(f);
                if (f is SpanGroupFragment group)
                    return group.StartsIn(beneath) || group.StartsWithExactRowTallerThan(room) || (!group.StartsIn(room) && group.PlacedIn(beneath).Reach(beneath) <= beneath + 0.01);
                return f is not RowFragment { CanSplit: true } || HasRoomIn(f, beneath);
            }

            // Whether the start of a row, with something that it shows, has room there, or all of a row that is not divided.
            static bool HasRoomIn(Fragment f, double beneath)
            {
                if (f is SpanGroupFragment group) return group.StartsIn(beneath);
                if (f is not RowFragment { CanSplit: true } row) return f.Height <= beneath + 0.01;
                if (row.MinimumHeight > beneath + 0.01) return false;
                // That height counts no space at the start of a cell, and the space may leave no room for what
                // follows it. So a row that is divided there is divided to see where what it shows ends.
                return row.Height <= beneath + 0.01 || RowFragment.Reach(row.SplitDroppingSpace(beneath)?.Head ?? row, beneath) <= beneath + 0.01;
            }

            // Whether the fragment is rows joined by a cell, taller than a page, of which something can be shown right
            // beneath their header rows, where these stand on the page already. The rows start there then, so that
            // the header rows are not alone on the page.
            bool StartsBeneathHeader(List<Fragment> fragments, int i) =>
                i > 0 && fragments[i] is SpanGroupFragment { SplitEagerly: true, RepeatOnNewPage: { Count: > 0 } heads } group
                && ReferenceEquals(fragments[i - 1], heads[^1]) && group.StartsIn(foot.Floor - y);

            // Whether a row of an exact height is taller than the room that its header rows leave it on any page. It runs
            // over the bottom beneath them then, wherever they are. Header rows that leave no room at all are another matter.
            bool NeverFitsBeneathHeader(Fragment f) => f is RowFragment { ExactHeight: not null, CanSplit: false } && TitlesHeight(f) is > 0 and var above && above < bottom - top && above + f.Height > bottom - top + 0.01 && !HasRoomAhead(above + f.Height);

            // Whether such a row comes first beneath its header rows, and these start the page. Another page would have
            // them in the same place: the row is placed here, so that they are not alone on this one. So is a header row
            // that would go on to the next page with the row, without the header rows above it, where the row is no lower
            // than these: the pages after it have as much room for the rest of the table then as that page would have.
            bool SameOnNextPage(List<Fragment> fragments, int i)
            {
                if (i == 0) return false;
                if (NeverFitsBeneathHeader(fragments[i]))
                    return ReferenceEquals(fragments[i - 1], fragments[i].RepeatOnNewPage![^1]) && y <= top + TitlesHeight(fragments[i]) + 0.01;
                if (fragments[i] is not RowFragment { RepeatOnNewPage: null }) return false;
                double above = 0;
                for (int k = 0; k < i; k++) if ((above += fragments[k].Height) > bottom - top) return false;
                return y <= top + above + 0.01 && RowBeneathHeader(fragments) is var row && row > i && above <= fragments[row].Height + 0.01;
            }

            // Whether the fragments start with header rows above such a row, and these start a page. They do not where
            // the last of them fit on a page with the row and the others beneath what this page holds: the header rows are
            // divided there, and no page is added for them.
            bool HeaderStartsPage(List<Fragment> fragments)
            {
                int row = RowBeneathHeader(fragments);
                double above = 0;
                for (int k = 1; k < row; k++)
                {
                    above += fragments[k - 1].Height;
                    if (Fragment.LeadingKeepHeight(fragments, k, out _) <= bottom - top + 0.01)
                        return above <= fragments[row].Height + 0.01 && y + fragments[0].TopSpace + above > foot.Floor + 0.01;
                }
                return row > 0;
            }

            // The place of the first row beneath the header rows that the fragments start with, where it is such a row; else -1.
            int RowBeneathHeader(List<Fragment> fragments)
            {
                int row = fragments.FindIndex(static f => f.RepeatOnNewPage != null);
                return row > 0 && row == fragments[row].RepeatOnNewPage!.Count && NeverFitsBeneathHeader(fragments[row]) ? row : -1;
            }

            // The height of the heading that pieces end with, and of what is carried beneath it; 0 where they end with something else.
            static double HeadingAtEnd(List<Fragment> fragments)
            {
                double height = 0;
                for (int k = fragments.Count - 1; k >= 0 && (fragments[k].Carried || fragments[k].StartsHeading); k--)
                {
                    height += fragments[k].Height;
                    if (fragments[k].StartsHeading) return height;
                    height += fragments[k].TopSpace;
                }
                return 0;
            }

            bool headingsApart = false;
            bool partsForNotes = false; // the blocks being placed are kept together, and have room on a page but not with their notes
            bool notesGoOn = false; // the notes of the fragment placed last, or of what it is kept with, have no room on its page
            for (int b = 0; b < blocks.Count; b++)
            {
                var fragments = Layout(b, keep: false);
                if (ctx.Placed != null) placing = blocks[b] is KeptBlocks ? null : new PlacedBlock(blocks[b]); // of kept blocks each has its own already
                if (fragments.Count > 0 && !fragments[^1].StartsHeading && !fragments[^1].Carried) headingsApart = false;
                (double Height, Fragment? Last, bool Links, bool Long, List<LaidOutNote> Notes)? nextStart = null;
                bool laidOutAgain = false, placedAny = false, wentOn = false, parted = false;
                // Rows that were given KeepWithNext, and blocks that stay together, and fill a page to the last point fit on it, whatever adding up makes of them.
                List<LaidOutNote> NotesOfRest(int i) => foot.InUse ? foot.NotesOf(fragments, i, fragments.FindLastIndex(static f => f is TableRowsFragment)) : foot.None;
                double slack = keeps || fragments.Exists(static f => f is TableRowsFragment { AskedToKeep: true }) ? 0.01 : 0;
                for (int i = 0; i < fragments.Count; i++)
                {
                    var f = fragments[i];
                    if (f is RoomFragment room)
                    {
                        if (blocks.FindIndex(b + 1, static block => block is not PageBreak { UnlessRoomFor: not null }) >= 0 && y + room.MinimumHeight > foot.Floor + 0.01 && (y > top + 0.01 || ShowsFrame(page))) NewPage();
                        continue;
                    }
                    bool together = blocks[b] is KeptBlocks; // it fits on a page: of what does not, the blocks are in its place
                    var carried = CarriedRows.Of(f);
                    carriedRoom = 0;
                    if (f.IsPageBreak)
                    {
                        // A text frame takes no room in the text, but a page that shows one is not empty.
                        if (y > top + 0.01 || ShowsFrame(page))
                        {
                            NewPage();
                            // A paragraph that starts a page shows the number of that page, not of the one it left.
                            if (i == 0 && !laidOutAgain && blocks[b] is Paragraph or KeptBlocks)
                            {
                                laidOutAgain = true;
                                fragments = Layout(b, keep: false);
                            }
                        }
                        continue;
                    }
                    // Blank space beneath content that ran over the bottom of the page ends there.
                    if (f is GapFragment && y > foot.Floor + 0.01) continue;
                    bool atTop = y <= top + 0.01;
                    double lead = atTop ? 0 : f.TopSpace;
                    double own = lead + f.Height - f.TrailingSpace;
                    // Room needed to start here: this fragment plus whatever it must stay with. What is carried needs
                    // its own room alone: it stays beneath what it follows.
                    Fragment? last = f;
                    double run = f.Carried ? f.Height - f.TrailingSpace : Fragment.LeadingKeepHeight(fragments, i, out last);
                    bool keepsWithNextBlock = last is null && b + 1 < blocks.Count;
                    // Blocks that stay together and end with space kept with the next, as the space under a heading is, where nothing comes next: it ends at the
                    // foot of the page, as LayoutEngine.KeepTogether counts it.
                    if (together && last is null && !keepsWithNextBlock) run -= fragments[^1].TrailingSpace;
                    // A chain of kept text that is longer than a page can be on no page together, however much of it
                    // was looked at: keeping gives up for each of its blocks but the last of the text, which stays
                    // with what follows the chain. So the chain fills its pages.
                    bool inLong = false;
                    // But a heading stays with the start of its text, which is then divided, or parts from what follows it.
                    (double Height, int Text, List<LaidOutNote> Notes)? text = null;
                    if (keepsWithNextBlock)
                    {
                        nextStart ??= NextBlocksStart(b, run, foot.NotesOfKept(fragments, i), fragments[^1].MinimumHeight, f.StartsHeading, together ? HeadingAtEnd(fragments) : null);
                        run += nextStart.Value.Height;
                        last = nextStart.Value.Last;
                        inLong = nextStart.Value.Long || inLongChain && nextStart.Value.Links;
                        // A heading at the end of blocks that stay together stays with what follows them only where a page has room for all of that,
                        // and for what a row needs beyond its least height to start.
                        if (together && (inLong || run + MoreToStart(last, RoomForGroup() - run) + foot.Alone([.. foot.NotesOfKept(fragments, i), .. nextStart.Value.Notes]) > RoomForGroup() + 0.01))
                        {
                            // Beneath space alone the heading would be alone too: it goes with what follows, and the space stays.
                            if (i == 0 && !placedAny && HeadingLeavesSpace())
                            {
                                TakeApart(b);
                                parted = true;
                                break;
                            }
                            fragments[^1].KeepWithNext = endsKept[b] = false;
                            i--;
                            continue;
                        }
                        // Whether these are headings beneath space that has room here, on a page that holds more than space and no heading right above them, and a
                        // page has room for all the headings and the start of what follows, with the notes of both. Otherwise they stay as they are: nothing is
                        // gained, a page is empty, or the heading above is alone.
                        bool HeadingLeavesSpace()
                        {
                            int first = fragments.FindIndex(static f => f is not GapFragment);
                            if (first <= 0 || HeadingAtEnd(fragments) == 0 || !fragments.TrueForAll(static f => f is GapFragment || f.StartsHeading || f.Carried)) return false;
                            double space = lead, headings = 0;
                            for (int k = 0; k < first; k++) space += (k == 0 ? 0 : fragments[k].TopSpace) + fragments[k].Height;
                            for (int k = first; k < fragments.Count; k++) headings += (k == first ? 0 : fragments[k].TopSpace) + fragments[k].Height;
                            if (atTop || OnlySpace(page) || b > 0 && endsKept[b - 1] || y + space > foot.Floor + 0.01) return false;
                            var follows = NextBlocksStart(b, headings, foot.NotesOfKept(fragments, first), fragments[^1].MinimumHeight, heading: true, HeadingAtEnd(fragments));
                            double all = headings + follows.Height;
                            return !follows.Long && all + MoreToStart(follows.Last, RoomForGroup() - all) + foot.Alone([.. foot.NotesOfKept(fragments, first), .. follows.Notes]) <= RoomForGroup() + 0.01;
                        }
                        inLongChain |= inLong;
                        if (inLong && f.StartsHeading) text = StartBeneath(b, f.Height, ref headingsApart);
                        // Where the chain ends beneath the heading, all that is left of it stays together as a short one does.
                        if (text is { Text: -1 }) (inLong, text) = (false, null);
                        if (text != null) textOfHeading = text.Value.Text;
                    }
                    double beneathRun = foot.Floor - y - lead - run, more = MoreToStart(last, beneathRun);
                    bool movesForLeastHeight = more > 0 && MoreForLeastHeight(last, beneathRun) > 0;
                    run += more;
                    // A heading also stays with the start of its text where the chain is too long only with that room for the row at its end.
                    if (more > 0 && !inLong && keepsWithNextBlock && f.StartsHeading && run > bottom - top + slack
                        && StartBeneath(b, f.Height, ref headingsApart) is { Text: >= 0 } beneath)
                    {
                        text = beneath;
                        textOfHeading = beneath.Text;
                        inLong = inLongChain = true;
                    }
                    double needed = lead + run;
                    // What it must stay with can never be on one page with it, though the space above it is dropped
                    // at the top of a page: give up keeping them together.
                    // A fragment that can be divided then needs room only to start, as it does without keeping.
                    bool divisible = f.MinimumHeight < f.Height;
                    bool gaveUp = !together && (inLong || b == textOfHeading && i == 0 || run > bottom - top + slack && !HasRoomAhead(run) || PageTall(f));
                    var notes = foot.NotesOfKept(fragments, i);
                    if (keepsWithNextBlock && foot.InUse) notes = [.. notes, .. nextStart!.Value.Notes];
                    // Blocks that stay together and fill a page that was to end sooner for the footer of the last one: it does not end sooner then.
                    if (atTop && !placedAny && page.Bottom < page.Free.Bottom && (together || keepsWithNextBlock && blocks[b + 1] is KeptBlocks)
                        && run + foot.Alone(notes, goesOn: true) is var inAll && inAll > bottom - top + 0.01 && inAll <= page.Free.Bottom - page.Free.Top + 0.01)
                    {
                        foot.Move(top, page.Bottom = bottom = page.Free.Bottom);
                        ctx.ImageRoom = bottom - top;
                        ahead.Clear();
                        nextStart = null;
                        fragments = Layout(b, keep: false);
                        i = -1;
                        continue;
                    }
                    // The same where what is kept together has no room on a page with its footnotes. It fills the pages then, from
                    // its first block on, and its last two lines or rows stay with what follows them. A heading stays with the
                    // start of its text.
                    double roomOfPage = bottom - top - HeaderHeight(f);
                    partsForNotes &= !together && (i > 0 ? fragments[i - 1].KeepWithNext : b > 0 && endsKept[b - 1]);
                    bool tooTall = !together && notes.Count > 0 && f.KeepWithNext && run + foot.Alone(notes, goesOn: true) is var all && all > roomOfPage + 0.01 && !HasRoomAhead(all + HeaderHeight(f));
                    if (tooTall || partsForNotes)
                    {
                        if (f.StartsHeading && keepsWithNextBlock && StartBeneath(b, f.Height, ref headingsApart, divided: true) is { Text: >= 0 } start) (text, textOfHeading) = (start, start.Text);
                        partsForNotes = text != null || !f.StartsHeading;
                        gaveUp |= partsForNotes && (tooTall || f.StartsHeading || i + 2 < fragments.Count && fragments[i + 1].KeepWithNext
                            || keepsWithNextBlock && (nextStart!.Value.Links || divisible && i == fragments.Count - 1));
                    }
                    // Rows joined by a cell that spans them, which fit on a page but are kept with more than a page
                    // holds, would be placed one by one from here and part from their cell or run over the bottom.
                    // Where they do not fit beneath what the page holds they become one piece, which moves to the
                    // next page whole.
                    if (gaveUp && bottom - top > 0.01 && f is RowFragment { JoinedToNext: true } && (i == 0 || fragments[i - 1] is not RowFragment { JoinedToNext: true }))
                    {
                        int lastRow = LastJoined(fragments, i);
                        double height = lead + CarriedRows.Beneath(fragments[lastRow]);
                        for (int k = i; k <= lastRow; k++) height += fragments[k].Height;
                        if (!foot.Fits(y + height, foot.NotesOf(fragments, i, lastRow)))
                        {
                            var group = Joined(fragments, i, lastRow, tall: false);
                            fragments.RemoveRange(i, lastRow - i + 1);
                            fragments.Insert(i, group);
                            i--;
                            continue;
                        }
                    }
                    if (gaveUp) needed = text != null ? lead + f.Height + text.Value.Height : carried != null ? lead + carried.Start(f, f.MinimumHeight) : divisible ? lead + f.MinimumHeight : own;
                    if (gaveUp && foot.InUse) notes = text != null ? [.. foot.NotesOf(f), .. text.Value.Notes] : carried?.NeedsRest(f) == true ? NotesOfRest(i) : foot.NotesOf(f, start: true);
                    // Not where a heading is kept with the table: it would be alone then.
                    if (gaveUp && i == 0 && !atTop && (b == 0 || !endsKept[b - 1]) && HeaderStartsPage(fragments)) needed = double.PositiveInfinity;

                    // The notes have to be on this page too. Where no page has room for all of them, the last starts here and goes on on
                    // the next page. What is kept with the fragment before stays with it, and its notes wait where they must.
                    bool stays = notesGoOn && (i > 0 ? fragments[i - 1].KeepWithNext : b > 0 && endsKept[b - 1]);
                    bool moves = !foot.Fits(y + needed, notes) && !(stays && foot.Fits(y + needed, foot.None))
                        && !(needed - lead + foot.Alone(notes) > roomOfPage + 0.01 && foot.Fits(y + needed, notes, goesOn: true))
                        || foot.PutsOff(f, y + needed);

                    double withNotes = needed - lead + (notes.Count > 0 ? foot.Alone(notes, goesOn: true) : 0);

                    // Space that would be alone on its page is dropped there when what does not fit beneath it is
                    // taller than a page with the space above it, or counts as that, or is a row that could start
                    // beneath the space but for its least height: that starts the page instead. Anything else that
                    // fits on a page still moves to the next one and leaves the space behind, and so does a page break. Not so blocks
                    // that stay together, or a row that holds such: without that they would start beneath the space.
                    if (!atTop && moves && OnlySpace(page) && (lead + run > bottom - top || movesForLeastHeight || PageTall(f) || together || keepsWithNextBlock && blocks[b + 1] is KeptBlocks
                        || last != null && LayoutEngine.PiecesOf(last).Any(static piece => piece is TableRow { HoldsKeptBlocks: true })))
                    {
                        page.Items.Clear();
                        y = top;
                        atTop = true;
                    }
                    if (!atTop && moves && StartsBeneathHeader(fragments, i)) openedFor = f;
                    else if (!atTop && moves && SameOnNextPage(fragments, i))
                    {
                        openedFor = f;
                        atTop = true;
                    }
                    else if (atTop ? HasRoomAhead(withNotes) : moves)
                    {
                        // Page-number fields inside the block must reflect the page it actually lands on.
                        if (!placedAny && (atTop ? !wentOn : !laidOutAgain))
                        {
                            NewPageWith(withNotes);
                            wentOn |= atTop;
                            laidOutAgain = true;
                            int count = blocks.Count;
                            fragments = Layout(b, keep: false);
                            if (blocks.Count != count) nextStart = null; // it was taken apart, as its page numbers are wider here
                            i = -1;
                            continue;
                        }
                        NewPageFor(f, needed - lead);
                        atTop = true;
                    }
                    // Lines of notes that waited for this page keep it to themselves where what would start it leaves them no room.
                    // None wait for the page after it. So too above an exact row that runs over the bottom beneath its header rows.
                    else if (atTop && (foot.PutsOff(f, y + needed) || i == 0 && foot.PutsOff(f, double.PositiveInfinity) && RowBeneathHeader(fragments) > 0))
                    {
                        NewPage();
                        if (!placedAny && (i == 0 || together)) fragments = Layout(b, keep: false);
                        i--;
                        continue;
                    }
                    if (atTop) needed -= lead;
                    runEnd = y + needed;
                    // The space under a heading inside blocks that stay together is looked at alone, without the notes of what follows: they go on as before it.
                    if (!(together && f.Carried && notesGoOn)) notesGoOn = notes.Count > 0 && !foot.Fits(runEnd, notes);
                    if (!atTop) y += f.TopSpace;
                    // Room for the carried forward row, unless all that is left of the table fits here, or the row could not start above it.
                    if (carried != null && !(y + carried.Rest(f) <= foot.Floor + 0.01 && foot.Fits(y + carried.Rest(f), NotesOfRest(i), goesOn: true))
                        && y + f.MinimumHeight + carried.ForwardHeight <= foot.Floor + 0.01) carriedRoom = carried.ForwardHeight;
                    bool fits = y + f.Height - f.TrailingSpace + carriedRoom <= foot.Floor + 0.01;
                    // A fragment that fits, but not with its notes, is divided so that the notes of the first part have room. Not where
                    // it is one to be placed whole, or its last note is longer than any page has room for: that goes on on the next page.
                    var its = fits ? foot.NotesOf(f) : foot.None;
                    if (fits && its.Count > 0 && !foot.Fits(y + f.Height - f.TrailingSpace + carriedRoom, its))
                        fits = (!f.SplitEagerly || foot.Alone([its[^1]]) > bottom - top) && foot.Fits(y + f.Height - f.TrailingSpace + carriedRoom, its, goesOn: true);
                    // It starts here but does not fit entirely: continue it on the next page. That happens
                    // for rows that may break anywhere, and for anything taller than a whole page.
                    bool continues = !fits && (atTop || f.SplitEagerly);
                    // It fits here, but the block it must stay with cannot start beneath it, and the two are
                    // too tall for one page: its last part goes over to that block, if they fit there together.
                    bool endGoesOver = fits && gaveUp && divisible && keepsWithNextBlock && i == fragments.Count - 1
                        && nextStart!.Value is { Height: > 0 } next && !foot.Fits(y + f.Height + next.Height + MoreToStart(next.Last, foot.Floor - y - f.Height - next.Height), [.. its, .. next.Notes]);
                    // On a page whose margins leave no room for content nothing is divided: it is
                    // placed as it is, and the page count does not grow with the number of its lines. But text in
                    // columns is all one piece here, and goes on as its lines would without columns.
                    // A row placed where it may run over the bottom of the page (at the top, or beneath the header rows
                    // it repeats) is divided so that a piece of a cell with no room beneath the space above it drops
                    // that space and is divided instead. That division differs from the other only where the row
                    // would run over the bottom with a line wholly beneath it, so the row is divided once.
                    bool placedHere = continues && (atTop || ReferenceEquals(openedFor, f));
                    (Fragment Head, Fragment? Tail)? Divided(double room) => placedHere && f is TableRowsFragment spaced ? spaced.SplitDroppingSpace(room) : f.Split(room);
                    (f as ColumnsFragment)?.FillAll();
                    var part = (continues || endGoesOver) && (bottom - top > 0.01 || f is ColumnsFragment) ? Divided(foot.Floor - y - carriedRoom) : null;
                    if (continues && foot.InUse && bottom - top > 0.01) part = AboveItsNotes(part);

                    // The part that has room with its notes, as large as a search finds it; or else with the start of the last of them.
                    (Fragment Head, Fragment? Tail)? AboveItsNotes((Fragment Head, Fragment? Tail)? whole)
                    {
                        double end = f.Height - f.TrailingSpace + carriedRoom;
                        // A row that is whole only as its picture fills the page has no room for its notes. It is divided for them.
                        bool fills = whole is null && f is RowFragment { CanSplit: true } && PageTall(f) && foot.NotesOf(f).Count > 0;
                        if (whole is null && !fills && y + end > foot.Floor + 0.01) return null;
                        bool Fits(Fragment head, bool goesOn) => foot.Fits(y + head.Height - head.TrailingSpace + carriedRoom, foot.NotesOf(head), goesOn);
                        if (Fits(whole?.Head ?? f, goesOn: false)) return whole;
                        var columns = f as ColumnsFragment;
                        (Fragment Head, Fragment? Tail)? blank = null;
                        for (int goesOn = 0; goesOn < 2 || columns?.FillLess(part: atTop || blank is null) == true && (goesOn = 0) == 0; goesOn++)
                        {
                            (Fragment Head, Fragment? Tail)? best = null;
                            double from = 0, to = Math.Min(foot.Floor - y, end) - carriedRoom, room = Math.Min(f.MinimumHeight, to);
                            for (int k = 0; k < 10; k++, room = (from + to) / 2)
                            {
                                var one = Divided(room);
                                if (one is { } parts ? !Fits(parts.Head, goesOn > 0) : fills) to = room;
                                else
                                {
                                    from = room;
                                    // A part that shows nothing, as the space at the top of a cell, would be alone on the page.
                                    if (one is { } shown && RowFragment.Reach(shown.Head, room) > 0) best = one;
                                    else blank ??= one;
                                }
                            }
                            if (best != null) return best;
                        }
                        // Beneath other text columns that start with space can go on the next page, without the space.
                        return columns != null && !atTop && blank != null ? blank : whole;
                    }
                    // Where the page has room for less than one line, a paragraph goes on a line to a page, kept
                    // or not, as its lines would one by one, and never runs whole over the bottom.
                    if (part is null && continues && atTop && f is BorderedParagraphFragment lines) part = lines.FirstLine();
                    // A first part that does not fit beneath what the page holds, a piece that cannot be divided,
                    // starts the next page instead: only there, beneath the header rows it repeats, is it placed
                    // though it runs over the bottom.
                    if (part is { } over && y + over.Head.Height - over.Head.TrailingSpace + carriedRoom > foot.Floor + 0.01
                        && (!atTop && !ReferenceEquals(openedFor, f) || !wentOn && HasRoomAhead(y - top + over.Head.Height - over.Head.TrailingSpace)))
                    {
                        wentOn |= atTop || ReferenceEquals(openedFor, f);
                        NewPageFor(f, over.Head.Height - over.Head.TrailingSpace + carriedRoom);
                        i--;
                        continue;
                    }
                    // Joined rows of which nothing can be placed here, as what is left of them starts with space that the page
                    // has no room for, start the next page too, and do not run whole over the bottom beneath what the page holds.
                    if (part is null && continues && !atTop && !ReferenceEquals(openedFor, f) && f is SpanGroupFragment rows && y + rows.Reach(foot.Floor - y) > foot.Floor + 0.01)
                    {
                        NewPageFor(f, f.MinimumHeight);
                        i--;
                        continue;
                    }
                    if (part is not null && !continues && !(part.Value.Tail is { } end && end.Height + nextStart!.Value.Height + MoreToStart(nextStart.Value.Last, bottom - top - end.Height - nextStart.Value.Height) <= bottom - top + 0.01)) part = null;
                    // Notes that waited for this page stay on it here too: what is placed may be higher than what it needed to start.
                    var placed = part?.Head ?? f;
                    if (foot.PutsOff(placed, y + placed.Height - placed.TrailingSpace + carriedRoom))
                    {
                        NewPageFor(f, placed.Height - placed.TrailingSpace + carriedRoom);
                        i--;
                        continue;
                    }
                    if (part is { } piece)
                    {
                        MakeRoomFor(piece.Head);
                        runEnd = 0;
                        if (piece.Head is SpanGroupFragment started) started.NoteRoom(Math.Max(0, foot.Floor - y));
                        else if (piece.Head is RowFragment begun && y + begun.Height > foot.Floor + 0.01) SpanGroupFragment.NoteRoomInside(begun, foot.Floor - y);
                        Place(piece.Head);
                        carried?.Placed(piece.Head, page, y);
                        (placedAny, wentOn) = (true, false);
                        // The page ends with the first part; space dropped at its foot goes no further.
                        y = Math.Max(y, bottom);
                        if (piece.Tail is null) continue;
                        fragments[i] = piece.Tail;
                        i--;
                        continue;
                    }
                    // A row with an exact height is placed whole where it does not fit either: at the top of a
                    // page, beneath the header rows that are repeated there. The warnings say so.
                    if (foot.InUse)
                    {
                        MakeRoomFor(f);
                        fits = y + f.Height - f.TrailingSpace <= foot.Floor + 0.01;
                    }
                    if (!fits && f is RowFragment { ExactHeight: not null } tall) tall.RoomOnPage = Math.Max(0, foot.Floor - y);
                    if (!fits && f is SpanGroupFragment whole) whole.NoteRoom(Math.Max(0, foot.Floor - y));
                    if (!fits && f is RowFragment { ExactHeight: null } one) SpanGroupFragment.NoteRoomInside(one, foot.Floor - y);
                    Place(f);
                    carried?.Placed(f, page, y);
                    placedAny = true;
                }
                if (parted) b--;
                else if (!endsKept[b]) inLongChain = false;
            }
            while (foot.Waits) NewPage();
            if (section.HasOwnLast && !EndSection())
            {
                // Once more. The pages before this one come out the same.
                pages.RemoveRange(startsOn, pages.Count - startsOn);
                shown[^1] = before;
                s--;
                continue;
            }
            ending = null;
            foot.Finish(page, Land);
        }
        counts.Add(pages.Count);
        return pages;
    }
}
