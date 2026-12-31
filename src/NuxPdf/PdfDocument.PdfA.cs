using System.Text;
using NuxPdf.Objects;
using static NuxPdf.PdfWarningLog;

namespace NuxPdf;

/// <summary>The forms of PDF/A, the standard for files that are to be kept for years, that a document can be saved in: see <see cref="PdfDocument.PdfA"/>. Later versions may have more: give a <c>switch</c> a default.</summary>
public enum PdfALevel
{
    /// <summary>An ordinary PDF. The default.</summary>
    None,
    /// <summary>PDF/A-2u (ISO 19005-2): the file holds all it needs to look the same later, and its text can be searched and copied.</summary>
    A2u,
    /// <summary>PDF/A-3u (ISO 19005-3): the same as <see cref="A2u"/>, and files of any kind may be attached (<see cref="PdfDocument.AttachFile"/>). Electronic invoices such as Factur-X and ZUGFeRD are of this kind.</summary>
    A3u,
}

public sealed partial class PdfDocument
{
    // The limits of PDF/A-2 and PDF/A-3 (ISO 19005-2, 6.1.13), as veraPDF tests them: the bytes of a string and of a name, and the
    // operators q in one another, 28. NuxPdf writes some of its own around what is drawn. A line of text is one string with two bytes for a character.
    internal const int LongestString = 32767;
    private const int LongestName = 127, MostSaves = 25, LongestText = 16000, MostObstacles = 20;
    private const double SmallestPage = 3, LargestPage = 14400;

    /// <summary>
    /// Saves the document as PDF/A, the standard for files that are to be kept. The default is <see cref="PdfALevel.None"/>, an ordinary PDF.
    /// </summary>
    /// <remarks>
    /// <para>Saving adds what PDF/A asks for: the statement that the file is PDF/A, and a description of the colors.
    /// What NuxPdf cannot mend stops the save with <see cref="InvalidOperationException"/>, and nothing is written. The message
    /// names everything that is in the way, each with the first page that has it and with what to do about it.</para>
    /// <para>In the way are: text in a standard font such as Helvetica, which is not in the file (the families that come with NuxPdf, and
    /// fonts you register, are); a character the font lacks; a picture in CMYK; a file attached to PDF/A-2; protection; a document
    /// that was opened from a file, or has pages of one; an object that was asked for through <see cref="Catalog"/>, <see cref="Trailer"/>,
    /// <see cref="PdfPage.Dictionary"/> or another low-level name; and a page smaller than 3 or larger than 14,400 points.</para>
    /// <para>NuxPdf checks what it writes itself, and does not replace a validator. The guide says more on its page about PDF/A.</para>
    /// </remarks>
    /// <example>
    /// <code>
    /// // using NuxPdf; using NuxPdf.Layout;
    /// var doc = new Document { Title = "Annual report", PdfA = PdfALevel.A2u };
    /// doc.AddSection().AddParagraph("To be kept for ten years.");
    /// doc.Save("report.pdf");
    /// </code>
    /// </example>
    /// <exception cref="ArgumentOutOfRangeException">The value is none of <see cref="PdfALevel"/>.</exception>
    public PdfALevel PdfA { get => _pdfA; set => _pdfA = GivenNumber.OneOf(value, "The level of PDF/A", nameof(value)); }
    private PdfALevel _pdfA;

    /// <summary>Whether something in the document came out of a file, or may have been changed as a low-level object: nobody has looked at it.</summary>
    private bool HasPartsFromElsewhere(HashSet<PdfDocument>? seen = null) =>
        _file is not null || HandedOut
        || _importers.Keys.Concat(_placedPages.Keys).Any(source => (seen ??= [this]).Add(source) && source.HasPartsFromElsewhere(seen));

