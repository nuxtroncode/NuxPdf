using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;
using Warning = (NuxPdf.PdfWarningKind Kind, string Message, int? Object);

/// <summary>
/// NUXPDF-66. The bookmarks of a file that is opened are shown, can be added to, and are saved as they were. The
/// files are written by hand. What was saved is read back from its bytes by <see cref="Saved"/>, a reader that is
/// written here and shares no code with NuxPdf, so a test does not check NuxPdf against itself.
/// </summary>
public static partial class OutlineTests
{
    private static readonly PdfOpenOptions Strict = new() { Strict = true };
    private const string StrictAdvice = " The file was opened with PdfOpenOptions.Strict, which refuses a file that needs repair. Open it without Strict to let NuxPdf repair it, and read PdfDocument.Warnings to see what was repaired.";

    // ---- files written by hand --------------------------------------------------------------------------

    /// <summary>A bookmark as a file has it. The file links its bookmarks by the rules, apart from what <see cref="With"/> changes.</summary>
    private sealed class B
    {
        public readonly string Title, More;
        public readonly bool Open;
        public readonly B[] Beneath;
        public readonly List<(string Key, string? Value)> Changes = new();
        public int Number;

        public B(string title, string more = "", bool open = true, params B[] beneath) => (Title, More, Open, Beneath) = (title, more, open, beneath);

        /// <summary>Writes one of its entries another way, or not at all (null): how a test damages a file.</summary>
        public B With(string key, string? value) { Changes.Add((key, value)); return this; }

        public int Shown => Beneath.Sum(b => 1 + (b.Open ? b.Shown : 0));
    }

    private static B Top(params B[] bookmarks) => new("", "", true, bookmarks);

    /// <summary>Three bookmarks, the objects 7, 8 and 10, with one more, object 9, beneath the second.</summary>
    private static B[] Three() => new[] { new B("One", To(1)), new B("Two", To(2), true, new B("Two-a", To(3))), new B("Three", To(3)) };
    private const string ThreeShown = "One@1, Two@2[Two-a@3], Three@3";

    /// <summary>The file of those three, with something wrong in it.</summary>
    private static byte[] Damaged(Action<B[]> how)
    {
        var three = Three();
        how(three);
        return File(Top(three));
    }

    /// <summary>A target on one of the three pages, which are the objects 3, 4 and 5.</summary>
    private static string To(int page, string how = "/Fit") => $"/Dest [{2 + page} 0 R {how}]";

    /// <summary>
    /// A file of three pages with bookmarks. Its objects: catalog 1, page tree 2, pages 3 to 5, the root of the
    /// bookmarks 6, the bookmarks from 7 in the order in which they are read, then whatever else is given.
    /// </summary>
    private static byte[] File(B root, string catalog = "/Outlines 6 0 R", params string[] more)
    {
        var all = new List<B>();
        var above = new Dictionary<B, B>();
        void Number(B b)
        {
            b.Number = 6 + all.Count;
            all.Add(b);
            foreach (var below in b.Beneath) { above[below] = b; Number(below); }
        }
        Number(root);
        return File(catalog, all.Select(b =>
        {
            var entries = new List<(string Key, string? Value)> { b == root ? ("Type", "/Outlines") : ("Title", b.Title.StartsWith('<') ? b.Title : "(" + b.Title + ")") };
            if (above.TryGetValue(b, out var parent))
            {
                int at = Array.IndexOf(parent.Beneath, b);
                entries.Add(("Parent", parent.Number + " 0 R"));
                if (at > 0) entries.Add(("Prev", parent.Beneath[at - 1].Number + " 0 R"));
                if (at + 1 < parent.Beneath.Length) entries.Add(("Next", parent.Beneath[at + 1].Number + " 0 R"));
            }
            if (b.Beneath.Length > 0)
                entries.AddRange(new (string, string?)[] { ("First", b.Beneath[0].Number + " 0 R"), ("Last", b.Beneath[^1].Number + " 0 R"), ("Count", (b.Open ? b.Shown : -b.Shown).ToString()) });
            foreach (var change in b.Changes)
            {
                entries.RemoveAll(e => e.Key == change.Key);
                if (change.Value != null) entries.Add(change);
            }
            return "<<" + string.Join(" ", entries.Select(e => "/" + e.Key + " " + e.Value)) + " " + b.More + ">>";
        }).Concat(more).ToArray());
    }

    private static byte[] File(string catalog, params string[] fromSix) => RawPdf.Build("/Root 1 0 R", new[]
    {
        $"<</Type /Catalog /Pages 2 0 R {catalog}>>", "<</Type /Pages /Kids [3 0 R 4 0 R 5 0 R] /Count 3>>",
        "<</Type /Page /Parent 2 0 R /MediaBox [0 0 612 792]>>", "<</Type /Page /Parent 2 0 R /MediaBox [0 0 612 792]>>", "<</Type /Page /Parent 2 0 R /MediaBox [0 0 612 792]>>",
    }.Concat(fromSix).ToArray());

    /// <summary>Bookmarks nested one in the other, each open: object 7 is beneath the root, object 8 beneath object 7, and so on.</summary>
    private static byte[] Nested(int levels, Func<int, string> entries, params string[] more) => File("/Outlines 6 0 R", Enumerable.Range(0, levels + 1).Select(level =>
        (level == 0 ? "<</Type /Outlines" : $"<<{entries(level)} /Parent {5 + level} 0 R") +
        (level < levels ? $" /First {7 + level} 0 R /Last {7 + level} 0 R /Count {levels - level}>>" : ">>")).Concat(more).ToArray());

    /// <summary>A list of bookmarks, the objects from 7, one after the other. A damaged one has none of the entries that say what a bookmark is beneath.</summary>
    private static byte[] Flat(int count, bool damaged = false) => File("/Outlines 6 0 R", Enumerable.Range(0, count + 1).Select(i => i == 0
        ? $"<</Type /Outlines /First 7 0 R /Last {6 + count} 0 R /Count {count}>>"
        : $"<</Title (Bookmark {i}){(damaged ? "" : " /Parent 6 0 R")}{(i > 1 ? $" /Prev {5 + i} 0 R" : "")}{(i < count ? $" /Next {7 + i} 0 R" : "")} {To(1 + i % 3)}>>").ToArray());

    // ---- a reader that shares no code with NuxPdf ----------------------------------------------------------

    /// <summary>
    /// A saved file as another reader sees it. The objects are found by their "n 0 obj" in the bytes and their
    /// entries by patterns, which is enough for the files of these tests when nothing in them is compressed. It
    /// fails when the bookmarks are not linked and counted by the rules of ISO 32000-1, 12.3.3: what a viewer
    /// does with such a tree is not known.
    /// </summary>
    private sealed class Saved
    {
        private readonly Dictionary<int, string> _objects = new();
        public readonly List<int> Pages = new();
        /// <summary>The root of the bookmarks and then each bookmark, in the order of <see cref="Tree"/>, as it is written apart from spacing and from the numbers of the objects it refers to.</summary>
        public readonly List<string> Written = new();
        /// <summary>The bookmarks, as <see cref="Shown"/> writes those of a document.</summary>
        public readonly string Tree = "";
        public readonly string Text;

        public Saved(PdfDocument doc) : this(Encoding.Latin1.GetBytes(PageTests.SavedInTheClear(doc))) { }

        public Saved(byte[] file)
        {
            Text = Encoding.Latin1.GetString(file);
            foreach (Match found in Regex.Matches(Text, @"(?<![\d.])(\d+) 0 obj\s(.*?)endobj", RegexOptions.Singleline))
                _objects[int.Parse(found.Groups[1].Value)] = found.Groups[2].Value.Trim();
            int catalog = int.Parse(Regex.Match(Text, @"/Root\s+(\d+)\s+0\s+R").Groups[1].Value), root = Ref(catalog, "Outlines");
            void Collect(int node)
            {
                if (Entry(node, @"Kids\s*\[(.*?)\]") is not { } kids) { Pages.Add(node); return; }
                foreach (Match kid in Regex.Matches(kids, @"(\d+) 0 R")) Collect(int.Parse(kid.Groups[1].Value));
            }
            Collect(Ref(catalog, "Pages"));
            if (root == 0) return;
            Written.Add(Plain(Of(root)));
            Tree = Beneath(root, new HashSet<int> { root }, out int shown);
            if (Entry(root, @"Count\s+(-?\d+)") is { } count) Equal(shown.ToString(), count, "the number of bookmarks that show in all:");
        }

        public string Of(int number) => _objects[number];

        /// <summary>The number of the one object whose text holds a piece of text.</summary>
        public int Number(string holding) => _objects.Single(o => o.Value.Contains(holding, StringComparison.Ordinal)).Key;

        public IEnumerable<string> Objects(string holding) => _objects.Values.Where(text => text.Contains(holding, StringComparison.Ordinal)).Select(Plain);
        public string Object(string holding) => Objects(holding).Single();

        /// <summary>What a pattern finds after the name of an entry of an object, or null.</summary>
        private string? Entry(int number, string pattern) => Regex.Match(Of(number), "/" + pattern, RegexOptions.Singleline) is { Success: true } found ? found.Groups[1].Value : null;

        /// <summary>The number of the object an entry refers to, or 0 when the object has no such entry.</summary>
        public int Ref(int number, string key) => int.Parse(Entry(number, key + @"\s+(\d+) 0 R") ?? "0");

        /// <summary>An object without what may differ in two files that say the same: spacing, the numbers of objects, and whether a string with bytes above ASCII is written in hexadecimal.</summary>
        private static string Plain(string written) => Regex.Replace(Regex.Replace(Regex.Replace(written, @"\((?:\\.|[^\\()])*\)",
            text => text.Value.Any(c => c > '~') ? "<" + Convert.ToHexString(Bytes(text.Value)) + ">" : text.Value, RegexOptions.Singleline), @"\d+ 0 R", "R"), @"\s*([\[\]<>/()])\s*", "$1");

        private static byte[] Bytes(string written) => written[0] == '<' ? Convert.FromHexString(written[1..^1]) : Encoding.Latin1.GetBytes(Regex.Replace(written[1..^1], @"\\(.)", "$1", RegexOptions.Singleline));

