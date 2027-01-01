using System.Globalization;

namespace NuxPdf;

/// <summary>What a <see cref="PdfWarning"/> is about. Later versions may have more: give a <c>switch</c> a default.</summary>
public enum PdfWarningKind
{
    /// <summary>
    /// The file does not start with its header: other bytes come before <c>%PDF-</c>, as when a web response
    /// was saved with its headers. They were passed over, and the places the file gives for its objects are
    /// counted from the header, as they were before those bytes were put in front. Where the table leads to
    /// more of its objects when the places are counted from the first byte of the file, they are taken as
    /// written. The message says which of the two it was.
    /// </summary>
    HeaderMisplaced = 0,
    /// <summary>
    /// The cross-reference table, which says where each object is in the file, could not be used. The objects
    /// were found by reading through the whole file instead, those in object streams too. Where the file has an
    /// object several times, from earlier saves, the one that was saved last is used. Or the last save of the
    /// file has lost only the line that says where its table is: the table was found by the one before it
    /// that it names, and the file is read as it was saved last. The same is done where that line names the table
    /// of an earlier save although a later save with its table follows. Or the objects were looked for in a file
    /// whose last save is cut off: the objects of that save that are still there are used with those of the save
    /// before it, so the document can be a mix of two states, and the message says so. Or a file written for old
    /// and new readers is cut off before the table that names its cross-reference stream, and the stream was found
    /// without it.
    /// </summary>
    CrossReferenceRebuilt = 1,
    /// <summary>
    /// Something about the trailer of the file, which names the document catalog and the document
    /// information, was put right. The file has no trailer that could be read, or its trailer does not lead
    /// to the document catalog, so the catalog was looked for among the objects of the file; where the
    /// trailer is missing, what only it names is not available: the document information (title, author and
    /// so on) and the file identifier. Or the trailer holds the catalog or the information itself, where it
    /// has to name an object: that was made an object. Or what it names as the information is no dictionary,
    /// or is a bookmark: the document then has none. Or the file has no trailer and may be protected with a password: dates,
    /// document information, titles of bookmarks or streams of it are noise, as encryption leaves them, and
    /// others are not, or it is one object only, so it is not certain. If the file is protected, its text and the data of its streams are noise. A
    /// file where that is certain is refused with a <see cref="PdfFormatException"/>.
    /// Or the list of an object stream gives one place for the object that the trailer names as the catalog and
    /// for another object, and an object that says it is a catalog was used.
    /// </summary>
    TrailerRepaired = 2,
    /// <summary>
    /// The document is shown as it was before it was saved the last time. The file was saved again after the
    /// save that is read, and the end of that later save is lost, with the table that says which objects it
    /// changed. Whether all its objects are there cannot be told, so none of them is used: what was changed
    /// in that save, a page that was added or a form that was filled in for example, is not in the document.
    /// A program that needs the last state asks for the file again, or tells its user that this is an earlier one.
    /// Or the last line of the file names the table of an earlier save, and the table of the later save that
    /// follows cannot be used: it does not lead back to the table that the line names, or does not name the
    /// document catalog.
    /// </summary>
    LastSaveNotRead = 3,
    /// <summary>
    /// An object could not be read and is treated as null: what it held, a page's content or a font for
    /// example, is missing from the document. Or an object is only a reference to another object, which is one
    /// again, through 64 objects or more or round in a circle: it leads to no object and is treated as null.
    /// Or the version of the document catalog that was saved last could not be read or is none, or the file is
    /// cut off in its last object, and an earlier version in the file is used. Or an object is missing, and only a protected PDF
    /// that is attached to the file has one with its number, which cannot be read without that protection.
    /// Or objects were taken from an attached PDF, and whether it is protected could not be found out.
    /// Or pages were imported from a document whose form has a font or another resource that cannot be copied
    /// and that none of the fields that came names: it was left out of the form of this document.
    /// Or the list of an object stream gives a place for an object where, by the objects of the stream, it does not start,
    /// or a place that it gives for another object too: neither of the two is used then.
    /// Or the text of a page was read, and the page shows some in a font that its resources do not have: each such character is given as U+FFFD (�).
    /// </summary>
    ObjectUnreadable = 4,
    /// <summary>
    /// Part of an object was not written by the rules and was read as well as it could be: a number that is
    /// no number is read as 0, a whole number beyond what 64 bits hold (-9,223,372,036,854,775,808 to
    /// 9,223,372,036,854,775,807) is read as a real number and saved as one, with a decimal point, a number with an
    /// exponent, which PDF does not have, is read as the number it stands for and saved without the exponent, a
    /// real number beyond the largest that the format allows (3403 followed by 35 noughts either way, ISO 32000-1,
    /// annex C) is read as the largest number that 32 bits hold, 340282346638528859811704183484516925440, and so is
    /// a number of the other two kinds that comes to more than that limit (what is written as more than about 1.8
    /// times 10 to the power of 308 is read as 0), a string that has no end is read up to the end of the file,
    /// encrypted data of
    /// a length that cannot be right is cut, a reference that gives the wrong generation for an object is
    /// followed all the same, an object in an object stream is used under the number the cross-reference
    /// table has for it when the stream gives another, a date that is no date is left out, an encryption
    /// dictionary that leaves out an entry or contradicts itself is read by what its other entries say. Or,
    /// when a protected file is saved: a stream that the file had readable without a password, because it
    /// says it is metadata, is encrypted in the saved file, because it is not certain that it is metadata, or the file's
    /// word on its metadata does not count.
    /// Or what a page names as its content (<c>/Contents</c>) is not a stream or an array of streams: the page
    /// is left without content, or an array without its entries that are no streams, and is saved so. That is
    /// looked at when the page is drawn on, imported into another document, flattened as part of a form or saved,
    /// not when the file is opened. Null in such an array, also as a reference to an object the file does not
    /// have, is no fault and no warning: it is taken out of the array without a word.
    /// Or, in a form: several fields have one name and are read as one field, or what the text of a field is drawn by
    /// has a fault, so that the field is left to the viewer (see <see cref="PdfFormField.SetValue"/>).
    /// Or, when pages with layers are imported: the settings that say how layers are shown are damaged, which both
    /// documents list, or not all of them could be carried over, which the document the pages come into lists, also
    /// when the source was opened with <see cref="PdfOpenOptions.Strict"/>. See <see cref="PdfDocument.ImportPages(PdfDocument, int, int)"/>.
    /// Or one entry of a dictionary could not be read and was left out, so that the other entries are not lost with it;
    /// where that entry is one that changes what a page, the catalog, the form or a form field shows or holds, the warning is an <see cref="EntryLost"/> instead.
    /// Or the list of an object stream gives one place for a group of pages and for another object, and the
    /// pages of the group say which of the two it is.
    /// </summary>
    ObjectRepaired = 5,
    /// <summary>
    /// A stream does not end where its <c>/Length</c> says, or has none. Its end was found by looking for the
    /// next <c>endstream</c>.
    /// </summary>
    StreamLengthRepaired = 6,
    /// <summary>
    /// The data of a stream is damaged or cannot be unpacked, and what could be unpacked is used, which may
    /// be part of it or nothing. Or what the stream says about how its data was prepared for compression
    /// (<c>/DecodeParms</c>) cannot be read and was passed over, so the data may not be what the file meant.
    /// Saving copies a stream as it is, so the file that is saved has the same damage.
    /// <para>Also: pages share one list of pictures, forms and fonts, some of them were removed or not imported, and
    /// NuxPdf could not tell what the others use of it. Everything in the list was kept, so what the pages that are not
    /// there showed may still be in the file. Or the settings of the form fields name, in a list of their own, a picture, a form or
    /// a pattern that only such a page showed: it was kept, as a field may need it. The same is told when a form object that
    /// an earlier import brought gets back everything its own list names, in a later import from a document that may have
    /// been changed in between.</para>
    /// </summary>
    StreamNotDecoded = 7,
    /// <summary>
    /// Something in the page tree is not a page or a group of pages, or is there twice, or beneath itself,
    /// and was skipped: the document catalog or another kind of object where a page should be, for example.
    /// Or a page that shows something of its own has a list of other pages as well, and the list was skipped.
    /// The document may have fewer pages than the file was meant to have.
    /// </summary>
    PageTreeNodeSkipped = 8,
    /// <summary>
    /// A page has no usable size: no <c>/MediaBox</c>, or one that is not four numbers or spans no area. The
    /// size of US Letter is used for it, and the page is saved with that size. Where such a page does have a
    /// <c>/CropBox</c> that can be used, which says what part of it is shown, that box is used as its
    /// <c>/MediaBox</c> as well and saved as such: the page is shown as before.
    /// Or, when a page of a file is first drawn on (<see cref="PdfPage.CreateGraphics"/>): its <c>/MediaBox</c> or
    /// <c>/CropBox</c> has a corner beyond 2,147,483,647 either way, or is wider or higher than that, which what is
    /// drawn on a page cannot hold. Of the <c>/MediaBox</c>, the part within 1,073,741,823 of the origin either way
    /// is kept; of one that lies beyond that altogether, the part within 2,147,483,647 either way where that can be
    /// drawn on; any other is replaced by the <c>/CropBox</c> where that can be drawn on, and else by the size of
    /// US Letter. Of the <c>/CropBox</c>, the part that lies on the sheet is kept, and
    /// where there is none the box is taken off the page. So is any <c>/CropBox</c> that lies beside the sheet
    /// altogether, with which viewers show nothing. A page that is only saved or copied keeps its boxes.
    /// </summary>
    PageSizeAssumed = 9,
    /// <summary>
    /// A page says how far it is turned when it is shown (<c>/Rotate</c>) with something that is not a multiple
    /// of 90 degrees, or not a number. The nearest multiple of 90 is used for it, or none, and the page is
    /// saved with what was used. A viewer may show the page of the file as it was turned another way.
    /// </summary>
    PageRotationAssumed = 10,
    /// <summary>
    /// The XMP metadata of the file could not be read when the document was saved. It was written back as it
    /// was, so it does not have the changes that the document information has, and may have what was cleared there.
    /// Or a value of <see cref="PdfDocument.Info"/> was changed or cleared, and the file has its form as an XFA form too
    /// (<c>/XFA</c>), which NuxPdf does not change and which still has the old value, or cannot be read. The message
    /// names what was changed, such as Author, and never gives the value. The warning about an XFA form is no damage
    /// of the file, so a document opened with <see cref="PdfOpenOptions.Strict"/> lists it too.
    /// </summary>
    MetadataNotUpdated = 11,
    /// <summary>
    /// The bookmarks of the file are not linked as they have to be, and were read as well as they can be: an
    /// entry that leads from one bookmark to the next, to the one before, to those beneath it or to the one
    /// above it is missing or leads elsewhere, a list of bookmarks goes round in a circle, a number that says
    /// how many bookmarks show (<c>/Count</c>) is not the number there is, a bookmark says it is another kind
    /// of object, or bookmarks are nested more than 100 levels deep and are shown at level 100. The bookmarks
    /// are saved linked and counted as <see cref="PdfDocument.Outline"/> shows them. The warning is given when
    /// the bookmarks are read: when <see cref="PdfDocument.Outline"/> is first used or the document is saved.
    /// </summary>
    OutlineRepaired = 12,
    /// <summary>
    /// Something among the bookmarks of the file was left out, with whatever only it led to: a page, the
    /// document catalog, a stream or a number where a bookmark should be, what the catalog names as the
    /// bookmarks when that is no list of bookmarks, or the bookmarks after the first 1,000,000. It is not in
    /// <see cref="PdfDocument.Outline"/> and is not saved.
    /// </summary>
    OutlineItemSkipped = 13,
    /// <summary>
    /// There were more warnings than the list keeps. This one is the last in the list and says how many were
    /// left out.
    /// </summary>
    WarningsOmitted = 14,
    /// <summary>
    /// A text was drawn into the document with a character its font cannot show: it is drawn as the font's box
    /// for a missing character, or as '?' in a standard font. Or with a mark, such as U+0301, that the font has no one
    /// character for together with its letter and no place on it, and draws beside the letter. The message
    /// names the character, the font and the page it is first drawn on. A font can have others for what it lacks
    /// (<see cref="PdfFontFamily.WithFallback"/>, <see cref="PdfFont.WithFallback"/>): then only a character that none of them has is
    /// listed, and the message names them all. Listed once for each font and character, for the first 100; one more warning of
    /// this kind then says there are more. Of Georgian, Armenian and Ethiopic (Amharic) letters, in a font that has none of the script, there is one warning
    /// for the script instead, which names the package with a font for it. It is not about the file, so a document opened with
    /// <see cref="PdfOpenOptions.Strict"/> lists it too. <see cref="PdfFontFace.CanDisplay"/> tells beforehand.
    /// </summary>
    MissingCharacter = 15,
    /// <summary>
    /// Pages were imported from a document that has files attached to it as a whole, and the files stayed behind:
    /// <see cref="PdfDocument.ImportPages(PdfDocument, int, int)"/> and <see cref="PdfDocument.Merge(PdfDocument[])"/> copy pages. The warning is in the
    /// document that received the pages, once for each document they came from, and says how many files there are.
    /// To keep them, import all pages of the document in one call with <see cref="PdfImportOptions.AttachedFiles"/> set to true. The kind is also that of a file that was asked for and holds nothing that can be copied. It is not about damage,
    /// so a document opened with <see cref="PdfOpenOptions.Strict"/> lists it too.
    /// </summary>
    AttachmentsNotImported = 16,
    /// <summary>
    /// The file has its form as an XFA form (<c>/XFA</c>), which NuxPdf does not read, and
    /// <see cref="PdfDocument.Form"/> may not have all of it: the form has no ordinary fields, so
    /// <see cref="PdfForm.Fields"/> is empty, or the file asks viewers to make its pages from the XFA form
    /// (<c>/NeedsRendering</c>). The pages in such a file often only say that the viewer cannot show the form. Listed
    /// when <see cref="PdfDocument.Form"/> is first used. For a form without ordinary fields of its own it is listed too
    /// when fields are imported beside it, and when the document is saved after pages were removed: what they showed may
    /// still be in the XFA form. Nothing is changed. It is no damage, so a document opened with
    /// <see cref="PdfOpenOptions.Strict"/> lists it too.
    /// </summary>
    XfaFormNotRead = 17,
    /// <summary>
    /// The form was in the file twice, as fields and as an XFA form (<c>/XFA</c>), from which some viewers show it, and
    /// the XFA form was taken out because it no longer has what the fields have: a field was set
    /// (<see cref="PdfFormField.SetValue"/>, <see cref="PdfFormField.SetChecked"/>), went with a page that was removed, or
    /// came with an imported one. The message says which. Every viewer shows the fields now. What only
    /// the XFA form had is gone, such as its calculations and its checks of what is typed in. Where the file asked
    /// viewers to make its pages from the XFA form (<c>/NeedsRendering</c>), that is taken out too, and the message says
    /// so. Listed at the first such change, for removed pages when the document is saved, and also for a document
    /// opened with <see cref="PdfOpenOptions.Strict"/>.
    /// </summary>
    XfaFormRemoved = 18,
    /// <summary>
    /// The document had usage rights: a signature of its publisher over the whole file that lets Adobe Reader offer
    /// more than it does otherwise, such as saving a filled-in form (<c>/Perms</c> with <c>/UR3</c> or <c>/UR</c> in
    /// the document catalog). NuxPdf writes a file anew when it saves, so the signature no longer fits whatever was
    /// changed, and Adobe Reader tells its reader that the document was changed when it finds one that does not fit.
    /// So the usage rights are taken out when the document is saved, and the saved file is an ordinary one: every
    /// viewer opens it, and what the rights added in Adobe Reader is no longer offered. A certification of the
    /// document (<c>/DocMDP</c>) beside them is not touched. Listed once, at the first save that writes a file,
    /// and also for a document opened with <see cref="PdfOpenOptions.Strict"/>; never for a document without
    /// usage rights, and not by a save that was refused.
    /// </summary>
    UsageRightsRemoved = 19,
    /// <summary>
    /// A value of a form field was drawn and does not show in full, as the field has no room for it at the size of its
    /// text: a line runs over the edge, or lines are below it. What has no room is cut off, so an amount can read as
    /// another. <see cref="PdfFormField.SetValue"/> stores the whole value; after <see cref="PdfForm.Flatten"/> the
    /// page shows the same, and the rest can still be read out of the file. The message names the field and never gives the value. Listed once for a field, however many places
    /// it has, and no longer once the field is set to a value that shows in full. Blanks at the end of a line do not
    /// count, nor do the options of a list that are not chosen. Not listed for a drawing that another program made. It is
    /// no damage of the file, so a document opened with <see cref="PdfOpenOptions.Strict"/> lists it too.
    /// </summary>
    FieldValueCut = 20,
    /// <summary>
    /// A text was drawn into the document in a script that NuxPdf cannot write yet. In Arabic, Hindi, Bengali, Tamil and related scripts, letters that belong
    /// together are not put together, and in Thai and Lao a mark can run into another one or into its letter where the font does not say its place. The message names the script and says what is
    /// wrong with it, how the first such text begins and which page it is on. Listed once for each script, however many texts are in it, and only where
    /// it comes out wrong: a Hindi text whose vowel signs all stand after their letters gives none, and neither does one Arabic letter alone. Characters the font cannot show give a
    /// <see cref="MissingCharacter"/> warning instead. It is not about the file, so a document opened with <see cref="PdfOpenOptions.Strict"/> lists it too.
    /// </summary>
    ScriptNotSupported = 21,
    /// <summary>
    /// <see cref="PdfFormField.SetValue"/> stored a value that it could not draw, neither in the field's own font nor in
    /// one the program gave (<see cref="PdfForm.Font"/>) or a built-in one, and left the field to the viewer: the file asks viewers to draw its fields
    /// (<c>/NeedAppearances</c>). The message names the field, says why, and never gives the value. A viewer may leave
    /// characters out, and many draw all other fields anew too, which can change how they look. No longer listed once the
    /// field is set to a value that can be drawn, or went with a removed page. <see cref="PdfForm.Flatten"/> refuses a form
    /// that shows such a field on a page. A field that is hidden or on no page does not stop it, and the warning goes with the form. When no such field is left, viewers are no longer asked to draw the
    /// fields, unless the file asked for it itself. After a save and an opening that is not known, and they are asked until every other field is seen to show its value. It is no damage of the
    /// file, so a document opened with <see cref="PdfOpenOptions.Strict"/> lists it too.
    /// </summary>
    FieldNotDrawn = 22,
    /// <summary>
    /// <see cref="PdfFormField.SetValue"/> stored a value that the form does not allow the field: one that is none of the
    /// <see cref="PdfFormField.Options"/> of a list, or of a drop-down that cannot be typed in, or one with more
    /// characters than the <see cref="PdfFormField.MaxLength"/> of a text field. A viewer would not let a person enter it, and a
    /// program that reads the form may refuse it. The message names the field and never gives the value. Listed once
    /// for a field, and no longer once it is set to a value that is allowed; an empty one always is. Not listed for a
    /// value that was in the file. It is no damage of the file, so a document opened with
    /// <see cref="PdfOpenOptions.Strict"/> lists it too.
    /// </summary>
    FieldValueNotAllowed = 23,
    /// <summary>
    /// <see cref="PdfGraphics.DrawPage(PdfPage, double, double, double, double)"/> drew a page without something that a
    /// viewer shows on it: a stamp, a comment or a shape, or a form field that shows a value. They lie on top of a page and are no part
    /// of its content. <see cref="PdfForm.Flatten"/> makes the fields part of it, and <see cref="PdfDocument.ImportPages(PdfDocument, int, int)"/> copies
    /// a page with all of them. Listed once for each document that pages come from, in the document that is drawn on,
    /// and not for links, whose frame is not drawn either, or for anything that is hidden. It is no damage of a file, so a document opened with
    /// <see cref="PdfOpenOptions.Strict"/> lists it too.
    /// </summary>
    AnnotationsNotDrawn = 24,
    /// <summary>
    /// An entry of a dictionary could not be read and was left out, as for <see cref="ObjectRepaired"/>, and it is
    /// one that changes what the document shows or holds. Of a page: its size (<c>/MediaBox</c>, <c>/CropBox</c>,
    /// <c>/UserUnit</c>), how it is turned (<c>/Rotate</c>), its content (<c>/Contents</c>), its fonts and pictures
    /// (<c>/Resources</c>), or its form fields, links and comments (<c>/Annots</c>). Of a group of pages:
    /// <c>/MediaBox</c>, <c>/CropBox</c>, <c>/Rotate</c> or <c>/Resources</c>, which it says for the pages in it;
    /// there is one warning for the group, not one for each page.
    /// Of the document catalog: the form (<c>/AcroForm</c>), the bookmarks (<c>/Outlines</c>), what the document
    /// has by name, attached files among it (<c>/Names</c>), or the tags (<c>/StructTreeRoot</c>). Of the form: the
    /// list of its fields (<c>/Fields</c>). Of a form field: its value (<c>/V</c>), what is beneath it
    /// (<c>/Kids</c>), its kind (<c>/FT</c>), or its name (<c>/T</c>). The message
    /// names the entry, shows what stood there, and says which page it is: the number of the page as the file
    /// was opened, which pages that are removed, inserted or moved afterwards do not change;
    /// <see cref="PdfWarning.ObjectNumber"/> is the object of the page. The entry is known also where a changed
    /// byte cut its name in two or ran it into its value, if enough of the name is left to tell.
    /// <para>The list is not all that can change a document. Any other entry that is left out is an
    /// <see cref="ObjectRepaired"/>: one of a dictionary inside a page, its resources for one, one of a font, a
    /// picture or the place where a field is shown, and one of a field that only a page names and the form does
    /// not. Other kinds tell of more than one entry: an object or a page that could not be read at all. A program
    /// that must not go on with a wrong page or a lost value asks for the file again, or leaves the page alone;
    /// one that must refuse every damage opens with <see cref="PdfOpenOptions.Strict"/>, or stops at any warning
    /// whose <see cref="PdfWarning.IsRepair"/> is true. One that only reads can go on.</para>
    /// <para>For the catalog and the pages it is in <see cref="PdfDocument.Warnings"/> when the file is opened. For
    /// the form and a field it is there once that object has been read, as for everything that is wrong with one
    /// object: when <see cref="PdfDocument.Form"/> is asked for, the page it is on is drawn on or imported, or
    /// the document is saved. Whenever the list is looked at, the entry of a field that has been read is in it as
    /// this kind and never as an <see cref="ObjectRepaired"/> first: there is one warning for one entry, and its
    /// kind does not change. An object that nothing in the document leads to has none. With
    /// <see cref="PdfOpenOptions.Strict"/> the file is refused where the entry is found, as for
    /// <see cref="ObjectRepaired"/>: the refusal names the entry and shows what stood there, and does not say
    /// which page or field it is.</para>
    /// </summary>
    EntryLost = 25,
    /// <summary>
    /// <see cref="PdfGraphics.DrawQrCode(string, double, double, double, QrErrorCorrection, bool)"/>, <see cref="PdfGraphics.DrawDataMatrix"/> or <see cref="PdfGraphics.DrawBarcode"/> drew a code so small that many scanners and phones
    /// cannot read it: the squares of a QR code are narrower than 0.34 mm, those of a Data Matrix or the narrowest bar of a barcode narrower than 0.25 mm (0.264 mm
    /// for the number of a product), or its bars lower than 5 mm. The message has the page, the size it was given and the size it needs. Listed for the first
    /// 100 such codes of a document; one more warning of this kind then says there are more. A code of a layout document has
    /// a <see cref="Layout.LayoutWarningKind.BarcodeTooSmall"/> warning there instead. It is no damage of a file, so a document
    /// opened with <see cref="PdfOpenOptions.Strict"/> lists it too.
    /// </summary>
    BarcodeTooSmall = 26,
    /// <summary>
    /// <see cref="PdfGraphics.DrawChart"/> drew a chart that does not show all it was given: names were cut or left out for want of room, it is too low for its values, the bars of
    /// a series are too small to be seen beside much larger values, it has more series than colors or more than three targets, areas could not be added up, a pie has a value below 0, the total of a ring is left out, a total of a waterfall is not the
    /// sum of its steps, or a task of a Gantt chart ends before it starts. The message has the page and what to change. Listed for the first 100 such charts of a document;
    /// one more warning of this kind then says there are more. A chart of a layout document has a
    /// <see cref="Layout.LayoutWarningKind.ChartIncomplete"/> warning there instead. It is no damage of a file, so a document opened with
    /// <see cref="PdfOpenOptions.Strict"/> lists it too.
    /// </summary>
    ChartIncomplete = 27,
    /// <summary>
    /// A file was opened that says in its metadata that it is PDF/A or PDF/UA, and a save took that statement out, as NuxPdf cannot vouch for it
    /// any more. It does so when the document was changed, or something was asked for that it can be changed with, used or not: its form, its
    /// bookmarks, a <see cref="PdfPage.Graphics"/> or a <see cref="PdfPage.Dictionary"/>. It also does so when the file was damaged. PDF/A goes
    /// for a file that is or was protected too, after <see cref="PdfDocument.AddMetadata"/>, for PDF/A-4, and for PDF/A-1 unless
    /// <see cref="PdfDocument.CompressObjects"/> is false, and when a value of more than 32,767 bytes was set in <see cref="PdfDocument.Info"/>;
    /// PDF/UA when the title was cleared, or the file is protected without <see cref="PdfPermissions.ExtractForAccessibility"/>.
    /// A document that is only opened and saved, also with other values in <see cref="PdfDocument.Info"/>, keeps the statement and has no such
    /// warning, and so has one whose program says itself that it is PDF/UA, with <see cref="PdfDocument.AddMetadata"/>. The message gives the
    /// standard, the level and the reason; a file that said both has two warnings. It is no damage
    /// of the file, so a document opened with <see cref="PdfOpenOptions.Strict"/> lists it too; and it is not listed by a save that was refused.
    /// </summary>
    ConformanceMarkRemoved = 28,
    /// <summary>
    /// A save wrote a file with a digital signature that no longer fits it. A signature is over the bytes of the file it
    /// was made for, and NuxPdf writes a file anew when it saves, also where nothing was changed. The signature is
    /// left in the saved file, where a viewer says that it is not valid or that the document was changed. To keep a
    /// signature valid, pass on the file as it was received. Listed once, at the first save that writes such a file, and also for signatures that came with imported pages.
    /// Not listed for a signature field that nobody has signed, for usage rights, which are taken out (<see cref="UsageRightsRemoved"/>), or
    /// where <see cref="PdfForm.Flatten"/> took the signature out with the form. It is no damage of a file, so a document
    /// opened with <see cref="PdfOpenOptions.Strict"/> lists it too.
    /// </summary>
    SignatureBroken = 29,
    /// <summary>
    /// A picture is not shown as its file has it, or may not be. Either <see cref="PdfGraphics.DrawImage(PdfImage, double, double, double, double)"/> drew an SVG picture that has something in it
    /// that NuxPdf does not draw, such as a shadow or an arrowhead, or text in a font that was not given (<see cref="PdfImageOptions.Fonts"/>): the rest of it is drawn, and the message says all that
    /// is left out. That is listed once for a picture, on the first page it is on, and for the first 100 such pictures of a document; one more warning of this kind then says there are more. An SVG
    /// picture of a layout document has a <see cref="Layout.LayoutWarningKind.ImageIncomplete"/> warning there instead. Or a JPEG picture was to be made smaller
    /// (<see cref="PdfDocument.MaxImageResolution"/>) and could not be read to its end, because it is damaged or would take too much memory: it is in the file as it was given. The message says which
    /// picture, and why, and it is found when the document is saved. Neither is damage of a PDF file, so a document opened with
    /// <see cref="PdfOpenOptions.Strict"/> lists it too.
    /// </summary>
    ImageIncomplete = 30,
    /// <summary>
    /// <see cref="PdfGraphics.DrawQrCode(string, double, double, double, QrErrorCorrection, bool)"/> or <see cref="PdfGraphics.DrawDataMatrix"/> was given GS1 content, such as "(01)09521234000129(10)A1234", without <c>gs1: true</c>,
    /// or <see cref="PdfGraphics.DrawBarcode"/> was with <see cref="BarcodeType.Code128"/>, where <see cref="BarcodeType.Gs1_128"/> is the one for it. So the code holds that as plain text, with the brackets, and scanners in shops, warehouses and pharmacies do not understand it. Only a text is listed that begins with (00), (01) or (02) or with two identifiers, each with a value that is right for it. The message has the page. Listed for the first 100 such codes of a document; one more warning of this kind then says there are more. A code of a layout
    /// document has a <see cref="Layout.LayoutWarningKind.Gs1ContentAsText"/> warning there instead. It is no damage of a file, so a document opened with <see cref="PdfOpenOptions.Strict"/> lists it too.
    /// </summary>
    Gs1ContentAsText = 31,
    /// <summary>
    /// A font with all weights in one file (a variable font) is drawn in the weight its outlines are stored in, often the thinnest: the whole font, because what the file has for
    /// its weights cannot be read, or single characters of it. The message names the font and says what was found and what to use instead. Listed once for a font: when it is first used, or, for
    /// single characters, when the document is saved. Such a font that can be read gives no warning: normal text has its regular weight, and bold text its bold one. It is no damage of a
    /// PDF file, so a document opened with <see cref="PdfOpenOptions.Strict"/> lists it too.
    /// </summary>
    FontWeightNotDrawn = 32,
    /// <summary>
    /// Some pages have tags for screen readers and others have none, since pages were imported: with <see cref="PdfDocument.ImportPages(PdfDocument, int, int)"/> or <see cref="PdfDocument.Merge(PdfDocument[])"/>
    /// from a document without tags, or into one. Somebody who has the file read aloud may not be told what is on such a page. Or the tags of a source were left behind, as there are
    /// more than NuxPdf reads or they are too damaged: the message says which. The warning is in the document that received the pages. Where all documents are to be accessible, tag each
    /// before they are merged. Listed when the pages come, or when the document is saved if it is seen only then. It is no repair; a source opened with <see cref="PdfOpenOptions.Strict"/> whose tags cannot be read refuses the import instead.
    /// </summary>
    TagsIncomplete = 33,
    /// <summary>
    /// A stamp or a text box that was added as a <see cref="PdfComment"/> has no room for all of its text, also with letters of 6 points, and the page shows it
    /// cut off. The comment holds the whole text. The message names the page and never gives the text. No longer listed once the comment
    /// is removed. Give it a larger area.
    /// </summary>
    CommentTextCut = 34,
    /// <summary>
    /// A Hebrew text was drawn into the document that the program seems to have turned around itself, as it had to before NuxPdf wrote from right to left: a word
    /// begins with a letter that only ends words. NuxPdf turns the text, so it now reads backwards. Give it in the order it is read in. The message has how the text begins, its
    /// page, and how a text is kept as it is. Listed once. It is not about a file, so a document opened with <see cref="PdfOpenOptions.Strict"/> lists it too.
    /// </summary>
    TextLooksReversed = 35,
    /// <summary>
    /// <see cref="PdfFormField.SetValue"/> put a value with Thai letters into a field of several lines. It is stored and drawn, but Adobe Reader may show the field empty,
    /// as it did where this was tried, on a computer without its font package for Thai. It showed the same value in a field of one line. Where nobody has to type in the form any more,
    /// <see cref="PdfForm.Flatten"/> makes the value part of the page, and Adobe Reader showed that. The message names the field and never gives the value. Listed once for a field,
    /// however many places it has, and no longer once it is set to a value without Thai letters, went with a removed page, or was flattened. A field that NuxPdf makes with such
    /// a value has the warning too. Not listed for a value that was in the file, nor for one that could not be drawn (<see cref="FieldNotDrawn"/>). It is no damage of the
    /// file, so a document opened with <see cref="PdfOpenOptions.Strict"/> lists it too.
    /// </summary>
    FieldMayShowEmpty = 36,
}

