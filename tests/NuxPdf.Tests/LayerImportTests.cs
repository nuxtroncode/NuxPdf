using System.Text;
using NuxPdf;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// NUXPDF-111. Which layers (optional content) of a file are hidden is said by its catalog, and a page only names
/// them. Pages that were merged or imported came without it, and what was hidden was shown.
/// </summary>
public static class LayerImportTests
{
    /// <summary>
    /// A file whose layers are the objects from 3 on, then its pages, then other objects. A layer of one letter is
    /// given as its name, another as the whole dictionary. In the texts, {A} stands for the reference to the layer
    /// A and {0} for that to the first of the other objects. A page names what it has in its resources, and draws a
    /// square in each layer of its properties: the first at the left.
    /// </summary>
    private static byte[] Source(string settings, string[] layers, string[] pages, params string[] others)
    {
        string Filled(string text)
        {
            for (int i = 0; i < layers.Length; i++) text = text.Replace("{" + NameOf(layers[i]) + "}", 3 + i + " 0 R");
            for (int i = 0; i < others.Length; i++) text = text.Replace("{" + i + "}", 3 + layers.Length + pages.Length + i + " 0 R");
            return text;
        }
        var objects = new List<string>
        {
            "<</Type /Catalog /Pages 2 0 R " + Filled(settings) + ">>",
            $"<</Type /Pages /Count {pages.Length} /Kids [{string.Join(' ', pages.Select((_, i) => 3 + layers.Length + i + " 0 R"))}]>>",
        };
        objects.AddRange(layers.Select(layer => Filled(layer.Length == 1 ? $"<</Type /OCG /Name (Layer {layer})>>" : layer)));
        objects.AddRange(pages.Select(page => Filled($"<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 60] {page}>>")));
        objects.AddRange(others.Select(Filled));
        return RawPdf.Build("/Root 1 0 R", [.. objects]);
    }

    private static string NameOf(string layer) => layer.Length == 1 ? layer : layer[(layer.IndexOf("(Layer ") + 7)..][..1];

    /// <summary>A page that names layers in its resources: /Pa for the layer A.</summary>
    private static string Page(string layers) => $"/Resources <</Properties <<{string.Concat(layers.Select(c => $"/P{c} {{{c}}} "))}>>>>";

    private static string Settings(string config) => $"/OCProperties <</OCGs [{{A}} {{B}} {{C}}] /D <<{config}>>>>";

    private static readonly string[] Abc = ["A", "B", "C"];

    private static PdfDictionary Properties(PdfDocument doc) => doc.Catalog.GetDict("OCProperties") ?? throw new Exception("the document has no settings for layers");
    private static PdfDictionary Config(PdfDocument doc) => Properties(doc).GetDict("D")!;

    /// <summary>A list of layers as text: the last letter of each name, the headings, and the lists in it.</summary>
    private static string Text(PdfObject? list) => list?.Resolve() switch
    {
        null or PdfNull => "-",
        PdfArray items => "[" + string.Join(' ', items.Items.Select(Text)) + "]",
        PdfDictionary layer when layer.GetText("Name") is { } name => name[^1..],
        PdfString heading => "(" + heading.ToText() + ")",
        PdfName name => name.Value,
        PdfDictionary use => $"{use.GetName("Event")}:{Text(use.Get("Category"))}:{Text(use.Get("OCGs"))}",
        _ => "?",
    };

    /// <summary>The layers that are off, by name: their order says nothing.</summary>
    private static string Hidden(PdfDocument doc) => Config(doc).GetArray("OFF") is { } off ? "[" + string.Join(' ', off.Items.Select(Text).Order(StringComparer.Ordinal)) + "]" : "-";

    private static List<string> Strings(PdfDocument doc)
    {
        var found = new List<string>();
        var seen = new HashSet<PdfObject>(ReferenceEqualityComparer.Instance);
        var open = new Stack<PdfObject>([doc.Trailer]);
        while (open.TryPop(out var o))
        {
            if (!seen.Add(o)) continue;
            if (o is PdfString text) found.Add(text.ToText());
            if (o is PdfRef r) open.Push(r.Value);
            if (o is PdfArray a) foreach (var item in a.Items) open.Push(item);
            if ((o as PdfDictionary ?? (o as PdfStream)?.Dictionary) is { } dict) foreach (var value in dict.Entries.Values) open.Push(value);
        }
        return found;
    }

    private static PdfDocument Merged(params byte[][] files) => RoundTrip(PdfDocument.Merge(files.Select(file => PdfDocument.Open(file)).ToArray()));

    /// <summary>A layer that a page names is the very object the settings list: a viewer goes by that.</summary>
    private static void SameLayer(PdfDocument doc, int page, string name, string list)
    {
        var named = doc.Pages[page].Dictionary.GetDict("Resources")!.GetDict("Properties")![name];
        True(named is PdfRef && (list == "OCGs" ? Properties(doc) : Config(doc)).GetArray(list)!.Items.Contains(named), $"/{name} of page {page + 1} is in {list}");
    }

    // ---- hidden stays hidden ---------------------------------------------------------------------------

    [Theory]
    [InlineData("/OFF [{B}]", "[B]")]
    [InlineData("", "-")]
    [InlineData("/BaseState /OFF", "[A B C]")]
    [InlineData("/BaseState /OFF /ON [{B}]", "[A C]")]
    [InlineData("/BaseState /ON /ON [{A}] /OFF [{C}]", "[C]")]
    [InlineData("/BaseState /Unchanged /OFF [{A}]", "[A]")]
    [InlineData("/ON [{A} {B}] /OFF [{B}]", "[B]")]                 // OFF is applied after ON
    [InlineData("/BaseState /OFF /ON [{A} {B}] /OFF [{B}]", "[B C]")]
    public static void ALayerIsHiddenAfterAMergeWhereItIsInTheSource(string config, string hidden)
    {
        byte[] file = Source(Settings(config), Abc, [Page("ABC")]);
        var merged = PdfDocument.Merge(PdfDocument.Open(file));
        Equal(0, merged.Warnings.Count, "warnings:");
        var back = RoundTrip(merged);
        Equal(hidden, Hidden(back));
        Equal("[A B C]", Text(Properties(back)["OCGs"]));
        foreach (char c in "ABC") SameLayer(back, 0, "P" + c, "OCGs");

        var target = new PdfDocument();
        target.AddPage();
        target.ImportPages(PdfDocument.Open(file, new PdfOpenOptions { Strict = true }));
        Equal(hidden, Hidden(RoundTrip(target)), "imported from a strict source:");
    }

