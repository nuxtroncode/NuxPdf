using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// NUXPDF-96. The name an object gets in the resources of a page costs the same whatever the resources hold
/// already. It used to cost a look through every entry and a try of every name from 1, so flattening a form took
/// time and memory by the square of the number of its fields: 13.7 GB for 20,000 of them. The names are the ones
/// that were chosen before: the name the resources have for the object already, and else the first of its prefix
/// that is free.
/// </summary>
public static class ResourceNameTests
{
    private static PdfRef Thing() => new(new PdfDictionary());
    private static string Name(PdfPage page, PdfRef what, string prefix = "UbI") => PdfDocument.Register(page, "XObject", prefix, what);
    private static PdfDictionary XObjects(PdfPage page) => page.Dictionary.GetDict("Resources")!.GetDict("XObject")!;

    /// <summary>So many pages of one document, which all have the resources of the first, as pages of a file may.</summary>
    private static PdfPage[] PagesThatShareResources(int count)
    {
        var doc = new PdfDocument();
        var pages = Enumerable.Range(0, count).Select(_ => doc.AddPage()).ToArray();
        var shared = new PdfRef(pages[0].Dictionary.GetDict("Resources")!);
        foreach (var page in pages) page.Dictionary["Resources"] = shared;
        return pages;
    }

    [Fact]
    public static void AnObjectGetsTheNameItHasAndElseTheFirstFreeOneOfItsPrefix()
    {
        var page = new PdfDocument().AddPage();
        PdfRef own = Thing(), twice = Thing(), a = Thing(), b = Thing(), c = Thing(), x = Thing(), y = Thing();
        page.Dictionary.GetDict("Resources")!["XObject"] = new PdfDictionary { ["UbI1"] = Thing(), ["Later"] = twice, ["UbI3"] = Thing(), ["Earlier"] = twice, ["Mine"] = own };

        Equal("Mine", Name(page, own), "an object the resources hold keeps its name:");
        Equal("Later", Name(page, twice), "of two names the first in the order of the entries:");
        Equal(5, XObjects(page).Entries.Count, "nothing was added for them:");
        Equal("UbI2,UbI4,UbI5", string.Join(",", Name(page, a), Name(page, b), Name(page, c)));
        // Each prefix counts for itself: what flattening adds, beside pictures.
        Equal("UbX1,UbX2,UbI2", string.Join(",", Name(page, x, "UbX"), Name(page, y, "UbX"), Name(page, a)));
        True(ReferenceEquals(XObjects(page)["UbI4"], b) && ReferenceEquals(XObjects(page)["UbX2"], y), "each name holds its object");
        Equal(10, XObjects(page).Entries.Count, "entries:");
    }

    [Fact]
    public static void PagesThatShareResourcesShareTheNamesAndSeeWhatWasChangedElsewhere()
    {
        var pages = PagesThatShareResources(3);
        PdfRef a = Thing(), b = Thing(), c = Thing(), d = Thing(), e = Thing(), other = Thing();
        Equal("UbI1,UbI1,UbI2,UbI3", string.Join(",", Name(pages[0], a), Name(pages[1], a), Name(pages[1], b), Name(pages[0], c)));
        Equal(3, XObjects(pages[0]).Entries.Count, "an object two pages use is there once:");

        // A caller may change the resources through PdfPage.Dictionary. A name that was given to another object is
        // not the object's any more: a page that has not used the object gets a new one, never the other's picture.
        XObjects(pages[0])["UbI1"] = other;
        Equal("UbI4", Name(pages[2], a), "after its name was given away:");
        True(ReferenceEquals(XObjects(pages[0])["UbI4"], a) && ReferenceEquals(XObjects(pages[0])["UbI1"], other), "each name holds its object");
        // A name that was taken out is free again, and an object that was put in is found.
        XObjects(pages[0]).Remove("UbI2");
        Equal("UbI2", Name(pages[0], d), "after a name was taken out:");
        XObjects(pages[0])["Theirs"] = e;
        Equal("Theirs", Name(pages[0], e), "an object that was put in elsewhere:");
        Equal(5, XObjects(pages[0]).Entries.Count, "entries:");
    }