/// <summary>
/// Something that was wrong with a PDF file and did not stop it from being read: NuxPdf repaired it, or went on
/// without the part it could not read. Or a character drawn into the document that its font cannot show
/// (<see cref="PdfWarningKind.MissingCharacter"/>), or a script that it cannot write yet
/// (<see cref="PdfWarningKind.ScriptNotSupported"/>), or files that an import left behind
/// (<see cref="PdfWarningKind.AttachmentsNotImported"/>), or stamps and fields of a page that was drawn on another
/// (<see cref="PdfWarningKind.AnnotationsNotDrawn"/>), or an XFA form that NuxPdf does not read or took out
/// (<see cref="PdfWarningKind.XfaFormNotRead"/>, <see cref="PdfWarningKind.XfaFormRemoved"/>), or usage rights that
/// a save took out (<see cref="PdfWarningKind.UsageRightsRemoved"/>), or a signature that a save broke
/// (<see cref="PdfWarningKind.SignatureBroken"/>), or a value of a form
/// field that was not drawn, or not in full (<see cref="PdfWarningKind.FieldNotDrawn"/>,
/// <see cref="PdfWarningKind.FieldValueCut"/>), or that the form does not allow
/// (<see cref="PdfWarningKind.FieldValueNotAllowed"/>), or a stamp without room for its text (<see cref="PdfWarningKind.CommentTextCut"/>). <see cref="PdfDocument.Warnings"/> lists them. Two warnings are equal
/// when they have the same kind, message, object number and offset, so the lists of two documents can be
/// compared.
/// </summary>
public sealed class PdfWarning : IEquatable<PdfWarning>
{
    internal PdfWarning(PdfWarningKind kind, string message, int? objectNumber, long? offset, bool isRepair = false)
    {
        Kind = kind;
        IsRepair = isRepair;
        Message = message;
        ObjectNumber = objectNumber;
        Offset = offset;
    }

