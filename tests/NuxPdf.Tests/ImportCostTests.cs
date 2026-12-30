using System.Text;
using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// NUXPDF-97. Importing a file a page a call costs by the pages imported. Every call used to read every page of
/// the source again, to see which annotations belong to pages that were not imported: 20,000 pages took 40 seconds,
/// and all of them in one call a tenth of a second. A source that is as it was opened cannot have changed, so its
/// pages are read once. A source that may have changed is read again in every call, as before, and the two ways give
/// the same copies.
/// </summary>
public static class ImportCostTests
{
    /// <summary>
    /// So many pages, as a file from a stranger may have them. Each has resources that are an object of their own, a
    /// note, a link to the next page, and a link that hides the note of the next page: an annotation of another page,
    /// which stays behind until its page is imported.
    /// </summary>
    private static byte[] Pages(int count)
    {
        var objects = new List<string>
        {
            "<</Type /Catalog /Pages 2 0 R>>",
            $"<</Type /Pages /Kids [{string.Join(' ', Enumerable.Range(0, count).Select(k => 4 + 5 * k + " 0 R"))}] /Count {count}>>",
            RawPdf.Stream("", "0 0 1 1 re f"u8.ToArray()),
        };
        for (int k = 0; k < count; k++)
        {
            int page = 4 + 5 * k, next = 4 + 5 * ((k + 1) % count);
            objects.Add($"<</Type /Page /Parent 2 0 R /MediaBox [0 0 600 800] /Resources {page + 1} 0 R /Contents 3 0 R /Annots [{page + 2} 0 R {page + 3} 0 R {page + 4} 0 R]>>");
            objects.Add("<</ProcSet [/PDF]>>");
            objects.Add($"<</Type /Annot /Subtype /Text /Rect [10 10 30 30] /Contents (NOTE-{k}-END)>>");
            objects.Add($"<</Type /Annot /Subtype /Link /Rect [40 10 60 30] /Dest [{next} 0 R /Fit]>>");
            objects.Add($"<</Type /Annot /Subtype /Link /Rect [70 10 90 30] /A <</S /Hide /T {next + 2} 0 R>>>>");
        }
        return RawPdf.Build("/Root 1 0 R", [.. objects]);
    }

    private static List<PdfDictionary> Annotations(PdfPage page) =>
        page.Dictionary.GetArray("Annots")?.Items.Select(item => (PdfDictionary)item.Resolve()).ToList() ?? [];

    /// <summary>What importing the pages one in a call costs, after a look at the copies.</summary>
    private static (double Seconds, long Bytes) CostOfAPageACall(int count, bool oneTarget)
    {
        var source = PdfDocument.Open(Pages(count));
        var target = new PdfDocument();
        var singles = new List<PdfDocument>();
        var cost = ThreadCpu.Cost(() =>
        {
            for (int i = 0; i < count; i++)
            {
                var into = oneTarget ? target : new PdfDocument();
                into.ImportPages(source, i, 1);
                // Of the documents of one page each, three are looked at.
                if (!oneTarget && (i < 2 || i == count - 1)) singles.Add(into);
            }
        });
        True(source.AsOpened, "the source is as it was opened: its pages were read once");
        // Counted, which no busy machine changes: each page is asked once when the pages are read, and once more
        // by the call that brings the last of them into one document. It was every page in every call.
        True(source.PagesAskedByImports <= 2L * count, $"{count} pages a page a call: the imports asked a page of the source something {source.PagesAskedByImports} times");

        if (oneTarget)
        {
            var back = RoundTrip(target);
            Equal(count, back.Pages.Count, "pages:");
            for (int i = 0; i < count; i++)
            {
                var annotations = Annotations(back.Pages[i]);
                var next = back.Pages[(i + 1) % count];
                Equal(3, annotations.Count, $"annotations of page {i + 1}:");
                Equal($"NOTE-{i}-END", annotations[0].GetText("Contents"));
                True(ReferenceEquals(annotations[1].GetArray("Dest")![0], next.Dictionary), $"the link of page {i + 1} leads to the copy of the next page");
                True(ReferenceEquals(annotations[2].GetDict("A")!.Get("T"), Annotations(next)[0]), $"page {i + 1} hides the note of the next page, which came with its own page");
            }
            return cost;
        }
        Equal(3, singles.Count, "documents looked at:");
        foreach (var (single, i) in singles.Zip(new[] { 0, 1, count - 1 }))
        {
            byte[] saved = TestOutput.Record(single.ToArray());
            var (pageObjects, text) = PageTests.Reachable(saved);
            Equal(1, pageObjects, "page objects:");
            True(text.Contains($"NOTE-{i}-END") && !text.Contains($"NOTE-{(i + 1) % count}-END"), $"page {i + 1} came with its own note and without the note of the next page");
            // The link to a page that did not come is taken out when the document is saved.
            Equal("Text,Link", string.Join(",", Annotations(PdfDocument.Open(saved).Pages[0]).Select(a => a.GetName("Subtype"))));
        }
        return cost;
    }

    /// <summary>
    /// Twenty thousand pages come at ten times the cost of two thousand: about 20 microseconds and 6 KB a page into
    /// one document. Before, each call read all the pages: 40 seconds, and into a new document for each page, as
    /// the guide splits a file, 20 GB on top. A quick run takes 12,000, which is six times 2,000 and was thirty-six.
    /// </summary>
    [Theory]
    [InlineData(true)] // every page into one document
    [InlineData(false)] // and each into a document of its own
    public static void ImportingAPageACallCostsByThePagesImported(bool oneTarget)
    {
        CostOfAPageACall(50, oneTarget); // what is loaded once is not counted
        int many = LongRun.Quick ? 12_000 : 20_000, times = many / 2_000;
        // The count of pages asked, in CostOfAPageACall, and the bytes are the same on any machine. The processor
        // time of this thread is not: a busy machine lengthens it severalfold, and not the two sizes alike. So it is
        // bounded by the two sizes against each other with room for four times, 2,000 pages have a floor because
        // they take too little to be measured, and it is measured again, twice at most, before it counts as too long.
        for (int attempt = 1; ; attempt++)
        {
            var few = CostOfAPageACall(2_000, oneTarget);
            var cost = CostOfAPageACall(many, oneTarget);
            string took = $"importing {many} pages a page a call took {cost.Seconds:0.00} s and {cost.Bytes >> 20} MB, and 2,000 pages {few.Seconds:0.00} s and {few.Bytes >> 20} MB";
            True(cost.Bytes < 1.5 * times * few.Bytes && cost.Bytes < many * (32L << 10), took);
            if (cost.Seconds < 4 * times * Math.Max(few.Seconds, 0.1)) break;
            InTime(attempt < 3, took + ", measured three times");
        }
    }

    // ---- NUXPDF-98: a source with a form ----------------------------------------------------------------

