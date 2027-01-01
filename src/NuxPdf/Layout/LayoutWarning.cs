namespace NuxPdf.Layout;

/// <summary>What a <see cref="LayoutWarning"/> is about. Later versions may have more: give a <c>switch</c> a default.</summary>
public enum LayoutWarningKind
{
    /// <summary>
    /// Content was taller than a table row with an exact height (<see cref="TableRow.Height"/>) and was cut off
    /// at the edge of its cell. It is given too for a form field (<see cref="FormField"/>) whose value does not show in full, and for
    /// one that has no room at all and was left out, or that runs over the bottom edge of the paper; <see cref="LayoutWarning.Source"/> is the field then.
    /// And it is given for a table that goes on from a page without its <see cref="Table.AddCarriedForwardRow"/> and
    /// <see cref="Table.AddBroughtForwardRow"/>, as there is no room for them; the table is the source then.
    /// A <see cref="TextFrame"/> gives it, and is the source, where words, a chart, a code or a form field in it are off an edge of the paper, or a picture:
    /// one with a description that goes over the edge by more than a quarter of an inch and not across the whole page, or any that is off the paper altogether.
    /// A background, a border or a line over the edge gives none. Given once for a frame, on the first page this happens on.
    /// </summary>
    ContentClipped = 0,
    /// <summary>
    /// A table row with an exact height (<see cref="TableRow.Height"/>) is taller than the room an empty page
    /// has for it. It is not divided and not made shorter, so it runs over the bottom margin. Or a row without an exact
    /// height has text beneath the bottom edge of the paper: the padding of its cells (<see cref="Table.CellPadding"/>)
    /// or the margins leave a line no room on so low a page. The message says what to change. Given once for a row.
    /// It is given for boxes side by side too, and <see cref="LayoutWarning.Source"/> is the <see cref="SideBySide"/> then.
    /// </summary>
    RowTallerThanPage = 1,
    /// <summary>
    /// A cell that spans table rows is taller than the room the page has beneath the top of the cell, and its
    /// rows cannot be divided there: they are header rows, repeated whole at the top of each page, or the margins
    /// leave the page no room. The cell runs over the bottom margin. Rows joined by a cell
    /// elsewhere are divided between pages, and the cell with them. The warning is then given for such a row where
    /// the page has too little room for the start of what is in it, a line of text for example, so that this runs
    /// over the bottom margin.
    /// </summary>
    SpanTallerThanPage = 2,
    /// <summary>
    /// A text has a character its font cannot show: it is drawn as the font's box for a missing character, or as
    /// '?' in a standard font. Or a mark, such as U+0301, is drawn beside its letter instead of on it, because the font has
    /// no one character for the two and no place for the mark, or because they are formatted differently. The message
    /// names the character, the font and the page it is first drawn on, as the
    /// <see cref="PdfWarningKind.MissingCharacter"/> warning of the document that was made does. Listed once for
    /// each font and character, for the first 100; one more warning of this kind then says there are more. Of Georgian, Armenian and Ethiopic (Amharic)
    /// letters, in a font that has none of the script, there is one warning for the script instead, which names the package with a font for it.
    /// <see cref="PdfFontFace.CanDisplay"/> tells beforehand.
    /// </summary>
    MissingCharacter = 3,
    /// <summary>
    /// The columns of a table are wider together (<see cref="TableColumn.Width"/>) than the room the table has, so
    /// each of them was made narrower in proportion. The message has both widths. Given once for a table, on the
    /// first page it is on. It is given for boxes side by side too (<see cref="SideBySide"/>), and names them.
    /// </summary>
    TableMadeNarrower = 4,
    /// <summary>
    /// The header or the footer of a section, with its distance from the edge of the page, leaves the text less height
    /// than a line at <see cref="Document.FontSize"/> takes, or less than its first line, picture or table row needs to
    /// be on the page. The text keeps a third of the height between the margins, or starts higher, and is drawn over
    /// what has no room. Where the margins alone leave less than a line, the message says so. Listed once for each
    /// section, or for each of its headers and footers where some of its pages have their own.
    /// </summary>
    HeaderOrFooterTooTall = 5,
    /// <summary>
    /// A column of a table that has no width (<see cref="TableColumn.Width"/>) has content and no room for it: the
    /// columns that have a width take all the room of the table, or all but a few points. The content runs over the
    /// edge of the column, off the page where it is the last one. Given once for a table, for the first such column.
    /// It is given too for a box (<see cref="SideBySide"/>) without a width, and for one whose padding takes all of it.
    /// </summary>
    ColumnWithoutRoom = 6,
    /// <summary>
    /// Two or more paragraphs of the document have the same anchor (<see cref="Paragraph.Anchor"/>). Links and page
    /// references lead to one of them: the last in the text, or, where only headers and footers have it, the first.
    /// The message names the anchor, the page they lead to and the page of another paragraph that has it. Given once
    /// for an anchor, on the page of the second such paragraph. One paragraph that is shown on several pages, as in a
    /// header or a repeated header row, is no reason for it. <see cref="LayoutWarning.Source"/> is null.
    /// </summary>
    DuplicateAnchor = 7,
    /// <summary>The old name of <see cref="DuplicateAnchor"/>, with the same value. Version 1.0.0 no longer has it.</summary>
    [Obsolete("DuplicateBookmark is now called DuplicateAnchor. Write that: version 1.0.0 no longer has DuplicateBookmark.")]
    DuplicateBookmark = 7,
    /// <summary>
    /// A link (<see cref="Paragraph.AddInternalLink"/>) or a page reference (<see cref="Paragraph.AddPageReference"/>)
    /// names an anchor that no paragraph of the document has (<see cref="Paragraph.Anchor"/>). The link leads
    /// nowhere and the page reference shows 0. The message names the anchor. Given once for an anchor, on the first
    /// page that refers to it.
    /// </summary>
    MissingAnchor = 8,
    /// <summary>The old name of <see cref="MissingAnchor"/>, with the same value. Version 1.0.0 no longer has it.</summary>
    [Obsolete("MissingBookmark is now called MissingAnchor. Write that: version 1.0.0 no longer has MissingBookmark.")]
    MissingBookmark = 8,
    /// <summary>
    /// A text is in a script that NuxPdf cannot write yet, such as Arabic, Hindi or Tamil, and comes out wrong. The message names the script and says what is
    /// wrong with it, how the first such text begins and which page it is on, as the <see cref="PdfWarningKind.ScriptNotSupported"/> warning of the
    /// document that was made does. Listed once for each script. Characters the font cannot show give a <see cref="MissingCharacter"/> warning instead.
    /// </summary>
    ScriptNotSupported = 9,
    /// <summary>
    /// The content of a text frame with a height (<see cref="TextFrame.Height"/>) is taller than the frame and runs past
    /// its bottom edge, and off the page where there is much of it: it is not cut off and not carried on to another page.
    /// The message has the height the frame has and the height it needs. Content that reaches into the padding at the
    /// bottom, but not past the edge, gives no warning. Given once for a frame, on the first page it is too small on.
    /// </summary>
    TextFrameTooSmall = 10,
    /// <summary>
    /// A word or a number in a cell of a table is wider than the cell and was cut in two: it goes on in the next line, so
    /// that an amount such as 1,234,567.00 can be read as two. The message names the word, where it was cut, the page, the
    /// table and the column, and the width that has room for each one that was cut in that column. Given once for a column
    /// of a table, on the first page it happens on. Where three columns or more are too narrow and there is no room to make them
    /// wider, it is given once for the table: how many they are, what is needed and what room there is. Three or more whose single letters run over the edges
    /// of their cells, where there is room, are named in one warning too. Text that is cut where it can go on in another line gives none: at a
    /// place where a line may break, after a hyphen or a slash that is not between the digits of a number or a date,
    /// anywhere in an address or a path (but not inside an amount such as 1,597,655.41 in what only looks like one), a code
    /// of letters and digits mixed that has 32 characters or more, or a text of more
    /// than 60, and between the characters of a script without spaces, such as Chinese. It is given for a box of a <see cref="SideBySide"/> too,
    /// and once for text in two or more columns (<see cref="TextColumns"/>).
    /// </summary>
    ColumnTooNarrow = 11,
    /// <summary>
    /// A QR code, a Data Matrix or a barcode is drawn so small that many scanners and phones cannot read it, because the cell, the frame, the page or
    /// the size it was given is too small for what it holds: the squares of a QR code are narrower than 0.34 mm, those of a Data Matrix or the narrowest bar
    /// of a barcode narrower than 0.25 mm (0.264 mm for the number of a product), or its bars lower than 5 mm. It is drawn all the
    /// same. The message has its size and the size it needs. A code on a page whose margins, header and footer leave no height at all
    /// is listed too, with a message that says so. Given once for a code, on the first page it is on.
    /// </summary>
    BarcodeTooSmall = 12,
    /// <summary>
    /// Two objects of form fields (<see cref="FormField"/>) have the same name, as easily happens in a loop. A form has one field for a
    /// name, so they were made one field that shows in two places: what is typed into one shows in both. The message has the name and the pages. Radio buttons
    /// of one name are a group and give none, unless two have the same value; nor does one object that is in several places, as in a header.
    /// Given once for each object after the first. <see cref="LayoutWarning.Source"/> is the field.
    /// </summary>
    DuplicateFieldName = 13,
    /// <summary>
    /// A footnote (<see cref="Paragraph.AddFootnote(string)"/>) starts on a later page than its mark, because the page of the mark has no room for
    /// it beneath what has to be there, such as a picture that fills the page or a high row of a table. Nothing of the note is lost. A note
    /// that starts on the page of its mark and goes on on the next gives no warning. The message has the number of the note and
    /// both pages. Given once for a note, on the page it starts on. <see cref="LayoutWarning.Source"/> is the <see cref="Paragraph"/> with the mark.
    /// </summary>
    FootnoteOnLaterPage = 14,
    /// <summary>
    /// A chart does not show all it was given: names were cut or left out for want of room, it is too low for its values, the bars of a series are too
    /// small to be seen beside much larger values, it has more series than colors or more than three targets, areas could not be added up, a pie has a value below 0, the total of a ring is left out, a total of a waterfall is not the sum of its
    /// steps, or a task of a Gantt chart ends before it starts.
    /// The message says all of it, and what to change. Given once for a chart. <see cref="LayoutWarning.Source"/> is the <see cref="Chart"/>.
    /// </summary>
    ChartIncomplete = 15,
    /// <summary>A text has more lines than its <see cref="Paragraph.MaxLines"/>, so it was shortened and ends with "…". <see cref="LayoutWarning.Source"/> is the <see cref="Paragraph"/>.</summary>
    TextShortened = 16,
    /// <summary>
    /// Blocks that were to stay on one page (<see cref="BlockContainer.AddKeepTogether"/>) were divided between pages, or between columns (<see cref="TextColumns"/>): no page or column has room for all of
    /// them with their footnotes and the heading right above them, one of them starts a page, or they are in rows of a table that are divided there. Given once for the blocks, on the page they start on.
    /// <see cref="LayoutWarning.Source"/> is the <see cref="BlockContainer"/> that was returned for them.
    /// </summary>
    KeepTogetherDivided = 17,
    /// <summary>
    /// A picture is not shown as its file has it, or may not be. Either an SVG picture has something in it that NuxPdf does not draw, such as a shadow or an arrowhead, or text in a font that was
    /// not given (<see cref="PdfImageOptions.Fonts"/>): the rest of it is drawn, and the message says all that is left out. Or a JPEG picture was to be made smaller
    /// (<see cref="Document.MaxImageResolution"/>) and could not be read to its end, because it is damaged or would take too much memory: it is in the file as it was given, and this is found when
    /// the document is saved, by the Save methods and <see cref="Document.ToArray"/> of <see cref="Document"/>. Given once for a picture, on the first page it is on.
    /// <see cref="LayoutWarning.Source"/> is the first <see cref="ImageBlock"/> that shows it.
    /// </summary>
    ImageIncomplete = 18,
    /// <summary>
    /// A text given to <see cref="BlockContainer.AddMarkdown"/> has tags of HTML, a comment or a script, a picture that the program gave none for, a link that is not made one, an address that no link uses,
    /// lists and quotations too deep in one another, or a table of too many columns. The message has the first of them, how many there are and what became of them. Given once for each of these kinds in a text, on the page where the
    /// first of them would be. <see cref="LayoutWarning.Source"/> is the <see cref="BlockContainer"/> that the text was added to.
    /// </summary>
    MarkdownLeftOut = 19,
    /// <summary>
    /// <see cref="Document.Hyphenation"/> has patterns, and no text of the document is in a language they are for, so no word was divided. Most often
    /// <see cref="Document.Language"/> was not set. Given once, on page 1.
    /// </summary>
    NoHyphenation = 20,
    /// <summary>
    /// A QR code or a Data Matrix was given GS1 content, such as "(01)09521234000129(10)A1234", without <c>gs1: true</c>, or a
    /// barcode of the kind <see cref="BarcodeType.Code128"/> was, where <see cref="BarcodeType.Gs1_128"/> is the one for it. So it holds that as plain text, with the brackets, and scanners in shops,
    /// warehouses and pharmacies do not understand it. Only a text is listed that begins with (00), (01) or (02) or with two identifiers, each with a value that is right for it. Given once for a code, on the first page it is on.
    /// <see cref="LayoutWarning.Source"/> is the <see cref="QrCodeBlock"/>, the <see cref="DataMatrixBlock"/> or the <see cref="BarcodeBlock"/>.
    /// </summary>
    Gs1ContentAsText = 21,
    /// <summary>
    /// A font with all weights in one file (a variable font) is drawn in the weight its outlines are stored in, often the thinnest: the whole font, because what the file has for
    /// its weights cannot be read, or single characters of it, which is found when the document is saved, by the Save methods and <see cref="Document.ToArray"/> of <see cref="Document"/>.
    /// The message names the font and says what was found and what to use instead. Given once for a font, on the first page it is on.
    /// </summary>
    FontWeightNotDrawn = 22,
    /// <summary>
    /// A Hebrew text seems to have been turned around by the program, as it had to be before NuxPdf wrote from right to left, and now reads backwards: the
    /// <see cref="PdfWarningKind.TextLooksReversed"/> warning of the document that was made. Given once.
    /// </summary>
    TextLooksReversed = 23,
    /// <summary>
    /// The language of the document (<see cref="Document.Language"/>) is not that of what it says. Either most of the text is in the letters of another alphabet, as with
    /// Russian text in a document that is still "en-US": a screen reader then reads it aloud as English. Only sentences outside of tables count for that. Names, addresses, quotations and a second language beside the first are no
    /// reason for it, nor are paragraphs and words with a language of their own (<see cref="Paragraph.Language"/>, <see cref="TextStyle.Language"/>), and a language in the same alphabet is not found out. It is given on page 1, and
    /// <see cref="LayoutWarning.Source"/> is null. Or a <see cref="Chart"/> writes numbers or dates and cannot do it the way of that language, as the program runs without
    /// the data .NET has about languages (InvariantGlobalization): given once, for the first such chart, which is the source.
    /// </summary>
    LanguageMismatch = 24,
}

