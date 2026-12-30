using System.Text.RegularExpressions;
using NuxPdf.Objects;
using static NuxPdf.PdfWarningLog;

namespace NuxPdf;

/// <summary>The forms of PDF/UA, the standard for files that people who use a screen reader can read, that a document can be saved in: see <see cref="PdfDocument.PdfUA"/>.</summary>
public enum PdfUALevel
{
    /// <summary>The file does not say that it is PDF/UA. The default.</summary>
    None,
    /// <summary>PDF/UA-1 (ISO 14289-1).</summary>
    UA1,
}

public sealed partial class PdfDocument
{
    /// <summary>
    /// Saves the document as PDF/UA, the standard for files that people who use a screen reader can read: the file says that it is, and is not saved where
    /// NuxPdf can see that it is not. The default is <see cref="PdfUALevel.None"/>. It can be set together with <see cref="PdfA"/>.
    /// </summary>
    /// <remarks>
    /// <para>What is in the way stops the save with <see cref="InvalidOperationException"/>, and nothing is written. The message
    /// names everything, each with the first page that has it and with what to do about it.</para>
    /// <para>In the way are: no title; no language, or one that nobody named; no tags; headings that leave out a level; a picture whose description is null (an
    /// empty one says that it is decoration); a form field that nothing says the purpose of; something drawn that has no tag and is not marked as decoration; a
    /// standard font such as Helvetica; a character the font lacks; protection that shuts out screen readers; pages of a document without tags, or of one that was opened; and a document that was itself
    /// opened from a file, or whose low-level objects were asked for.</para>
    /// <para>By setting it you state that the file is PDF/UA. Whether a description fits its picture, the headings are the right ones and the order makes sense, only
    /// a person can tell: read the file through, best with a screen reader. Set it before you add form fields to pages you draw, so that they get tags.</para>
    /// </remarks>
    /// <example>
    /// <code>
    /// // using NuxPdf; using NuxPdf.Layout;
    /// var doc = new Document { Title = "Annual report", Language = "en-GB", PdfUA = PdfUALevel.UA1 };
    /// doc.AddSection().AddHeading("Annual report");
    /// doc.Save("report.pdf");
    /// </code>
    /// </example>
    /// <exception cref="ArgumentOutOfRangeException">The value is none of <see cref="PdfUALevel"/>.</exception>
    public PdfUALevel PdfUA { get => _pdfUA; set => _pdfUA = GivenNumber.OneOf(value, "The level of PDF/UA", nameof(value)); }
    private PdfUALevel _pdfUA;

    /// <summary>Whether a tag may be in another, by their types: only those the standard names (ISO 32000-1, 14.8.4), and the parts of a table or a list only in one.</summary>
    private static bool Fits(string type, string? within) => type switch
    {
        "THead" or "TBody" or "TFoot" => within is "Table",
        "TR" => within is "Table" or "THead" or "TBody" or "TFoot",
        "TH" or "TD" => within is "TR",
        "LI" => within is "L",
        "LBody" => within is "LI",
        "TOCI" => within is "TOC",
        "Document" or "Part" or "Art" or "Sect" or "Div" or "BlockQuote" or "Caption" or "TOC" or "Index" or "NonStruct" or "Private" or "P" or "H1" or "H2" or "H3" or "H4" or "H5" or "H6"
            or "L" or "Lbl" or "Table" or "Span" or "Quote" or "Note" or "Reference" or "BibEntry" or "Code" or "Link" or "Annot" or "Ruby" or "RB" or "RT" or "RP" or "Warichu" or "WT" or "WP"
            or "Figure" or "Formula" or "Form" => within switch
            {
                "Table" => type is "Caption",
                "THead" or "TBody" or "TFoot" or "TR" => false,
                "L" => type is "L" or "Caption",
                "LI" => type is "Lbl",
                "TOC" => type is "TOC" or "Caption",
                _ => true,
            },
        _ => false,
    };

    /// <summary>Whether a text is the name of a language as a file can have it (RFC 3066): "en", "en-US". Whether there is such a language is not looked up.</summary>
    [GeneratedRegex(@"\A[a-zA-Z]{1,8}(-[a-zA-Z0-9]{1,8})*\z")]
    private static partial Regex LanguageTag();
    internal static bool IsLanguage(string name) => LanguageTag().IsMatch(name);