    /// <summary>
    /// A file whose form has what an importer has a rule for. Each page shows a text field of its own that hides a
    /// field of the next page, the two widgets of a field two levels down (the second on the next page), a radio
    /// button, a widget of a field that the list of fields holds written out, a widget of a field the form does not
    /// list, and one widget that every page shows. The form lists a field twice, a widget of another field, a field
    /// that no page shows, one with a place that no page shows, and the order to calculate in. A field with others
    /// beneath it names fields of pages that come later. kind 1: the form is an object of its own; kind 2: with a
    /// chain of fields too deep to follow.
    /// </summary>
    private static byte[] Form(int n, int kind, bool forCost = false)
    {
        var o = new List<string> { "", "" };
        int Add(string s) { o.Add(s); return o.Count; }
        int[] Each() => [.. Enumerable.Range(0, n).Select(_ => Add("null"))];
        string Refs(IEnumerable<int> numbers) => string.Join(' ', numbers.Select(x => x + " 0 R"));
        int M(int k) => ((k % n) + n) % n;
        int font = Add("<</Type /Font /Subtype /Type1 /BaseFont /Helvetica>>");
        int[] pg = Each(), t = Each(), mid = Each(), w1 = Each(), w2 = Each(), radio = Each(), inl = Each(), un = Each();
        int a = Add("null"), shared = Add("null"), hidden = Add("null"), calc = Add("null"), group = Add("null"), unlisted = Add("null"), twice = Add("null");
        int solo = Add("<</FT /Tx /T (solo) /V (no page shows me)>>"), leaf = Add("null");
        for (int k = 0; k < n; k++)
        {
            int c = Add(RawPdf.Stream("", Encoding.ASCII.GetBytes($"BT /F1 10 Tf 20 700 Td (page {k}) Tj ET")));
            o[t[k] - 1] = $"<</Type /Annot /Subtype /Widget /FT /Tx /T (t{k}) /V (value {k}) /Rect [70 70 170 90] /P {pg[k]} 0 R /A <</S /Hide /T {mid[M(k + 1)]} 0 R>>>>";
            o[mid[k] - 1] = $"<</T (b{k}) /Parent {a} 0 R /Kids [{w1[k]} 0 R {w2[k]} 0 R] /Buddy {t[M(k + 2)]} 0 R>>";
            o[w1[k] - 1] = $"<</Type /Annot /Subtype /Widget /Parent {mid[k]} 0 R /Rect [70 100 170 120] /P {pg[k]} 0 R>>";
            o[w2[k] - 1] = $"<</Type /Annot /Subtype /Widget /Parent {mid[k]} 0 R /Rect [70 130 170 150] /P {pg[M(k + 1)]} 0 R>>";
            o[radio[k] - 1] = $"<</Type /Annot /Subtype /Widget /Parent {group} 0 R /Rect [40 40 60 60] /P {pg[k]} 0 R /AS /Off>>";
            o[inl[k] - 1] = $"<</Type /Annot /Subtype /Widget /Rect [200 40 260 60] /P {pg[k]} 0 R>>";
            o[un[k] - 1] = $"<</Type /Annot /Subtype /Widget /Parent {unlisted} 0 R /Rect [300 40 360 60] /P {pg[k]} 0 R>>";
            o[pg[k] - 1] = $"<</Type /Page /Parent 2 0 R /MediaBox [0 0 600 800] /Resources <</Font <</F1 {font} 0 R>>>> /Contents {c} 0 R /Annots [{Refs([t[k], w1[k], radio[k], inl[k], forCost ? inl[k] : un[k], w2[M(k - 1)], shared])}{(k == 0 ? $" {twice} 0 R" : k == 1 && kind == 2 ? $" {leaf} 0 R" : "")}]>>";
        }
        o[a - 1] = $"<</FT /Tx /T (a) /V (above) /Kids [{Refs(mid)}] /Last {t[n - 1]} 0 R /Hidden {hidden} 0 R>>";
        o[shared - 1] = $"<</Type /Annot /Subtype /Widget /FT /Tx /T (everywhere) /V (same) /Rect [400 40 500 60] /P {pg[0]} 0 R>>";
        o[hidden - 1] = $"<</Type /Annot /Subtype /Widget /FT /Tx /T (a_2) /Rect [0 0 10 10] /P {pg[0]} 0 R>>"; // never comes, and its name is not given away
        o[calc - 1] = $"<</FT /Tx /T (calc) /AA <</C <</S /JavaScript /JS (1)>>>> /Kids [{Add($"<</Type /Annot /Subtype /Widget /Parent {calc} 0 R /Rect [10 600 60 620] /P {pg[n - 1]} 0 R>>")} 0 R]>>";
        // Not in a test of what a page costs: the values beside the buttons are gone through for every button that
        // comes, and a field that the form does not list is read whole by every importer that meets a widget of it.
        o[group - 1] = $"<</FT /Btn /Ff 32768 /T (radio) /V /Off{(!forCost ? $" /Opt [{string.Join(' ', Enumerable.Range(0, n).Select(k => $"(choice {k})"))}]" : "")} /Kids [{Refs(radio)}]>>";
        o[unlisted - 1] = $"<</FT /Tx /T (unlisted) /Kids [{Refs(un)}]>>";
        o[twice - 1] = $"<</Type /Annot /Subtype /Widget /FT /Tx /T (twice) /Rect [10 500 60 520] /P {pg[0]} 0 R>>";
        string chain = "";
        if (kind == 2)
        {
            int[] deep = [.. Enumerable.Range(0, 104).Select(_ => Add("null"))];
            o[leaf - 1] = $"<</Type /Annot /Subtype /Widget /Parent {deep[^1]} 0 R /Rect [10 400 60 420] /P {pg[1]} 0 R>>";
            for (int d = 0; d < deep.Length; d++)
                o[deep[d] - 1] = $"<</T (d{d}){(d == 0 ? " /FT /Tx" : $" /Parent {deep[d - 1]} 0 R")} /Kids [{(d == deep.Length - 1 ? leaf : deep[d + 1])} 0 R]>>";
            chain = $" {deep[0]} 0 R";
        }
        string fields = $"{a} 0 R {Refs(t.Reverse())} {shared} 0 R {solo} 0 R <</FT /Tx /T (inline) /Kids [{Refs(inl)}]>> {hidden} 0 R {calc} 0 R {group} 0 R {twice} 0 R {twice} 0 R {w1[0]} 0 R{chain}";
        string whole = $"<</Fields [{fields}] /CO [{calc} 0 R {t[0]} 0 R {mid[n - 1]} 0 R] /DA (/Helv 10 Tf 0 g) /Q 1 /DR <</Font <</Helv {font} 0 R>>>>>>";
        o[0] = $"<</Type /Catalog /Pages 2 0 R /AcroForm {(kind == 1 ? Add(whole) + " 0 R" : whole)}>>";
        o[1] = $"<</Type /Pages /Kids [{Refs(pg)}] /Count {n}>>";
        return RawPdf.Build("/Root 1 0 R", [.. o]);
    }

    /// <summary>What importing the pages of such a file one in a call costs, with a look at the fields that came.</summary>
    private static (double Seconds, long Bytes) CostWithAForm(int count, bool oneTarget)
    {
        var source = PdfDocument.Open(Form(count, kind: 0, forCost: true));
        var target = new PdfDocument();
        var cost = ThreadCpu.Cost(() => { for (int i = 0; i < count; i++) (oneTarget || i == count - 1 ? target : new PdfDocument()).ImportPages(source, i, 1); });
        True(source.AsOpened && source.PagesAskedByImports <= 2L * count, "control: the source is as it was opened, and its pages were read once");
        // Into one document: a text field and a two-level field for each page, the one every page shows, the one
        // no page shows, the written-out one, the radio group and the one listed twice. The last page alone shows
        // its text field, two of the two-level fields, and a widget of three more.
        var names = target.Form.Fields.Select(field => field.Name).ToHashSet();
        Equal(oneTarget ? 2 * count + 5 : 6, names.Count, "fields in the last document:");
        True(names.Contains($"t{count - 1}") && names.Contains($"a.b{count - 1}") && names.Contains("everywhere") && names.Contains("solo") == oneTarget, "the fields of the last page came: " + string.Join(" ", names.Take(8)));
        return cost;
    }