    [Fact]
    public static void AnIndependentReaderShowsTheSameSquares()
    {
        // At the left a square in a layer that is hidden, in the middle one that is shown, at the right one in a group
        // that is shown only while the hidden layer is off.
        string page = "/Contents {0} /Resources <</Properties <</PA {A} /PB {B} /PC {1}>>>>";
        byte[] file = Source("/OCProperties <</OCGs [{A} {B}] /D <</OFF [{A}]>>>>", ["A", "B"], [page],
            RawPdf.Stream("", "/OC /PA BDC 10 10 40 40 re f EMC /OC /PB BDC 80 10 40 40 re f EMC /OC /PC BDC 150 10 40 40 re f EMC"u8.ToArray()),
            "<</Type /OCMD /OCGs [{A}] /P /AllOff>>");
        foreach (byte[] pdf in new[] { file, PdfDocument.Merge(PdfDocument.Open(file), PdfDocument.Open(file)).ToArray() })
        {
            var drawn = IndependentReader.Render(pdf);
            Equal(0, drawn.InkIn(new Area(0, 0, 70, 60)).Pixels, "pixels of the hidden square:");
            Equal(1600, drawn.InkIn(new Area(70, 0, 135, 60)).Pixels, "pixels of the shown square:");
            Equal(1600, drawn.InkIn(new Area(135, 0, 200, 60)).Pixels, "pixels of the square shown while the layer is off:");
        }
    }

    [Theory]
    [InlineData("/Resources <</XObject <</X {0}>>>>", "/Type /XObject /Subtype /Form /BBox [0 0 9 9] /OC {A}")]
    [InlineData("/Resources <</XObject <</X {0}>>>>", "/Type /XObject /Subtype /Image /Width 1 /Height 1 /BitsPerComponent 8 /ColorSpace /DeviceGray /OC {A}")]
    [InlineData("/Resources <</XObject <</X {0}>>>>", "/Type /XObject /Subtype /Form /BBox [0 0 9 9] /Resources <</Properties <</P {A}>>>>")]
    [InlineData("/Annots [<</Type /Annot /Subtype /Stamp /Rect [0 0 9 9] /OC {A}>>]", "")]
    [InlineData("/Annots [<</Type /Annot /Subtype /Stamp /Rect [0 0 9 9] /AP <</N {0}>>>>]", "/Type /XObject /Subtype /Form /BBox [0 0 9 9] /Resources <</Properties <</P {A}>>>>")]
    [InlineData("/Annots [<</Type /Annot /Subtype /Stamp /Rect [0 0 9 9] /OC <</Type /OCMD /OCGs {A}>>>>]", "")]
    public static void ALayerCountsWhateverNamesIt(string page, string stream)
    {
        var merged = Merged(Source(Settings("/OFF [{A} {B}]"), Abc, [page], RawPdf.Stream(stream, "f"u8.ToArray())));
        Equal("[A]", Hidden(merged));
        Equal("[A]", Text(Properties(merged)["OCGs"]));
    }

    [Fact]
    public static void AGroupOfLayersBringsEveryLayerItNames()
    {
        byte[] file = Source("/OCProperties <</OCGs [{A} {B} {C} {D}] /D <</OFF [{B} {C} {D}]>>>>", ["A", "B", "C", "D"], ["/Resources <</Properties <</P {0}>>>>"],
            "<</Type /OCMD /OCGs [{A} {B}] /P /AllOn /VE [/Or [/Not {C}] {A}]>>");
        var merged = Merged(file);
        Equal("[B C]", Hidden(merged));
        var group = merged.Pages[0].Dictionary.GetDict("Resources")!.GetDict("Properties")!.GetDict("P")!;
        Equal("AllOn", group.GetName("P"));
        Equal("[A B]", Text(group["OCGs"]));
        Equal("[Or [Not C] A]", Text(group["VE"]));
        True(Config(merged).GetArray("OFF")!.Items.Contains(group.GetArray("OCGs")!.Items[1]), "the group names the layer that the settings list");
    }

    // ---- what comes and what stays ---------------------------------------------------------------------

    [Fact]
    public static void LayersThatThePagesDoNotNameStayBehindWithTheirNames()
    {
        byte[] file = Source("/OCProperties <</OCGs [{A} {B} {C}] /D <</Name (Secret set) /Creator (Secret maker) /OFF [{A} {B} {C}] /Order [{A} [(Secret heading) {B}] [(Heading) {C}]] /RBGroups [[{A} {B}] [{A} {C}]] /Locked [{B} {A}] /AS [<</Event /View /Category [/View] /OCGs [{B}]>> <</Event /Print /Category [/Print] /OCGs [{B} {A}]>>]>>>>",
            Abc, [Page("AC"), Page("B")]);
        var target = new PdfDocument();
        target.ImportPages(PdfDocument.Open(file), 0, 1);
        var back = RoundTrip(target);
        Equal("[A C]", Text(Properties(back)["OCGs"]));
        Equal("[A C]", Hidden(back));
        Equal("[A [(Heading) C]]", Text(Config(back)["Order"]));
        Equal("[[A] [A C]]", Text(Config(back)["RBGroups"]));
        Equal("[A]", Text(Config(back)["Locked"]));
        Equal("[Print:[Print]:[A]]", Text(Config(back)["AS"]));
        var texts = Strings(back);
        True(texts.Contains("Layer A") && !texts.Exists(text => text == "Layer B" || text.StartsWith("Secret")), "texts of the file: " + string.Join(", ", texts));
    }

    private const string Rich = "/OFF [{B} {D}] /ListMode /VisiblePages /Order [{A} [{B} {C}] [(Heading) {D} [{E}]]] /RBGroups [[{B} {C}]] /Locked [{D} {A}] " +
        "/AS [<</Event /View /Category [/View /Zoom] /OCGs {0}>> <</Event /Print /Category [/Print] /OCGs {0}>> <</Event /Export /Category [/Export] /OCGs {0}>>]";
    private static readonly string[] Five = ["A", "B", "C", "D", "<</Type /OCG /Name (Layer E) /Usage <</Print <</PrintState /OFF>> /View <</ViewState /ON>>>>>>"];
    private static byte[] RichFile(params string[] pages) => Source($"/OCProperties <</OCGs {{0}} /D <<{Rich}>>>>", Five, pages, "[{A} {B} {C} {D} {E}]");

    private static void IsRich(PdfDocument doc)
    {
        Equal("[B D]", Hidden(doc));
        Equal("VisiblePages", Config(doc).GetName("ListMode"));
        Equal("[A [B C] [(Heading) D [E]]]", Text(Config(doc)["Order"]));
        Equal("[[B C]]", Text(Config(doc)["RBGroups"]));
        Equal("[D A]", Text(Config(doc)["Locked"]));
        Equal("[View:[View Zoom]:[A B C D E] Print:[Print]:[A B C D E] Export:[Export]:[A B C D E]]", Text(Config(doc)["AS"]));
        Equal("OFF", ((PdfDictionary)Properties(doc).GetArray("OCGs")!.Single(x => Text(x) == "E")!.Resolve()).GetDict("Usage")!.GetDict("Print")!.GetName("PrintState"));
    }