    /// <summary>A drawing call that is refused takes back the names it was given: the next object gets them.</summary>
    [Fact]
    public static void ANameThatWasTakenBackIsGivenAgain()
    {
        var page = new PdfDocument().AddPage();
        PdfRef a = Thing(), b = Thing(), c = Thing();
        Equal("UbI1", Name(page, a));
        int before = page.Registered.Count;
        Equal("UbI2", Name(page, b));
        page.TakeBackResources(before);
        True(!XObjects(page).ContainsKey("UbI2"), "the name is gone from the resources");
        // As many entries as before the name went: what is known of the resources is not taken for current.
        XObjects(page)["Other"] = Thing();
        Equal("UbI2,UbI3,UbI1", string.Join(",", Name(page, c), Name(page, b), Name(page, a)));
        True(ReferenceEquals(XObjects(page)["UbI2"], c) && ReferenceEquals(XObjects(page)["UbI3"], b), "each name holds its object");
    }

    /// <summary>
    /// A refused call costs the same whatever the page holds. Taking a name back made the resources be read again
    /// for the next object: 2,000 refused calls on a page of 20,000 names took 18 seconds and 6.5 GB, and before
    /// NUXPDF-96 6 seconds and 2.7 GB. What is known of the resources is put right instead, and stays right.
    /// </summary>
    [Fact]
    public static void ARefusedCallCostsTheSameWhateverThePageHolds()
    {
        const int held = 20_000, calls = 2_000;
        var page = new PdfDocument().AddPage();
        var g = page.Graphics;
        for (int i = 1; i <= held; i++) g.SetOpacity(i / (held + 1.0));
        PdfDictionary States() => page.Dictionary.GetDict("Resources")!.GetDict("ExtGState")!;
        int refused = 0;
        var cost = ThreadCpu.Cost(() =>
        {
            for (int i = 0; i < calls; i++)
                try { g.DrawPath(null, PdfColor.Black, _ => { g.SetOpacity(0.5 / (held + 1) + i * 1e-9); g.SetOpacity(0.25 / (held + 1)); throw new InvalidOperationException("no"); }); }
                catch (InvalidOperationException) { refused++; }
        });
        Equal(calls, refused, "calls refused:");
        Equal(held, States().Entries.Count, "names left:");
        string took = $"{calls} refused calls on a page of {held} names took {cost.Seconds:0.00} s and {cost.Bytes >> 20} MB";
        True(cost.Bytes < 32 << 20, took);

        // The names taken back are free, and are in no content: the next opacities get them, each its own.
        int drawn = g.ContentSoFar.Length;
        g.SetOpacity(0.123);
        g.SetOpacity(0.456);
        Equal($"/UbG{held + 1} gs\n/UbG{held + 2} gs\n", g.ContentSoFar[drawn..]);
        True(!g.ContentSoFar[..drawn].Contains($"/UbG{held + 1} gs") && !g.ContentSoFar[..drawn].Contains($"/UbG{held + 2} gs"), "no content from before uses the names");
        Equal("0.123,0.456", string.Join(",", new[] { held + 1, held + 2 }.Select(n => States().GetDict("UbG" + n)!.GetNumber("ca")!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture))));
        // An opacity the page has is found under the name it was given, before the refused calls and after.
        g.SetOpacity(7 / (held + 1.0));
        Equal("/UbG7 gs\n", g.ContentSoFar[^9..]);
        Equal(held + 2, States().Entries.Count, "entries:");
        InTime(cost.Seconds < 1, took);
    }

    /// <summary>What is known of resources that were changed elsewhere while a call ran is not kept when the call is refused.</summary>
    [Fact]
    public static void ANameTakenBackFromResourcesThatWereChangedElsewhereIsGivenAgainToo()
    {
        var page = new PdfDocument().AddPage();
        PdfRef a = Thing(), b = Thing(), c = Thing(), d = Thing(), e = Thing();
        Equal("UbI1,UbI2", string.Join(",", Name(page, a), Name(page, b)));
        int before = page.Registered.Count;
        Equal("UbI3,UbI4", string.Join(",", Name(page, c), Name(page, d)));
        XObjects(page).Remove("UbI1");
        page.TakeBackResources(before);
        Equal("UbI2", string.Join(",", XObjects(page).Entries.Keys));
        Equal("UbI1,UbI3,UbI4,UbI2", string.Join(",", Name(page, e), Name(page, d), Name(page, c), Name(page, b)));
        True(ReferenceEquals(XObjects(page)["UbI3"], d) && ReferenceEquals(XObjects(page)["UbI4"], c), "each name holds its object");
    }

    /// <summary>
    /// Sixty thousand objects on one page, and again on a page that shares its resources: looking through the
    /// resources for each object is 3.6 thousand million steps and takes 7 seconds, and trying each name from 1 is
    /// 1.8 thousand million names, some 120 GB. Named by their number, they take 0.2 seconds and 47 MB.
    /// </summary>
    [Fact]
    public static void SixtyThousandObjectsAreNamedInTimeAndMemoryByTheirNumber()
    {
        const int count = 60_000;
        var pages = PagesThatShareResources(2);
        var things = Enumerable.Range(0, count).Select(_ => Thing()).ToArray();
        Name(pages[0], Thing(), "UbW");
        var cost = ThreadCpu.Cost(() =>
        {
            foreach (var page in pages)
                for (int i = 0; i < count; i++) Equal("UbX" + (i + 1), Name(page, things[i], "UbX"));
        });
        Equal(count + 1, XObjects(pages[0]).Entries.Count, "entries:");
        string took = $"naming {count} objects on two pages took {cost.Seconds:0.00} s and {cost.Bytes >> 20} MB";
        True(cost.Bytes < 128 << 20, took);
        InTime(cost.Seconds < 1.5, took);
    }

    // ---- flattening ----------------------------------------------------------------------------------

    /// <summary>
    /// A form of so many text fields that each have a value and no appearance, so that flattening draws each, as a
    /// file from a stranger may hold them. So many are on each page, and the pages have one resources object.
    /// </summary>
    private static PdfDocument Form(int fields, int onAPage)
    {
        int pages = (fields + onAPage - 1) / onAPage, firstPage = 5, firstField = firstPage + pages;
        var objects = new List<string>
        {
            $"<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [{string.Join(' ', Enumerable.Range(firstField, fields).Select(n => n + " 0 R"))}] /DA (/Helv 10 Tf 0 g) /DR <</Font <</Helv 4 0 R>>>>>>>>",
            $"<</Type /Pages /Kids [{string.Join(' ', Enumerable.Range(firstPage, pages).Select(n => n + " 0 R"))}] /Count {pages}>>",
            "<</Font <</Helv 4 0 R>>>>",
            "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding>>",
        };
        for (int p = 0; p < pages; p++)
            objects.Add($"<</Type /Page /Parent 2 0 R /MediaBox [0 0 600 800] /Resources 3 0 R /Annots [{string.Join(' ', Enumerable.Range(firstField + p * onAPage, Math.Min(onAPage, fields - p * onAPage)).Select(n => n + " 0 R"))}]>>");
        for (int i = 0; i < fields; i++)
            objects.Add($"<</Type /Annot /Subtype /Widget /F 4 /P {firstPage + i / onAPage} 0 R /Rect [50 {700 - i % 30 * 22} 250 {720 - i % 30 * 22}] /FT /Tx /T (n{i}) /V (Ada)>>");
        return PdfDocument.Open(RawPdf.Build("/Root 1 0 R", [.. objects]));
    }

    /// <summary>What flattening the form costs, after a look at what it made: each field is drawn once, under a name of its own.</summary>
    private static (double Seconds, long Bytes) FlattenCost(int fields, int onAPage)
    {
        var doc = Form(fields, onAPage);
        var form = doc.Form;
        Equal(fields, form.Fields.Count, "fields:");
        var cost = ThreadCpu.Cost(form.Flatten);
        var drawn = doc.Pages.SelectMany(page => Regex.Matches(ContentOf(page), @"/(UbX[0-9]+) Do").Select(match => match.Groups[1].Value)).ToList();
        Equal(string.Join(",", Enumerable.Range(1, fields).Select(n => "UbX" + n)), string.Join(",", drawn), "the names drawn, in the order of the fields:");
        var back = PdfDocument.Open(TestOutput.Record(doc.ToArray()));
        True(back.Form.Fields.Count == 0 && back.Pages.All(page => !page.Dictionary.ContainsKey("Annots")), "the saved file has no form and no widgets");
        Equal(fields, back.Pages.Sum(page => Regex.Matches(ContentOf(page), @"/UbX[0-9]+ Do").Count(match => XObjects(page).Get(match.Value[1..^3]) is PdfStream)), "names drawn in the saved file that hold a drawing:");
        Equal(0, back.Warnings.Count, "warnings:");
        return cost;
    }

    /// <summary>
    /// Twenty thousand fields flatten at ten times the cost of two thousand: about 10 KB and 70 microseconds a
    /// field. Before, each field cost what all the fields before it had cost together: 138 MB for 2,000 and 13.7 GB
    /// and 18 seconds for 20,000. A quick run takes 4,000, which is twice the cost of 2,000 and was four times.
    /// </summary>
    [Theory]
    [InlineData(1_000_000)] // every field on one page
    [InlineData(4)] // and four to a page, on pages that share their resources
    public static void FlatteningCostsByTheNumberOfFields(int onAPage)
    {
        FlattenCost(50, onAPage); // what is loaded once is not counted
        int many = LongRun.Quick ? 4_000 : 20_000, times = many / 2_000;
        var few = FlattenCost(2_000, onAPage);
        var cost = FlattenCost(many, onAPage);
        string took = $"flattening {many} fields took {cost.Seconds:0.00} s and {cost.Bytes >> 20} MB, and 2,000 fields {few.Seconds:0.00} s and {few.Bytes >> 20} MB";
        True(cost.Bytes < 1.5 * times * few.Bytes && cost.Bytes < many * (24L << 10), took);
        // Processor time of this thread. 2,000 fields take too little of it to be measured to a half, so a quick run holds it to a bound alone.
        InTime(cost.Seconds < 10 && (LongRun.Quick || cost.Seconds < 1.5 * times * Math.Max(few.Seconds, 0.2)), took);
    }

    /// <summary>One check box that is on, with so many widgets that name no state of their own (/AS).</summary>
    private static PdfDocument Box(int widgets)
    {
        string kids = "[" + string.Join(' ', Enumerable.Range(6, widgets).Select(n => n + " 0 R")) + "]";
        var objects = new List<string>
        {
            "<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [5 0 R]>>>>", "<</Type /Pages /Kids [3 0 R] /Count 1>>",
            $"<</Type /Page /Parent 2 0 R /MediaBox [0 0 600 800] /Resources <<>> /Annots {kids}>>",
            RawPdf.Stream("/Type /XObject /Subtype /Form /BBox [0 0 10 10]", "0 0 5 5 re f"u8.ToArray()),
            $"<</FT /Btn /T (box) /V /Yes /Kids {kids}>>",
        };
        objects.AddRange(Enumerable.Repeat("<</Type /Annot /Subtype /Widget /F 4 /P 3 0 R /Parent 5 0 R /Rect [50 50 70 70] /AP <</N <</On 4 0 R /Off 4 0 R>>>>>>", widgets));
        return PdfDocument.Open(RawPdf.Build("/Root 1 0 R", [.. objects]));
    }

    /// <summary>
    /// A box that stands alone may leave its state to the field's value, so flattening asks of each widget whether
    /// it is the only one. It counted all the widgets to answer, for each of them: 30,000 widgets took 21 seconds.
    /// </summary>
    [Fact]
    public static void AFieldOfManyWidgetsIsFlattenedInTimeByTheirNumber()
    {
        // The only widget of a field that is on shows the value, and has no drawing for it here: that is refused.
        Assert.Contains("'box': it is on, and has no appearance for that state", Assert.Throws<PdfNotSupportedException>(() => Box(1).Form.Flatten()).Message);
        // One of two leaves its state to nobody: it shows nothing, as a viewer shows it.
        var two = Box(2);
        two.Form.Flatten();
        True(two.Form.Fields.Count == 0 && !ContentOf(two.Pages[0]).Contains(" Do"), "two widgets without a state are flattened to nothing");

        const int count = 30_000;
        var many = Box(count);
        Equal(1, many.Form.Fields.Count, "fields:");
        var cost = ThreadCpu.Cost(many.Form.Flatten);
        string took = $"flattening one field of {count} widgets took {cost.Seconds:0.00} s and {cost.Bytes >> 20} MB";
        True(cost.Bytes < 256 << 20, took);
        True(many.Form.Fields.Count == 0 && !many.Pages[0].Dictionary.ContainsKey("Annots"), "the form and its widgets are gone");
        InTime(cost.Seconds < 3, took);
    }

    /// <summary>One list with so many options, shown by as many widgets that have no appearance, so that flattening draws each.</summary>
    private static PdfDocument List(int count)
    {
        string options = "[" + string.Join(' ', Enumerable.Range(0, count).Select(i => $"(option {i})")) + "]";
        string kids = "[" + string.Join(' ', Enumerable.Range(6, count).Select(n => n + " 0 R")) + "]";
        var objects = new List<string>
        {
            "<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [5 0 R] /DA (/Helv 10 Tf 0 g) /DR <</Font <</Helv 4 0 R>>>>>>>>", "<</Type /Pages /Kids [3 0 R] /Count 1>>",
            $"<</Type /Page /Parent 2 0 R /MediaBox [0 0 600 800] /Resources <</Font <</Helv 4 0 R>>>> /Annots {kids}>>",
            "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding>>",
            $"<</FT /Ch /T (list) /V (option 0) /Opt {options} /Kids {kids}>>",
        };
        objects.AddRange(Enumerable.Repeat("<</Type /Annot /Subtype /Widget /F 4 /P 3 0 R /Parent 5 0 R /Rect [50 50 250 150]>>", count));
        return PdfDocument.Open(RawPdf.Build("/Root 1 0 R", [.. objects]));
    }

    private static (double Seconds, long Bytes) ListCost(int count)
    {
        var doc = List(count);
        var form = doc.Form;
        Equal(1, form.Fields.Count, "fields:");
        var cost = ThreadCpu.Cost(form.Flatten);
        Equal(count, Regex.Matches(ContentOf(doc.Pages[0]), @"/UbX[0-9]+ Do").Count, "widgets drawn:");
        var back = PdfDocument.Open(TestOutput.Record(doc.ToArray()));
        True(back.Form.Fields.Count == 0 && !back.Pages[0].Dictionary.ContainsKey("Annots"), "the saved file has no form and no widgets");
        // Each widget shows the rows that have room, eight of them, from the first option, which is chosen and marked.
        foreach (string name in new[] { "UbX1", "UbX" + count })
        {
            string drawn = System.Text.Encoding.Latin1.GetString(((PdfStream)XObjects(back.Pages[0]).Get(name)!).Decode());
            Equal(string.Join(",", Enumerable.Range(0, Math.Min(count, 8)).Select(i => "option " + i)), string.Join(",",Regex.Matches(drawn, @"\((option [0-9]+)\) Tj").Select(match => match.Groups[1].Value)), $"rows of {name}:");
            Equal(1, Regex.Matches(drawn, "0.6 0.75 0.85 rg").Count, $"rows marked as chosen in {name}:");
        }
        return cost;
    }

    /// <summary>
    /// A list of 4,000 options on 4,000 widgets is flattened at four times the cost of 1,000 on 1,000: about 17 KB
    /// and 100 microseconds a widget. Before NUXPDF-97 each widget read all the options again, so the cost was the
    /// square: 140 MB for 1,000 and 2 GB and 2.5 seconds for 4,000. A quick run takes 2,000, which was 527 MB.
    /// </summary>
    [Fact]
    public static void AListOfManyOptionsOnManyWidgetsIsFlattenedByTheirNumber()
    {
        ListCost(5); // what is loaded once is not counted
        int many = LongRun.Quick ? 2_000 : 4_000, times = many / 1_000;
        // The bytes are the same on any machine, and they are what tells: a quarter of a megabyte a widget before, 17 KB
        // now. The processor time of this thread a busy machine lengthens severalfold, so it has room for four times
        // between the two sizes and is measured again, twice at most, before it counts as too long.
        for (int attempt = 1; ; attempt++)
        {
            var few = ListCost(1_000);
            var cost = ListCost(many);
            string took = $"flattening a list of {many} options on {many} widgets took {cost.Seconds:0.00} s and {cost.Bytes >> 20} MB, and of 1,000 on 1,000 {few.Seconds:0.00} s and {few.Bytes >> 20} MB";
            True(cost.Bytes < 1.5 * times * few.Bytes && cost.Bytes < many * (64L << 10), took);
            if (cost.Seconds < 4 * times * Math.Max(few.Seconds, 0.2)) break;
            InTime(attempt < 3, took + ", measured three times");
        }
    }

    /// <summary>
    /// A list that has no value is not drawn, and its options are not read for it: a file whose options cannot be
    /// read is flattened all the same, also when it was opened strictly, where reading them is refused. With a
    /// value the options are read, and the strict file is refused, as before NUXPDF-97.
    /// </summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public static void AListWithoutAValueIsFlattenedWithoutItsOptionsBeingRead(bool strict, bool value)
    {
        string file = System.Text.Encoding.Latin1.GetString(RawPdf.Build("/Root 1 0 R",
            "<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [5 0 R] /DA (/Helv 10 Tf 0 g) /DR <</Font <</Helv 4 0 R>>>>>>>>", "<</Type /Pages /Kids [3 0 R] /Count 1>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 600 800] /Resources <</Font <</Helv 4 0 R>>>> /Annots [6 0 R]>>",
            "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding>>",
            $"<</FT /Ch /T (list) {(value ? "/V (a)" : "")} /Opt 7 0 R /Kids [6 0 R]>>",
            "<</Type /Annot /Subtype /Widget /F 4 /P 3 0 R /Parent 5 0 R /Rect [50 50 250 150]>>", "[(a) (b)]"));
        // The table of the file gives a place for the options where they are not.
        string place = file.IndexOf("7 0 obj", StringComparison.Ordinal).ToString("D10");
        True(Regex.Matches(file, place).Count == 1, "control: the place of the options is in the table once");
        var doc = PdfDocument.Open(System.Text.Encoding.Latin1.GetBytes(file.Replace(place, (long.Parse(place) + 7).ToString("D10"))), new PdfOpenOptions { Strict = strict });
        if (strict && value)
        {
            Assert.Throws<PdfFormatException>(() => doc.Form.Flatten());
            return;
        }
        doc.Form.Flatten();
        Equal(value ? 1 : 0, doc.Warnings.Count, "warnings:");
        var back = PdfDocument.Open(TestOutput.Record(doc.ToArray()));
        True(back.Form.Fields.Count == 0 && !back.Pages[0].Dictionary.ContainsKey("Annots"), "the saved file has no form and no widget");
        Equal(value ? 1 : 0, Regex.Matches(ContentOf(back.Pages[0]), @"/UbX[0-9]+ Do").Count, "widgets drawn:");
    }

    // ---- resources that a caller changed ---------------------------------------------------------------

    /// <summary>The widths of the pictures that the content of a page draws, in order, by what its names hold in the saved file.</summary>
    private static string PicturesDrawn(PdfDocument doc)
    {
        var page = PdfDocument.Open(TestOutput.Record(doc.ToArray())).Pages[0];
        return string.Join(",", Regex.Matches(ContentOf(page), @"/(\S+) Do").Select(match => (XObjects(page).Get(match.Groups[1].Value) as PdfStream)?.Dictionary.GetInt("Width") ?? -1));
    }

    private static PdfImage Picture(string name, out int width)
    {
        var picture = PdfImage.FromFile(Asset(name));
        width = picture.PixelWidth;
        return picture;
    }

    /// <summary>
    /// A page remembers the name it has for each object it drew. A caller may give that name to another object,
    /// through <see cref="PdfPage.Dictionary"/>. The page then gave the old name again when it drew its object once
    /// more, and the page showed the caller's picture in its place (NUXPDF-97). It looks first, and names anew.
    /// </summary>
    [Fact]
    public static void AnObjectWhoseNameWasGivenToAnotherIsNamedAnewOnTheSamePage()
    {
        var doc = new PdfDocument();
        var page = doc.AddPage();
        var mine = Picture("graykey-13x9.png", out int myWidth);
        var theirs = new PdfDictionary { ["Type"] = new PdfName("XObject"), ["Subtype"] = new PdfName("Image"), ["ColorSpace"] = new PdfName("DeviceGray") };
        foreach (string key in new[] { "Width", "Height", "BitsPerComponent" }) theirs.Set(key, key == "Width" ? 3L : key == "Height" ? 1L : 8L);
        page.Graphics.DrawImage(mine, 10, 10, 20, 20);
        XObjects(page)["UbI1"] = new PdfRef(PdfStream.Create(new byte[3], compress: true, theirs));
        page.Graphics.DrawImage(mine, 40, 10, 20, 20);
        page.Graphics.DrawImage(mine, 70, 10, 20, 20);
        Equal("UbI1,UbI2", string.Join(",", XObjects(page).Entries.Keys), "names:");
        // What was drawn before shows what the caller gave its name to: that is the caller's doing. What is drawn after shows the picture.
        Equal($"3,{myWidth},{myWidth}", PicturesDrawn(doc));
    }

    /// <summary>
    /// The same for resources that were replaced whole: a font, a picture and an opacity that are drawn again are
    /// put into the new resources. Before, the page gave the names they had in the old ones, which led to nothing or
    /// to whatever had been given the name since.
    /// </summary>
    [Fact]
    public static void WhatIsDrawnAgainAfterTheResourcesWereReplacedIsNamedInTheNewOnes()
    {
        var doc = new PdfDocument();
        var page = doc.AddPage();
        var font = new PdfFont(PdfFontFace.Helvetica, 12);
        var first = Picture("graykey-13x9.png", out int firstWidth);
        var second = Picture("i-rgba8-33x17.png", out int secondWidth);
        True(firstWidth != secondWidth, "control: the pictures are told apart by their widths");
        void Draw(PdfImage picture)
        {
            page.Graphics.SetOpacity(0.5);
            page.Graphics.DrawString("text", font, PdfColor.Black, 10, 50);
            page.Graphics.DrawImage(picture, 10, 10, 20, 20);
        }
        Draw(first);
        page.Graphics.Dispose();
        page.Dictionary["Resources"] = new PdfDictionary();
        Draw(second);
        Draw(first);
        var resources = page.Dictionary.GetDict("Resources")!;
        Equal("UbI1,UbI2|UbF1|UbG1", string.Join("|", new[] { "XObject", "Font", "ExtGState" }.Select(kind => string.Join(",", resources.GetDict(kind)!.Entries.Keys))), "names in the new resources:");
        // The content from before the resources were replaced uses the name UbI1 too, which is the second picture's
        // now: PdfPage.Dictionary says that this is what replacing resources does. What was drawn after is right.
        Equal($"{secondWidth},{secondWidth},{firstWidth}", PicturesDrawn(doc));
    }
}