    /// <summary>
    /// A file with seven widgets on every page, a page a call, costs by the pages imported, and about what the
    /// same pages cost without a form. The form of a source that is as it was opened is read once, and an importer
    /// takes from it the fields that its pages show: every call used to read the whole form, into a record of every
    /// field for each importer, so that 2,000 pages into a document each took 20 seconds and 7.8 GB. Into one
    /// document, a call adds its fields to the lists the last one left: it used to make the lists anew.
    /// </summary>
    [Theory]
    [InlineData(true)] // every page into one document
    [InlineData(false)] // and each into a document of its own
    public static void ImportingAPageACallFromAFileWithAFormCostsByThePagesImported(bool oneTarget)
    {
        CostWithAForm(20, oneTarget);
        CostOfAPageACall(20, oneTarget);
        int few = LongRun.Quick ? 200 : 500, many = 4 * few;
        // As above: the bytes are the same on any machine, and the time is measured again before it counts.
        for (int attempt = 1; ; attempt++)
        {
            var small = CostWithAForm(few, oneTarget);
            var cost = CostWithAForm(many, oneTarget);
            var plain = CostOfAPageACall(many, oneTarget);
            string took = $"{many} pages with a form took {cost.Seconds:0.00} s and {cost.Bytes >> 20} MB, {few} pages {small.Seconds:0.00} s and {small.Bytes >> 20} MB, and {many} pages without a form {plain.Seconds:0.00} s and {plain.Bytes >> 20} MB";
            True(cost.Bytes < 6 * small.Bytes && cost.Bytes < 3 * plain.Bytes, took);
            if (cost.Seconds < 16 * Math.Max(small.Seconds, 0.05) && cost.Seconds < 6 * Math.Max(plain.Seconds, 0.1)) break;
            InTime(attempt < 3, took + ", measured three times");
        }
    }

    private static readonly byte[] OwnForm = RawPdf.Build("/Root 1 0 R",
        "<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [4 0 R 5 0 R <</FT /Tx /T (t0_2)>>] /DA (/Cour 9 Tf)>>>>",
        "<</Type /Pages /Kids [3 0 R] /Count 1>>",
        "<</Type /Page /Parent 2 0 R /MediaBox [0 0 600 800] /Annots [4 0 R 6 0 R]>>",
        "<</Type /Annot /Subtype /Widget /FT /Tx /T (t0) /V (mine) /Rect [70 70 170 90] /P 3 0 R>>",
        "<</FT /Tx /T (a) /Kids [6 0 R]>>",
        "<</Type /Annot /Subtype /Widget /Parent 5 0 R /Rect [70 100 170 120] /P 3 0 R>>");

    /// <summary>
    /// Imports in four ways and holds them to the same bytes: the source as it was opened or handed out before
    /// (its form read once, or in every call), and the target only imported into or handed out before (its lists
    /// of fields added to, or made anew in every call). The last way is the one there was before NUXPDF-98.
    /// </summary>
    private static string InEveryWay(string name, Func<Func<byte[], PdfDocument>, Func<bool, PdfDocument>, PdfDocument> import, bool strict = false, bool sound = false)
    {
        string? first = null;
        foreach (string way in new[] { "st", "s-", "-t", "--" })
        {
            var sources = new List<PdfDocument>();
            var target = import(
                file => { sources.Add(PdfDocument.Open(file, new PdfOpenOptions { Strict = strict })); if (way[0] == 's') _ = sources[^1].Pages[0].Dictionary; return sources[^1]; },
                own => { var made = own ? PdfDocument.Open(OwnForm) : new PdfDocument(); if (way[1] == 't') _ = made.Catalog; return made; });
            True(sources.TrueForAll(source => source.AsOpened == (way[0] == '-')), $"{name}, way {way}: control, the sources are as they were opened or not");
            target.Info.CreationDate = target.Info.ModificationDate = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
            // The copies are compared with each other. Only a copy of a sound file is kept for the checker: most
            // of the forms here are not sound, with a field written out in the list and widgets of an unlisted one.
            byte[] saved = target.ToArray();
            if (sound && way == "--") TestOutput.Record(saved);
            string bytes = Regex.Replace(Encoding.Latin1.GetString(saved), @"/ID\s*\[[^\]]*\]", "/ID[]");
            True(bytes == (first ??= bytes), $"{name}, way {way}: the copies differ from the way there was before ({bytes.Length} and {first.Length} bytes)");
        }
        return first!;
    }

    /// <summary>
    /// A call that fails half way has met the widgets of its page, and in a strict source the damage is found
    /// when the page is copied. The next call makes the lists anew, as every call did, and does not add to them.
    /// </summary>
    [Fact]
    public static void ACallThatFailedHalfWayIsNotAddedTo()
    {
        var objects = new List<string> { "<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [7 0 R 8 0 R 9 0 R 10 0 R]>>>>", "<</Type /Pages /Kids [3 0 R 4 0 R 5 0 R 6 0 R] /Count 4>>" };
        for (int k = 0; k < 4; k++) objects.Add($"<</Type /Page /Parent 2 0 R /MediaBox [0 0 600 800] /Annots [{7 + k} 0 R]{(k == 1 ? " /Resources <</Font <</F1 11 0 R>>>>" : "")}>>");
        for (int k = 0; k < 4; k++) objects.Add($"<</Type /Annot /Subtype /Widget /FT /Tx /T (t{k}) /Rect [70 70 170 90] /P {3 + k} 0 R>>");
        objects.Add("<</Type /Font /Subtype");
        byte[] file = RawPdf.Build("/Root 1 0 R", [.. objects]);
        string saved = InEveryWay("a call that fails",(source, target) =>
        {
            var (a, t) = (source(file), target(false));
            t.ImportPages(a, 0, 1);
            Assert.Throws<PdfFormatException>(() => t.ImportPages(a, 1, 1));
            t.ImportPages(a, 2, 1);
            return t;
        }, strict: true);
        Equal("t0 t1 t2", string.Join(" ", Names(saved).Order()), "the fields whose pages were met:");
    }