    /// <summary>What the warning is about. Code that decides what to do with a file goes by this, not by the message.</summary>
    public PdfWarningKind Kind { get; }
    /// <summary>
    /// True when the warning is about a fault of a PDF file: NuxPdf put it right, or went on without the part that could not
    /// be read, and with <see cref="PdfOpenOptions.Strict"/> it is refused instead. False for a note, which a
    /// file that is in order gives too, or a document without any file: about what was drawn, a value that was set in a
    /// form, or something that a save or an import does not keep.
    /// </summary>
    /// <remarks>
    /// Most kinds are always the one or always the other. <see cref="PdfWarningKind.MetadataNotUpdated"/>,
    /// <see cref="PdfWarningKind.ObjectRepaired"/> and <see cref="PdfWarningKind.StreamNotDecoded"/> can be either, as their
    /// descriptions say. <see cref="PdfWarningKind.WarningsOmitted"/> is a repair when one of the warnings that were
    /// left out is.
    /// </remarks>
    public bool IsRepair { get; }
    /// <summary>
    /// What was wrong, where, and what NuxPdf did about it, in full sentences, for a log or for the developer.
    /// Numbers are written the same way whatever the culture of the thread. The wording may change between
    /// versions.
    /// </summary>
    public string Message { get; }
    /// <summary>
    /// The number of the object the warning is about, as the file numbers its objects, or null when it is not
    /// about one object or the number is not known. It is the number in the file the document was opened
    /// from. A warning about a page that was imported from another file has none: the number the object has
    /// in that other file is in the message.
    /// </summary>
    public int? ObjectNumber { get; }
    /// <summary>
    /// Where in the file the problem is, in bytes from its start, or null when that is not known. For an
    /// object stored inside a compressed object stream it is null.
    /// </summary>
    public long? Offset { get; }