    /// <summary>What keeps the document from being PDF/UA-1, as sentences, but for what <see cref="FindObstacles"/> looks for.</summary>
    private List<string> FindObstaclesToUA()
    {
        const string NoLanguage = "is no name of a language that a file can have. Write it like \"en\" or \"en-US\": letters, and further parts after a hyphen, without spaces.";
        var found = new List<string>();
        // That is the whole answer for such a document, and the other list has it.
        if (_file is not null) return found;
        // Nor is there anything to mend in one that is made of the pages of others without tags.
        const string TagsStayBehind = "imported without tags, as its document has none for it, or more than NuxPdf reads. ";
        if (_pages.Count > 0 && _pages.TrueForAll(page => page.Imported && !page.TagsCame))
            return [$"Every page was {TagsStayBehind}Tag those documents, make one {nameof(Layout.Document)} of all, or save this one with {nameof(PdfUA)} set to {nameof(PdfUALevel)}.{nameof(PdfUALevel.None)}."];
        if (string.IsNullOrWhiteSpace(Info.Title)) found.Add("The document has no title, which a screen reader says first. Set Title.");
        if (string.IsNullOrWhiteSpace(Language)) found.Add("The document has no language, so a screen reader does not know how to say its words. Set Language, such as \"en-GB\".");
        else if (LanguageGuessed) found.Add($"Nobody named the language of the document, and a screen reader would read it as American English. Set Language, also where it is \"{Language}\".");
        else if (!LanguageTag().IsMatch(Language)) found.Add($"The language of the document, \"{PdfForm.Cut(Language)}\", {NoLanguage}");
        // PDF/A allows no protection at all, and says so.
        if (PdfA == PdfALevel.None && Security.ShutsOutAssistiveSoftware) found.Add($"The document is protected without {nameof(PdfPermissions)}.{nameof(PdfPermissions.ExtractForAccessibility)}, which screen readers go by. Add it to the permissions.");

        First(page => page.Imported && !page.TagsCame, $"was {TagsStayBehind}Tag that document, or make its content in this one.");
        First(page => Comments(page).Any(comment => string.IsNullOrWhiteSpace(comment.GetText("Contents"))), $"has a comment without a text, of which a screen reader can say nothing. Give the {nameof(PdfComment)} a text.");
        if (_structure is null || TagsUnwanted)
            found.Add($"The document has no tags. Leave {nameof(Layout.Document)}.{nameof(Layout.Document.Tagged)} true, or tag what you draw with {nameof(Structure)} and {nameof(PdfGraphics.BeginMarkedContent)}.");
        First(page => page.PictureWithoutWords, $"has a picture without a description. Set its {nameof(Layout.ImageBlock.AltText)} to what the picture tells, or to \"\" where it is decoration.");
        if (First(page => page.FieldWithoutWords is not null, "has the ") is { FieldWithoutWords: { } field })
            found[^1] += (field is Layout.RadioButton { Value: var button } ? $"radio button \"{PdfForm.Cut(button)}\" of the " : "") + $"form field \"{PdfForm.Cut(field.Name)}\", and nothing says what it is for. "
                + $"Give it a {nameof(Layout.FormField.Description)}, as in Add(new {field.GetType().Name}(...) {{ {nameof(Layout.FormField.Description)} = \"...\" }}), or put it into a line of text with AddField, right {(field.IsButton ? "before" : "after")} the words that say it.";
        if (_structure is null) return found;
        First(page => page.DrawnWithoutTag, $"has something drawn that a screen reader is told nothing of. Draw it between {nameof(PdfGraphics.BeginMarkedContent)} and {nameof(PdfGraphics.EndMarkedContent)}, or, where it is decoration, after {nameof(PdfGraphics.BeginArtifact)}.");
        First(page => HasUntagged(page, "Link"), $"has a link without a tag, made with {nameof(PdfPage)}.{nameof(PdfPage.AddLink)}. Make it in a {nameof(Layout.Document)}.");
        First(page => HasUntagged(page, "Widget"), $"has a form field without a tag. Set {nameof(PdfUA)} before you add it.");
        First(page => Comments(page).Any(comment => !comment.ContainsKey("StructParent")), $"has a comment without a tag. Set {nameof(PdfUA)} before you add it.");

        // The tags in the order in which they are read. Those of removed pages alone are not in the file.
        int last = 0;
        var told = new HashSet<string>();
        var open = new Stack<PdfStructureElement>([_structure.Root]);
        while (open.TryPop(out var tag))
        {
            if (!Fits(tag.Type, tag.Parent?.Type)) Tell(tag.Type, $"has a tag of the type \"{PdfForm.Cut(tag.Type)}\" where PDF/UA has none{(tag.Parent is { } within ? $", in one of the type \"{PdfForm.Cut(within.Type)}\"" : "")}. Use another, such as P.");
            if (tag.Language is { } language && !LanguageTag().IsMatch(language)) Tell("language", $"has a tag of the type {tag.Type} whose {nameof(PdfStructureElement.Language)}, \"{PdfForm.Cut(language)}\", {NoLanguage}");
            if (tag.Type == "Form" && !(tag.Kids is [PdfStructureElement.Annotation { Annot.Value: PdfDictionary held }] && held.GetName("Subtype") == "Widget")) Tell("Form", "has a tag of the type Form that does not hold a form field and nothing else. Use another, such as P: a field gets its tag by itself.");
            if (tag.Type is ['H', >= '1' and <= '6' and var digit])
            {
                int level = digit - '0';
                if (level > last + 1) Tell("heading", Say($"has a heading of level {level} ") + (last == 0 ? "as the first of the document. Begin with level 1" : Say($"beneath one of level {last}. Leave out no level")) + "; a heading without text is none.");
                last = level;
            }
            if (tag.Type == "Note" && tag.Id is null) Tell("Note", $"has a tag of the type Note without a name of its own, which only NuxPdf gives. Make the note with {nameof(Layout.Paragraph)}.{nameof(Layout.Paragraph.AddFootnote)}.");
            if (tag.Type == "TH" && tag.OwnAttributes is null) Tell("TH", $"has a header cell of a table that does not say what it is the header of, which only a {nameof(Layout.Table)} does. Make the table in a {nameof(Layout.Document)}.");
            // The cells of a Layout.Table that cover more than one place say so. What a program tags itself cannot.
            if (tag.Type == "Table" && Parts(tag).SelectMany(part => part.Type == "TR" ? [part] : Parts(part)).Select(row => Parts(row).ToList()).ToList() is { Count: > 0 } rows
                && rows.Exists(row => row.Count != rows[0].Count) && rows.TrueForAll(row => row.TrueForAll(cell => cell.OwnAttributes is null)))
                Tell("Table", "has a table whose rows do not have the same number of cells. Give each as many as the others, with empty ones where need be.");
            if (tag.Type is "Figure" or "Formula" && string.IsNullOrWhiteSpace(tag.AltText)) Tell("Figure", $"has a tag of the type {tag.Type} without a description. Set its {nameof(PdfStructureElement.AltText)}.");
            foreach (var part in Parts(tag).Reverse()) open.Push(part);

            // Of each kind the first.
            void Tell(string kind, string what) { if (told.Add(kind)) found.Add(PageOf(tag) + " " + what); }
        }
        return found;