    [Fact]
    public static void TheOtherSettingsOfALayerComeAlong() => IsRich(Merged(RichFile(Page("ABCDE"))));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void PagesImportedOneAtATimeAndAgainGiveTheSameSettings(bool changed)
    {
        // The nested layer comes before the one it is under, and the last one of a list before the first.
        var source = PdfDocument.Open(RichFile(Page("EC"), Page("DB"), Page("A"), "", Page("EC")));
        var target = new PdfDocument();
        for (int i = 0; i < 5; i++)
        {
            // A source whose catalog was asked for may have changed, and is read again in every call.
            if (changed) _ = source.Catalog;
            target.ImportPages(source, i, 1);
            if (i == 0) Equal("[[() C] [(Heading) [() E]]]", Text(Config(target)["Order"]), "a layer whose place is under one that did not come has a list without a heading:");
        }
        target.ImportPages(source);
        Equal(!changed, source.AsOpened, "as it was opened:");
        var back = RoundTrip(target);
        IsRich(back);
        Equal(5, Properties(back).GetArray("OCGs")!.Count, "layers:");
        SameLayer(back, 0, "PC", "OCGs");
        SameLayer(back, 5, "PC", "OCGs");
        Equal(0, target.Warnings.Count, "warnings:");
    }

    [Fact]
    public static void EachCallTakesTheStateTheSourceHasThen()
    {
        var source = PdfDocument.Open(Source(Settings("/OFF [{A}]"), Abc, [Page("A"), Page("B")]));
        var target = new PdfDocument();
        target.ImportPages(source, 0, 1);
        var off = source.Catalog.GetDict("OCProperties")!.GetDict("D")!.GetArray("OFF")!;
        off.Items.Clear();                  // as many as before
        off.Add(source.Pages[1].Dictionary.GetDict("Resources")!.GetDict("Properties")!["PB"]!);
        Equal("[A]", Hidden(target), "what is done to the source later does not reach the copy:");
        target.ImportPages(source, 1, 1);
        Equal("[A B]", Hidden(RoundTrip(target)));
        // A list that is replaced, and an entry of the settings.
        void Now(string hidden, Action change)
        {
            change();
            Equal(hidden, Hidden(PdfDocument.Merge(source)));
        }
        var config = source.Catalog.GetDict("OCProperties")!.GetDict("D")!;
        Now("[B]", () => { });
        Now("[A]", () => off.Items[0] = source.Pages[0].Dictionary.GetDict("Resources")!.GetDict("Properties")!["PA"]!);
        // Another object behind the reference that the list and the page hold.
        Now("[A]", () => ((PdfRef)off.Items[0]).Value = new PdfDictionary(((PdfRef)off.Items[0]).Value as PdfDictionary ?? new PdfDictionary()));
        // The same for a reference that was made here.
        var made = new PdfRef(new PdfDictionary());
        Now("[A C]", () => { off.Add(made); source.Pages[1].Dictionary.GetDict("Resources")!.GetDict("Properties")!["PC"] = made; made.Value = new PdfDictionary { ["Name"] = new PdfString("C"u8.ToArray()) }; });
        Now("[A C]", () => made.Value = new PdfDictionary((PdfDictionary)made.Value));
        Now("-", () => config["OFF"] = new PdfArray());
        Now("[A B]", () => config.Set("BaseState", "OFF"));
        Now("-", () => source.Catalog.GetDict("OCProperties")!["D"] = new PdfDictionary());
    }

    [Theory]
    [InlineData("", "/OFF [{A}]")]
    [InlineData("/OFF [{A}]", "")]
    public static void ALayerThatTheSourceShowsOnceAndHidesOnceIsHidden(string first, string then)
    {
        byte[] File(string config) => Source(Settings(config), Abc, [Page("AB"), Page("A"), Page("B")]);
        var source = PdfDocument.Open(File(first));
        var target = new PdfDocument();
        target.ImportPages(source, 0, 1);
        var other = new PdfArray();
        if (then.Length > 0) other.Add(source.Pages[0].Dictionary.GetDict("Resources")!.GetDict("Properties")!["PA"]!);
        source.Catalog.GetDict("OCProperties")!.GetDict("D")!["OFF"] = other;
        target.ImportPages(source, 2, 1);
        for (int i = 0; i < 3; i++) target.ImportPages(source, 1, 1);
        Equal("[A]", Hidden(RoundTrip(target)));
        Equal("[A B]", Text(Properties(target)["OCGs"]));
        Assert.Contains("showed one of its layers at one time", Assert.Single(target.Warnings).Message);
    }

    // ---- several sources, and a target with layers of its own ------------------------------------------

    [Fact]
    public static void LayersOfOneNameInSeveralFilesStaySeparate()
    {
        byte[] hides = Source(Settings("/OFF [{A}] /Order [{A}]"), Abc, [Page("A")]), shows = Source(Settings("/Order [{A}]"), Abc, [Page("A")]);
        var merged = PdfDocument.Merge(PdfDocument.Open(shows), PdfDocument.Open(hides), PdfDocument.Open(shows));
        Equal(0, merged.Warnings.Count, "warnings:");
        var back = RoundTrip(merged);
        Equal("[A A A]", Text(Properties(back)["OCGs"]));
        Equal("[A A A]", Text(Config(back)["Order"]));
        Equal("[A]", Hidden(back));
        SameLayer(back, 1, "PA", "OFF");
    }

    [Fact]
    public static void ATargetKeepsItsOwnLayersAsTheyWere()
    {
        // All its layers, the shown ones and the order are one list, and what it does not mention is hidden.
        byte[] own = Source("/OCProperties <</OCGs {0} /D <</BaseState /OFF /ON {0} /Order {0} /Name (Mine)>>>>", ["X", "Y"], [Page("XY")], "[{X} {Y}]");
        var target = PdfDocument.Open(own);
        target.ImportPages(PdfDocument.Open(Source(Settings("/OFF [{A}] /Order [{C} {A}]"), Abc, [Page("ABC")])));
        var back = RoundTrip(target);
        Equal("[X Y A B C]", Text(Properties(back)["OCGs"]));
        Equal("[X Y B C]", Text(Config(back)["ON"]), "a shown layer is listed as shown, and a hidden one is not:");
        Equal("[A]", Hidden(back));
        Equal("[X Y C A]", Text(Config(back)["Order"]));
        Equal("Mine", Config(back).GetText("Name"));
        // What a document leaves as it was has to be mentioned as well.
        target = PdfDocument.Open(Source("/OCProperties <</OCGs [{X}] /D <</BaseState /Unchanged>>>>", ["X"], [Page("X")]));
        target.ImportPages(PdfDocument.Open(Source(Settings("/OFF [{A}]"), Abc, [Page("AB")])));
        Equal("[B]", Text(Config(target)["ON"]));
        Equal(0, target.Warnings.Count, "warnings:");
    }

    [Fact]
    public static void AFileWithoutSettingsForItsLayersIsLeftAlone()
    {
        byte[] none = Source("", Abc, [Page("A")]);
        Equal(false, Merged(none).Catalog.ContainsKey("OCProperties"), "settings made for a file that has none:");
        // In a target that hides what it does not mention, the layer has to be mentioned.
        var target = PdfDocument.Open(Source("/OCProperties <</OCGs [{X}] /D <</BaseState /OFF /Intent /Design>>>>", ["X"], [Page("X")]));
        target.ImportPages(PdfDocument.Open(none));
        Equal("[A]", Text(Config(RoundTrip(target))["ON"]));
        Equal(0, target.Warnings.Count, "warnings:");
    }