    /// <summary>Whether the other warning has the same kind, message, object number and offset.</summary>
    public bool Equals(PdfWarning? other) =>
        other is not null && Kind == other.Kind && ObjectNumber == other.ObjectNumber && Offset == other.Offset && Message == other.Message;

    /// <summary>
    /// Whether the other object is a <see cref="PdfWarning"/> that is equal to this one, as
    /// <see cref="Equals(PdfWarning?)"/> says.
    /// </summary>
    public override bool Equals(object? obj) => Equals(obj as PdfWarning);

    /// <summary>
    /// A hash code made from the kind, object number, offset and message: warnings that are equal have the same one.
    /// </summary>
    public override int GetHashCode() => HashCode.Combine(Kind, ObjectNumber, Offset, Message);

    /// <summary>The <see cref="Message"/>.</summary>
    public override string ToString() => Message;
}

/// <summary>
/// Collects the warnings of one document. In strict mode it refuses instead: what would be a warning is thrown
/// as a <see cref="PdfFormatException"/> at the moment it is found.
/// </summary>
internal sealed class PdfWarningLog
{
    /// <summary>How many warnings the list keeps. One more, the last, says how many were left out.</summary>
    public const int Limit = 1000;

    /// <summary>What a strict refusal adds to the message of the warning: there is something the developer can do.</summary>
    public const string StrictAdvice =
        $" The file was opened with {nameof(PdfOpenOptions)}.{nameof(PdfOpenOptions.Strict)}, which refuses a file that needs repair. Open it without {nameof(PdfOpenOptions.Strict)} to let NuxPdf repair it, and read {nameof(PdfDocument)}.{nameof(PdfDocument.Warnings)} to see what was repaired.";