    /// <summary>
    /// Where the fields of a file go in a list that has fields of others. The first of them come in a call that
    /// adds to the lists, after a page without fields: they go to the end, behind the target's own. And a call
    /// that made the lists anew without moving anything, because another file had come in between, is not added
    /// to by the next: the fields of the other file have moved the place.
    /// </summary>
    [Fact]
    public static void FieldsOfOneFileStayTogetherBehindTheFieldsThatWereThere()
    {
        // Five pages: a field of its own on the first and on the fourth, a widget of one field on each of the
        // first four, and nothing on the fifth.
        byte[] file = RawPdf.Build("/Root 1 0 R", [
            "<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [8 0 R 10 0 R 9 0 R]>>>>", "<</Type /Pages /Kids [3 0 R 4 0 R 5 0 R 6 0 R 7 0 R] /Count 5>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 600 800] /Annots [8 0 R 11 0 R]>>", "<</Type /Page /Parent 2 0 R /MediaBox [0 0 600 800] /Annots [12 0 R]>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 600 800] /Annots [13 0 R]>>", "<</Type /Page /Parent 2 0 R /MediaBox [0 0 600 800] /Annots [9 0 R 14 0 R]>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 600 800]>>",
            "<</Type /Annot /Subtype /Widget /FT /Tx /T (first) /Rect [70 70 170 90] /P 3 0 R>>", "<</Type /Annot /Subtype /Widget /FT /Tx /T (fourth) /Rect [70 70 170 90] /P 6 0 R>>",
            "<</FT /Tx /T (every) /Kids [11 0 R 12 0 R 13 0 R 14 0 R]>>",
            .. Enumerable.Range(0, 4).Select(k => $"<</Type /Annot /Subtype /Widget /Parent 10 0 R /Rect [70 100 170 120] /P {3 + k} 0 R>>")]);
        string Order(string saved) => string.Join(" ", PdfDocument.Open(Encoding.Latin1.GetBytes(saved)).Form.Fields.Select(field => field.Name));

        string behind = InEveryWay("after a page without fields", (source, target) =>
        {
            var (a, t) = (source(file), target(true));
            foreach (int k in new[] { 4, 0, 3 }) t.ImportPages(a, k, 1);
            return t;
        });
        Equal("t0 a t0_2 first every fourth", Order(behind), "the fields, as the form lists them:");

        string turns = InEveryWay("another file in between", (source, target) =>
        {
            var (a, b, t) = (source(file), source(file), target(false));
            t.ImportPages(b, 0, 1);
            t.ImportPages(a, 0, 1);
            t.ImportPages(b, 3, 1); // the fields of the other file are one more, before the fields of this one
            t.ImportPages(a, 1, 1); // nothing new at the top: the list stays as it is
            t.ImportPages(a, 3, 1);
            return t;
        });
        Equal("first every fourth first_2 every_2 fourth_2", Order(turns), "the fields, as the form lists them:");
    }

    /// <summary>
    /// A field leaves the list of the field above it between two calls, before the page of its widget is
    /// imported. An importer that read the form in every call has met it as a field, and one that took from a form
    /// read once has not: it takes up every field when it finds the source changed. The widget then comes with
    /// its page and names an empty place, as it always did. Without that the field would be copied as something
    /// that is no field, with the field above it, outside the form.
    /// </summary>
    [Fact]
    public static void AFieldThatLeftTheFieldAboveItBeforeItsPageCameIsNotBroughtAsItWas()
    {
        byte[] file = RawPdf.Build("/Root 1 0 R",
            "<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [5 0 R]>>>>", "<</Type /Pages /Kids [3 0 R 4 0 R] /Count 2>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 600 800] /Annots [8 0 R]>>", "<</Type /Page /Parent 2 0 R /MediaBox [0 0 600 800] /Annots [9 0 R]>>",
            "<</FT /Tx /T (top) /V (TOP-FIELD) /Kids [6 0 R 7 0 R]>>", "<</T (zero) /Parent 5 0 R /Kids [8 0 R]>>", "<</T (one) /V (LEFT-FIELD) /Parent 5 0 R /Kids [9 0 R]>>",
            "<</Type /Annot /Subtype /Widget /Parent 6 0 R /Rect [70 100 170 120] /P 3 0 R>>",
            "<</Type /Annot /Subtype /Widget /Parent 7 0 R /Rect [70 100 170 120] /P 4 0 R /Contents (LEFT-WIDGET)>>");
        var source = PdfDocument.Open(file);
        var target = new PdfDocument();
        target.ImportPages(source, 0, 1);
        True(source.AsOpened, "control: the first call took from a form that was read once");
        var top = ((PdfDictionary)source.Pages[0].Dictionary.GetArray("Annots")![0].Resolve()).GetDict("Parent")!.GetDict("Parent")!;
        top.GetArray("Kids")!.Items.RemoveAt(1);
        target.ImportPages(source, 1, 1);

        target.CompressObjects = false;
        byte[] saved = target.ToArray();
        string text = Encoding.Latin1.GetString(saved);
        var back = PdfDocument.Open(saved);
        var widget = (PdfDictionary)back.Pages[1].Dictionary.GetArray("Annots")![0].Resolve();
        Equal("LEFT-WIDGET", widget.GetText("Contents"), "the widget came with its page:");
        Equal(0, widget.GetDict("Parent")!.Entries.Count, "entries of what the widget names as its field:");
        var fields = back.Catalog.GetDict("AcroForm")!.GetArray("Fields")!;
        Equal(1, fields.Count, "fields the form lists:");
        Equal(1, ((PdfDictionary)fields[0].Resolve()).GetArray("Kids")!.Count, "fields beneath it, the one of the first page:");
        // No field outside the form: the one that left is not in the file, and the one above it is there once.
        True(!text.Contains("LEFT-FIELD") && Regex.Matches(text, "TOP-FIELD").Count == 1, "the field that left did not come, and the field above it came once");
    }

    private static HashSet<string> Names(string saved) => [.. PdfDocument.Open(Encoding.Latin1.GetBytes(saved)).Form.Fields.Select(field => field.Name)];

