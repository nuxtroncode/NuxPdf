using NuxPdf.Objects;

namespace NuxPdf;

public sealed partial class PdfDocument
{
    // What AttachedFiles found, kept for as long as the document is as it was opened.
    private (List<PdfObject> Files, bool All)? _attachedAsOpened;

    /// <summary>
    /// The files that are attached to the document as a whole, each once, as the catalog names them: in the tree of
    /// attached files (<c>/Names</c>, <c>/EmbeddedFiles</c>) and among the associated files (<c>/AF</c>). An entry
    /// that leads to no dictionary is no file. What the files hold is not read.
    /// </summary>
    /// <returns>The entries, and whether the lists were read to their end.</returns>
    private (List<PdfObject> Files, bool All) AttachedFiles()
    {
        if (AsOpened && _attachedAsOpened is { } known) return known;
        // A tree can lead back to itself, and be made to have no end in sight. Each node and list is read once.
        int left = 1_000_000;
        var files = new List<PdfObject>();
        var seen = new HashSet<PdfObject>(ReferenceEqualityComparer.Instance);
        void Take(PdfObject file) { if (seen.Add(file) && file.Resolve() is PdfDictionary) files.Add(file); }
        bool all = true;
        try
        {
            if (CatalogAsItIs.GetArray("AF") is { } associated)
                foreach (var file in associated.Items)
                {
                    if (left-- <= 0) break;
                    Take(file);
                }
            var open = new Stack<PdfObject>();
            if (CatalogAsItIs.GetDict("Names")?["EmbeddedFiles"] is { } tree) open.Push(tree);
            while (left > 0 && open.TryPop(out var next))
            {
                left--;
                if (next.Resolve() is not PdfDictionary node || !seen.Add(node)) continue;
                // A name and its file, in turn.
                if (node.GetArray("Names") is { } pairs && seen.Add(pairs))
                    for (int i = 1; i < pairs.Count && left-- > 0; i += 2) Take(pairs.Items[i]);
                if (node.GetArray("Kids") is { } kids && seen.Add(kids))
                    for (int i = 0; i < kids.Count && left-- > 0; i++) open.Push(kids.Items[i]);
            }
            all = left > 0;
        }
        catch (PdfFormatException)
        {
            // A source in strict mode, or one that unpacks to too much. The pages have come without these lists.
            all = false;
        }
        if (AsOpened) _attachedAsOpened = (files, all);
        return (files, all);
    }

    private sealed partial class Importer
    {
        private bool _toldOfAttachments;

        /// <summary>
        /// Warns, once for a source, that its attached files stay behind. One that a page leads to, by an annotation
        /// for a file or as an associated file of the page, has come with the page and is not counted.
        /// </summary>
        /// <param name="page">The number of the first page that came, in the target.</param>
        /// <param name="ofTags">The files that tags name, which can be in no list of the document.</param>
        /// <param name="asked">They were asked for, and all pages came in the call.</param>
        public void TellOfAttachments(int page, bool asked, List<PdfObject>? ofTags)
        {
            if (_toldOfAttachments) return;
            _toldOfAttachments = true;
            var (files, all) = _source.AttachedFiles();
            var each = new HashSet<PdfObject>(ReferenceEqualityComparer.Instance);
            int count = (ofTags is null ? files : files.Concat(ofTags)).Count(file => each.Add(file.Resolve()) && !(file is PdfRef named && _map.ContainsKey(named)) && !_filesBrought.ContainsKey(file.Resolve()));
            if (count == 0 && all) return;
            bool one = count == 1;
            string what = count == 0 ? "may have attached files" : PdfWarningLog.Say($"has {(all ? "" : "at least ")}{count:N0} attached file{(one ? "" : "s")}");
            _target._log.Note(PdfWarningKind.AttachmentsNotImported, PdfWarningLog.Say(
                $"The document that page {page} of this one was imported from {what} that {(one ? "was" : "were")} left behind: ")
                + (asked ? $"NuxPdf found no data in {(one ? "it" : "them")} that it can copy."
                    : $"importing copies pages, and what is attached to a document as a whole belongs to none of them. To keep {(one ? "it" : "them")}, import all pages of the document in one call with {nameof(PdfImportOptions)}.{nameof(PdfImportOptions.AttachedFiles)} set to true, and look first at what it brings if the file is from somebody you do not know."));
        }
    }
}