    private readonly bool _strict;
    private List<PdfWarning>? _kept;
    // What is in the list, so that damage which is met again, when a stream is unpacked a second time for
    // one, is listed once.
    private HashSet<PdfWarning>? _known;
    // The warnings that were left out, each by a number made from what it says, so that one which is met
    // again is not counted again. A number takes far less room than the warning: a file made to do harm can
    // have a million of them.
    private Dictionary<ulong, bool>? _omitted;   // and whether it is a repair
    // What Warnings hands out. It is made anew after a warning has come in, so a list that was read earlier
    // does not change.
    private IReadOnlyList<PdfWarning> _snapshot = Array.Empty<PdfWarning>();
    private bool _stale;

    public PdfWarningLog(bool strict) => _strict = strict;

    public bool Strict => _strict;

    /// <summary>Text with its numbers written the same way under every culture.</summary>
    public static string Say(FormattableString text) => FormattableString.Invariant(text);

    /// <summary>Records a warning, or in strict mode throws it. A warning that is in the list already is not added again.</summary>
    /// <param name="kind">What the warning is about.</param>
    /// <param name="message">What was wrong, where, and what was done about it, in full sentences.</param>
    /// <param name="objectNumber">The number of the object it is about, when it is about one.</param>
    /// <param name="offset">Where in the file the problem is, when that is known.</param>
    /// <param name="cause">The exception that told of the problem, if one did. A strict refusal carries it as its inner exception.</param>
    /// <param name="repair">False where nothing of the file is read or saved differently for what the warning tells: see <see cref="FirstRepair"/>.</param>
    public void Add(PdfWarningKind kind, string message, int? objectNumber = null, long? offset = null, Exception? cause = null, bool repair = true)
    {
        if (_strict) throw PdfFormatException.Refusal(message + StrictAdvice, cause);
        if (repair) FirstRepair ??= message;
        Note(kind, message, objectNumber, offset, isRepair: true);
    }