/// <summary>
/// Something that went wrong while a <see cref="Document"/> was laid out, without stopping it: the file was
/// made, but it may not show what was asked for. <see cref="Document.Warnings"/> lists them after
/// <see cref="Document.Render"/> or <see cref="Document.Save(string)"/>. Two warnings are equal when they have
/// the same kind, message and page number and are about the same part of the document, so the lists of two
/// runs can be compared.
/// </summary>
public sealed class LayoutWarning : IEquatable<LayoutWarning>
{
    internal LayoutWarning(LayoutWarningKind kind, string message, int pageNumber, object? source)
    {
        Kind = kind;
        Message = message;
        PageNumber = pageNumber;
        Source = source;
    }

    /// <summary>
    /// What went wrong, for code that decides what to do about it: content that was cut off, a character the font
    /// does not have, and so on.
    /// </summary>
    public LayoutWarningKind Kind { get; }
    /// <summary>
    /// What happened and where, in one sentence, with the sizes needed to put it right. Sizes are in points.
    /// For a table row it says where the table is, which row it is and how the text of the row begins. For a table
    /// that was made narrower, or has a column without room, it says where the table is and how its text begins. For a
    /// text frame that is too small, or runs off the paper, it says where the frame is and how its text begins.
    /// </summary>
    public string Message { get; }
    /// <summary>
    /// The page it happened on, counted through the document; the first page is 1, also where the numbers on the pages
    /// start elsewhere (<see cref="Section.FirstPageNumber"/>). For something that is repeated on later pages, such as
    /// a header row, it is the first of them.
    /// </summary>
    public int PageNumber { get; }
    /// <summary>
    /// The part of the document the warning is about, or null. For a table row with an exact height it is the
    /// <see cref="TableRow"/>; for a cell that spans rows, the row the cell starts in. For
    /// <see cref="LayoutWarningKind.TableMadeNarrower"/>, <see cref="LayoutWarningKind.ColumnWithoutRoom"/> and
    /// <see cref="LayoutWarningKind.ColumnTooNarrow"/> it is the <see cref="Table"/>, or the <see cref="SideBySide"/> where it is about boxes, or the <see cref="TextColumns"/>, for
    /// <see cref="LayoutWarningKind.HeaderOrFooterTooTall"/> the <see cref="Section"/>, for
    /// <see cref="LayoutWarningKind.TextFrameTooSmall"/> the <see cref="TextFrame"/>, for
    /// <see cref="LayoutWarningKind.BarcodeTooSmall"/> the <see cref="QrCodeBlock"/>, the <see cref="DataMatrixBlock"/> or the <see cref="BarcodeBlock"/>, for
    /// <see cref="LayoutWarningKind.Gs1ContentAsText"/> the <see cref="QrCodeBlock"/>, the <see cref="DataMatrixBlock"/> or the <see cref="BarcodeBlock"/>, for
    /// <see cref="LayoutWarningKind.ChartIncomplete"/> the <see cref="Chart"/>, for
    /// <see cref="LayoutWarningKind.ImageIncomplete"/> the <see cref="ImageBlock"/>, for
    /// <see cref="LayoutWarningKind.MarkdownLeftOut"/> the <see cref="BlockContainer"/> that the text was added to, for
    /// <see cref="LayoutWarningKind.FootnoteOnLaterPage"/> the <see cref="Paragraph"/> with the mark. For
    /// <see cref="LayoutWarningKind.MissingCharacter"/>, <see cref="LayoutWarningKind.ScriptNotSupported"/>, <see cref="LayoutWarningKind.FontWeightNotDrawn"/> and
    /// <see cref="LayoutWarningKind.MissingAnchor"/> it is null.
    /// </summary>
    public object? Source { get; }

    /// <summary>
    /// Whether the other warning has the same kind, page number and message and is about the same object of the
    /// document (<see cref="Source"/>).
    /// </summary>
    public bool Equals(LayoutWarning? other) =>
        other is not null && Kind == other.Kind && PageNumber == other.PageNumber && ReferenceEquals(Source, other.Source) && Message == other.Message;

    /// <summary>
    /// Whether the other object is a <see cref="LayoutWarning"/> that is equal to this one, as
    /// <see cref="Equals(LayoutWarning?)"/> says.
    /// </summary>
    public override bool Equals(object? obj) => Equals(obj as LayoutWarning);

    /// <summary>
    /// A hash code made from the kind, the page number and the message: warnings that are equal have the same one.
    /// </summary>
    public override int GetHashCode() => HashCode.Combine(Kind, PageNumber, Message);

    /// <summary>The <see cref="Message"/>.</summary>
    public override string ToString() => Message;
}