    /// <summary>
    /// Refuses a document that is to be PDF/A or PDF/UA and is not, and gives it what PDF/A asks for and other files do without, when it is
    /// otherwise ready to be written. The statement of what it is is in the metadata: <see cref="WriteMetadata"/>.
    /// </summary>
    /// <returns>What takes it out again.</returns>
    /// <exception cref="InvalidOperationException">Something is in the way. The document is as it was.</exception>
    private Action MeetStandards()
    {
        bool archive = PdfA != PdfALevel.None, accessible = PdfUA != PdfUALevel.None;
        if (!archive && !accessible) return () => { };
        string standard = (archive ? Say($"PDF/A-{PartOfPdfA}u") : "") + (archive && accessible ? " and " : "") + (accessible ? "PDF/UA-1" : "");
        var links = new List<PdfDictionary>();
        var found = FindObstacles(links);
        if (accessible) found.InsertRange(0, FindObstaclesToUA());
        if (found.Count > 0)
            throw new InvalidOperationException(Say($"The document cannot be saved as {standard}, and nothing was saved. ")
                + (found.Count == 1 ? "This is in the way:" : Say($"{found.Count} things are in the way, each named with the first page that has it:"))
                + string.Concat(found.Take(MostObstacles).Select((what, i) => Say($"\n{i + 1}. {what}")))
                + (found.Count > MostObstacles ? Say($"\nThe other {found.Count - MostObstacles} are not listed.") : ""));

        if (!archive) return () => { };
        // The flag for printing, which every annotation has to have. A link draws nothing.
        foreach (var link in links) link.Set("F", 4L);
        var profile = new PdfDictionary();
        profile.Set("N", 3L);
        var intent = new PdfDictionary();
        intent.Set("Type", "OutputIntent");
        intent.Set("S", "GTS_PDFA1");
        intent.SetText("OutputConditionIdentifier", "sRGB IEC61966-2.1");
        intent.SetText("Info", "sRGB IEC61966-2.1");
        intent["DestOutputProfile"] = new PdfRef(PdfStream.Create(SrgbProfile.Make(), compress: true, profile));
        CatalogAsItIs["OutputIntents"] = new PdfArray(new PdfObject[] { intent });
        return () =>
        {
            CatalogAsItIs.Remove("OutputIntents");
            foreach (var link in links) link.Remove("F");
        };
    }

    // Where the warnings are, also for who has a Document of NuxPdf.Layout, which has none itself.
    private const string InWarnings = $"{nameof(PdfDocument)}.{nameof(Warnings)} (of what {nameof(Layout.Document.Render)}() gives, for a {nameof(Layout.Document)})";

    private int PartOfPdfA => PdfA == PdfALevel.A2u ? 2 : 3;

    /// <summary>The statement in the metadata that the file is PDF/A, or nothing.</summary>
    private string PdfAIdentification() => PdfA == PdfALevel.None ? "" : Say(
        $"<rdf:Description rdf:about=\"\" xmlns:pdfaid=\"{XmpPacket.PdfANamespace}\">\n<pdfaid:part>{PartOfPdfA}</pdfaid:part>\n<pdfaid:conformance>U</pdfaid:conformance>\n</rdf:Description>\n");

    // NUXPDF-229. Whether anything was touched since the document was opened or saved, and whether anything was before a save:
    // what a save does itself does not count.
    private bool _touchedSinceSave, _changedAsOpened;
    // What there is to tell of the statements that a file is PDF/A or PDF/UA, by their namespaces, once a save has taken them out.
    private readonly Dictionary<string, string> _marksOut = [];