    /// <summary>
    /// The first warning that told of something repaired, left out or read by a guess, or null: the document then
    /// holds what its file holds. A file opened without its owner password is saved only so (NUXPDF-142). Every
    /// warning counts unless the caller says that nothing of the file is read differently for it.
    /// </summary>
    public string? FirstRepair { get; private set; }

    /// <summary>Records a warning also in strict mode: one that is about what was drawn into the document, about a form that it changed or cannot draw, and not about a fault of the file.</summary>
    /// <param name="kind">What the warning is about.</param>
    /// <param name="message">What there is to say, in full sentences.</param>
    /// <param name="objectNumber">The number of the object it is about, when it is about one.</param>
    /// <param name="offset">Where in the file it is, when that is known.</param>
    /// <param name="isRepair">True where it is about a fault all the same, of a file that something was taken from: see <see cref="PdfWarning.IsRepair"/>.</param>
    public void Note(PdfWarningKind kind, string message, int? objectNumber = null, long? offset = null, bool isRepair = false)
    {
        var warning = new PdfWarning(kind, message, objectNumber, offset, isRepair);
        if (_kept is { Count: >= Limit })
        {
            // A hostile file can have a million broken objects. The first ones say what is wrong with it.
            if (_known!.Contains(warning)) return;
            if ((_omitted ??= new Dictionary<ulong, bool>()).TryAdd(Mark(warning), isRepair)) _stale = true;
            return;
        }
        _kept ??= new List<PdfWarning>();
        if (!(_known ??= new HashSet<PdfWarning>()).Add(warning)) return;
        _kept.Add(warning);
        _stale = true;
    }