    /// <summary>A viewer shows every layer of a file that has no list of them, and hides a group of layers that are not in the list.</summary>
    [Theory]
    [InlineData("none first")]
    [InlineData("none last")]
    [InlineData("into none")]
    [InlineData("into damaged settings")]
    public static void LayersOfAFileWithoutSettingsAreShownBesideThoseOfAFileWithSettings(string order)
    {
        const string InGroup = "/Contents {0} /Resources <</Properties <</P {1}>>>>";
        string square = RawPdf.Stream("", "/OC /P BDC 10 10 40 40 re f EMC"u8.ToArray());
        byte[] Without(string settings) => Source(settings, ["N"], [InGroup], square, "<</Type /OCMD /OCGs [{N}]>>");
        byte[] none = Without(""), with = Source(Settings("/OFF [{A}]"), Abc, [InGroup], square, "<</Type /OCMD /OCGs [{A}]>>");
        PdfDocument merged;
        if (order == "none first") merged = PdfDocument.Merge(PdfDocument.Open(none), PdfDocument.Open(with));
        else if (order == "none last") merged = PdfDocument.Merge(PdfDocument.Open(with), PdfDocument.Open(none));
        else (merged = PdfDocument.Open(order == "into none" ? none : Without("/OCProperties 5"))).ImportPages(PdfDocument.Open(with));
        byte[] saved = merged.ToArray();
        int shown = order == "none last" ? 1 : 0;
        Equal(1600, IndependentReader.Render(saved, shown + 1).InkIn().Pixels, "pixels of the page without settings:");
        Equal(0, IndependentReader.Render(saved, 2 - shown).InkIn().Pixels, "pixels of the hidden layer:");
        Equal(shown == 0 ? "[N A]" : "[A N]", Text(Properties(merged)["OCGs"]));
        Equal("[A]", Hidden(merged));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void ALayerWithoutSettingsThatWentWithItsPageIsShownWhenItComesBack(bool before)
    {
        // The page goes before the target has settings, or after.
        var none = PdfDocument.Open(Source("", ["N"], [Page("N")]));
        var with = PdfDocument.Open(Source(Settings("/OFF [{A}]"), Abc, [Page("A")]));
        var target = new PdfDocument();
        target.ImportPages(none);
        if (before) { target.AddPage(); target.RemovePage(0); }
        target.ImportPages(with);
        if (!before) target.RemovePage(0);
        Equal("[A]", Text(Properties(RoundTrip(target))["OCGs"]), "without the page:");
        target.ImportPages(none);
        Equal("[A N]", Text(Properties(RoundTrip(target))["OCGs"]));
        Equal("[A]", Hidden(target));
        Equal(1, Properties(target).GetArray("OCGs")!.Items.Count(layer => Text(layer) == "N"), "entries for the layer:");
    }

    /// <summary>
    /// The settings go with the last layer. What an import then finds on a page that was removed must not be entered
    /// as shown: the state it came with counts when the page comes back.
    /// </summary>
    [Theory]
    [InlineData("same file")]
    [InlineData("other file")]
    [InlineData("both files removed")]
    public static void AHiddenLayerComesBackHiddenAfterTheSettingsWentAndOthersCame(string between)
    {
        var source = PdfDocument.Open(Source(Settings("/OFF [{A}]"), Abc, [Page("A"), Page("B")]));
        var other = PdfDocument.Open(Source("/OCProperties <</OCGs [{X} {Y}] /D <</OFF [{X}]>>>>", ["X", "Y"], [Page("X"), Page("Y")]));
        var target = new PdfDocument();
        target.ImportPages(source, 0, 1);
        if (between == "both files removed") target.ImportPages(other, 0, 1);
        while (target.Pages.Count > 0) target.RemovePage(0);
        SavedWithoutItsPages(target);
        Equal(false, target.Catalog.ContainsKey("OCProperties"), "settings after every page went:");
        target.ImportPages(between == "same file" ? source : other, 1, 1);
        Equal("-", Text(Config(target)["OFF"]));
        Equal(1, Properties(target).GetArray("OCGs")!.Count, "layers while the hidden one is gone:");
        target.ImportPages(source, 0, 1);
        target.ImportPages(other, 0, 1);
        Equal("[A X]", Hidden(RoundTrip(target)));
        SameLayer(target, 1, "PA", "OFF");
        SameLayer(target, 2, "PX", "OFF");
        Equal(0, target.Warnings.Count, "warnings:");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void ALayerThatTheTargetHidComesBackHidden(bool settingsWent)
    {
        // The source says nothing of its layer, and the target switched it off.
        var none = PdfDocument.Open(Source("", ["N"], [Page("N")]));
        var with = PdfDocument.Open(Source(Settings(""), Abc, [Page("A"), Page("B")]));
        var target = new PdfDocument();
        target.ImportPages(none);
        target.ImportPages(with, 0, 1);
        Config(target)["OFF"] = new PdfArray { Properties(target).GetArray("OCGs")!.Items.Single(layer => Text(layer) == "N") };
        if (settingsWent) target.RemovePage(1);
        target.RemovePage(0);
        if (settingsWent) SavedWithoutItsPages(target); else target.ToArray();
        Equal(!settingsWent, target.Catalog.ContainsKey("OCProperties"), "settings:");
        target.ImportPages(none);
        target.ImportPages(with, 1, 1);
        Equal("[N]", Hidden(RoundTrip(target)));
    }

    [Theory]
    [InlineData("A")]
    [InlineData("<</Name (Layer A)>>")]     // a layer only because the settings list it
    public static void ALayerThatASourceHidesOnlySinceItHasSettingsIsHidden(string layer)
    {
        var source = PdfDocument.Open(Source("", [layer], [Page("A")]));
        var target = new PdfDocument();
        target.ImportPages(source);
        var list = new PdfArray { source.Pages[0].Dictionary.GetDict("Resources")!.GetDict("Properties")!["PA"]! };
        source.Catalog["OCProperties"] = new PdfDictionary { ["OCGs"] = list, ["D"] = new PdfDictionary { ["OFF"] = list } };
        target.ImportPages(source);
        SameLayer(target, 1, "PA", "OFF");
        SameLayer(target, 1, "PA", "OCGs");
        Equal(1, Properties(target).GetArray("OCGs")!.Count, "layers:");
        Assert.Contains("showed one of its layers at one time", Assert.Single(target.Warnings).Message);
    }

    [Fact]
    public static void TheListsOfADocumentThatIsImportedOnAreComplete()
    {
        // The first target was not asked for its catalog, so its layers are not in all lists yet.
        var between = new PdfDocument();
        between.ImportPages(PdfDocument.Open(RichFile(Page("ABCDE"))));
        IsRich(PdfDocument.Merge(between));
    }

    [Fact]
    public static void AFileWithLayersThatNoImportedPageNamesAddsNothing() =>
        Equal(false, Merged(Source(Settings("/OFF [{A}]"), Abc, [""])).Catalog.ContainsKey("OCProperties"), "settings:");

    // ---- what cannot be carried over -------------------------------------------------------------------

    [Fact]
    public static void SettingsForDifferentPurposesAreJoinedAndSaidSo()
    {
        byte[] View(string intent) => Source(Settings("/OFF [{A}] " + intent), Abc, [Page("A")]);
        var same = PdfDocument.Merge(PdfDocument.Open(View("/Intent [/Design /View]")), PdfDocument.Open(View("/Intent [/View /Design]")));
        Equal("[Design View]", Text(Config(same)["Intent"]));
        Equal(0, same.Warnings.Count, "warnings for the same purposes:");
        Equal("[]", Text(Config(PdfDocument.Merge(PdfDocument.Open(View("/Intent []"))))["Intent"]));

        var strict = new PdfOpenOptions { Strict = true };
        var merged = PdfDocument.Open(View(""), strict);
        merged.ImportPages(PdfDocument.Open(View("/Intent /Design"), strict));
        Equal("[View Design]", Text(Config(merged)["Intent"]));
        Equal("[A A]", Hidden(RoundTrip(merged)));
        var warning = Assert.Single(merged.Warnings);
        Equal(PdfWarningKind.ObjectRepaired, warning.Kind);
        Assert.Contains("another purpose", warning.Message);
    }

    [Fact]
    public static void TheOtherSetsOfSettingsAreNotBroughtAndAWarningSaysSo()
    {
        byte[] file = Source("/OCProperties <</OCGs [{A}] /D <</OFF [{A}]>> /Configs [<</Name (Other set)>>]>>", ["A"], [Page("A"), ""]);
        var merged = PdfDocument.Merge(PdfDocument.Open(file));
        Assert.Contains("/Configs", Assert.Single(merged.Warnings).Message);
        Equal("[A]", Hidden(RoundTrip(merged)));
        True(!Strings(merged).Contains("Other set"), "the name of the other set stays behind");
        var plain = new PdfDocument();
        plain.ImportPages(PdfDocument.Open(file), 1, 1);
        Equal(0, plain.Warnings.Count, "warnings for a page without layers:");
        Equal(0, PdfDocument.Merge(PdfDocument.Open(Source("/OCProperties <</OCGs [{A}] /D <<>> /Configs []>>", ["A"], [Page("A")]))).Warnings.Count, "warnings for no other sets:");
    }

    /// <summary>What is damaged is read as absent, as viewers do: the result shows what the source shows.</summary>
    [Theory]
    [InlineData("/OCProperties 5", "-", "(/OCProperties) are damaged")]
    [InlineData("/OCProperties <</OCGs [{A} {B}] /D [1]>>", "-", "/D ")]
    [InlineData("/OCProperties <</OCGs [{A} {B}] /D <</OFF 7>>>>", "-", "/OFF ")]
    [InlineData("/OCProperties <</OCGs [{A} {B}] /D <</OFF {0}>>>>", "-", "/OFF ", "[ <</Oops")]     // an object that cannot be read
    [InlineData("/OCProperties <</OCGs [{A} {B}] /D <</OFF [{A}] /ON (x)>>>>", "[A]", "/ON ")]
    [InlineData("/OCProperties <</OCGs [{A} {B}] /D <</OFF [{A}] /BaseState 1>>>>", "[A]", "/BaseState ")]
    [InlineData("/OCProperties <</OCGs [{A} {B}] /D <</OFF [{A}] /AS 3>>>>", "[A]", "/AS ")]
    [InlineData("/OCProperties <</OCGs [{A} {B}] /D <</OFF [{A}] /AS [<</Event /View /OCGs 3>>]>>>>", "[A]", "/AS ")]
    [InlineData("/OCProperties <</OCGs 5 /D <</OFF [{A}]>>>>", "[A]", "/OCGs ")]
    public static void AnEntryThatIsDamagedIsReadAsIfItWereNotThere(string settings, string hidden, string named, params string[] others)
    {
        byte[] file = Source(settings, ["A", "B"], [Page("AB"), ""], others);
        static List<PdfWarning> Said(PdfDocument doc) => doc.Warnings.Where(w => w.Kind == PdfWarningKind.ObjectRepaired && w.Message.Contains("settings for layers")).ToList();
        var source = PdfDocument.Open(file);
        var target = new PdfDocument();
        target.ImportPages(source, 1, 1);
        Equal(0, Said(source).Count + Said(target).Count, "warnings for a page without layers:");
        target.ImportPages(source, 0, 1);
        target.ImportPages(source);
        Equal(hidden, target.Catalog.ContainsKey("OCProperties") ? Hidden(RoundTrip(target)) : "-");
        Assert.Contains(named, Assert.Single(Said(source)).Message);
        Assert.Contains(named, Assert.Single(Said(target)).Message);

        var strict = PdfDocument.Open(file, new PdfOpenOptions { Strict = true });
        var refused = new PdfDocument();
        for (int i = 0; i < 2; i++) Assert.ThrowsAny<PdfFormatException>(() => refused.ImportPages(strict, 0, 1));
        // A page without layers comes, and nothing tells of the layer of the page that did not.
        refused.ImportPages(strict, 1, 1);
        Equal(1, RoundTrip(refused).Pages.Count, "pages:");
        Equal(false, refused.Catalog.ContainsKey("OCProperties"), "settings:");
    }

    [Theory]
    [InlineData("/ListMode 5")]     // says nothing of what is shown
    [InlineData("/OFF null")]
    [InlineData("/OFF 99 0 R")]     // by the rules of the format, null
    [InlineData("/OFF [99 0 R null 4 (x)]")]
    public static void NullInTheSettingsIsNoDamage(string config)
    {
        var source = PdfDocument.Open(Source(Settings(config), Abc, [Page("A")]));
        var back = RoundTrip(PdfDocument.Merge(source));
        Equal("-", Hidden(back));
        Equal(0, source.Warnings.Count, "warnings:");
    }

    [Theory]
    [InlineData("<</Name (Layer A)>>")]
    [InlineData("<</Intent /View /X (Layer A)>>")]
    [InlineData("<</Type /Other /Name (Layer A)>>")]
    [InlineData("a stream")]
    public static void ALayerIsWhatTheSettingsListWhateverItSaysItIs(string layer)
    {
        if (layer == "a stream") layer = RawPdf.Stream("/Type /OCG /Name (Layer A)", "x"u8.ToArray());
        // In every list, only in that of all layers, and only in ON and OFF.
        foreach (string settings in new[] { Settings("/OFF [{A}]"), Settings("/BaseState /OFF"), "/OCProperties <</OCGs [{B}] /D <</OFF [{A}]>>>>" })
        {
            var merged = PdfDocument.Merge(PdfDocument.Open(Source(settings, [layer, "B", "C"], [Page("AB")])));
            SameLayer(merged, 0, "PA", "OFF");
            SameLayer(merged, 0, "PA", "OCGs");
        }
        var shown = PdfDocument.Open(Source("/OCProperties <</OCGs [{X}] /D <</BaseState /OFF>>>>", ["X"], [Page("X")]));
        shown.ImportPages(PdfDocument.Open(Source("/OCProperties <</OCGs [{B}] /D <</ON [{A}]>>>>", [layer, "B"], [Page("A")])));
        SameLayer(shown, 1, "PA", "ON");
    }

    [Fact]
    public static void ALayerBehindAnotherObjectIsFound()
    {
        // The page and the settings name an object that is only a reference to the layer. A viewer compares what they name.
        byte[] file = Source("/OCProperties <</OCGs [{0}] /D <</OFF [{0}]>>>>", ["B"], ["/Resources <</Properties <</PB {0}>>>>"], "{B}");
        SameLayer(PdfDocument.Merge(PdfDocument.Open(file)), 0, "PB", "OFF");
    }

    [Fact]
    public static void AFurtherCopyOfAPageHasTheLayerItBringsHidden()
    {
        // The layer leads to its page, so each copy of the page has a layer of its own.
        byte[] file = Source("/OCProperties <</OCGs [{A}] /D <</OFF [{A}]>>>>", ["<</Type /OCG /Name (Layer A) /Of {0}>>"], ["/Annots [{0}]"], "<</Type /Annot /Subtype /Stamp /Rect [0 0 9 9] /OC {A}>>");
        var source = PdfDocument.Open(file);
        var target = new PdfDocument();
        target.ImportPages(source);
        target.ImportPages(source);
        var off = Config(target).GetArray("OFF")!.Items;
        for (int page = 0; page < 2; page++)
            True(off.Contains(((PdfDictionary)target.Pages[page].Dictionary.GetArray("Annots")![0]!.Resolve())["OC"]!), $"the layer of page {page + 1} is hidden");
    }

    [Fact]
    public static void AHeadingThatIsAnObjectOfItsOwnIsAHeading()
    {
        var source = PdfDocument.Open(Source(Settings("/Order [{B} [{0} {A}]]"), Abc, [Page("AB")], "(Heading)"));
        var merged = PdfDocument.Merge(source);
        Equal("[B [(Heading) A]]", Text(Config(merged)["Order"]));
        var direct = PdfDocument.Open(Source(Settings("/Order [[(Heading) {A}]]"), Abc, [Page("AB")]));
        True(!ReferenceEquals(((PdfArray)Config(PdfDocument.Merge(direct)).GetArray("Order")![0]!)[0], ((PdfArray)Config(direct).GetArray("Order")![0]!)[0]), "the heading is a copy");
    }

    [Fact]
    public static void OnlyPagesThatNameALayerBringItAfterACallThatWasRefused()
    {
        // The first page names a layer, and then something that a strict source refuses to give.
        string bad = "/Resources <</Properties <</PA {A}>>>> /Annots [{0}]";
        var source = PdfDocument.Open(Source(Settings("/OFF [{A} {B}]"), Abc, [bad, Page("B"), Page("A")], "<</Type /Annot /Subtype /Stamp /Rect [0 0 9 9] /AP {1}>>", "[ <</Oops"), new PdfOpenOptions { Strict = true });
        var target = new PdfDocument();
        Assert.ThrowsAny<PdfFormatException>(() => target.ImportPages(source, 0, 1));
        target.ImportPages(source, 1, 1);
        Equal("[B]", Text(target.CatalogAsItIs.GetDict("OCProperties")!["OCGs"]), "the layer of the page that did not come is not mentioned:");
        target.ImportPages(source, 2, 1);
        target.ImportPages(source, 2, 1);
        Equal("[A B]", Hidden(RoundTrip(target)));
        Equal("[B A]", Text(Properties(target)["OCGs"]), "each layer once:");
    }

    [Fact]
    public static void AProtectedFileKeepsItsLayersHidden()
    {
        var source = PdfDocument.Open(Source(Settings("/OFF [{A}] /Order [[(Heading) {A}]]"), Abc, [Page("AB")]));
        source.Security.Encrypt("user", "owner");
        var merged = PdfDocument.Merge(PdfDocument.Open(source.ToArray(), "owner"));
        merged.Security.RemoveEncryption();
        var back = RoundTrip(merged);
        Equal("[A]", Hidden(back));
        Equal("[[(Heading) A]]", Text(Config(back)["Order"]));
        SameLayer(back, 0, "PA", "OFF");
    }

    [Theory]
    [InlineData("merged")]
    [InlineData("imported")]
    [InlineData("page removed")]
    public static async Task AProtectedSaveHasTheLayersAsTheyAreInTheSource(string how)
    {
        PdfDocument Made()
        {
            var source = PdfDocument.Open(RichFile(Page("ABCDE"), Page("E")));
            PdfDocument doc;
            if (how == "merged") doc = PdfDocument.Merge(source);
            else
            {
                doc = new PdfDocument();
                doc.ImportPages(source, 0, 1);
                if (how == "page removed") { doc.ImportPages(PdfDocument.Open(Source(Settings("/OFF [{B}] /Order [{B}]"), ["A", "B", "C"], [Page("B")]))); doc.RemovePage(1); }
            }
            doc.Security.Encrypt("user", "owner");
            return doc;
        }
        using var stream = new MemoryStream();
        Made().Save(stream);
        using var written = new MemoryStream();
        await Made().SaveAsync(written, TestContext.Current.CancellationToken);
        string path = Path.GetTempFileName();
        try
        {
            Made().Save(path);
            byte[] saved = await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken);
            await Made().SaveAsync(path, TestContext.Current.CancellationToken);
            foreach (byte[] file in new[] { stream.ToArray(), written.ToArray(), saved, await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken) })
            {
                Assert.Throws<PdfPasswordException>(() => PdfDocument.Open(file));
                var back = PdfDocument.Open(file, "user");
                IsRich(back);
                Equal(5, Properties(back).GetArray("OCGs")!.Count, "layers:");
                foreach (char c in "ABCDE") SameLayer(back, 0, "P" + c, "OCGs");
                SameLayer(back, 0, "PB", "OFF");
            }
        }
        finally { File.Delete(path); }
    }