        static IEnumerable<PdfStructureElement> Parts(PdfStructureElement tag) => tag.Kids.OfType<PdfStructureElement>().Where(part => part.Written);

        PdfPage? First(Predicate<PdfPage> has, string what)
        {
            int at = _pages.FindIndex(has);
            if (at < 0) return null;
            found.Add(Say($"Page {at + 1} {what}"));
            return _pages[at];
        }

        static bool HasUntagged(PdfPage page, string kind) => page.Dict.GetArray("Annots")?.Items.Exists(item =>
            item.Resolve() is PdfDictionary annotation && annotation.GetName("Subtype") == kind && !annotation.ContainsKey("StructParent")) == true;

        static IEnumerable<PdfDictionary> Comments(PdfPage page) => (page.Dict.GetArray("Annots")?.Items ?? []).Select(item => item.Resolve()).OfType<PdfDictionary>().Where(one => PdfComment.IsMade(one.GetName("Subtype")));

        string PageOf(PdfStructureElement tag)
        {
            var within = new Stack<PdfStructureElement>([tag]);
            while (within.TryPop(out var one))
                foreach (var kid in one.Kids)
                    if (kid is PdfStructureElement.Content { Page: var page } && _pages.IndexOf(page) is >= 0 and var at) return Say($"Page {at + 1}");
                    else if (kid is PdfStructureElement more) within.Push(more);
            return "The document";
        }
    }
}