    [Fact]
    public static void TheFieldsComeTheSameHoweverTheFormAndTheListsOfFieldsAreRead()
    {
        byte[][] files = [Form(3, 0), Form(5, 1), Form(4, 2), Tangled(4, 0, form: true)];
        for (int f = 0; f < files.Length; f++)
            for (int schedule = 0; schedule < 5; schedule++)
            {
                byte[] file = files[f], other = files[(f + 1) % files.Length];
                string name = $"file {f}, schedule {schedule}";
                List<int> Order(PdfDocument source)
                {
                    var order = Enumerable.Range(0, source.Pages.Count).ToList();
                    if (schedule == 1) order.Reverse();
                    if (schedule == 2) order = [.. order.Where(k => k % 2 == 0), .. order.Where(k => k % 2 == 1)];
                    if (schedule == 3) order.RemoveAt(order.Count - 1); // one page never comes
                    if (schedule == 4) order.AddRange([0, order.Count - 1, 0]); // second and third copies
                    return order;
                }
                foreach (bool own in new[] { false, true })
                {
                    string into = own ? "a document with a form of its own" : "a new document";
                    string one = InEveryWay($"{name}, into {into}", (source, target) =>
                    {
                        var (a, t) = (source(file), target(own));
                        foreach (int k in Order(a)) t.ImportPages(a, k, 1);
                        return t;
                    }, sound: f == 3 && schedule == 0 && !own);
                    if (f == 0)
                    {
                        // Its own fields keep their names, and one that comes gets the next name that is free.
                        var names = Names(one);
                        True(names.IsSupersetOf([own ? "a_3.b0" : "a.b0", "everywhere", "inline", "radio", "twice", own ? "t0_3" : "t0"]) && !names.Contains("a_2") && !names.Contains("unlisted"), $"{name}, into {into}: " + string.Join(" ", names));
                        Equal(schedule != 3, names.Contains("solo"), $"{name}: the field that no page shows comes when every page has come:");
                    }
                    InEveryWay($"{name}, two files one after the other into {into}", (source, target) =>
                    {
                        var (a, b, t) = (source(file), source(other), target(own));
                        foreach (int k in Order(a)) t.ImportPages(a, k, 1);
                        foreach (int k in Order(b)) t.ImportPages(b, k, 1);
                        t.ImportPages(a, 0, 1);
                        return t;
                    });
                    InEveryWay($"{name}, a page of two files in turn into {into}", (source, target) =>
                    {
                        var (a, b, t) = (source(file), source(other), target(own));
                        var (first, second) = (Order(a), Order(b));
                        for (int k = 0; k < Math.Max(first.Count, second.Count); k++)
                        {
                            if (k < first.Count) t.ImportPages(a, first[k], 1);
                            if (k < second.Count) t.ImportPages(b, second[k], 1);
                        }
                        return t;
                    });
                }
                // The same file opened twice: every name is taken when the second comes.
                string twice = InEveryWay($"{name}, the same file twice",(source, target) =>
                {
                    var (a, b, t) = (source(file), source(file), target(false));
                    foreach (int k in Order(a)) { t.ImportPages(a, k, 1); t.ImportPages(b, k, 1); }
                    return t;
                });
                if (f == 0) True(Names(twice).IsSupersetOf(["t0", "t0_2", "a.b1", "a_3.b1", "everywhere_2"]), $"{name}: " + string.Join(" ", Names(twice)));
                // What a caller does to the target between two calls is seen by the next: its first field moved to
                // the end, or a page of it removed. And some pages in one call before the rest.
                foreach (string between in new[] { "a field moved", "a page removed", "two pages in a call" })
                    InEveryWay($"{name}, {between} between two calls",(source, target) =>
                    {
                        var (a, t) = (source(file), target(false));
                        var order = Order(a);
                        if (between == "two pages in a call") { t.ImportPages(a, 0, 2); order.RemoveAll(k => k < 2); }
                        for (int k = 0; k < order.Count; k++)
                        {
                            if (k == 2 && between == "a page removed") t.RemovePage(0);
                            if (k == 2 && between == "a field moved" && t.Catalog.GetDict("AcroForm")?.GetArray("Fields") is { Count: > 1 } fields)
                            {
                                fields.Add(fields[0]);
                                fields.Items.RemoveAt(0);
                            }
                            t.ImportPages(a, order[k], 1);
                        }
                        return t;
                    });
            }
    }

    // ---- a source that may have changed is read again, and gives the same copies ----------------------

    /// <summary>
    /// A source of so many pages that name each other's annotations in every way an importer has a rule for. Each
    /// page has a note, a thing that does not say what it is, a link to another page, a button that hides the note
    /// of the page after the next, and a text field. A page lists the note of the page before as well, or the
    /// thing of the next page, which it also uses for something else.
    /// </summary>
    private static byte[] Tangled(int count, int kind, bool form)
    {
        const int First = 4, Each = 5;
        int pagesFrom = First + Each * count;
        int Page(int k) => pagesFrom + 2 * (((k % count) + count) % count) + 1;
        int Note(int k) => First + Each * (((k % count) + count) % count);
        string fields = string.Join(' ', Enumerable.Range(0, count).SelectMany(k => new[] { $"{Note(k) + 3} 0 R", $"{Note(k) + 4} 0 R" }));
        var objects = new List<string>
        {
            $"<</Type /Catalog /Pages 2 0 R{(form ? $" /AcroForm <</Fields [{fields}] /DA (/F1 10 Tf 0 g)>>" : "")}>>",
            $"<</Type /Pages /Kids [{string.Join(' ', Enumerable.Range(0, count).Select(k => Page(k) + " 0 R"))}] /Count {count}>>",
            "<</Type /Font /Subtype /Type1 /BaseFont /Courier>>",
        };
        for (int k = 0; k < count; k++)
        {
            objects.Add($"<</Type /Annot /Subtype /Text /Rect [10 10 30 30] /Contents (note {k}) /P {Page(k)} 0 R>>");
            objects.Add($"<</Kind (untyped {k})>>");
            objects.Add($"<</Type /Annot /Subtype /Link /Rect [0 0 9 9] /Dest [{Page(k + 1 + kind % 2)} 0 R /Fit]>>");
            objects.Add($"<</Type /Annot /Subtype /Widget /FT /Btn /Ff 65536 /T (b{k}) /Rect [40 40 60 60] /P {Page(k)} 0 R /A <</S /Hide /T {Note(k + 2)} 0 R>>>>");
            objects.Add($"<</Type /Annot /Subtype /Widget /FT /Tx /T (t{k}) /V (v{k}) /Rect [70 70 170 90] /P {Page(k)} 0 R>>");
        }
        for (int k = 0; k < count; k++)
        {
            string annotations = string.Join(' ', Enumerable.Range(Note(k), Each).Select(n => n + " 0 R"))
                + (kind % 3 == 1 ? $" {Note(k - 1)} 0 R" : "") + (kind % 3 == 2 ? $" {Note(k + 1) + 1} 0 R" : "");
            objects.Add(RawPdf.Stream("", Encoding.ASCII.GetBytes($"BT /F1 10 Tf (page {k}) Tj ET")));
            objects.Add($"<</Type /Page /Parent 2 0 R /MediaBox [0 0 600 800] /Resources <</Font <</F1 3 0 R>>>> /Contents {Page(k) - 1} 0 R /Annots [{annotations}] /Uses {Note(k + 1) + 1} 0 R /Other {Note(k + 3)} 0 R>>");
        }
        return RawPdf.Build("/Root 1 0 R", [.. objects]);
    }

    /// <summary>The bytes of the document that the pages of a source make, imported in an order, with what differs from one save to the next left out.</summary>
    private static string Imported(byte[] file, int kind, bool readAgain)
    {
        var source = PdfDocument.Open(file);
        // An object that was handed out can be changed at any time: such a source is read again in every call.
        if (readAgain) _ = source.Pages[0].Dictionary;
        int count = source.Pages.Count;
        var order = Enumerable.Range(0, count).ToList();
        if (kind % 4 == 1) order.Reverse();
        if (kind % 4 == 2) order = [.. order.Where(k => k % 2 == 0), .. order.Where(k => k % 2 == 1)];
        if (kind % 4 == 3) order.RemoveAt(count - 1); // one page never comes
        var target = new PdfDocument();
        foreach (int k in order) target.ImportPages(source, k, 1);
        // Second copies, a call each, and some pages a third time together.
        if (kind % 3 == 0) foreach (int k in order.Take(2)) target.ImportPages(source, k, 1);
        if (kind % 5 == 3) { target.ImportPages(source, 0, 2); target.ImportPages(source, 1, 1); }
        Equal(!readAgain, source.AsOpened, "the source is as it was opened:");
        target.Info.CreationDate = target.Info.ModificationDate = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
        // The copies are compared with each other, and are not kept for the checker: there are sixty of them.
        return Regex.Replace(Encoding.Latin1.GetString(target.ToArray()), @"/ID\s*\[[^\]]*\]", "/ID[]");
    }