    // ---- made to do harm -------------------------------------------------------------------------------

    [Fact]
    public static void ListsThatLeadBackToThemselvesOrAreNestedDeepCome()
    {
        // 200 lists, each in the one before, with a layer in the last.
        var deep = Enumerable.Range(1, 200).Select(i => i < 200 ? $"[{{{i + 1}}}]" : "[{B}]");
        byte[] file = Source($"/OCProperties <</OCGs [{{A}}] /D <</OFF [{{A}} {{B}}] /Order {{0}} /RBGroups [{{1}}]>>>>", ["A", "B"], [Page("AB")], ["[{A} {0} [{0} {A}]]", .. deep]);
        var back = Merged(file);
        Equal("[A B]", Hidden(back));
        Equal("[A [A]]", Text(Config(back)["Order"]));
        Equal("-", Text(Config(back)["RBGroups"]), "a list too deep to follow:");
    }

    [Fact]
    public static void ManyLayersAPageACallCostByThePagesImported()
    {
        // The settings of a source that is as it was opened are read once, for every target.
        const int Count = 400;
        var layers = Enumerable.Range(0, Count).Select(i => $"<</Type /OCG /Name (Layer {(char)(0x4E + i % 5)}{i})>>").ToArray();
        string all = string.Join(' ', Enumerable.Range(0, Count).Select(i => 3 + i + " 0 R"));
        byte[] file = Source($"/OCProperties <</OCGs [{all}] /D <</OFF [{all}] /Order [{all}]>>>>", layers, Enumerable.Range(0, Count).Select(i => $"/Resources <</Properties <</P {3 + i} 0 R>>>>").ToArray());
        var source = PdfDocument.Open(file);
        var target = new PdfDocument();
        target.ImportPages(source, 0, 1);
        var read = PdfDocument.LayerSettings.Of(source);
        // From the last to the first: each goes in front of the one before.
        for (int i = Count - 1; i > 0; i--) target.ImportPages(source, i, 1);
        var other = new PdfDocument();
        other.ImportPages(source, 7, 1);
        True(ReferenceEquals(read, PdfDocument.LayerSettings.Of(source)), "the settings were read once");
        _ = source.Catalog;
        read = PdfDocument.LayerSettings.Of(source);
        _ = source.Catalog;
        True(ReferenceEquals(read, PdfDocument.LayerSettings.Of(source)), "and once more when the source may have been changed");
        Equal(1, Properties(other).GetArray("OCGs")!.Count, "layers of the other document:");
        var order = Config(target).GetArray("Order")!.Select(layer => ((PdfDictionary)layer.Resolve()).GetText("Name")).ToList();
        Equal(Text(Config(source)["Order"]), Text(Config(target)["Order"]), "the order of the source:");
        Equal(Count, order.Distinct().Count(), "layers:");
    }

