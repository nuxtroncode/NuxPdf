using NuxPdf.Objects;
using NuxPdf.Reading;

namespace NuxPdf;

public sealed partial class PdfPage
{
    // Streams of content are put together up to this size, since some programs end one in the middle of an operator. Larger ones are gone through one by one.
    private const int TakenTogether = 1 << 20, MostAnnotations = 20_000;

    private bool _textWasRead;

    /// <summary>Reads the text of a page of a file that was opened: its words and lines, and where each stands.</summary>
    /// <remarks>
    /// <para>Characters come from what the file tells of its fonts. One that the file does not explain is given as U+FFFD (�). What a file
    /// tells wrongly is read wrongly, and nothing says so. The text of a comment that was added here is left out until the document was saved and opened again. Text
    /// that is hidden from the eye, white on white or beneath a picture, is read like any other.</para>
    /// <para>NuxPdf does not read pictures: see <see cref="PdfPageText.LooksScanned"/>.</para>
    /// </remarks>
    /// <exception cref="PdfPasswordException">The file does not permit copying its text, and was opened without its owner password.</exception>
    /// <exception cref="PdfFormatException">
    /// The page takes more time or memory to read than NuxPdf gives a page, or something in it unpacks to more than
    /// <see cref="PdfOpenOptions.MaxDecodedSize"/>. Part of a text is never given for the whole. For a file that was opened with
    /// <see cref="PdfOpenOptions.Strict"/>: what the page draws is damaged.
    /// </exception>
    /// <exception cref="InvalidOperationException">The page was made, imported or drawn on here. Save the document, open what was saved, and read that.</exception>
    public PdfPageText ReadText()
    {
        using var turn = Document.TakeTurn();
        if (!Document.Security.Permissions.HasFlag(PdfPermissions.CopyContent)) Document.Security.RequirePermissionToCopy("read its text");
        if (!_ofAFile || From is not null) throw new InvalidOperationException("The text of a page can be read from a file only, and this page was made or imported here. Save the document, open what was saved, and read its page.");
        if (_drawnOn) throw new InvalidOperationException("This page was drawn on, and its text can be read from a file only. Read the text before you draw on the page, or save the document, open what was saved, and read its page.");
        var work = new ReadingWork(Document, Document.PlaceOf(this) + 1, counts: !_textWasRead);
        _textWasRead = true;
        Document.ReadFonts.LetGo();
        double[] m = DisplayMatrix;
        // The other way round: from the page of the file to the page as it is shown.
        double by = m[0] * m[3] - m[1] * m[2];
        double[] back = [m[3] / by, -m[1] / by, -m[2] / by, m[0] / by, (m[2] * m[5] - m[3] * m[4]) / by, (m[1] * m[4] - m[0] * m[5]) / by];
        var read = new ShownLetters(Width, Height, Document.ReadFonts, Document.HiddenLayers(), work);
        read.Read(ContentToRead(work), Dict.GetDict("Resources"), back);
        if (Dict.GetArray("Annots") is { } annotations)
        {
            for (int i = 0; i < Math.Min(annotations.Count, MostAnnotations); i++)
            {
                work.Take(50);
                // What is hidden or never shown on a screen, and notes that open.
                if (annotations[i] is not PdfDictionary annotation || (annotation.GetInt("F") & (2 | 32)) != 0 || annotation.GetName("Subtype") == "Popup" || annotation.GetArray("Rect") is not { Count: >= 4 } rect || read.IsHidden(annotation.Entries.GetValueOrDefault("OC"))) continue;
                var shown = annotation.GetDict("AP")?.Get("N");
                if (shown is PdfDictionary states) shown = annotation.GetName("AS") is { } state ? states.Get(state) : null;
                if (shown is PdfStream form) read.ReadAppearance(form, rect, back, Document.CatalogAsItIs.GetDict("AcroForm")?.GetDict("DR"));
            }
        }
        var lines = PageLines.Of(read.Letters, Document.TagOrder(Dict), Layout.LayoutEngine.IsRightToLeft(Document.Language), work);
        return new PdfPageText(lines, lines.Count == 0 && read.PictureShare >= 0.5);
    }