    [Fact]
    public static void ASourceReadOnceAndASourceReadInEveryCallGiveTheSameBytes()
    {
        for (int kind = 0; kind < 30; kind++)
        {
            byte[] file = Tangled(3 + kind % 5, kind, form: kind % 2 == 0);
            string once = Imported(file, kind, readAgain: false), again = Imported(file, kind, readAgain: true);
            True(once == again, $"kind {kind}: the copies differ ({once.Length} and {again.Length} bytes)");
            string text = PageTests.Reachable(Encoding.Latin1.GetBytes(once)).Text;
            True(text.Contains("(page 0) Tj") && text.Contains("note 0"), $"kind {kind}: control, the copies hold the pages and their notes");
        }
    }

    /// <summary>
    /// An annotation that a caller gives a page between two calls stays behind with its page. The caller needs an
    /// object of the source for that, and may have had it handed out before the first call: whichever way an object
    /// is handed out, the source is read again in every call from then on.
    /// </summary>
    [Theory]
    [InlineData("page")]
    [InlineData("catalog")]
    [InlineData("trailer")]
    [InlineData("form")]
    [InlineData("outline")]
    [InlineData("outline, read when the file was opened")]
    public static void WhatACallerChangesThroughAnObjectHandedOutEarlierIsSeen(string handedOut)
    {
        var made = new PdfDocument();
        for (int i = 0; i < 3; i++) made.AddPage();
        var field = new PdfRef(new PdfDictionary
        {
            ["Type"] = new PdfName("Annot"), ["Subtype"] = new PdfName("Widget"), ["FT"] = new PdfName("Tx"), ["T"] = PdfString.FromText("name"),
            ["Rect"] = new PdfArray(10, 40, 110, 60), ["P"] = made.Pages[1].Ref,
        });
        made.Pages[1].Dictionary["Annots"] = new PdfArray(new PdfObject[] { field });
        made.Catalog["AcroForm"] = new PdfDictionary { ["Fields"] = new PdfArray(new PdfObject[] { field }) };
        made.Outline.Items.Add(new PdfOutlineItem("Second", made.Pages[1]));
        // Strict mode reads the bookmarks when it opens the file, which hands nothing out.
        var source = PdfDocument.Open(TestOutput.Record(made.ToArray()), new PdfOpenOptions { Strict = handedOut.Contains("opened") });
        True(source.AsOpened && source.Info.Producer is not null && source.Pages[1].Width == 612 && source.AsOpened, "control: reading the size of a page or the title hands nothing out");

        // The second page, and through it the third, before anything is imported.
        var tree = handedOut is "catalog" or "trailer" ? (handedOut == "catalog" ? source.Catalog : source.Trailer.GetDict("Root")!).GetDict("Pages")!.GetArray("Kids")! : null;
        var second = handedOut switch
        {
            "page" => source.Pages[1].Dictionary,
            "form" => source.Form["name"].Dictionary.GetDict("P")!,
            "outline" or "outline, read when the file was opened" => (PdfDictionary)source.Outline.Items[0].Dictionary.GetArray("Dest")![0],
            _ => (PdfDictionary)tree![1],
        };
        var third = (PdfDictionary)second.GetDict("Parent")!.GetArray("Kids")![2];
        True(ReferenceEquals(second, source.Pages[1].Dict) && ReferenceEquals(third, source.Pages[2].Dict), "control: the pages were handed out");

        var target = new PdfDocument();
        target.ImportPages(source, 0, 1);
        // As in ImportTests: the second page gets a note after the first import, and the third a link that hides it.
        var note = new PdfRef(new PdfDictionary
        {
            ["Type"] = new PdfName("Annot"), ["Subtype"] = new PdfName("Text"), ["Rect"] = new PdfArray(10, 10, 30, 30), ["Contents"] = PdfString.FromText("SECRET-LATE-NOTE"),
        });
        second.GetArray("Annots")!.Add(note);
        third["Annots"] = new PdfArray(new PdfObject[] { new PdfRef(new PdfDictionary
        {
            ["Type"] = new PdfName("Annot"), ["Subtype"] = new PdfName("Link"), ["Rect"] = new PdfArray(10, 10, 60, 30),
            ["A"] = new PdfDictionary { ["S"] = new PdfName("Hide"), ["T"] = note },
        }) });
        target.ImportPages(source, 2, 1);
        var (pageObjects, text) = PageTests.Reachable(TestOutput.Record(target.ToArray()));
        Equal(2, pageObjects, "page objects:");
        Assert.DoesNotContain("SECRET", text);
        target.ImportPages(source, 1, 1);
        True(PageTests.Reachable(TestOutput.Record(target.ToArray())).Text.Contains("SECRET-LATE-NOTE"), "the note comes with its own page");
        True(!source.AsOpened, "the source knows that its objects were handed out");
    }

    // ---- every way to an object of a source tells the source ------------------------------------------

    /// <summary>What only reads, and hands out nothing that leads to a page: after these a source is as it was opened still.</summary>
    private static readonly HashSet<string> OnlyReads =
    [
        "PdfDocument.get_Info", "PdfDocument.get_Pages", "PdfDocument.get_Warnings", "PdfDocument.get_Security", "PdfDocument.get_Language",
        "PdfDocument.get_PrintScaling", "PdfDocument.get_CompressObjects", "PdfDocument.set_CompressObjects", "PdfDocument.get_PdfA", "PdfDocument.set_PdfA", "PdfDocument.get_PdfUA", "PdfDocument.set_PdfUA",
        "PdfDocument.get_MaxImageResolution", "PdfDocument.set_MaxImageResolution",
        "PdfDocument.get_Reproducible", "PdfDocument.set_Reproducible",
        "PdfPage.get_Document", "PdfPage.get_Width", "PdfPage.get_Height", "PdfPage.get_Size", "PdfPage.get_Rotation", "PdfPage.get_Comments", "PdfPage.ReadText",
        // This source has no form, so what is given has no fields. For one that has a form see NoFormTests.
        "PdfDocument.get_Form",
        // Refused for a document that was opened.
        "PdfDocument.AttachInvoice",
        // Does nothing: a source that a using has disposed of is still read by the document it was imported into.
        "PdfDocument.Dispose",
        // As the source of an import: that is what the source is as it was opened for.
        "PdfDocument.ImportPages(source)", "PdfDocument.Merge(documents)", "PdfGraphics.DrawPage(page)",
    ];

    /// <summary>What refuses a page of another document before it keeps it.</summary>
    private static readonly HashSet<string> Refuses = ["PdfOutline.Add(page)", "PdfOutlineItem.Add(page)", "PdfOutlineItem.set_Page(value)", "PdfPage.AddLink(target)"];

    private static PdfDocument Opened()
    {
        var made = new PdfDocument();
        for (int i = 0; i < 3; i++) made.AddPage().AddLink(new PdfRect(1, 1, 5, 5), "https://example.com/");
        var source = PdfDocument.Open(made.ToArray());
        True(source.AsOpened, "control: a file that was opened is as it was opened");
        return source;
    }