    /// <summary>
    /// Takes a warning out of the list again: what it told of was set aside before anybody was given the list,
    /// and is read anew, or is no longer so, as a value that was cut off and has been replaced. If it is still so
    /// then, it is warned of again.
    /// </summary>
    public void Withdraw(PdfWarningKind kind, string message, int? objectNumber, long? offset = null)
    {
        var warning = new PdfWarning(kind, message, objectNumber, offset);
        if (_omitted is not null && _omitted.Remove(Mark(warning))) _stale = true;
        if (_known is null || !_known.Remove(warning)) return;
        _kept!.Remove(warning);
        _stale = true;
    }

    // Another in every process, so that a file cannot simply be made with warnings that count as one.
    private static readonly ulong MarkStart = BitConverter.ToUInt64(System.Security.Cryptography.RandomNumberGenerator.GetBytes(8));

    /// <summary>
    /// A number that stands for a warning: the same for equal warnings, and for two that differ the same only
    /// once in many billions of times, which would make the count of those left out one too low.
    /// </summary>
    private static ulong Mark(PdfWarning warning)
    {
        // FNV-1a, 64 bits. Not the hash code of the string, which has 32 bits.
        ulong hash = MarkStart;
        void Mix(ulong value) { for (int i = 0; i < 8; i++) { hash = (hash ^ (value & 0xFF)) * 1099511628211; value >>= 8; } }
        Mix((ulong)warning.Kind);
        Mix(warning.ObjectNumber is { } number ? (ulong)number + 1 : 0);
        Mix(warning.Offset is { } offset ? (ulong)offset + 1 : 0);
        foreach (char c in warning.Message) hash = (hash ^ c) * 1099511628211;
        return hash;
    }

    public IReadOnlyList<PdfWarning> Snapshot()
    {
        if (!_stale) return _snapshot;
        var list = new List<PdfWarning>(_kept!.Count + 1);
        list.AddRange(_kept);
        if (_omitted is { Count: > 0 })
            list.Add(new PdfWarning(PdfWarningKind.WarningsOmitted,
                Say($"{_omitted.Count.ToString("N0", CultureInfo.InvariantCulture)} more warnings were left out: the list keeps the first {Limit.ToString("N0", CultureInfo.InvariantCulture)}. A file with this many is damaged throughout."), null, null, _omitted.ContainsValue(true)));
        _stale = false;
        return _snapshot = list.AsReadOnly();
    }
}