    private IEnumerable<byte[]> ContentToRead(ReadingWork work)
    {
        var streams = Streams();
        using var together = new MemoryStream();
        for (int i = 0; i < streams.Count; i++)
        {
            work.Take(20);
            if (streams[i] is not PdfStream stream || work.DataOf(stream, ReadingWork.MostContent, "the content") is not { } data) continue;
            if (streams.Count == 1 || data.Length > TakenTogether)
            {
                if (together.Length > 0) { yield return together.ToArray(); together.SetLength(0); }
                yield return data;
                continue;
            }
            together.Write(data);
            together.WriteByte((byte)'\n');
            if (together.Length > TakenTogether) { yield return together.ToArray(); together.SetLength(0); }
        }
        if (together.Length > 0) yield return together.ToArray();
    }
}

public sealed partial class PdfDocument
{
    internal FontsRead ReadFonts { get; } = new();

    // All pages of a file together, each counted the first time it is read: pages can share what they draw, and a small file can have
    // a hundred thousand pages of the same. It goes with the size of the file and the number of pages, so a mailing with a letterhead stays below it.
    internal long StepsOfReading;
    internal long MostStepsOfReading => 1_000_000_000 + 200L * (_file?.Length ?? 0) + 100_000L * _pages.Count;

    private HashSet<PdfObject>? _hiddenLayers;
    private Dictionary<PdfObject, Dictionary<int, int>>? _tagOrder;

    /// <summary>The layers that are off when the file is opened: a viewer shows nothing of them.</summary>
    internal HashSet<PdfObject> HiddenLayers()
    {
        if (_hiddenLayers is not null) return _hiddenLayers;
        _hiddenLayers = new(ReferenceEqualityComparer.Instance);
        var config = CatalogAsItIs.GetDict("OCProperties")?.GetDict("D");
        if (config?.GetName("BaseState") == "OFF" && CatalogAsItIs.GetDict("OCProperties")?.GetArray("OCGs") is { } all) foreach (var one in all) _hiddenLayers.Add(one.Resolve());
        if (config?.GetArray("ON") is { } on) foreach (var one in on) _hiddenLayers.Remove(one.Resolve());
        if (config?.GetArray("OFF") is { } off) foreach (var one in off) _hiddenLayers.Add(one.Resolve());
        return _hiddenLayers;
    }

    /// <summary>For each number of marked content of a page its place in the order of the tags, or null for a page without tags.</summary>
    internal Dictionary<int, int>? TagOrder(PdfDictionary page)
    {
        if (_tagOrder is null)
        {
            _tagOrder = new(ReferenceEqualityComparer.Instance);
            var seen = new HashSet<PdfObject>(ReferenceEqualityComparer.Instance);
            var todo = new Stack<(PdfObject What, PdfObject? Page)>();
            int order = 0;
            if (CatalogAsItIs.GetDict("StructTreeRoot") is { } root) todo.Push((root, null));
            void Mark(PdfObject? on, PdfObject? number)
            {
                if (on is null || number is not PdfNumber n) return;
                if (!_tagOrder.TryGetValue(on, out var its)) _tagOrder[on] = its = [];
                its.TryAdd(n.AsInt, order++);
            }
            for (int steps = 0; steps < 10_000_000 && todo.TryPop(out var next); steps++)
            {
                var (what, on) = next;
                switch (what.Resolve())
                {
                    case PdfNumber number: Mark(on, number); break;
                    case PdfArray many: if (seen.Add(many)) for (int i = many.Count - 1; i >= 0; i--) todo.Push((many.Items[i], on)); break;
                    case PdfDictionary tag:
                        on = tag.Get("Pg") ?? on;
                        if (tag.GetName("Type") == "MCR") { if (!tag.ContainsKey("Stm")) Mark(on, tag.Get("MCID")); }
                        else if (tag.GetName("Type") != "OBJR" && seen.Add(tag) && tag.Get("K") is { } kids) todo.Push((kids, on));
                        break;
                }
            }
        }
        return _tagOrder.GetValueOrDefault(page);
    }
}