    // ---- fields ----------------------------------------------------------------------------------------

    private static byte[] Form(string widget, string appearance = "", string settings = "/OCProperties <</OCGs [{A}] /D <</OFF [{A}]>>>>") => Source(
        "/AcroForm <</Fields [{0}] /DR <</Font <</Helv {2}>>>> /DA (/Helv 12 Tf 0 g)>> " + settings, ["A"], ["/Annots [{0}]"],
        $"<</Type /Annot /Subtype /Widget /FT /Tx /T (name) /V (HIDDEN) /F 4 /Rect [10 10 110 50] /AP <</N {{1}}>> {widget}>>",
        RawPdf.Stream($"/Type /XObject /Subtype /Form /BBox [0 0 100 40] {appearance}", "0 0 100 40 re f"u8.ToArray()),
        "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica>>");

    [Theory]
    [InlineData("/OC {A}", 0)]
    [InlineData("/OC <</Type /OCMD /OCGs [{A}] /P /AllOn>>", 0)]
    [InlineData("/OC <</Type /OCMD /OCGs [{A}] /P /AllOff>>", 4000)]
    [InlineData("/OC 5", 4000)]
    [InlineData("", 4000)]
    public static void AFlattenedFieldStaysInItsLayer(string widget, int pixels)
    {
        var direct = PdfDocument.Open(Form(widget));
        var merged = PdfDocument.Merge(PdfDocument.Open(Form(widget)));
        foreach (var doc in new[] { direct, merged })
        {
            doc.Form!.Flatten();
            var back = RoundTrip(doc);
            bool layered = widget.Contains("{A}");
            Equal(layered, ContentOf(back.Pages[0]).Contains("/OC /UbL1 BDC q "), "in a layer:");
            Equal(layered, ContentOf(back.Pages[0]).Contains(" Do Q EMC"), "and closed:");
            Equal(layered, back.Pages[0].Dictionary.GetDict("Resources")!.GetDict("Properties")?["UbL1"] is PdfRef, "named by a reference:");
            Equal(pixels, IndependentReader.Render(doc.ToArray()).InkIn().Pixels, "pixels of the field:");
        }
    }