    /// <summary>Calls a member with something for each of its parameters, and waits for it. What it throws is of no interest here.</summary>
    private static object? Call(System.Reflection.MethodBase member, object? owner, Func<System.Reflection.ParameterInfo, object?> special, List<string> temporary)
    {
        object? Argument(System.Reflection.ParameterInfo p)
        {
            if (special(p) is { } given) return given;
            var type = p.ParameterType;
            if (type == typeof(string) && p.Name == "path") { temporary.Add(Path.Combine(Path.GetTempPath(), "nuxpdf-doors-" + Guid.NewGuid().ToString("N") + ".pdf")); return temporary[^1]; }
            if (type == typeof(string)) return member.Name is "AttachFile" or "AddMetadata" ? p.Name == "mediaType" ? "text/xml" : "a" : "https://example.com/";
            if (type == typeof(byte[])) return Array.Empty<byte>();
            if (type == typeof(IEnumerable<KeyValuePair<string, string>>)) return new Dictionary<string, string> { ["a"] = "b" };
            if (type == typeof(Stream)) return new MemoryStream();
            if (type == typeof(PageSize)) return PageSize.A4;
            if (type == typeof(PdfRect)) return new PdfRect(1, 1, 5, 5);
            if (type == typeof(PdfImportOptions)) return new PdfImportOptions();
            if (type == typeof(NuxPdf.Layout.FormField)) return new NuxPdf.Layout.TextField("field");
            if (type == typeof(PdfComment)) return new PdfComment(PdfCommentKind.Note, "a");
            if (type == typeof(IEnumerable<PdfRect>)) return new[] { new PdfRect(1, 1, 5, 5) };
            if (type.IsValueType) return Activator.CreateInstance(type);
            throw new InvalidOperationException($"{member.DeclaringType!.Name}.{member.Name} takes a {type.Name} ({p.Name}): say here what to call it with.");
        }
        try
        {
            object?[] arguments = [.. member.GetParameters().Select(Argument)];
            object? result = member is System.Reflection.ConstructorInfo make ? make.Invoke(arguments) : member.Invoke(owner, arguments);
            if (result is Task task) task.GetAwaiter().GetResult();
            return result;
        }
        catch (Exception e) when (e is System.Reflection.TargetInvocationException or PdfFormatException or ArgumentException or PdfNotSupportedException) { return e.InnerException ?? e; }
    }

    /// <summary>
    /// A source is as it was opened, and its pages are read once, only until a caller can have changed it. That is
    /// decided by marks, so no way to an object of the source may be without one. Every public member of a document
    /// and of a page is called here on a file just opened, and every public member anywhere that takes a page or a
    /// document is given one of the source: each either leaves the mark, or is listed above as one that only reads
    /// or that refuses. A member that is added later and is not listed has to leave the mark.
    /// </summary>
    [Fact]
    public static void EveryWayToAnObjectOfASourceTellsTheSource()
    {
        const System.Reflection.BindingFlags Declared = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.DeclaredOnly;
        var temporary = new List<string>();
        var wrong = new List<string>();
        int called = 0;
        try
        {
            // Its own members, with what belongs to it.
            foreach (var type in new[] { typeof(PdfDocument), typeof(PdfPage) })
                foreach (var member in type.GetMethods(Declared).Where(m => !m.IsStatic))
                {
                    var source = Opened();
                    string name = $"{type.Name}.{member.Name}";
                    object? given = Call(member, type == typeof(PdfDocument) ? source : source.Pages[1], p =>
                        p.ParameterType == typeof(PdfPage) ? source.Pages[2] : p.ParameterType == typeof(PdfDocument) ? new PdfDocument() : null, temporary);
                    called++;
                    // The same marks say whether anything but an import can have changed a document that pages
                    // are imported into (NUXPDF-98): an import into it is the one thing that leaves that as it is.
                    if (source.OnlyImportedInto != (source.AsOpened || member.Name == "ImportPages")) wrong.Add($"{name} leaves the document {(source.OnlyImportedInto ? "as only imports left it" : "as one that was handed out")}");
                    if (source.AsOpened != OnlyReads.Contains(name)) wrong.Add($"{name} leaves the source {(source.AsOpened ? "as it was opened" : "marked")}");
                    // What only reads gives nothing that can be changed: no object of the file, and no array, list,
                    // set or dictionary but one that says it is read-only, or an array of nothing. A list of the
                    // library's own would be cast back and changed.
                    else if (source.AsOpened && (given is PdfObject or Array { Length: > 0 } or System.Collections.IList { IsReadOnly: false, Count: > 0 } or System.Collections.IDictionary { IsReadOnly: false }
                        || given is not null and not string && given.GetType().GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(ICollection<>) && !(bool)i.GetProperty("IsReadOnly")!.GetValue(given)!)))
                        wrong.Add($"{name} leaves the source as it was opened and gives a {given!.GetType().Name}, which can be changed");
                }

            // Members of anything that are given a page of the source, or the source.
            foreach (var type in typeof(PdfDocument).Assembly.GetExportedTypes())
                foreach (var member in type.GetMethods(Declared).Cast<System.Reflection.MethodBase>().Concat(type.GetConstructors()))
                {
                    var takes = member.GetParameters().Where(p => p.ParameterType.IsAssignableFrom(typeof(PdfPage)) && p.ParameterType != typeof(object)
                        || p.ParameterType.IsAssignableFrom(typeof(PdfDocument)) && p.ParameterType != typeof(object) || p.ParameterType == typeof(PdfDocument[])).ToList();
                    foreach (var taken in takes)
                    {
                        var source = Opened();
                        var other = new PdfDocument();
                        var page = other.AddPage();
                        object? owner = member.IsStatic || member.IsConstructor ? null
                            : type == typeof(PdfDocument) ? other : type == typeof(PdfPage) ? page : type == typeof(PdfOutline) ? other.Outline : type == typeof(PdfGraphics) ? page.Graphics
                            : type == typeof(PdfOutlineItem) ? other.Outline.Add("first", page)
                            : throw new InvalidOperationException($"{type.Name}.{member.Name} takes a page or a document: say here how to make a {type.Name} of another document.");
                        string name = $"{type.Name}.{member.Name}({taken.Name})";
                        object? result = Call(member, owner, p =>
                            p != taken ? (p.ParameterType == typeof(PdfPage) ? page : p.ParameterType == typeof(PdfDocument) ? new PdfDocument() : p.ParameterType == typeof(PdfDocument[]) ? Array.Empty<PdfDocument>() : null)
                            : p.ParameterType == typeof(PdfDocument[]) ? new[] { source } : p.ParameterType.IsAssignableFrom(typeof(PdfPage)) ? source.Pages[1] : source, temporary);
                        // A bookmark that was made for the page is put to use: it is refused, or the page is told.
                        if (result is PdfOutlineItem made)
                        {
                            try { other.Outline.Items.Add(made); other.ToArray(); }
                            catch (ArgumentException e) { result = e; }
                        }
                        called++;
                        bool refused = result is ArgumentException;
                        string? expected = OnlyReads.Contains(name) ? "read" : Refuses.Contains(name) || member.IsConstructor && refused ? "refused" : "marked";
                        string found = !source.AsOpened ? "marked" : refused ? "refused" : "read";
                        if (found != expected) wrong.Add($"{name}: the source was {found}, and should have been {expected}");
                    }
                }
        }
        finally
        {
            foreach (string path in temporary) File.Delete(path);
        }
        True(called >= 40, $"control: {called} members were called");
        Equal("", string.Join("; ", wrong), "ways to an object of a source that do not tell it:");