    /// <summary>
    /// Whether a file that was opened can go on saying that it is PDF/A or PDF/UA when it is saved. If not, takes note of the warning.
    /// </summary>
    /// <param name="standard">The namespace of the statement.</param>
    /// <param name="level">What it says: the part, and the letter of the level where it has one, such as 2B.</param>
    /// <param name="titleOut">The title was cleared.</param>
    /// <param name="longest">The bytes of the longest value of the document information that was changed.</param>
    private bool KeepsMark(string standard, string level, bool titleOut, int longest)
    {
        _marksOut.Remove(standard);   // of a save that failed
        if (WhyNoMark(standard, level, titleOut, longest) is not { } why) return true;
        bool ua = standard == XmpPacket.PdfUaNamespace;
        // A file can have anything there. Only what can be a level is repeated.
        string name = ua ? "PDF/UA" : "PDF/A", called = level.Length <= 3 && level.All(char.IsAsciiLetterOrDigit) ? name + "-" + level : name;
        _marksOut[standard] = Say($"The file that was opened says that it is {called}, and the saved one does not say so any more: {why}. NuxPdf does not check whether such a file is {name} still. Its pages and the rest of its metadata are as they would be otherwise. ")
            + (ua ? $"Where {name} is needed, check the saved file with a validator and read it through, and then say it again with {nameof(AddMetadata)}."
                : $"Where {name} is needed, have the saved file converted and checked by a program that does it, or make the document anew with NuxPdf and set {nameof(PdfA)}.");
        return false;
    }

    /// <summary>Why a file cannot go on saying it, as a part of a sentence, or null when it can. The level is empty when it is not known.</summary>
    private string? WhyNoMark(string standard, string level, bool titleOut, int longest)
    {
        const string Changed = "the document was changed, or something was asked for that it can be changed with, such as its form, its bookmarks or the Graphics of a page",
            Damaged = "the file was damaged, and is saved as it was repaired";
        if (standard == XmpPacket.PdfUaNamespace)
            // The program says it itself: that is its own statement. PDF/UA allows most protection, and any form of a file.
            return _moreMetadata.Exists(one => one.Namespace == standard) ? null
                : _changedAsOpened ? Changed
                : _log.FirstRepair is not null ? Damaged
                : titleOut ? "its title was cleared, which PDF/UA asks for"
                // ISO 14289-1, 7.16.
                : Security.ShutsOutAssistiveSoftware ? $"it is protected without {nameof(PdfPermissions)}.{nameof(PdfPermissions.ExtractForAccessibility)}, which PDF/UA asks for"
                : null;
        // The objects are written as they came, but in the form that NuxPdf gives a file, which parts 2 and 3 allow.
        return Security.WillEncrypt || Security.WasEncrypted ? "the file is or was protected with a password, which PDF/A does not allow"
            : _changedAsOpened ? Changed
            // PDF/A asks for a description of them, which is only written for a document made here.
            : _moreMetadata.Count > 0 ? $"properties were added to its metadata with {nameof(AddMetadata)}"
            : _log.FirstRepair is not null ? Damaged
            : longest > (level.StartsWith('1') ? 65535 : LongestString) ? Say($"a title, author or other value of {longest:N0} bytes was set in {nameof(Info)}, and PDF/A does not allow a text that long")
            : level.StartsWith('1') && CompressObjects ? $"PDF/A-1 does not allow objects that are packed together, as NuxPdf saves them unless {nameof(CompressObjects)} is false"
            : level is "" || level[0] is '1' or '2' or '3' ? null
            : "NuxPdf does not write this part of PDF/A";
    }