    /// <summary>
    /// The layer of an appearance goes with the appearance that a new value replaces: viewers show a field whose
    /// appearance names a layer. That of the widget stays. A value with a line that ends with a space, in a field of
    /// several lines, is left to the viewer.
    /// </summary>
    [Theory]
    [InlineData("NEW", false)]
    [InlineData("NEW", true)]
    [InlineData(" NEW\n B", false)]
    [InlineData(" NEW\n B", true)]
    public static void AValueThatIsSetIsShownUnlessTheWidgetIsInAHiddenLayer(string value, bool flatten)
    {
        foreach (string widget in new[] { "", "/OC {A}" })
        {
            var doc = PdfDocument.Open(Form("/Ff 4096 " + widget, "/OC {A}"));
            doc.Form!["name"].SetValue(value);
            if (flatten) doc.Form!.Flatten();
            else Equal(widget.Length > 0, ((PdfDictionary)doc.Pages[0].Dictionary.GetArray("Annots")![0]!.Resolve()).ContainsKey("OC"), "the widget is in a layer:");
            Equal(widget.Length == 0, IndependentReader.Render(doc.ToArray()).InkIn().Pixels > 0, "the value is shown:");
        }
    }

    // ---- pages that are removed ------------------------------------------------------------------------

    private const string Everywhere = "/OCProperties <</OCGs [{A} {B} {C}] /D <</ON [{A}] /OFF [{B} {C}] /Order [{A} [{0} {B}] {C} [{A} {B}]] /RBGroups [[{B}] [{A} {B}]] /Locked [{B}] /AS [<</Event /View /Category [/View] /OCGs [{B}]>>]>> " +
        "/Configs [<</Name (Other) /OFF [{B}] /Order [{B} {A}]>>]>>";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void ALayerThatOnlyRemovedPagesNameGoesWithThem(bool imported)
    {
        // C is named by no page: in the file that was opened it stays.
        byte[] file = Source(Everywhere, ["A", "B", "C"], [Page("A"), Page("AB")], "(Secret heading)");
        var doc = PdfDocument.Open(file);
        if (imported) doc = PdfDocument.Merge(doc);
        doc.RemovePage(1);
        for (int save = 0; save < 2; save++)
        {
            var back = RoundTrip(doc);
            Equal(imported ? "[A]" : "[A C]", Text(Properties(back)["OCGs"]));
            Equal(imported ? "[A [() A]]" : "[A C [A]]", Text(Config(back)["Order"]));
            Equal("[[A]]", Text(Config(back)["RBGroups"]));
            Equal(imported ? "-" : "[C]", Hidden(back));
            Equal("- -", Text(Config(back)["Locked"]) + " " + Text(Config(back)["AS"]));
            if (!imported) Equal("[A]", Text(((PdfDictionary)Properties(back).GetArray("Configs")![0]!.Resolve())["Order"]), "in the other set:");
            True(!Strings(back).Exists(text => text is "Layer B" or "Secret heading"), "texts of the file: " + string.Join(", ", Strings(back)));
        }
    }