        // The pages are a view, one for the document, that is not the list and refuses every change. Before, the
        // list itself was handed out: cast back, a page was taken out of a source that knew nothing of it.
        var file = Opened();
        object pages = file.Pages;
        True(pages is not List<PdfPage> && ReferenceEquals(pages, file.Pages) && pages is IList<PdfPage> { IsReadOnly: true }, "the pages are handed out as one read-only view");
        var list = (IList<PdfPage>)pages;
        foreach (var change in new Action[] { () => list.RemoveAt(2), list.Clear, () => list.Add(file.Pages[0]), () => list.Insert(0, file.Pages[0]), () => list.Remove(file.Pages[0]), () => list[0] = file.Pages[1] })
            Assert.Throws<NotSupportedException>(change);
        True(file.AsOpened && file.Pages.Count == 3 && file.Pages.Last() == file.Pages[2] && list.IndexOf(file.Pages[1]) == 1 && file.Pages.ToArray().Length == 3, "and are read through it as through a list");
        file.RemovePage(0);
        True(ReferenceEquals(pages, file.Pages) && list.Count == 2, "the view shows the pages as they are now");

        // What a document hands out without a mark has no way to an object: nothing of it takes or gives one.
        foreach (var type in new[] { typeof(PdfDocumentInfo), typeof(PdfSecurity), typeof(PdfWarning) })
            foreach (var member in type.GetMethods(Declared))
                True(!member.GetParameters().Select(p => p.ParameterType).Append(member.ReturnType).Any(t => typeof(PdfObject).IsAssignableFrom(t) || t == typeof(PdfPage) || t == typeof(PdfDocument)),
                    $"{type.Name}.{member.Name} neither takes nor gives an object, a page or a document");
    }

    /// <summary>
    /// NUXPDF-113. Forms that each have another font under one name were compared with one another in full: 1,000 of
    /// them took 7 seconds. What is allocated is counted, which no busy machine changes.
    /// </summary>
    [Fact]
    public static void FormsWithAFontOfTheirOwnUnderOneNameAreNotComparedWithEachOther()
    {
        const int Forms = 800;
        long Bytes(bool own)
        {
            var sources = Enumerable.Range(0, Forms).Select(i => PdfDocument.Open(RawPdf.Build("/Root 1 0 R",
                $"<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [4 0 R] /DR <</Font <</F1 <</Type /Font /Subtype /Type1 /BaseFont /Helvetica /Widths [{string.Concat(Enumerable.Repeat("500 ", 60))}{(own ? i : 0)}]>>>>>>>>>>",
                "<</Type /Pages /Count 1 /Kids [3 0 R]>>", "<</Type /Page /Parent 2 0 R /MediaBox [0 0 300 120] /Annots [4 0 R]>>",
                $"<</Type /Annot /Subtype /Widget /FT /Tx /T (f{i}) /DA (/F1 9 Tf) /P 3 0 R /Rect [10 10 90 30]>>"))).ToArray();
            PdfDocument merged = null!;
            var cost = ThreadCpu.Cost(() => merged = PdfDocument.Merge(sources));
            Equal(own ? Forms : 1, merged.Catalog.GetDict("AcroForm")!.GetDict("DR")!.GetDict("Font")!.Entries.Count, "fonts:");
            return cost.Bytes;
        }
        long same = Bytes(false), different = Bytes(true);
        // Each font has a copy. Compared with each other, they took 50 times as much.
        True(different < 3 * same, $"{Forms} forms with a font each allocate {different:N0} bytes, and {same:N0} with one font");
    }

    /// <summary>NUXPDF-172. A short name is read each time, and nothing is kept of it. A long one is read once, by the object and not by its text.</summary>
    [Theory, InlineData(100, "True True True", 0), InlineData(101, "True False True", 2)]
    public static void OnlyLongNamesAreKept(int length, string read, int kept)
    {
        var (one, same) = (PdfString.FromText(new string('n', length)), PdfString.FromText(new string('n', length)));
        var names = new LongNames();
        Equal(read, $"{names.IsNew(one)} {names.IsNew(one)} {names.IsNew(same)}");
        Equal(kept, names.Count);
    }

    /// <summary>
    /// NUXPDF-172. Each form that comes in goes through the fields that the target has. Their names were all put into a second set for it, once
    /// for each file, which made a merge of 200 forms half as slow again. What is allocated is counted, which no busy machine changes.
    /// </summary>
    [Fact]
    public static void MergingFormsPutsTheNamesOfTheTargetIntoOneSet()
    {
        const int Forms = 500, Fields = 5;
        string refs = string.Join(' ', Enumerable.Range(4, Fields).Select(n => $"{n} 0 R"));
        var sources = Enumerable.Range(0, Forms).Select(i => PdfDocument.Open(RawPdf.Build("/Root 1 0 R",
            [$"<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [{refs}]>>>>", "<</Type /Pages /Count 1 /Kids [3 0 R]>>", $"<</Type /Page /Parent 2 0 R /MediaBox [0 0 300 120] /Annots [{refs}]>>",
            .. Enumerable.Range(0, Fields).Select(f => $"<</Type /Annot /Subtype /Widget /FT /Tx /T (f{i}_{f}) /P 3 0 R /Rect [10 10 90 30]>>")]))).ToArray();
        PdfDocument merged = null!;
        var cost = ThreadCpu.Cost(() => merged = PdfDocument.Merge(sources));
        Equal(Forms * Fields, merged.Form.Fields.Count);
        // 102 million now, and 139 million with the second set.
        True(cost.Bytes < 120_000_000, $"{Forms} forms allocate {cost.Bytes:N0} bytes");
    }

    /// <summary>What an import finds taken is what the target has then: names, short and long, that were changed in their own bytes, taken away or flattened between two merges.</summary>
    [Theory, InlineData(3), InlineData(1200)]
    public static void ANameIsTakenAsItIsWhenTheNextFormComes(int length)
    {
        byte[] file = RawPdf.Build("/Root 1 0 R", "<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [4 0 R]>>>>", "<</Type /Pages /Count 1 /Kids [3 0 R]>>", "<</Type /Page /Parent 2 0 R /MediaBox [0 0 300 120] /Annots [4 0 R]>>",
            $"<</Type /Annot /Subtype /Widget /FT /Tx /T ({new string('n', length)}) /P 3 0 R /Rect [10 10 90 30]>>");
        var target = new PdfDocument();
        void Import() => target.ImportPages(PdfDocument.Open(file));
        string Names() => string.Join(' ', target.Catalog.GetDict("AcroForm")!.GetArray("Fields")!.Items.Select(field => ((PdfDictionary)field.Resolve()).GetText("T")![(length - 1)..]));
        Import(); Import();
        Equal("n n_2", Names());
        ((PdfString)((PdfDictionary)target.Catalog.GetDict("AcroForm")!.GetArray("Fields")!.Items[0].Resolve())["T"]!.Resolve()).Bytes[^1] = (byte)'z';
        Import();
        Equal("z n_2 n", Names(), "after a change in place:");
        target.RemovePage(2);
        // A save takes the field off the list.
        _ = target.ToArray();
        Equal("z n_2", Names());
        Import();
        Equal("z n_2 n", Names(), "after a page was removed:");
        target.Form.Flatten();
        Import(); Import();
        Equal("n n_2", Names(), "after the form was flattened:");
    }
}