    /// <summary>
    /// Everything that keeps the document from being PDF/A, as sentences. Without <see cref="PdfA"/>, what of it keeps it from being PDF/UA too; <see cref="FindObstaclesToUA"/> has the rest of that.
    /// </summary>
    /// <param name="links">Gets the links that lack the flag for printing.</param>
    private List<string> FindObstacles(List<PdfDictionary> links)
    {
        var found = new List<string>();
        // What both standards ask for is looked for once, and what only PDF/A asks for where the document is to be that.
        bool archive = PdfA != PdfALevel.None;
        string standard = archive ? "PDF/A" : "PDF/UA", setting = archive ? nameof(PdfA) : nameof(PdfUA);
        if (archive && Security.WillEncrypt) found.Add($"The document is protected with a password, which PDF/A does not allow. Leave out {nameof(Security)}.{nameof(PdfSecurity.Encrypt)}.");
        if (PdfA == PdfALevel.A2u && (_attached?.Count ?? 0) / 2 + _filesOfTags is > 0 and var files)
            found.Add(Say($"The document has {files} attached file{(files == 1 ? "" : "s")}, and PDF/A-2 takes only files that are PDF/A themselves, which NuxPdf does not check. Use {nameof(PdfALevel)}.{nameof(PdfALevel.A3u)}, which takes any, or import without {nameof(PdfImportOptions)}.{nameof(PdfImportOptions.AttachedFiles)} where they came with pages."));
        if (_file is not null)
            found.Add($"The document was opened from a file. NuxPdf saves as {standard} only what it made itself, as it does not check what is in a file. Save it with {setting} left at {(archive ? nameof(PdfALevel) : nameof(PdfUALevel))}.None.");
        else if (HandedOut)
            found.Add($"A low-level object of the document was asked for, with {nameof(Catalog)}, {nameof(Trailer)}, a {nameof(PdfPage.Dictionary)} or the {nameof(PdfStructureElement.Attributes)} of a tag for one, and NuxPdf does not check what a program changes there. Make the document without them.");
        else
        {
            const string Elsewhere = " a document that was opened from a file, or from one whose low-level objects were asked for. NuxPdf does not check what is in them. ";
            int page = _pages.FindIndex(p => p.From is { } source && source.HasPartsFromElsewhere([this]));
            if (page >= 0) found.Add(Say($"Page {page + 1} was imported from{Elsewhere}Leave those pages out."));
            // What came with a page, such as the fields of a form or layers, can be there when the page is not.
            else if (_importers.Keys.Any(source => source.HasPartsFromElsewhere([this])))
                found.Add($"Pages were imported and removed again that came from{Elsewhere}What came with them can still be in the document. Make it without importing them.");
            if (_placedPages.Keys.Any(source => source.HasPartsFromElsewhere([this])))
                found.Add($"A page was drawn on a page of this document, with {nameof(PdfGraphics.DrawPage)}, that came from{Elsewhere}Make the document without it.");
        }
        // What is in such a document would be read here for the first time, and could be anything.
        if (found.Count > 0 && HasPartsFromElsewhere()) return found;

        // Each object once, the pages first: so an obstacle is found on the first page that has it.
        var seen = new HashSet<PdfObject>(ReferenceEqualityComparer.Instance);
        var told = new HashSet<string>();
        // The same text or name is in several places of a file, the name of an attached file in three.
        var tooLong = new HashSet<string>();
        for (int i = 0; i < _pages.Count; i++)
        {
            var page = _pages[i];
            string where = Say($"Page {i + 1}");
            if (page.LacksCharacterOf is { } lacking) Tell(where, $" has a character that its font lacks ({lacking}). Use a font that has it. {InWarnings} names the character.");
            Look(page.Dict["Resources"], where, inPage: true);
            Look(page.Dict["Annots"], where, inPage: true);
            if (!archive) continue;
            var (width, height) = (page.Size.Width, page.Size.Height);
            if (Math.Min(width, height) < SmallestPage || Math.Max(width, height) > LargestPage)
                Tell(where, Say($" is {width:0.##} by {height:0.##} points. Give it a size of {SmallestPage} to {LargestPage:N0} points each way."));
            if (page.DeepestSave > MostSaves) Tell(where, Say($" has {page.DeepestSave} calls of Graphics.Save() in one another. Call Restore() before the next: at most {MostSaves} are possible."));
            if (page.LongestText > LongestText) Tell(where, Say($" has a line of text of {page.LongestText:N0} characters. Divide it: at most {LongestText:N0} are possible in one line."));
        }
        Look(CatalogAsItIs, "The document", inPage: false);
        Look(TrailerAsItIs, "The document", inPage: false);
        return found;

        void Tell(string where, string what) { if (told.Add(what)) found.Add(where + what); }

        void Look(PdfObject? start, string where, bool inPage)
        {
            var open = new Stack<(PdfObject What, string Key)>();
            if (start is not null) open.Push((start, ""));
            while (open.TryPop(out var next))
            {
                var o = next.What.Resolve();
                if (archive && o is PdfString text && text.Bytes.Length > LongestString && tooLong.Add(text.ToText()))
                    Tell(where, Say($" has a text of {text.Bytes.Length:N0} bytes (/{next.Key}), such as a title, a description, the address of a link or the value of a field. Make it shorter: at most {LongestString:N0} are possible."));
                else if (archive && o is PdfName name) CheckName(name.Value, where);
                if (o is not (PdfArray or PdfDictionary or PdfStream) || !seen.Add(o)) continue;
                if (o is PdfArray array) { foreach (var item in array.Items) open.Push((item, next.Key)); continue; }
                var dict = (o as PdfStream)?.Dictionary ?? (PdfDictionary)o;
                Check(dict, where, inPage);
                // The look of a field names all fonts of the form as its own. Only those it draws with have to be in the file.
                if (inPage && o is PdfStream look && dict.GetName("Subtype") == "Form" && dict.GetDict("Resources")?.GetDict("Font") is { } fonts)
                {
                    seen.Add(fonts);
                    string content = Encoding.Latin1.GetString(look.Decode());
                    foreach (var (key, font) in fonts.Entries)
                        if (content.Contains(PdfName.Token(key) + " ", StringComparison.Ordinal)) open.Push((font, key));
                }
                foreach (var (key, value) in dict.Entries)
                {
                    if (archive) CheckName(key, where);
                    // From an annotation to its page, and from there to all others.
                    if (!inPage || key is not ("P" or "Parent" or "Dest" or "A") || key == "A" && dict.GetDict("A")?.GetName("S") == "URI") open.Push((value, key));
                }
            }
        }

        void CheckName(string name, string where)
        {
            // Three bytes at most for each char of a name.
            if (name.Length > LongestName / 3 && Encoding.UTF8.GetByteCount(name) > LongestName)
                Tell(where, Say($" has a name of more than {LongestName} bytes, such as the name of a font or of a tag: \"{name[..30]}...\". Make it shorter."));
        }

        void Check(PdfDictionary dict, string where, bool inPage)
        {
            string? kind = dict.GetName("Subtype");
            if (kind == "Link" && !dict.ContainsKey("F")) links.Add(dict);
            // What NuxPdf made itself: nothing else comes this far.
            if (archive && PdfComment.IsMade(kind) && dict.GetName("Type") == "Annot" && (dict.GetInt("F") & 4) == 0)
                Tell(where, $" has a comment that is not printed, and PDF/A has only comments that are. Leave out {nameof(PdfComment.Prints)} = false.");
            if (dict.Get("NeedAppearances") is PdfBool { Value: true })
                Tell(where, $" has a form field with a value that could not be drawn, and leaves that to the viewer. {InWarnings} names the field and says why.");
            if (archive && kind == "Image" && dict.GetName("ColorSpace") == "DeviceCMYK")
                Tell(where, " has a JPEG picture in CMYK, the colors of a printing press. NuxPdf writes PDF/A with the colors of a screen. Save the picture as RGB.");
            // The fonts that a form offers for typing are not drawn with.
            if (!inPage || dict.GetName("Type") != "Font" || kind is not ("Type1" or "TrueType" or "Type0")) return;
            var font = (dict.GetArray("DescendantFonts")?.Items[0].Resolve() as PdfDictionary) ?? dict;
            string called = font.GetName("BaseFont") ?? "";
            var about = font.GetDict("FontDescriptor");
            if (about is null || !(about.ContainsKey("FontFile") || about.ContainsKey("FontFile2") || about.ContainsKey("FontFile3")))
            {
                string? instead = called.StartsWith("Times", StringComparison.Ordinal) ? nameof(PdfFontFamily.Tinos)
                    : called.StartsWith("Courier", StringComparison.Ordinal) ? nameof(PdfFontFamily.Cousine)
                    : called.StartsWith("Helvetica", StringComparison.Ordinal) ? nameof(PdfFontFamily.Arimo) : null;
                Tell(where, $" has text in {called}, a standard font, which is not in the file. Use " + (instead is null ? "a font of your own that has these characters."
                    : $"{nameof(PdfFontFamily)}.{instead}, whose letters are as wide, or a font of your own."));
            }
        }
    }
}