    [Fact]
    public static void ALayerThatAnotherPageNamesStaysAndOneThatIsImportedAgainComesBack()
    {
        var source = PdfDocument.Open(Source(Settings("/OFF [{A} {B}] /Order [{A} [(Heading) {B}] {C}]"), Abc, [Page("A"), Page("B"), Page("BC"), Page("C")]));
        var target = new PdfDocument();
        target.ImportPages(source);
        target.RemovePage(1);
        Equal("[A B C]", Text(Properties(RoundTrip(target))["OCGs"]), "a page that stays names it:");
        target.RemovePage(1);
        var back = RoundTrip(target);
        Equal("[A C]", Text(Properties(back)["OCGs"]));
        Equal("[A C]", Text(Config(back)["Order"]));
        target.ImportPages(source, 1, 1);
        back = RoundTrip(target);
        Equal("[A B]", Hidden(back));
        Equal("[A [(Heading) B] C]", Text(Config(back)["Order"]));
        SameLayer(back, 2, "PB", "OFF");
        // Without any layer left there are no settings.
        while (target.Pages.Count > 1) target.RemovePage(1);
        target.InsertPage(0, PageSize.A4);
        target.RemovePage(1);
        Equal(false, RoundTrip(target).Catalog.ContainsKey("OCProperties"), "settings for no layer:");
        target.ImportPages(source, 0, 2);
        Equal("[A B]", Hidden(RoundTrip(target)));
    }

    [Fact]
    public static void AfterALayerWentWithItsPageNoImportGoesThroughSharedObjectsAgain()
    {
        const int Count = 60, Shared = 100;
        // Page 1 has a layer. The others share objects, and the last leads to the layer through one of its own. The objects are
        // colour spaces, which come along with a page whether it uses them or not.
        string shared = string.Join(' ', Enumerable.Range(0, Shared).Select(i => $"/C{i} {{{i}}}"));
        var pages = Enumerable.Range(0, Count).Select(i => i == 0 ? Page("A") : $"/Resources <</ColorSpace <<{shared}>> {(i == Count - 1 ? "/Properties <</P {A}>>" : "")}>>").ToArray();
        var source = PdfDocument.Open(Source(Settings("/OFF [{A}]"), Abc, pages, Enumerable.Repeat("[/CalGray <</WhitePoint [1 1 1]>>]", Shared).ToArray()));
        var target = new PdfDocument();
        target.AddPage();
        target.ImportPages(source, 0, 1);
        target.RemovePage(1);
        target.ToArray();
        for (int i = 1; i < Count - 1; i++) target.ImportPages(source, i, 1);
        Equal(false, target.Catalog.ContainsKey("OCProperties"), "settings while no page names the layer:");
        target.ImportPages(source, Count - 1, 1);
        Equal("[A]", Hidden(RoundTrip(target)));
        True(target.FollowedForLayers is >= Shared and <= 2 * (Shared + Count), $"{Count} calls for pages that share {Shared} objects followed {target.FollowedForLayers} references");
    }

    [Fact]
    public static void ALayerComesBackWithWhatAnEarlierPageNamedAndDidNotBring()
    {
        // The second page names a note of the third, which comes with that page and is in the layer of the first.
        byte[] file = Source(Settings("/OFF [{A}]"), Abc, [Page("A"), "/Annots [<</Type /Annot /Subtype /Stamp /Rect [0 0 9 9] /IRT {0}>>]", "/Annots [{0}]"], "<</Type /Annot /Subtype /Stamp /Rect [0 0 9 9] /OC {A}>>");
        var source = PdfDocument.Open(file);
        var target = new PdfDocument();
        target.AddPage();
        target.ImportPages(source, 0, 1);
        target.RemovePage(1);
        target.ToArray();
        target.ImportPages(source, 1, 1);
        target.ImportPages(source, 2, 1);
        Equal("[A]", Hidden(RoundTrip(target)));
    }

    [Fact]
    public static void ALayerThatCameBackIsEnteredOnce()
    {
        var source = PdfDocument.Open(Source(Settings("/OFF [{A} {B}]"), Abc, [Page("A"), Page("B")]));
        var target = new PdfDocument();
        target.AddPage();
        target.ImportPages(source);
        target.RemovePage(1);
        target.ToArray();
        target.ImportPages(source, 0, 1);
        // Another layer goes, after which everything is looked at again.
        target.RemovePage(1);
        target.ToArray();
        target.ImportPages(source, 0, 1);
        Equal("[A]", Text(Properties(target)["OCGs"]));
        Equal("[A]", Hidden(target));
    }

    [Fact]
    public static void AListUnderALayerThatWentIsNotUnderTheOneBefore()
    {
        var doc = PdfDocument.Open(Source(Settings("/Order [{A} {B} [{C}]]"), Abc, [Page("AC"), Page("B")]));
        doc.RemovePage(1);
        Equal("[A [() C]]", Text(Config(RoundTrip(doc))["Order"]));
    }

    [Theory]
    [InlineData(PdfContentLayer.Over)]
    [InlineData(PdfContentLayer.Under)]
    public static void AStampOnAnImportedPageLeavesTheHiddenLayerHidden(PdfContentLayer place)
    {
        byte[] file = Source(Settings("/OFF [{A}]"), Abc, ["/Contents {0} " + Page("AB")],
            RawPdf.Stream("", "/OC /PA BDC 10 10 40 40 re f EMC /OC /PB BDC 80 10 40 40 re f EMC"u8.ToArray()));
        var merged = PdfDocument.Merge(PdfDocument.Open(file));
        using (var g = merged.Pages[0].CreateGraphics(place)) g.DrawRectangle(null, PdfColor.Red, 150, 10, 40, 40);
        var drawn = IndependentReader.Render(TestOutput.Record(merged.ToArray()));
        Equal(0, drawn.InkIn(new Area(0, 0, 70, 60)).Pixels, "pixels of the hidden square:");
        Equal(1600, drawn.InkIn(new Area(70, 0, 135, 60)).Pixels, "pixels of the shown square:");
        Equal(1600, drawn.InkIn(new Area(135, 0, 200, 60)).Pixels, "pixels of the stamp:");
    }

    [Fact]
    public static void AStampOverContentThatLeavesAHiddenLayerOpenIsShown()
    {
        var doc = PdfDocument.Open(Source(Settings("/OFF [{A}]"), Abc, ["/Contents {0} " + Page("A")], RawPdf.Stream("", "/OC /PA BDC 10 10 40 40 re f"u8.ToArray())));
        using (var g = doc.Pages[0].CreateGraphics(PdfContentLayer.Over)) g.DrawRectangle(null, PdfColor.Red, 150, 10, 40, 40);
        Equal(1600, IndependentReader.Render(doc.ToArray()).InkIn(new Area(135, 0, 200, 60)).Pixels, "pixels of the stamp:");
    }
}