        /// <summary>The text of a string as it is written, in hexadecimal or between parentheses, by its mark: UTF-16, UTF-8, or a byte for each character.</summary>
        private static string TextOf(string written)
        {
            byte[] bytes = Bytes(written);
            if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF) return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
            return bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3) : Encoding.Latin1.GetString(bytes);
        }

        private string Beneath(int holder, HashSet<int> met, out int shown)
        {
            var titles = new List<string>();
            int previous = 0;
            shown = 0;
            for (int at = Ref(holder, "First"); at != 0; previous = at, at = Ref(at, "Next"))
            {
                True(met.Add(at), $"object {at} is a bookmark once");
                Written.Add(Plain(Of(at)));
                Equal(holder, Ref(at, "Parent"), $"what object {at} is beneath:");
                Equal(previous, Ref(at, "Prev"), $"the bookmark before object {at}:");
                string title = TextOf(Entry(at, @"Title\s*(\((?:\\.|[^\\()])*\)|<[^<>]*>)") ?? "()");
                string below = Beneath(at, met, out int beneath);
                // Open or closed is the sign of /Count. A bookmark with others beneath it and no /Count is closed.
                string? count = Entry(at, @"Count\s+(-?\d+)");
                bool open = count is null ? beneath == 0 : !count.StartsWith('-');
                if (beneath == 0) True(count is null or "0", $"'{title}' has nothing beneath it, and its /Count is {count}");
                else if (count != null) Equal((open ? "" : "-") + beneath, count, $"/Count of '{title}':");
                shown += 1 + (open ? beneath : 0);
                // The page is the first thing in the array that is its /Dest, or the /D of its action. Either can be an object of its own.
                string target = Of(at) + (Entry(at, @"(?:Dest|A)\s+(\d+) 0 R") is { } apart ? "/D" + Of(int.Parse(apart)) : "");
                int page = Regex.Match(target, @"/(?:Dest|D)\s*\[\s*(\d+) 0 R") is { Success: true } first ? Pages.IndexOf(int.Parse(first.Groups[1].Value)) + 1 : 0;
                titles.Add(title + (page > 0 ? "@" + page : "") + (beneath > 0 ? (open ? "" : "-") + "[" + below + "]" : ""));
            }
            Equal(previous, Ref(holder, "Last"), $"the last bookmark beneath object {holder}:");
            return string.Join(", ", titles);
        }
    }

    // ---- what a test expects ---------------------------------------------------------------------------------

    /// <summary>The bookmarks as a document shows them: "Title@page", those beneath one in brackets, and a minus before the brackets of one that is closed.</summary>
    private static string Shown(IEnumerable<PdfOutlineItem> items) => string.Join(", ", items.Select(item =>
        item.Title + (item.Page is { } page ? "@" + (page.Document.Pages.ToList().IndexOf(page) + 1) : "") + (item.Children.Count > 0 ? (item.Expanded ? "" : "-") + "[" + Shown(item.Children) + "]" : "")));

    /// <summary>How many bookmarks a document has and how deep they are nested, counted without a method that calls itself.</summary>
    private static (int All, int Deepest) Size(PdfDocument doc)
    {
        int all = 0, deepest = 0;
        var todo = new Stack<(PdfOutlineItem Item, int Level)>(doc.Outline.Items.Select(item => (item, 1)));
        while (todo.TryPop(out var next))
        {
            (all, deepest) = (all + 1, Math.Max(deepest, next.Level));
            foreach (var below in next.Item.Children) todo.Push((below, next.Level + 1));
        }
        return (all, deepest);
    }

    /// <summary>A warning for one kind of fault: how many there are, and the first object that has it.</summary>
    private static Warning W(PdfWarningKind kind, string before, int count, int? first, string word, string after) =>
        (kind, $"{before} is {count.ToString("N0", CultureInfo.InvariantCulture)}{(first is null ? "" : $", and the first is {word}object {first}")}. {after}", first);
    private static Warning Links(int count, int? first) => W(PdfWarningKind.OutlineRepaired,
        "The entries that link the bookmarks of the file to each other (/First, /Last, /Next, /Prev and /Parent) do not all lead where they have to: an entry is missing or leads elsewhere, a list of bookmarks goes round in a circle, or a bookmark is listed twice. The number of such entries",
        count, first, "in ", "Each bookmark is shown once, where it was found first, and the entries are put right when the document is saved.");
    private static Warning Counts(int count, int? first) => W(PdfWarningKind.OutlineRepaired,
        "The numbers that say how many bookmarks show beneath a bookmark, or in all (/Count), are not all the numbers there are. The number of them that differ",
        count, first, "in ", "Whether a bookmark is open or closed is taken from the sign of its number, and the numbers are put right when the document is saved.");
    private static Warning Deeper(int count, int? first) => W(PdfWarningKind.OutlineRepaired,
        "The bookmarks of the file are nested more than 100 levels deep, which those of no real file are. The number of bookmarks that are deeper",
        count, first, "", "Each is shown at level 100, after the bookmarks that are there, and is saved there.");
    private static Warning SomethingElse(int count, int? first) => W(PdfWarningKind.OutlineRepaired,
        "The bookmarks of the file list objects that say they are something else: each has a /Subtype, /S, /FT or /Kids, which a bookmark does not have, or a /Type that is not that of a bookmark. The number of them",
        count, first, "", "Each is shown as a bookmark and is saved as a copy without those entries, so that the object itself is not changed.");
    private static Warning NotBookmarks(int count, int? first) => W(PdfWarningKind.OutlineItemSkipped,
        "The bookmarks of the file list what cannot be a bookmark, such as a page, the document catalog, a stream or a number. The number of such things",
        count, first, "", "Each was left out, and with it the bookmarks that only it led to.");

    private static string Told(IEnumerable<Warning> warnings) => string.Join("\n", warnings.Select(w => $"{w.Kind} {w.Object}: {w.Message}"));
    private static string Told(PdfDocument doc) => Told(doc.Warnings.Select(w => (w.Kind, w.Message, w.ObjectNumber)));

    /// <summary>
    /// What every file here has to do. Open says nothing about the bookmarks. Reading them shows what is
    /// expected and gives exactly the warnings, and so does a save that reads them. Strict mode refuses the file
    /// when it is opened, with the first warning, and opens a file that has none. What is saved is linked by the
    /// rules, shows the same bookmarks, and opens in strict mode.
    /// </summary>
    private static PdfDocument Read(byte[] file, string shown, params Warning[] expected)
    {
        var doc = PdfDocument.Open(file);
        Equal("", Told(doc), "warnings before the bookmarks are read:");
        Equal(shown, Shown(doc.Outline.Items));
        Equal(Told(expected), Told(doc), "warnings when the bookmarks were read:");
        var untouched = PdfDocument.Open(file);
        untouched.ToArray();
        Equal(Told(expected), Told(untouched), "warnings when the file was saved and the bookmarks were not looked at:");
        if (expected.Length == 0) PdfDocument.Open(file, Strict);
        else Assert.Equal(expected[0].Message + StrictAdvice, Assert.Throws<PdfFormatException>(() => PdfDocument.Open(file, Strict)).Message);
        var saved = new Saved(doc);
        Equal(shown, saved.Tree, "what was saved:");
        Equal(shown, Shown(PdfDocument.Open(Encoding.Latin1.GetBytes(saved.Text), Strict).Outline.Items), "what was saved, opened in strict mode:");
        return doc;
    }

    private static void Ends(Action reading) => True(Task.Run(reading).Wait(TimeSpan.FromSeconds(60)), "reading and saving end");

    // ---- bookmarks are shown and kept ------------------------------------------------------------------------

    [Fact]
    public static void AFileWithNestedBookmarksShowsThemAllInOrderWithTheirPagesAndWhetherTheyAreOpen()
    {
        var doc = Read(File(Top(
            new B("One", To(1, "/XYZ 0 692 null"), true, new B("One-a", To(2, "/FitH 500"), false, new B("One-a-i", To(3))), new B("One-b", To(3, "/FitR 10 20 300 400"))),
            new B("Two", "/A <</S /GoTo /D [4 0 R /FitBH 792]>>"), new B("Heading"))), "One@1[One-a@2-[One-a-i@3], One-b@3], Two@2, Heading");
        var one = doc.Outline.Items[0];
        Equal("100, 292, 392, 0, 0", string.Join(", ", new[] { one, one.Children[0], one.Children[1], doc.Outline.Items[1], doc.Outline.Items[2] }.Select(item => item.Top)), "how far down each leads:");
        True(one.Expanded && !one.Children[0].Expanded && one.Children[0].Children[0].Expanded, "open and closed are as the file says");
    }

    [Fact]
    public static void OpeningAndSavingWithoutTouchingTheOutlineWritesEveryBookmarkEntryAsItWas()
    {
        // A colour, a style and an entry of the file's own; targets by name, by string and as an object of its
        // own; actions that lead to the web and to another file; a closed bookmark that does not count.
        byte[] file = File(Top(
            new B("Colour", To(1) + " /C [1 0 0.5] /F 3 /Mine (kept)", false, new B("By name", "/Dest /Chapter2")),
            new B("Web", "/A <</S /URI /URI (https://example.com/a)>>"), new B("Other file", "/A 15 0 R"), new B("By string", "/Dest (chapter 2)"),
            new B("Array apart", "/Dest 16 0 R"), new B("No count", To(2), false, new B("Hidden", To(3))).With("Count", null)).With("Mine", "(the root too)"),
            "/Outlines 6 0 R", "<</S /GoToR /F (other.pdf) /D [0 /Fit]>>", "[4 0 R /XYZ 0 700 0]");
        var doc = Read(file, "Colour@1-[By name], Web, Other file, By string, Array apart@2, No count@2-[Hidden@3]");
        Equal(string.Join("\n", new Saved(file).Written), string.Join("\n", new Saved(doc).Written), "every entry of every bookmark:");
        Equal(92.0, doc.Outline.Items[4].Top, "a target that is an object of its own is read:");
        Equal(0.5, ((PdfNumber)doc.Outline.Items[0].Dictionary.GetArray("C")![2]).Value, "the colour is there to read:");

        // A bookmark that is closed and does not count what is beneath it counts once it is opened.
        doc.Outline.Items[5].Expanded = true;
        Equal("Colour@1-[By name], Web, Other file, By string, Array apart@2, No count@2[Hidden@3]", new Saved(doc).Tree);
    }

    [Fact]
    public static void AddOnAFileThatHasBookmarksGivesOneMoreAndLeavesTheOthersAsTheyWere()
    {
        byte[] file = File(Top(new B("One", To(1), true, new B("One-a", To(2))), new B("Two", To(2, "/FitH 700") + " /C [1 0 0] /F 2")));
        var doc = PdfDocument.Open(file);
        doc.Outline.Add("Three", doc.Pages[2], 50).Add("Three-a", doc.Pages[0]);
        doc.Outline.Items[0].Add("One-b", doc.Pages[1]);
        const string all = "One@1[One-a@2, One-b@2], Two@2, Three@3[Three-a@1]";
        Equal(all, Shown(doc.Outline.Items));
        var saved = new Saved(doc);
        Equal(all, saved.Tree);
        // What a bookmark of the file says about itself, without the entries that link it to the others, is in the saved file.
        static IEnumerable<string> Own(Saved of) => of.Written.Select(written => Regex.Replace(written, @"/(Parent|Prev|Next|First|Last) R|/Count -?\d+", ""));
        foreach (string before in Own(new Saved(file))) Assert.Contains(before, Own(saved));
        Equal(0, doc.Warnings.Count, "warnings:");
        Near(50, PdfDocument.Open(Encoding.Latin1.GetBytes(saved.Text), Strict).Outline.Items[2].Top);
    }

    [Fact]
    public static void TitlesInEveryEncodingAreReadAndTheirBytesAreNotWrittenAnew()
    {
        string utf16 = RawPdf.Hex(new byte[] { 0xFE, 0xFF }.Concat(Encoding.BigEndianUnicode.GetBytes("Grüße €")).ToArray());
        string utf8 = RawPdf.Hex(new byte[] { 0xEF, 0xBB, 0xBF }.Concat(Encoding.UTF8.GetBytes("naïve")).ToArray());
        // The last two have no title, and a number where a title has to be.
        byte[] file = File(Top(new B("Café \u0080"), new B(utf16), new B(utf8), new B("<>"), new B("").With("Title", null), new B("").With("Title", "42")));
        var doc = PdfDocument.Open(file);
        Equal("Café •|Grüße €|naïve|||", string.Join("|", doc.Outline.Items.Select(item => item.Title)));
        foreach (var item in doc.Outline.Items) item.Title = item.Title;
        Equal(string.Join("\n", new Saved(file).Written), string.Join("\n", new Saved(doc).Written), "a title that is set to what it is keeps its bytes:");
        Equal(0, doc.Warnings.Count, "warnings:");

        (doc.Outline.Items[1].Title, doc.Outline.Items[4].Title) = ("Thé", "Ωmega");
        Equal("Café \u0080, Thé, naïve, , Ωmega, ", new Saved(doc).Tree, "titles that were set are written, and the others stay:");
        Assert.Throws<ArgumentNullException>(() => doc.Outline.Items[0].Title = null!);
    }

    [Fact]
    public static void SettingThePageOrTheTopABookmarkHasWritesNothingAndAnotherReplacesItsTarget()
    {
        var doc = PdfDocument.Open(File(Top(new B("Action", "/A <</S /GoTo /D [3 0 R /FitH 700]>>"), new B("Named", "/Dest /ByName"), new B("Web", "/A <</S /URI /URI (https://example.com)>>"))));
        var (action, named, web) = (doc.Outline.Items[0], doc.Outline.Items[1], doc.Outline.Items[2]);
        (action.Page, action.Top, named.Page, web.Page, web.Top) = (doc.Pages[0], 92, null, null, 0);
        True(action.Dictionary.ContainsKey("A") && named.Dictionary.ContainsKey("Dest") && web.Dictionary.ContainsKey("A"), "what a bookmark has already, set again, writes nothing");
        Assert.Throws<InvalidOperationException>(() => named.Top = 5);

        (action.Top, web.Page, named.Page) = (10, doc.Pages[2], doc.Pages[1]);
        True(!action.Dictionary.ContainsKey("A") && !web.Dictionary.ContainsKey("A"), "another target replaces the action that was there");
        // Another page keeps the place on the page, and no page takes the target away.
        (action.Page, named.Page) = (doc.Pages[1], null);
        True(!named.Dictionary.ContainsKey("Dest"), "no page, no target");
        var saved = new Saved(doc);
        Equal("Action@2, Named, Web@3", saved.Tree);
        Near(10, PdfDocument.Open(Encoding.Latin1.GetBytes(saved.Text), Strict).Outline.Items[0].Top);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    [InlineData(180)]
    [InlineData(270)]
    public static void TheTopOfABookmarkIsReadBackOnAPageHoweverItIsTurned(int rotation)
    {
        var made = new PdfDocument();
        var page = made.AddPage(new PageSize(300, 500));
        page.Rotation = rotation;
        made.Outline.Add("Place", page, 120.5);
        var back = RoundTrip(made).Outline.Items.Single();
        Near(120.5, back.Top);
        True(back.Page != null, "it leads to the page");
    }

    [Fact]
    public static void SavingTwiceGivesTheSameBookmarksAndADocumentMadeHereIsWrittenAsItWasBefore()
    {
        var doc = new PdfDocument();
        var (first, second) = (doc.AddPage(), doc.AddPage());
        doc.Outline.Add("One", first, 30).Add("One-a", second);
        doc.Outline.Add("Two", second).Add("Two-a", first);
        doc.Outline.Add("Three", first);
        doc.Outline.Items[1].Expanded = false;
        var saved = new Saved(doc);
        Equal("One@1[One-a@2], Two@2-[Two-a@1], Three@1", saved.Tree);
        // The names in each object, in their order: the one NuxPdf has always written, so the bytes of a document
        // that is made and saved are as they were before bookmarks were read from files.
        static string Names(string written) => string.Join(" ", Regex.Matches(Regex.Replace(written, @"\[.*?\]|\(.*?\)", ""), @"/(\w+)").Select(name => name.Groups[1].Value));
        Equal("Type Outlines First Last Count|Title Parent Next Dest First Last Count|Title Parent Dest|Title Parent Prev Next Dest First Last Count|Title Parent Dest|Title Parent Prev Dest", string.Join("|", saved.Written.Select(Names)));
        var again = new Saved(doc);
        Equal(string.Join("\n", saved.Written), string.Join("\n", again.Written), "the second save:");
        Equal(saved.Text.Length, again.Text.Length, "the second save is as long as the first:");
    }

    [Fact]
    public static void AnOutlineReplacedThroughTheCatalogIsReadAgainUnlessItemsWereChanged()
    {
        var doc = PdfDocument.Open(File(Top(new B("Old", To(1)))));
        Equal("Old@1", Shown(doc.Outline.Items));
        PdfRef ByHand(string title)
        {
            var root = new PdfRef(new PdfDictionary());
            var only = new PdfRef(new PdfDictionary { ["Title"] = PdfString.FromText(title), ["Parent"] = root, ["Dest"] = doc.Pages[1].Destination(0) });
            (((PdfDictionary)root.Value)["First"], ((PdfDictionary)root.Value)["Last"]) = (only, only);
            return root;
        }
        doc.Catalog["Outlines"] = ByHand("By hand");
        Equal("By hand@2", Shown(doc.Outline.Items), "replaced, and not changed here: it is read again:");
        doc.Outline.Add("Added", doc.Pages[0]);
        doc.Catalog["Outlines"] = ByHand("Lost");
        Equal("By hand@2, Added@1", new Saved(doc).Tree, "changed here: the bookmarks of the document are the ones that are saved:");
        doc.Catalog.Remove("Outlines");
        Equal(0, doc.Outline.Items.Count, "taken out of the catalog:");
        Equal(0, doc.Warnings.Count, "warnings:");
    }

    // ---- bookmarks that need repair --------------------------------------------------------------------------

    [Fact]
    public static void LinksThatAreMissingOrLeadElsewhereAreWarningsAndAreSavedRight()
    {
        // The root does not say which bookmark is its last, or which is its first: the list is read from the other end.
        Read(File(Top(Three()).With("Last", null)), ThreeShown, Links(1, 6));
        Read(File(Top(Three()).With("First", null)), ThreeShown, Links(1, 6));
        // The first bookmark does not say what it is beneath, and the last names the wrong one as the one before it.
        Read(Damaged(b => { b[0].With("Parent", null); b[2].With("Prev", "7 0 R"); }), ThreeShown, Links(2, 7));
        // A bookmark names another one as what it is beneath. It is read into a copy, and saved where it is listed.
        Read(Damaged(b => b[2].With("Parent", "8 0 R")), ThreeShown, Links(1, 10));
        // A bookmark that is written into the root, where the root has to name an object.
        Read(File("/Outlines 6 0 R", $"<</Type /Outlines /First <</Title (Within) {To(2)}>> /Count 1>>"), "Within@2", Links(3, null));
    }

    [Fact]
    public static void BookmarksThatOnlyLastAndPrevReachAreReadAndKept()
    {
        // The first does not say which one is next: the other two are found from the end.
        Read(Damaged(b => b[0].With("Next", null)), ThreeShown, Links(1, 7));
        // Nor does the second say which one is before it: the list is in two pieces, and both are read.
        Read(Damaged(b => { b[0].With("Next", null); b[1].With("Prev", null); }), ThreeShown, Links(2, 7));
    }

    [Fact]
    public static void AWrongCountIsAWarningAndIsSavedRight()
    {
        Read(File(Top(Three()).With("Count", "9")), ThreeShown, Counts(1, 6));
        // A root that does not count is no fault, and stays as it is.
        True(!new Saved(Read(File(Top(Three()).With("Count", null)), ThreeShown)).Written[0].Contains("/Count"), "the root is saved without /Count");
        // The sign says that the second is closed. Then one fewer shows in all than the root says.
        Read(Damaged(b => b[1].With("Count", "-5")), "One@1, Two@2-[Two-a@3], Three@3", Counts(2, 8));
        // What is no number, and a number on a bookmark with nothing beneath it, which is saved without one. A zero there is right.
        var saved = new Saved(Read(Damaged(b => { b[0].With("Count", "/Many"); b[2].With("Count", "3"); b[1].Beneath[0].With("Count", "0"); }), ThreeShown, Counts(2, 10)));
        True(!saved.Written[1].Contains("/Count") && !saved.Written[4].Contains("/Count") && saved.Written[3].Contains("/Count 0"), "the numbers of the three that have nothing beneath them");
    }

    [Fact]
    public static void BookmarksThatLoopAreEachReadOnceAndTheSaveEnds()
    {
        // The last bookmark names the first as the one after it.
        Ends(() => Read(Damaged(b => b[2].With("Next", "7 0 R")), ThreeShown, Links(1, 10)));
        // The first names itself. The rest of the list is read from its end.
        Ends(() => Read(Damaged(b => b[0].With("Next", "7 0 R")), ThreeShown, Links(1, 7)));
        // A bookmark lists the root, which it is beneath, as what is beneath it.
        Ends(() => Read(Damaged(b => b[1].Beneath[0].With("First", "6 0 R").With("Last", "6 0 R")), ThreeShown, Links(2, 9)));
        // A bookmark lists and counts what is beneath another one. That its number then differs says nothing more.
        Ends(() => Read(Damaged(b => b[2].With("First", "9 0 R").With("Last", "9 0 R").With("Count", "1")), ThreeShown, Links(2, 10)));

        // Forty levels of two bookmarks, where both bookmarks of a level list the two of the next level: there
        // are 2 to the power of 40 ways down. Each bookmark is shown once, beneath the first that lists it.
        string[] levels = Enumerable.Range(1, 40).SelectMany(level => new[] { "a", "b" }.Select((name, at) =>
            $"<</Title ({name}{level}) /Parent {(level == 1 ? 6 : 3 + 2 * level)} 0 R {(at == 0 ? "/Next" : "/Prev")} {5 + 2 * level + 1 - at} 0 R" +
            (level < 40 ? $" /First {7 + 2 * level} 0 R /Last {8 + 2 * level} 0 R>>" : ">>"))).ToArray();
        string tree = "a40, b40";
        for (int level = 39; level >= 1; level--) tree = $"a{level}-[{tree}], b{level}";
        Ends(() => Read(File("/Outlines 6 0 R", levels.Prepend("<</Type /Outlines /First 7 0 R /Last 8 0 R>>").ToArray()), tree, Links(78, 8)));
    }

    [Fact]
    public static void WhatIsNoBookmarkIsLeftOutAndWhatSaysItIsSomethingElseIsCopied()
    {
        // The list goes on from its first bookmark to a page. The other two are found from the end.
        Read(Damaged(b => b[0].With("Next", "4 0 R")), ThreeShown, NotBookmarks(1, 4));
        // With no way back from the end, what the page stands before is lost: the second, and the one beneath it.
        Read(Damaged(b => { b[0].With("Next", "4 0 R"); b[2].With("Prev", null); }), "One@1, Three@3", NotBookmarks(1, 4), Links(1, 10));
        // The catalog and a number where the first and the last bookmark have to be.
        Read(File(Top(Three()).With("First", "1 0 R").With("Last", "17")), "", NotBookmarks(2, 1));

        // An annotation and a form field among the bookmarks. Each is shown, and saved as a copy.
        var listed = Top(new B("One", To(1)), new B("Link", "/Type /Annot /Subtype /Link /Rect [0 0 9 9] " + To(2)), new B("Field", "/FT /Tx /T (name) /Kids []"));
        var saved = new Saved(Read(File(listed, "/Outlines 6 0 R /AcroForm <</Fields [9 0 R]>>"), "One@1, Link@2, Field", SomethingElse(2, 8)));
        Equal("<</Title(Field)/Parent R/Prev R/FT/Tx/T(name)/Kids[]>>", saved.Object("/FT"), "the field of the form is as it was:");
        Equal("<</Title(Link)/Parent R/Prev R/Next R/Rect[0 0 9 9]/Dest[R/Fit]>>", saved.Written[2], "the copy of the annotation has what the annotation has, and does not say that it is one:");

        // What has no title is no bookmark by the rules, and may be anything: here it is what the catalog names
        // as the settings of the viewer. It is shown without a title, and nothing is written into the object.
        saved = new Saved(Read(File(Top(new B("One", To(1)), new B("").With("Title", null).With("Parent", null).With("Prev", null).With("HideMenubar", "true")),
            "/Outlines 6 0 R /ViewerPreferences 8 0 R"), "One@1, ", Links(2, 8)));
        Assert.Contains("<</HideMenubar true>>", saved.Objects("/HideMenubar"));
    }

    [Theory]
    [InlineData("/Outlines 42", "a number", null)]
    [InlineData("/Outlines [6 0 R]", "an array", null)]
    [InlineData("/Outlines 7 0 R", "object 7, which is a stream", 7)]
    [InlineData("/Outlines 1 0 R /First 6 0 R /Last 6 0 R", "object 1, which is the document catalog itself", 1)]
    [InlineData("/Outlines 4 0 R", "object 4, which is the document information, a page or a group of pages", 4)]
    [InlineData("/Outlines 2 0 R", "object 2, which is the document information, a page or a group of pages", 2)]
    public static void WhatTheCatalogNamesAsItsBookmarksAndIsNoListOfThemIsNotReadAndNotSaved(string catalog, string what, int? number)
    {
        byte[] file = File(catalog, $"<</Title (SECRET) {To(2)}>>", RawPdf.Stream("/First 6 0 R", Array.Empty<byte>()));
        var doc = Read(file, "", (PdfWarningKind.OutlineItemSkipped,
            $"What the document catalog names as the bookmarks of the document (/Outlines) is {what}, not a list of bookmarks. The document was opened without bookmarks, and /Outlines is left out when it is saved.", number));
        // One can be added, and a bookmark that could not be read does not keep the title of a removed page.
        doc.Outline.Add("New", doc.Pages[0]);
        doc.RemovePage(1);
        var saved = new Saved(doc);
        Equal("New@1", saved.Tree);
        Assert.DoesNotContain("SECRET", saved.Text);
    }

    [Fact]
    public static void BookmarksThatAreMissingOrEmptyAreNoFaultAndStayAsTheyAre()
    {
        // An object the file does not have is null by the rules of the format, and a root may have nothing beneath it.
        foreach (string catalog in new[] { "", "/Outlines null", "/Outlines 99 0 R" })
        {
            var doc = PdfDocument.Open(File(catalog));
            Equal(0, doc.Outline.Items.Count);
            Equal(0, RoundTrip(doc).Outline.Items.Count + doc.Warnings.Count, "bookmarks and warnings:");
        }
        True(new Saved(Read(File(Top()), "")).Text.Contains("/Type /Outlines"), "a list that the file has empty stays");
    }

    [Fact]
    public static void StrictModeRefusesBookmarksThatNeedRepairWhenTheFileIsOpenedAndWhenTheyAreReadLater()
    {
        // Every file above that needs repair is refused by Open. This one is sound when it is opened, and is
        // given bookmarks that need repair afterwards, through the catalog.
        var doc = PdfDocument.Open(File(Top(Three())), Strict);
        Equal(ThreeShown, Shown(doc.Outline.Items));
        doc.Catalog["Outlines"] = new PdfRef(new PdfDictionary { ["First"] = new PdfNumber(1L) });
        for (int time = 0; time < 2; time++) Assert.Equal(NotBookmarks(1, null).Message + StrictAdvice, Assert.Throws<PdfFormatException>(() => doc.Outline).Message);
        Assert.Throws<PdfFormatException>(() => doc.ToArray());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void AListOfBookmarksThatTheFileReadsFromTheObjectOfABookmarkIsSavedWithoutAFault(bool read)
    {
        // The table gives the list of the bookmarks (object 5) and the first of them (object 6) as the same entry of the object
        // stream: both numbers lead to one dictionary, which is saved as two objects. The bookmark beneath names the wrong one.
        string one = "<</Title (One) /Parent 5 0 R /Dest [3 0 R /Fit] /First 7 0 R /Last 7 0 R /Count 1>>", two = "<</Title (Two) /Parent 6 0 R /Dest [3 0 R /Fit]>>";
        string first = $"6 0 7 {one.Length + 1} ";
        var sb = new StringBuilder("%PDF-1.7\n");
        var at = new List<int>();
        foreach (string body in new[] { "<</Type /Catalog /Pages 2 0 R /Outlines 5 0 R>>", "<</Type /Pages /Kids [3 0 R] /Count 1>>", "<</Type /Page /Parent 2 0 R /MediaBox [0 0 612 792]>>",
            RawPdf.Stream($"/Type /ObjStm /N 2 /First {first.Length}", Encoding.Latin1.GetBytes($"{first}{one} {two}")) })
        {
            at.Add(sb.Length);
            sb.Append(CultureInfo.InvariantCulture, $"{at.Count} 0 obj\n{body}\nendobj\n");
        }
        int table = sb.Length;
        var rows = new List<byte> { 0, 0, 0, 0 };
        void At(int offset) => rows.AddRange([1, (byte)(offset >> 8), (byte)offset, 0]);
        at.ForEach(At);
        // Objects 5, 6 and 7 are in object stream 4, and the table itself is object 8.
        rows.AddRange([2, 0, 4, 0, 2, 0, 4, 0, 2, 0, 4, 1]);
        At(table);
        sb.Append(CultureInfo.InvariantCulture, $"8 0 obj\n{RawPdf.Stream("/Type /XRef /W [1 2 1] /Size 9 /Root 1 0 R", rows.ToArray())}\nendobj\nstartxref\n{table}\n%%EOF\n");

        var doc = PdfDocument.Open(Encoding.Latin1.GetBytes(sb.ToString()));
        if (read) Equal("Two@1", Shown(doc.Outline.Items));
        byte[] saved = doc.ToArray();
        var again = PdfDocument.Open(saved, Strict);
        Equal("Two@1", Shown(again.Outline.Items), "what was saved:");
        Equal("", Told(again), "warnings when what was saved is opened:");
    }

    [Fact]
    public static void EntriesThatLeadToABookmarkByWayOfAnObjectThatIsOnlyAReferenceAreRight()
    {
        // Objects 8 to 11 are references to the objects 5, 4, 6 and 7, and stand for them in every kind of entry.
        const string to = "/Dest [3 0 R /Fit]";
        byte[] file = RawPdf.Build("/Root 1 0 R", "<</Type /Catalog /Pages 2 0 R /Outlines 4 0 R>>", "<</Type /Pages /Kids [3 0 R] /Count 1>>", "<</Type /Page /Parent 2 0 R /MediaBox [0 0 612 792]>>",
            "<</Type /Outlines /First 8 0 R /Last 10 0 R /Count 3>>", $"<</Title (One) /Parent 9 0 R /Next 10 0 R {to}>>",
            $"<</Title (Two) /Parent 4 0 R /Prev 8 0 R /First 7 0 R /Last 11 0 R /Count 1 {to}>>", $"<</Title (Three) /Parent 10 0 R {to}>>", "5 0 R", "4 0 R", "6 0 R", "7 0 R");
        var doc = PdfDocument.Open(file);
        Equal("One@1, Two@1[Three@1]", Shown(doc.Outline.Items));
        Equal("", Told(doc), "warnings when it is read:");
        doc = PdfDocument.Open(doc.ToArray(), Strict);
        Equal("One@1, Two@1[Three@1]", Shown(doc.Outline.Items), "what was saved:");
        Equal("", Told(doc), "warnings when what was saved is opened:");
    }

    // ---- files made to do harm ---------------------------------------------------------------------------------

    [Fact]
    public static void BookmarksNestedTenThousandDeepAreShownNoDeeperThanAHundredLevels()
    {
        byte[] file = Nested(10_000, level => $"/Title (Level {level}) " + To(1 + level % 3));
        var doc = PdfDocument.Open(file);
        Ends(() => Equal((10_000, 100), Size(doc)));
        Equal(Told(new[] { Deeper(9_900, 107) }), Told(doc), "the one warning:");
        Assert.Equal(Deeper(9_900, 107).Message + StrictAdvice, Assert.Throws<PdfFormatException>(() => PdfDocument.Open(file, Strict)).Message);
        // Those that were deeper come after the one at level 100, in the order in which they were nested.
        var last = doc.Outline.Items[0];
        for (int level = 2; level < 100; level++) last = last.Children.Single();
        Equal("Level 100, Level 101, Level 102", string.Join(", ", last.Children.Take(3).Select(item => item.Title)));
        Equal("Level 10000", last.Children[^1].Title);
        var saved = new Saved(doc);
        Equal(10_000, saved.Written.Count - 1, "saved, and linked by the rules:");
        Equal((10_000, 100), Size(PdfDocument.Open(Encoding.Latin1.GetBytes(saved.Text), Strict)));

        // Two bookmarks at level 101, the objects 107 and 108: the warning counts the bookmarks.
        Read(Nested(101, level => $"/Title ({level})" + (level == 101 ? " /Next 108 0 R" : ""), "<</Title (101 too) /Parent 106 0 R /Prev 107 0 R>>"),
            string.Concat(Enumerable.Range(1, 99).Select(level => level + "[")) + "100, 101, 101 too" + new string(']', 99), Deeper(2, 107));
    }

    [Fact]
    public static void BookmarksAfterTheFirstMillionAreLeftOutWithAWarning()
    {
        Equal(1_000_000, new PdfDocument().OutlineLimit, "how many bookmarks of a file are read:");
        // A file of a million bookmarks is 80 MB, so the limit is lowered here.
        var doc = PdfDocument.Open(Flat(9));
        doc.OutlineLimit = 6;
        Equal(6, doc.Outline.Items.Count);
        Equal("OutlineItemSkipped : The file has more than 6 bookmarks, which no real file has. The first 6 are shown and saved, and the rest were left out.", Told(doc));
        var saved = new Saved(doc);
        Equal(string.Join(", ", Enumerable.Range(1, 6).Select(i => $"Bookmark {i}@{1 + i % 3}")), saved.Tree);
        Assert.DoesNotContain("Bookmark 7", saved.Text);

        var atTheLimit = PdfDocument.Open(Flat(9));
        atTheLimit.OutlineLimit = 9;
        Equal(9, atTheLimit.Outline.Items.Count + atTheLimit.Warnings.Count, "as many as the limit are all read, without a warning:");
    }

    [Fact]
    public static void AHundredThousandBookmarksAreReadAddedToAndSavedInTimeThatGrowsWithTheirNumber()
    {
        static double Seconds(int count, bool damaged)
        {
            byte[] file = Flat(count, damaged);
            double started = ThreadCpu.Seconds();
            var doc = PdfDocument.Open(file);
            doc.Outline.Add("One more", doc.Pages[0]);
            var back = PdfDocument.Open(doc.ToArray(), Strict);
            double seconds = ThreadCpu.Seconds() - started;
            Equal(count + 1, back.Outline.Items.Count);
            // A hundred thousand faults are one warning.
            Equal(damaged ? Told(new[] { Links(count, 7) }) : "", Told(doc));
            return seconds;
        }
        double few = Seconds(12_500, damaged: false), many = Seconds(100_000, damaged: false), faults = Seconds(100_000, damaged: true);
        True(many < 60 && faults < 60, $"100,000 bookmarks took {many:F1} s, and {faults:F1} s when each of them has a fault");
        InTime(many < 30 * few + 5, $"8 times the bookmarks took {many:F1} s against {few:F1} s: more than 8 times as long, by far");
    }

    // ---- pages that are removed, moved and imported -------------------------------------------------------------

    [Fact]
    public static void ABookmarkToARemovedPageGoesAtAnyDepthAndItemsShowsWhatWasSaved()
    {
        var doc = PdfDocument.Open(File(Top(new B("One", To(1), true, new B("SECRET-a", To(2), true, new B("Kept deep", To(3)))),
            new B("SECRET-b", To(2), false, new B("Kept", To(1))), new B("SECRET-heading", "", true, new B("SECRET-c", To(2))), new B("Heading"))));
        doc.RemovePage(1);
        // Until the save a bookmark of the removed page is there, and leads to no page.
        Equal("One@1[SECRET-a[Kept deep@2]], SECRET-b-[Kept@1], SECRET-heading[SECRET-c], Heading", Shown(doc.Outline.Items));
        for (int time = 0; time < 2; time++)
        {
            var saved = new Saved(doc);
            Equal("One@1[Kept deep@2], Kept@1, Heading", saved.Tree);
            Equal(saved.Tree, Shown(doc.Outline.Items), "the document shows what was saved:");
            Assert.DoesNotContain("SECRET", saved.Text);
        }
        Equal(0, doc.Warnings.Count, "warnings:");
    }

    [Fact]
    public static void ATitleDeeperThanAHundredLevelsGoesWithItsRemovedPage()
    {
        // Until NUXPDF-66 the bookmarks deeper than 100 levels were left as they were when a page was removed:
        // the title of the removed page stayed in the file.
        var doc = PdfDocument.Open(Nested(150, level => level == 150 ? "/Title (SECRET-DEEP) " + To(2) : $"/Title (Level {level}) " + To(1)));
        doc.RemovePage(1);
        var saved = new Saved(doc);
        Assert.DoesNotContain("SECRET-DEEP", saved.Text);
        Assert.Contains("(Level 149)", saved.Text);
    }

    [Fact]
    public static void ATitleThatOnlyLastAndPrevReachGoesWithItsRemovedPage()
    {
        // The first bookmark does not say which one comes next, so the second is reached from the end only. A
        // viewer that lists bookmarks from the end shows it.
        var doc = PdfDocument.Open(File(Top(new B("Public", To(1)).With("Next", null), new B("SECRET-LAST", To(2)))));
        doc.RemovePage(1);
        var saved = new Saved(doc);
        Assert.DoesNotContain("SECRET-LAST", saved.Text);
        Equal("Public@1", saved.Tree);
    }

    [Fact]
    public static void APageOrAFormFieldThatAFileListsAsABookmarkKeepsItsParentWhenAPageIsRemoved()
    {
        // Beneath the bookmark of the removed page the file lists a form field (object 9), and after it a page
        // (object 5). Until NUXPDF-66 both were moved up as bookmarks: their /Parent was overwritten, so the
        // field left its form and the page its page tree.
        // The field says what kind it is through its group, as fields may: nothing in it says it is a field.
        var doc = PdfDocument.Open(File(Top(new B("SECRET", To(2) + " /First 9 0 R /Last 5 0 R /Count 2")), "/Outlines 6 0 R /AcroForm <</Fields [8 0 R]>>",
            "<</T (group) /FT /Tx /Kids [9 0 R]>>", "<</T (field) /Parent 8 0 R /Title (Field) /Next 5 0 R>>"));
        doc.RemovePage(1);
        var saved = new Saved(doc);
        Equal(Told(new[] { NotBookmarks(1, 5), Links(1, 9) }), Told(doc), "the page is left out, and the field is read into a copy:");
        Equal(2, saved.Pages.Count, "the pages that stay:");
        foreach (int page in saved.Pages) True(saved.Of(saved.Ref(page, "Parent")).Contains("/Type /Pages"), "a page is beneath the group of pages");
        int group = saved.Number("(group)"), field = int.Parse(Regex.Match(saved.Of(group), @"/Kids\s*\[\s*(\d+) 0 R").Groups[1].Value);
        Equal(group, saved.Ref(field, "Parent"), "what the field is beneath:");
        Equal("Field", saved.Tree, "what the field says is shown as a bookmark, in place of the one that went:");
        Assert.DoesNotContain("SECRET", saved.Text);
    }

    [Fact]
    public static void APageThatDoesNotSayItIsOneIsNoBookmarkAndNothingOfARemovedPageIsSavedAsOne()
    {
        // Pages may leave /Type out. The file lists its two pages as its bookmarks, and the second is removed
        // before the bookmarks are read: what it holds must not be saved as a bookmark.
        byte[] file = RawPdf.Build("/Root 1 0 R", "<</Type /Catalog /Pages 2 0 R /Outlines 5 0 R>>", "<</Type /Pages /Kids [3 0 R 4 0 R] /Count 2>>",
            "<</Parent 2 0 R /MediaBox [0 0 612 792]>>", "<</Parent 2 0 R /MediaBox [0 0 612 792] /Mine (SECRET)>>", "<</Type /Outlines /First 3 0 R /Last 4 0 R>>");
        var doc = PdfDocument.Open(file);
        doc.RemovePage(1);
        var saved = new Saved(doc);
        Equal(Told(new[] { NotBookmarks(2, 3) }), Told(doc));
        Assert.DoesNotContain("SECRET", saved.Text);
        // The page that stays is as it was, but that it says it is one and has resources, which every saved page does.
        Equal("<</Parent R/MediaBox[0 0 612 792]/Type/Page/Resources<<>>>>", saved.Written.Count == 1 ? saved.Object("/MediaBox") : "", "no bookmarks, and the page that stays:");
    }

    [Fact]
    public static void ATitleGoesWithItsPageWhereSomethingElseInTheFileStillNamesItsBookmark()
    {
        // A form field is listed after the bookmark of the removed page, and names it as the one before it. The
        // field stays in its form as it was, and must not keep the bookmark, with its title, in the file.
        var doc = PdfDocument.Open(File(Top(new B("SECRET", To(2)), new B("Field", "/FT /Tx /T (name)")), "/Outlines 6 0 R /AcroForm <</Fields [8 0 R]>>"));
        doc.RemovePage(1);
        var saved = new Saved(doc);
        Assert.DoesNotContain("SECRET", saved.Text);
        Equal("Field", saved.Tree);
        Equal("<</Title(Field)/Parent R/FT/Tx/T(name)>>", saved.Object("/FT"), "the field, without what led to the bookmark that went:");
    }

    /// <summary>
    /// The file of <see cref="File(string, string[])"/> with something on its second page to look for: a private
    /// entry, and a content stream, which is the last object. The third page can be given more entries.
    /// </summary>
    private static byte[] WithASecondPageToLookFor(string catalog, string thirdPage, params string[] fromSix)
    {
        string[] objects = fromSix.Append(RawPdf.Stream("", Encoding.ASCII.GetBytes("BT (PAGE-TWO) Tj ET"))).ToArray();
        string text = Encoding.Latin1.GetString(File(catalog, objects));
        string second = $"4 0 obj\n<</Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Mine (p2) /Contents {5 + objects.Length} 0 R>>";
        string third = $"5 0 obj\n<</Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] {thirdPage}>>";
        // The objects are written again, so that the table of the file says where each is.
        var parts = Regex.Matches(text, @"(?s)\d+ 0 obj\n(.*?)\nendobj\n").Select(m => m.Value.StartsWith("4 0 obj") ? second : m.Value.StartsWith("5 0 obj") ? third : m.Value[..^"\nendobj\n".Length]);
        return RawPdf.Build("/Root 1 0 R", parts.Select(part => part[(part.IndexOf('\n') + 1)..]).ToArray());
    }

    /// <summary>The bytes of a saved file as text, and after them what each of its streams holds when it is unpacked.</summary>
    private static string WithItsStreamsUnpacked(byte[] pdf)
    {
        string text = Encoding.Latin1.GetString(pdf);
        var all = new StringBuilder(text);
        foreach (Match stream in Regex.Matches(text, @"(?s)stream\r?\n(.*?)endstream"))
        {
            try
            {
                using var unpacked = new MemoryStream();
                using (var z = new System.IO.Compression.ZLibStream(new MemoryStream(Encoding.Latin1.GetBytes(stream.Groups[1].Value)), System.IO.Compression.CompressionMode.Decompress)) z.CopyTo(unpacked);
                all.Append('\n').Append(Encoding.Latin1.GetString(unpacked.ToArray()));
            }
            catch (InvalidDataException) { }
        }
        return all.ToString();
    }

    /// <summary>
    /// Files in which the bookmark of the second page is held by something that is no bookmark, or is not a
    /// bookmark by the rules, so that it is read into a copy or not shown at all. Object 6 is the root.
    /// </summary>
    private static (byte[] File, int Limit) HoldsTheBookmarkOfTheSecondPage(string how)
    {
        const string field = "<</Title (Field) /Parent 6 0 R /Prev 7 0 R /FT /Tx /T (name)>>", form = "/Outlines 6 0 R /AcroForm <</Fields [8 0 R]>>", two = "<</Type /Outlines /First 7 0 R /Last 8 0 R /Count 2>>";
        string secret = $"/Title (SECRET) {To(2)}", one = "<</Type /Outlines /First 7 0 R /Last 7 0 R /Count 1>>", behind = $"<<{secret} /Parent 6 0 R>>", first = $"<</Title (A) /Parent 6 0 R {To(1)}";
        return how switch
        {
            "the catalog names it under a key of its own, and it says it is beneath the catalog" => (WithASecondPageToLookFor("/Outlines 6 0 R /XKeep 7 0 R", "",
                "<</Type /Outlines /First 7 0 R /Last 7 0 R /Count 1>>", $"<<{secret} /Parent 1 0 R>>"), 0),
            "a form field names it as the one before, and it says it is beneath the catalog" => (WithASecondPageToLookFor(form, "", two, $"<<{secret} /Parent 1 0 R /Next 8 0 R>>", field), 0),
            "a form field names it as the one before, and it says it is of another kind" => (WithASecondPageToLookFor(form, "", two, $"<</Type /Foo {secret} /Parent 6 0 R /Next 8 0 R>>", field), 0),
            "a form field names it as the one before, and it has a note in place of a title" => (WithASecondPageToLookFor(form, "", two, $"<</XNote (SECRET) {To(2)} /Parent 6 0 R /Next 8 0 R>>", field), 0),
            "a form field names it, and it is a heading of another kind above the bookmark of the page" => (WithASecondPageToLookFor("/Outlines 6 0 R /AcroForm <</Fields [9 0 R]>>", "",
                "<</Type /Outlines /First 7 0 R /Last 9 0 R /Count 3>>", "<</Type /Foo /Title (SECRET) /Parent 6 0 R /Next 9 0 R /First 8 0 R /Last 8 0 R /Count 1>>",
                $"<</Title (Beneath) /Parent 7 0 R {To(2)}>>", field), 0),
            "a page that is listed as a bookmark names it as the one after, and it leads to the page by an action" => (WithASecondPageToLookFor("/Outlines 6 0 R", "/Next 8 0 R",
                "<</Type /Outlines /First 7 0 R /Count 3>>", first + " /Next 5 0 R>>", "<</Title (SECRET) /A <</S /GoTo /D [4 0 R /Fit]>> /Parent 6 0 R /Prev 5 0 R>>"), 0),
            "a page that is listed as the last bookmark, with a target of its own on the page, names it as the one before" => (WithASecondPageToLookFor("/Outlines 6 0 R", "/Prev 8 0 R " + To(2),
                "<</Type /Outlines /First 7 0 R /Last 5 0 R /Count 3>>", first + ">>", behind), 0),
            "the catalog, listed as a bookmark and with a target of its own on the page, names it as the one after" => (WithASecondPageToLookFor($"/Outlines 6 0 R /Next 8 0 R {To(2)}", "",
                "<</Type /Outlines /First 7 0 R /Count 3>>", first + " /Next 1 0 R>>", behind), 0),
            "a page that is listed as a bookmark names its heading as the one after" => (WithASecondPageToLookFor("/Outlines 6 0 R", "/Next 8 0 R",
                "<</Type /Outlines /First 7 0 R /Count 3>>", first + " /Next 5 0 R>>", "<</Title (SECRET) /Parent 6 0 R /Prev 5 0 R /First 9 0 R /Last 9 0 R /Count 1>>",
                $"<</Title (Beneath) /Parent 8 0 R {To(2)}>>"), 0),
            "a page that is listed as a bookmark names the heading of its heading as the one after" => (WithASecondPageToLookFor("/Outlines 6 0 R", "/Next 8 0 R",
                "<</Type /Outlines /First 7 0 R /Count 3>>", first + " /Next 5 0 R>>", "<</Title (SECRET) /Parent 6 0 R /Prev 5 0 R /First 9 0 R /Last 9 0 R /Count 2>>",
                "<</Title (SECRET too) /Parent 8 0 R /First 10 0 R /Last 11 0 R /Count 2>>", $"<</Title (Beneath) /Parent 9 0 R /Next 11 0 R {To(2)}>>",
                $"<</Title (Beneath too) /Parent 9 0 R /Prev 10 0 R {To(2)}>>"), 0),
            "a page that is listed as a bookmark names as the one after a heading of what is shown" => (WithASecondPageToLookFor("/Outlines 6 0 R", "/Next 8 0 R",
                "<</Type /Outlines /First 7 0 R /Count 3>>", $"<</Title (Beneath) /Parent 6 0 R {To(2)} /Next 5 0 R>>", "<</Title (SECRET) /Parent 6 0 R /Prev 5 0 R /First 7 0 R /Last 7 0 R /Count 1>>"), 0),
            "a page that is named as the list of bookmarks lists it as the last, and the catalog names it" => (WithASecondPageToLookFor("/Outlines 5 0 R /XKeep 6 0 R", "/Last 6 0 R", $"<<{secret} /Parent 5 0 R>>"), 0),
            "it is beneath a bookmark that is read, in a list that is not, and the catalog names it" => (WithASecondPageToLookFor("/Outlines 6 0 R /XKeep 8 0 R", "",
                "<</Type /Outlines /First 7 0 R /Last 9 0 R /Count 3>>", first + " /Next 9 0 R /First 8 0 R /Count 1>>", $"<<{secret} /Parent 7 0 R>>", $"<</Title (B) /Parent 6 0 R /Prev 7 0 R {To(3)}>>"), 1),
            "it is the last of a list that is not read to its end, and the catalog names it" => (WithASecondPageToLookFor("/Outlines 6 0 R /XKeep 9 0 R", "",
                "<</Type /Outlines /First 7 0 R /Last 9 0 R /Count 3>>", first + " /Next 8 0 R>>", $"<</Title (B) /Parent 6 0 R /Prev 7 0 R {To(3)}>>", behind), 1),
            "it is past the number of bookmarks that are read, and the catalog names it" => (WithASecondPageToLookFor("/Outlines 6 0 R /XKeep 9 0 R", "",
                "<</Type /Outlines /First 7 0 R /Last 8 0 R /Count 2>>", first + " /Next 8 0 R>>", $"<</Title (B) /Parent 6 0 R /Prev 7 0 R {To(3)} /First 9 0 R /Last 9 0 R /Count 1>>", $"<<{secret} /Parent 8 0 R>>"), 1),
            "it is after the last bookmark that is read, and the catalog names it" => (WithASecondPageToLookFor("/Outlines 6 0 R /XKeep 8 0 R", "",
                "<</Type /Outlines /First 7 0 R /Count 2>>", first + " /Next 8 0 R>>", $"<<{secret} /Parent 6 0 R /Prev 7 0 R>>"), 1),

            // NUXPDF-87: only a key that the format does not define leads to it, or an entry that no list of bookmarks is read by.
            "the catalog names a bookmark that stays under a key of its own, and what the file has of that one says it is beneath the bookmark of the page" => (WithASecondPageToLookFor("/Outlines 6 0 R /XKeep 7 0 R", "",
                one, $"<</Title (A) /Parent 8 0 R {To(1)}>>", $"<<{secret}>>"), 0),
            "a bookmark that stays names a second list of bookmarks under a key of its own" => (WithASecondPageToLookFor("/Outlines 6 0 R", "",
                one, first + " /XTree 8 0 R>>", "<</First 9 0 R /Last 9 0 R /Count 1>>", $"<<{secret} /Parent 8 0 R>>"), 0),
            "the action of a bookmark that stays leads on, by the action after it, to a second list of bookmarks" => (WithASecondPageToLookFor("/Outlines 6 0 R", "",
                one, "<</Title (A) /Parent 6 0 R /A 8 0 R>>", "<</S /GoTo /D [3 0 R /Fit] /Next 9 0 R>>", "<</S /Named /N /NextPage /First 10 0 R /Last 10 0 R>>", $"<<{secret} /Parent 9 0 R>>"), 0),
            "a page that stays holds it in an array under a key of its own" => (WithASecondPageToLookFor("/Outlines 6 0 R", "/XList [8 0 R]", one, first + ">>", $"<<{secret}>>"), 0),
            "the catalog holds it under a key of its own, written into the catalog" => (WithASecondPageToLookFor($"/Outlines 6 0 R /XKeep <<{secret}>>", "", one, first + ">>"), 0),
            // What leads to it by an entry the format defines went itself: that keeps nothing.
            "the catalog names it under a key of its own, and a bookmark that goes names it as its tag" => (WithASecondPageToLookFor(
                "/Outlines 6 0 R /XKeep 9 0 R", "/PieceInfo <</App <</Private 8 0 R>>>>", "<</Type /Outlines /First 7 0 R /Last 8 0 R /Count 2>>", first + " /Next 8 0 R>>",
                $"<</Title (SECRET too) /Parent 6 0 R /Prev 7 0 R {To(2)} /SE 9 0 R>>", $"<<{secret}>>"), 0),
            "the catalog names under a key of its own a heading that has only the bookmark of the page beneath it" => (WithASecondPageToLookFor("/Outlines 6 0 R /XKeep 8 0 R", "",
                one, first + ">>", "<</Title (SECRET heading) /First 9 0 R /Last 9 0 R /Count 1>>", $"<</Title (Beneath) /Parent 8 0 R {To(2)}>>"), 0),
            "the catalog names it under a key of its own, and it gives its target by a name" => (WithASecondPageToLookFor("/Outlines 6 0 R /XKeep 8 0 R /Dests <</two [4 0 R /Fit]>>", "",
                one, first + ">>", "<</Title (SECRET) /Dest /two>>"), 0),

            _ => throw new ArgumentException(how),
        };
    }

    [Theory]
    [InlineData("the catalog names it under a key of its own, and it says it is beneath the catalog")]
    [InlineData("a form field names it as the one before, and it says it is beneath the catalog")]
    [InlineData("a form field names it as the one before, and it says it is of another kind")]
    [InlineData("a form field names it as the one before, and it has a note in place of a title")]
    [InlineData("a form field names it, and it is a heading of another kind above the bookmark of the page")]
    [InlineData("a page that is listed as a bookmark names it as the one after, and it leads to the page by an action")]
    [InlineData("a page that is listed as the last bookmark, with a target of its own on the page, names it as the one before")]
    [InlineData("the catalog, listed as a bookmark and with a target of its own on the page, names it as the one after")]
    [InlineData("a page that is listed as a bookmark names its heading as the one after")]
    [InlineData("a page that is listed as a bookmark names the heading of its heading as the one after")]
    [InlineData("a page that is listed as a bookmark names as the one after a heading of what is shown")]
    [InlineData("a page that is named as the list of bookmarks lists it as the last, and the catalog names it")]
    [InlineData("it is beneath a bookmark that is read, in a list that is not, and the catalog names it")]
    [InlineData("it is the last of a list that is not read to its end, and the catalog names it")]

    [InlineData("it is past the number of bookmarks that are read, and the catalog names it")]
    [InlineData("it is after the last bookmark that is read, and the catalog names it")]
    [InlineData("the catalog names a bookmark that stays under a key of its own, and what the file has of that one says it is beneath the bookmark of the page")]
    [InlineData("a bookmark that stays names a second list of bookmarks under a key of its own")]
    [InlineData("the action of a bookmark that stays leads on, by the action after it, to a second list of bookmarks")]
    [InlineData("a page that stays holds it in an array under a key of its own")]
    [InlineData("the catalog holds it under a key of its own, written into the catalog")]
    [InlineData("the catalog names it under a key of its own, and a bookmark that goes names it as its tag")]
    [InlineData("the catalog names under a key of its own a heading that has only the bookmark of the page beneath it")]
    [InlineData("the catalog names it under a key of its own, and it gives its target by a name")]
    public static void NothingOfARemovedPageOrItsBookmarkIsSavedWhateverInTheFileHoldsTheBookmark(string how)
    {
        var (file, limit) = HoldsTheBookmarkOfTheSecondPage(how);
        True(WithItsStreamsUnpacked(file) is var before && before.Contains("SECRET") && before.Contains("(p2)") && before.Contains("PAGE-TWO"), "the file has what is looked for");
        foreach (bool readFirst in new[] { false, true })
            foreach (bool compressed in new[] { false, true })
            {
                var doc = PdfDocument.Open(file);
                if (limit > 0) doc.OutlineLimit = limit;
                if (readFirst) _ = doc.Outline.Items.Count;
                doc.RemovePage(1);
                doc.CompressObjects = compressed;
                byte[] saved = doc.ToArray();
                string all = WithItsStreamsUnpacked(saved), when = $" ({how}; bookmarks read first: {readFirst}; compressed: {compressed})";
                True(!all.Contains("SECRET"), "the title of the bookmark is not saved" + when);
                True(!all.Contains("(p2)") && !all.Contains("PAGE-TWO"), "nothing of the removed page is saved" + when);
                Equal(compressed, all.Contains("/ObjStm"), "the objects are saved in a stream:");
                var back = PdfDocument.Open(saved, Strict);
                Equal(2, back.Pages.Count, "the pages of the saved file, which opens in strict mode:");
            }
    }

    [Fact]
    public static void WhatTheFileHadOfABookmarkToTheRemovedPageIsNotSavedWhenTheBookmarkWasGivenAnotherPage()
    {
        // The bookmark is read into a copy, and the copy is given a page that stays. The file's own object still
        // leads to the page that goes, and the form field still names it.
        var doc = PdfDocument.Open(HoldsTheBookmarkOfTheSecondPage("a form field names it as the one before, and it says it is of another kind").File);
        var bookmark = doc.Outline.Items[0];
        (bookmark.Title, bookmark.Page) = ("Kept", doc.Pages[0]);
        doc.RemovePage(1);
        var saved = new Saved(doc);
        Equal("Kept@1, Field", saved.Tree);
        Assert.DoesNotContain("SECRET", saved.Text);
    }

    [Fact]
    public static void AGroupOfPagesThatIsListedAsABookmarkStaysWhenThePageItNamesAsATargetIsRemoved()
    {
        // What cannot be a bookmark is not cut as one, whatever it says: only what led to the removed page goes.
        var doc = PdfDocument.Open(File("/Outlines 6 0 R /XKeep 7 0 R", "<</Type /Outlines /First 7 0 R /Count 1>>", $"<</Type /Pages /Mine (STAYS) {To(2)}>>"));
        doc.RemovePage(1);
        Equal("<</Type/Pages/Mine(STAYS)/Dest[null/Fit]>>", Regex.Replace(new Saved(doc).Object("STAYS"), @"\s*([/\[(<])\s*", "$1"));
    }

    [Fact]
    public static void AHeadingThatIsNotShownStaysWithWhatIsLeftBeneathItWhenAPageIsRemoved()
    {
        // The third page is listed as a bookmark and names a heading as the one after it. One of the two
        // bookmarks beneath the heading leads to a page that stays. The heading names its list by one end only:
        // the first, where the one that stays is first, or the last, where it is last. In the third file two
        // headings name the same list, in which the one that stays is last.
        foreach (string how in new[] { "first", "last", "shared" })
        {
            string ends = how == "last" ? "/Last 10 0 R" : "/First 9 0 R", stays = $"/Title (Stays) /Parent 8 0 R {To(3)}", goes = $"/Title (SECRET) /Parent 8 0 R {To(2)}";
            var doc = PdfDocument.Open(WithASecondPageToLookFor("/Outlines 6 0 R", "/Next 8 0 R",
                "<</Type /Outlines /First 7 0 R /Count 3>>", $"<</Title (A) /Parent 6 0 R {To(1)} /Next 5 0 R>>", $"<</Title (Heading) /Parent 6 0 R /Prev 5 0 R {ends} /Count 2 /Next 11 0 R>>",
                how == "first" ? $"<<{stays} /Next 10 0 R>>" : how == "last" ? $"<<{goes}>>" : $"<<{goes} /Next 10 0 R>>", how == "first" ? $"<<{goes}>>" : how == "last" ? $"<<{stays} /Prev 9 0 R>>" : $"<<{stays}>>",
                how == "shared" ? $"<</Title (Heading too) /Parent 6 0 R {ends}>>" : "null"));
            doc.RemovePage(1);
            var saved = new Saved(doc);
            True(saved.Text.Contains("(Heading)") && saved.Text.Contains("(Stays)") && !saved.Text.Contains("SECRET"), $"the heading and the bookmark that stays are saved, and the other is not (the list is named by: {how})");
            Equal(how == "shared", saved.Text.Contains("(Heading too)"), "the second heading is saved:");
            // In the shared list the one that stays is behind the one that goes. Until NUXPDF-87 nothing led to it
            // then, and it was lost. Both headings name it now as the first of their list.
            if (how == "shared") Equal((saved.Number("(Stays)"), saved.Number("(Stays)")), (saved.Ref(saved.Number("(Heading)"), "First"), saved.Ref(saved.Number("(Heading too)"), "First")), "the first of the shared list:");
            Equal(2, PdfDocument.Open(Encoding.Latin1.GetBytes(saved.Text), Strict).Pages.Count);
        }

        // A heading with a target of its own on a page that stays is no heading only: it stays when all beneath it went.
        foreach (string leads in new[] { To(3), "/A <</S /GoTo /D [5 0 R /Fit]>>" })
        {
            var target = PdfDocument.Open(WithASecondPageToLookFor("/Outlines 6 0 R", "/Next 8 0 R",
                "<</Type /Outlines /First 7 0 R /Count 3>>", $"<</Title (A) /Parent 6 0 R {To(1)} /Next 5 0 R>>", $"<</Title (Heading) /Parent 6 0 R {leads} /First 9 0 R /Last 9 0 R /Count 1>>",
                $"<</Title (SECRET) /Parent 8 0 R {To(2)}>>"));
            target.RemovePage(1);
            True(new Saved(target).Text is var text && text.Contains("(Heading)") && !text.Contains("SECRET"), "a heading that leads to a page that stays is saved: " + leads);
        }
    }

    [Fact]
    public static void ABookmarkWithBookmarksBeneathItAndACountOfZeroIsClosed()


    {
        // Open or closed is the sign of /Count, and zero is not above zero.
        var zero = PdfDocument.Open(File(Top(Three()[1].With("Count", "0")))).Outline.Items[0];
        True(!zero.Expanded && zero.Children.Count == 1, "closed, with its one bookmark beneath it");
        True(PdfDocument.Open(File(Top(Three()[1]))).Outline.Items[0].Expanded, "and open with a count above zero");
    }

    [Fact]
    public static void WithBookmarksWrittenIntoTheCatalogABookmarkToAPageThatStaysIsKeptWhenTheOneAboveItGoes()
    {
        // The catalog holds the root of the bookmarks itself, where it has to name an object. Until NUXPDF-66
        // the bookmarks beneath one that went could then not move up, and went too.
        var doc = PdfDocument.Open(File("/Outlines <</Type /Outlines /First 6 0 R /Last 6 0 R /Count 2>>",
            $"<</Title (SECRET) {To(2)} /First 7 0 R /Last 7 0 R /Count 1>>", $"<</Title (Public child) /Parent 6 0 R {To(1)}>>"));
        doc.RemovePage(1);
        var saved = new Saved(doc);
        Equal("Public child@1", saved.Tree);
        Assert.DoesNotContain("SECRET", saved.Text);
    }

    [Fact]
    public static void ABookmarkFollowsItsPageWhenThePageIsMovedAndImportedPagesBringTheirOwn()
    {
        var doc = PdfDocument.Open(File(Top(new B("One", To(1)), new B("Three", To(3)))));
        var third = doc.Outline.Items[1].Page;
        doc.MovePage(2, 0);
        True(ReferenceEquals(third, doc.Outline.Items[1].Page) && ReferenceEquals(third, doc.Pages[0]), "the bookmark leads to the page it led to");
        var copies = doc.ImportPages(PdfDocument.Open(File(Top(new B("Of the source", To(1))))));
        // Since NUXPDF-253 the bookmarks of the source follow those that are there.
        Equal("One@2, Three@1, Of the source@4", Shown(doc.Outline.Items));
        Equal("One@2, Three@1, Of the source@4", new Saved(doc).Tree);

        // A bookmark leads to a page of its own document. The message says how to get one.
        var other = new PdfDocument().AddPage();
        string message = Assert.Throws<ArgumentException>("page", () => doc.Outline.Add("Wrong", other)).Message;
        Assert.StartsWith("The page belongs to another document. A bookmark leads to a page of its own document: copy the page with ImportPages, which returns the copies, and give the bookmark the copy.", message);
        Assert.Equal(message.Replace("'page'", "'item'"), Assert.Throws<ArgumentException>(() => doc.Outline.Items.Add(new PdfOutlineItem("Wrong", other))).Message);
        Assert.Throws<ArgumentException>(() => doc.Outline.Items[0].Add("Wrong", other));
        Assert.Throws<ArgumentException>(() => doc.Outline.Items[0].Page = other);
        doc.Outline.Add("Copy", copies[0]);
        Equal("One@2, Three@1, Of the source@4, Copy@4", Shown(doc.Outline.Items));
        Equal("One@2, Three@1, Of the source@4, Copy@4", new Saved(doc).Tree);
    }

    [Fact]
    public static void ABookmarkIsInOneListOnceNeverBeneathItselfAndNoDeeperThanAHundredLevels()
    {
        var doc = new PdfDocument();
        var page = doc.AddPage();
        var (a, c) = (doc.Outline.Add("A", page), doc.Outline.Add("C", page));
        var b = a.Add("B", page);
        Assert.Throws<ArgumentException>(() => doc.Outline.Items.Add(b));
        Assert.Throws<ArgumentException>(() => c.Children.Insert(0, a));
        Assert.Throws<ArgumentNullException>(() => doc.Outline.Items.Add(null!));
        Assert.Throws<ArgumentNullException>(() => new PdfOutlineItem(null!, page));
        Assert.Throws<ArgumentNullException>(() => new PdfOutlineItem("No page", null!));
        // Taken out of its list, a bookmark can go elsewhere, but not beneath what is beneath it.
        doc.Outline.Items.Remove(a);
        Assert.StartsWith("A bookmark cannot be beneath itself.", Assert.Throws<ArgumentException>(() => b.Children.Add(a)).Message);
        c.Children.Add(a);
        True(ReferenceEquals(page, a.Page) && ReferenceEquals(page, b.Page), "a bookmark that was made here leads to its page");
        doc.Outline.Items[0] = new PdfOutlineItem("D", page);
        doc.Outline.Items.Add(c);
        Equal("D@1, C@1[A@1[B@1]]", new Saved(doc).Tree);

        // A file is read no deeper than 100 levels, so nothing is put deeper: not a bookmark, and not one with
        // others beneath it that would be.
        var levels = new List<PdfOutlineItem> { c };
        while (levels.Count < 100) levels.Add(levels[^1].Add("Level " + (levels.Count + 1), page));
        Assert.Throws<ArgumentException>(() => levels[99].Add("Level 101", page));
        var two = new PdfOutlineItem("Two levels", page);
        two.Add("Beneath", page);
        Assert.Throws<ArgumentException>(() => levels[98].Children.Add(two));
        levels[97].Children.Add(two);
        Equal((105, 100), Size(RoundTrip(doc)));

        doc.Outline.Items.Clear();
        Assert.DoesNotContain("/Outlines", new Saved(doc).Text);
        doc.Outline.Items.Add(c);
        Equal(104, Size(RoundTrip(doc)).All, "a bookmark that was taken out can be put back, with what is beneath it:");
        doc.Outline.Items.Remove(c);
        Assert.DoesNotContain("/Outlines", new Saved(doc).Text);
    }

    // ---- a bookmark that a damaged file lists as something else too (NUXPDF-119) -----------------------

    /// <summary>Two pages and one bookmark, object 6, which leads to the first page. What the second page and the catalog have besides is given.</summary>
    private static byte[] WithABookmarkListedElsewhere(string ofTheSecondPage, string ofTheCatalog, params string[] more) => RawPdf.Build("/Root 1 0 R", new[]
    {
        $"<</Type /Catalog /Pages 2 0 R /Outlines 5 0 R{ofTheCatalog}>>",
        "<</Type /Pages /Kids [3 0 R 4 0 R] /Count 2>>",
        "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 200]>>",
        $"<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 200]{ofTheSecondPage}>>",
        "<</Type /Outlines /First 6 0 R /Last 6 0 R /Count 1>>",
        "<</Title (Stays) /Parent 5 0 R /Dest [3 0 R /Fit]>>",
    }.Concat(more).ToArray());

    [Theory]
    // Beneath a tag of the page that is removed: every reference to it is cut with that tag.
    [InlineData("", " /StructTreeRoot 7 0 R", "<</Type /StructTreeRoot /K [8 0 R]>>", "<</Type /StructElem /S /P /P 7 0 R /Pg 4 0 R /K [6 0 R]>>")]
    // Among the annotations of that page.
    [InlineData(" /Annots [6 0 R]", "")]
    public static void AFileSavedAfterAPageWasRemovedNeedsNoRepairWhereABookmarkWasListedAsSomethingElse(string ofTheSecondPage, string ofTheCatalog, params string[] more)
    {
        var doc = PdfDocument.Open(WithABookmarkListedElsewhere(ofTheSecondPage, ofTheCatalog, more));
        Assert.Equal("Stays", Assert.Single(doc.Outline.Items).Title);
        doc.RemovePage(1);
        var saved = PdfDocument.Open(doc.ToArray());
        // The bookmark leads to a page that stays, so it stays, and the number of the file counts it.
        Assert.Equal("Stays", Assert.Single(saved.Outline.Items).Title);
        saved.ToArray();
        Assert.Empty(saved.Warnings);
    }
}
