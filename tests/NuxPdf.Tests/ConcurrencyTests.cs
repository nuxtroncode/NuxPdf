using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Fonts;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// A web application makes many documents at the same time, from fonts and images it loaded once. These tests do
/// the same on threads that start together, and hold every file against the same document made alone, on one
/// thread, from fonts and images that nothing else has ever used.
/// </summary>
/// <remarks>
/// The threads run first and the documents made alone come after, so that whatever a shared font reads or
/// caches on first use, it does so while the threads are running. Two files are the same when
/// <see cref="Snapshot"/> finds no difference: that is everything in them except the file identifier, the
/// dates, and the keys and salts of a protected file, which every save makes anew.
/// </remarks>
public static partial class ConcurrencyTests
{
    private const int Threads = 16;
    /// <summary>The documents differ by person. Each person's text, fonts in use, page size and page count are their own.</summary>
    private const int Persons = 24;
    private const string OwnerPassword = "owner";
    private static readonly CultureInfo Plain = CultureInfo.InvariantCulture;

    // ---- what the documents are made from ---------------------------------------------------

    /// <summary>The fonts, images and template a document is made from.</summary>
    private sealed class Kit
    {
        private PdfFontFamily? _arimo, _tinos, _cousine;

        // The three built-in families. In the shared kit they are the library's own objects, one for the whole
        // process, and they are asked for by the threads themselves, not before the threads start.
        public PdfFontFamily Arimo => _arimo ?? PdfFontFamily.Arimo;
        public PdfFontFamily Tinos => _tinos ?? PdfFontFamily.Tinos;
        public PdfFontFamily Cousine => _cousine ?? PdfFontFamily.Cousine;
        /// <summary>The font of a document that does not choose one. Null leaves the choice to the library.</summary>
        public PdfFontFamily? Default => _arimo;

        /// <summary>A family loaded from two files.</summary>
        public PdfFontFamily DejaVu { get; } = PdfFontFamily.FromFiles(Asset("DejaVuSans.ttf"), bold: Asset("DejaVuSans-Bold.ttf"));
        /// <summary>An OpenType font with PostScript outlines, which is embedded whole.</summary>
        public PdfFontFace LatinModern { get; } = PdfFontFace.FromFile(Asset("lmroman10-regular.otf"));
        /// <summary>The second font of a collection.</summary>
        public PdfFontFace CollectionBold { get; } = PdfFontFace.FromFile(Asset("DejaVuSubset.ttc"), 1);
        /// <summary>A PNG with transparency and a JPEG.</summary>
        public PdfImage Logo { get; } = PdfImage.FromFile(Asset("logo.png"));
        public PdfImage Photo { get; } = PdfImage.FromFile(Asset("photo.jpg"));
        /// <summary>The bytes of a PDF with a form. Every document opened from them reads this one array.</summary>
        public byte[] Template { get; } = File.ReadAllBytes(Asset("form.pdf"));

        // Settings that can be changed, used in every document and changed by none.
        public TextStyle Small { get; } = new() { Font = PdfFontFamily.Courier, FontSize = 7 };
        public PageSetup Narrow { get; } = new() { Size = PageSize.A4, Margins = new Margins(60) };
        public Borders Underlined { get; } = Borders.Horizontal(PdfPen.Black(0.25));

        /// <summary>
        /// What an application shares between its requests: the built-in and standard fonts, and fonts and
        /// images loaded once. The loaded ones are new, so nothing has been read from them or cached in them yet.
        /// </summary>
        public static Kit Shared() => new();

        /// <summary>The same fonts and images loaded anew, the built-in fonts too: objects nothing else has seen.</summary>
        public static Kit OfItsOwn()
        {
            static PdfFontFamily BuiltIn(string family) => new(
                PdfFontFace.FromBytes(BundledFontFiles.Read(family + "-Regular")), PdfFontFace.FromBytes(BundledFontFiles.Read(family + "-Bold")),
                PdfFontFace.FromBytes(BundledFontFiles.Read(family + "-Italic")), PdfFontFace.FromBytes(BundledFontFiles.Read(family + "-BoldItalic")));
            return new Kit { _arimo = BuiltIn("Arimo"), _tinos = BuiltIn("Tinos"), _cousine = BuiltIn("Cousine") };
        }
    }

    /// <summary>
    /// A word that only this person's documents hold: the number, then Cyrillic and Greek letters picked by it.
    /// No two persons have the same letters, so each document embeds a set of glyphs that no other one has.
    /// </summary>
    private static string Word(int person)
    {
        var word = new StringBuilder(Mark(person));
        for (int k = 0; k < 4; k++) word.Append((char)(0x0410 + (person * 7 + k * 11) % 64));
        for (int k = 0; k < 3; k++) word.Append((char)(0x03B1 + (person * 5 + k * 7) % 24));
        return word.ToString();
    }

    /// <summary>The start of everything that names a person; unlike <see cref="Word"/>, the standard fonts can show it.</summary>
    private static string Mark(int person) => $"P{person:000}-";

    /// <summary>
    /// A flow document: header with page number and page count, footer, table of contents, text in every kind
    /// of font, kerned and justified text, images, a table that runs over several pages, links and a page reference.
    /// </summary>
    private static Document Statement(Kit kit, int person)
    {
        string word = Word(person);
        var doc = new Document { Title = "Statement " + word, Author = "NuxPdf tests", Subject = Mark(person) + "std", Tagged = person % 3 != 0, FontSize = 9 + person % 3 };
        switch (person % 4)
        {
            case 1: doc.Font = kit.Tinos; break;
            case 2: doc.Font = kit.DejaVu; break;
            case 3: doc.Font = PdfFontFamily.Times; break;
            default: if (kit.Default is { } chosen) doc.Font = chosen; break;   // otherwise the library's default font
        }
        var section = doc.AddSection();
        if (person % 2 == 1) section.PageSetup = kit.Narrow;

        var header = section.Header.AddParagraph();
        header.TabStops.Add(TabStop.RightEdge());
        header.AddText("Statement " + word).AddTab().AddText("Page ").AddPageNumber().AddText(" of ").AddPageCount();
        section.Footer.AddParagraph()
            .AddText(Mark(person) + "std ", kit.Small)
            .AddPageNumber(new TextStyle { Font = kit.Cousine, FontSize = 7 });

        section.AddHeading("Statement for " + word);
        section.AddTableOfContents();
        section.AddImage(kit.Logo, 60 + person % 4 * 15, altText: "Logo");

        var kerned = section.AddParagraph();
        kerned.Alignment = TextAlignment.Justify;
        kerned.AddText("AVATAR Wave To Yo LT. ").AddBold("Bold " + word + ". ").AddItalic("Italic " + word + ". ");
        for (int k = 0; k < 12; k++) kerned.AddText($"Line {k} of person {person}, kerned: AV To Wa Yo LT. ");

        (string Name, PdfFontFamily Family)[] families =
        {
            ("Arimo", kit.Arimo), ("Tinos", kit.Tinos), ("Cousine", kit.Cousine), ("DejaVu", kit.DejaVu),
            ("Helvetica", PdfFontFamily.Helvetica), ("Times", PdfFontFamily.Times), ("Courier", PdfFontFamily.Courier),
        };
        foreach (var (name, family) in families)
        {
            var sample = section.AddParagraph();
            sample.TextStyle.Font = family;
            sample.AddText($"{name}: {word} AVATAR To Yo ").AddBold("bold ").AddItalic("italic ").AddText("both", new TextStyle { Bold = true, Italic = true });
        }

        section.AddHeading("Lines", 2).Bookmark = "lines";
        var table = section.AddTable();
        table.AddColumn(36, TextAlignment.Right);
        table.AddColumn();
        table.AddColumn(80, TextAlignment.Right);
        table.AddHeaderRow("#", "Item", "Amount");
        int rows = 25 + person * 13 % 60;
        for (int i = 1; i <= rows; i++)
        {
            var row = table.AddRow(i.ToString(Plain), $"Item {i} for {word}, AV To Wa", (i * (person + 3) / 7.0).ToString("0.00", Plain));
            if (i % 5 == 0) row.Cells[1].TextStyle.Font = families[i / 5 % families.Length].Family;
            if (i % 9 == 0) row.TextStyle.Bold = true;
            if (i % 7 == 0) row.Cells[2].Borders = kit.Underlined;
        }

        section.AddHeading("Picture", 2);
        section.AddImage(kit.Photo, 120, altText: "Photo");
        section.AddBullet("A point for " + word);
        section.AddParagraph().AddText("The lines start on page ").AddPageReference("lines").AddText(", see ")
            .AddInternalLink("the lines", "lines").AddText(" or ").AddLink("the site", "https://example.com/" + person).AddText(".");
        return doc;
    }

    /// <summary>
    /// The font programs a badge embeds: DejaVu Sans in regular and in bold, Cousine in italic, Latin Modern, the
    /// bold font of the collection, Arimo and Tinos. The regular DejaVu Sans is drawn with and without kerning,
    /// and the face without kerning is asked for anew on every page; it is one font program all the same.
    /// </summary>
    private const int BadgeFontPrograms = 7;

    /// <summary>A document drawn directly: text in every kind of font, wrapped text, shapes, opacity, images, links, bookmarks.</summary>
    private static PdfDocument Badge(Kit kit, int person)
    {
        string word = Word(person);
        var pdf = new PdfDocument();
        pdf.Info.Title = "Badge " + word;
        for (int n = 0; n < 2 + person % 3; n++)
        {
            var page = pdf.AddPage(n % 2 == 0 ? PageSize.A5 : PageSize.Letter);
            var g = page.Graphics;
            g.DrawRoundedRectangle(PdfPen.Black(0.5), PdfColor.FromGray(0.95), 20, 20, 300, 180, 8);
            g.DrawString($"Badge {word} page {n + 1}", new PdfFont(kit.DejaVu.Bold, 14), PdfColor.Black, 30, 50);
            g.DrawString(Mark(person) + "std in Times", new PdfFont(PdfFontFace.TimesBold, 12), PdfColor.Blue, 30, 70);
            g.DrawString(word + " To Yo", new PdfFont(kit.Cousine.Italic, 10), PdfColor.DarkGray, 30, 86);
            g.DrawString($"Latin Modern AVATAR {person}", new PdfFont(kit.LatinModern, 11), PdfColor.Black, 30, 102);
            g.DrawString($"Collection {person}", new PdfFont(kit.CollectionBold, 11), PdfColor.Black, 30, 118);
            g.DrawString("Imitated " + word, new PdfFont(kit.Arimo.Regular, 10) { SyntheticBold = true, SyntheticItalic = true }, PdfColor.Black, 30, 134);
            g.DrawString("Without kerning: AVATAR " + word, new PdfFont(kit.DejaVu.Regular.WithKerning(false), 10), PdfColor.Black, 30, 150);
            g.DrawString("With kerning: AVATAR " + word, new PdfFont(kit.DejaVu.Regular, 10), PdfColor.Black, 30, 166);
            g.DrawText(string.Concat(Enumerable.Repeat($"Wrapped text for {word}, AV To Wa Yo. ", 6 + person % 4)),
                new PdfFont(kit.Tinos.Regular, 9), PdfColor.Black, new PdfRect(30, 210, 280, 200), TextAlignment.Justify);
            g.Save();
            g.SetOpacity(0.25 + person % 3 * 0.25);
            g.DrawImage(kit.Logo, 240, 30, 60);
            g.Restore();
            g.DrawImage(kit.Photo, 30, 420, 80 + person % 5 * 10);
            page.AddLink(new PdfRect(30, 40, 200, 16), "https://example.com/badge/" + person);
            pdf.Outline.Add($"Badge {person}, page {n + 1}", page);
        }
        return pdf;
    }

    /// <summary>A form opened from the shared template, filled in and drawn on.</summary>
    private static PdfDocument Form(Kit kit, int person)
    {
        var form = PdfDocument.Open(kit.Template);
        form.Form["name"].SetValue("Person " + person);
        using (var g = form.Pages[0].CreateGraphics()) g.DrawString("Copy " + Word(person), new PdfFont(kit.DejaVu.Regular, 9), PdfColor.Gray, 20, 20);
        if (person % 2 == 0) form.Form.Flatten();
        return form;
    }

    /// <summary>
    /// What one request might do with existing files: make a statement and a badge, fill in the template, merge
    /// the three, bring one page in a second time, stamp every page and take one out.
    /// </summary>
    private static PdfDocument Pack(Kit kit, int person)
    {
        var statement = Statement(kit, person).Render();
        // One source that was saved and opened again, and two that never were.
        var pack = PdfDocument.Merge(PdfDocument.Open(statement.ToArray()), Badge(kit, person), Form(kit, person));
        pack.ImportPages(statement, start: 0, count: 1);
        foreach (var page in pack.Pages)
        {
            using var layer = page.CreateGraphics(PdfContentLayer.Under);
            layer.SetOpacity(0.2);
            layer.DrawString("PERSON " + person, new PdfFont(kit.Arimo.Bold, 40), PdfColor.Red, 60, 300);
        }
        pack.RemovePage(1);
        return pack;
    }

    /// <summary>Saves the way this person's documents are saved: most as they come, some protected, some without compressed objects.</summary>
    private static byte[] Saved(PdfDocument pdf, int person)
    {
        if (person % 5 == 4) pdf.Security.Encrypt("", OwnerPassword, PdfPermissions.Print);
        if (person % 6 == 5) pdf.CompressObjects = false;
        return TestOutput.Record(pdf.ToArray());
    }

    // ---- running at the same time -----------------------------------------------------------

    /// <summary>
    /// Runs the work on threads of its own, one for each number from 0, and lets them go at the same moment.
    /// Returns what each made. A thread that throws, or does not come back, fails the test.
    /// </summary>
    private static T[] Together<T>(int threads, Func<int, T> work)
    {
        var results = new T[threads];
        var failures = new Exception?[threads];
        using var start = new Barrier(threads);
        var running = new Thread[threads];
        for (int t = 0; t < threads; t++)
        {
            int number = t;
            running[t] = new Thread(() =>
            {
                try
                {
                    start.SignalAndWait();
                    results[number] = work(number);
                }
                catch (Exception e) { failures[number] = e; }
            })
            { IsBackground = true, Name = "ConcurrencyTests " + t };
            running[t].Start();
        }
        // Unsynchronised writes to a shared collection can leave a thread spinning for ever; do not wait for that.
        var limit = DateTime.UtcNow.AddMinutes(5);
        for (int t = 0; t < threads; t++)
        {
            var left = limit - DateTime.UtcNow;
            if (left <= TimeSpan.Zero || !running[t].Join(left)) Assert.Fail($"Thread {t} of {threads} did not finish within five minutes.");
        }
        for (int t = 0; t < threads; t++)
            if (failures[t] is { } failure) Assert.Fail($"Thread {t} of {threads} failed: {failure}");
        return results;
    }

    // ---- comparing --------------------------------------------------------------------------

    /// <summary>
    /// What a saved file holds, without what every save makes anew. The parts overlap on purpose: the first
    /// three say what went wrong in words a person can read, the last one leaves nothing out.
    /// </summary>
    /// <param name="Pages">The content of each page: every drawing and text operator, with positions and glyph numbers.</param>
    /// <param name="PageTexts">The text of each page, read back through the character maps of the file's own fonts.</param>
    /// <param name="Fonts">Each font of the pages: its name, its widths, its character map and the embedded font program.</param>
    /// <param name="Everything">
    /// Whether the file is protected and what it permits, then every object that can be reached from the trailer,
    /// in the order it is reached. The keys and salts of a protected file are new in every save and are not part
    /// of the trailer once the file is open.
    /// </param>
    private sealed record Snapshot(string[] Pages, string[] PageTexts, string[] Fonts, string Everything)
    {
        public static Snapshot Of(byte[] file)
        {
            // The owner password opens the protected files; the others ignore it.
            var doc = PdfDocument.Open(file, OwnerPassword);
            string protection = doc.Security.WasEncrypted ? $"protected, permits {doc.Security.Permissions}\n" : "not protected\n";
            var fonts = new List<string>();
            var seen = new HashSet<PdfObject>(ReferenceEqualityComparer.Instance);
            foreach (var page in doc.Pages)
                if (page.Dictionary.GetDict("Resources")?.GetDict("Font") is { } resources)
                    foreach (var entry in resources.Entries.Values)
                        if (entry.Resolve() is PdfDictionary font && seen.Add(font)) fonts.Add(Written(font, null));
            return new Snapshot(doc.Pages.Select(ContentOf).ToArray(), doc.Pages.Select(TextOf).ToArray(), fonts.ToArray(), protection + Written(doc.Trailer, doc.Trailer.GetDict("Info")));
        }

        public string Text => string.Join(" ", PageTexts);
    }

    // The three dates in the XMP metadata of a document that was made here: when it was created, and the time of saving twice.
    private static readonly Regex XmpDate = new(@"<xmp:(CreateDate|ModifyDate|MetadataDate)>[^<]*</xmp:\1>", RegexOptions.CultureInvariant);

    /// <summary>
    /// An object and everything it leads to, written in one fixed way. Objects are numbered in the order they
    /// are first met, so two files give the same text only if they hold the same objects, with the same values,
    /// tied together in the same way. A stream is its dictionary and the SHA-256 of its bytes as stored.
    /// </summary>
    /// <param name="root">Where to start: the trailer for a whole file. The file identifier is not part of it once a file is opened.</param>
    /// <param name="info">The document information, whose two dates are left out; so are the dates in the XMP metadata.</param>
    private static string Written(PdfObject root, PdfDictionary? info)
    {
        var text = new StringBuilder();
        var numbers = new Dictionary<PdfRef, int>(ReferenceEqualityComparer.Instance);
        var waiting = new Queue<PdfRef>();

        void WriteDictionary(PdfDictionary dictionary)
        {
            text.Append("<<");
            foreach (var (key, value) in dictionary.Entries)
            {
                text.Append('/').Append(key).Append(' ');
                if (ReferenceEquals(dictionary, info) && key is "CreationDate" or "ModDate") text.Append("(a date)");
                else WriteValue(value);
                text.Append(' ');
            }
            text.Append(">>");
        }

        void WriteValue(PdfObject value)
        {
            switch (value)
            {
                case PdfRef reference:
                    if (!numbers.TryGetValue(reference, out int number))
                    {
                        numbers[reference] = number = numbers.Count + 1;
                        waiting.Enqueue(reference);
                    }
                    text.Append('@').Append(number);
                    break;
                case PdfStream stream:
                    WriteDictionary(stream.Dictionary);
                    if (stream.Dictionary.GetName("Type") == "Metadata")
                        text.Append(" stream ").Append(XmpDate.Replace(Encoding.UTF8.GetString(stream.RawData.Span), "<xmp:$1>a date</xmp:$1>"));
                    else
                        text.Append(" stream of ").Append(stream.RawData.Length).Append(" bytes, SHA-256 ").Append(Convert.ToHexString(SHA256.HashData(stream.RawData.Span)));
                    break;
                case PdfDictionary dictionary: WriteDictionary(dictionary); break;
                case PdfArray array:
                    text.Append('[');
                    foreach (var item in array.Items) { WriteValue(item); text.Append(' '); }
                    text.Append(']');
                    break;
                case PdfName name: text.Append('/').Append(name.Value); break;
                case PdfNumber n: text.Append(n.IsInteger ? n.AsLong.ToString(Plain) : n.Value.ToString("R", Plain)); break;
                case PdfString bytes: text.Append('<').Append(Convert.ToHexString(bytes.Bytes)).Append('>'); break;
                case PdfBool flag: text.Append(flag.Value ? "true" : "false"); break;
                default: text.Append("null"); break;
            }
        }

        text.Append("0: ");
        WriteValue(root);
        while (waiting.TryDequeue(out var next))
        {
            text.Append('\n').Append(numbers[next]).Append(": ");
            WriteValue(next.Value);
        }
        return text.ToString();
    }

    private static readonly Regex TextTokens = new(
        @"/(?<font>[^\s/<>\[\]()]+)\s+-?[\d.]+\s+Tf|<(?<glyphs>[0-9A-Fa-f]+)>|\((?<bytes>(?:\\.|[^\\()])*)\)|(?<![\w/])ET(?!\w)",
        RegexOptions.CultureInvariant | RegexOptions.Singleline);

    /// <summary>
    /// The text of a page, read the way a viewer reads it for copying: glyph numbers go through the character
    /// map of the font they were written in, and the bytes of a standard font are taken as they are, which is
    /// right for the ASCII text these documents write in standard fonts. This is not a general
    /// text extractor. It knows the two ways NuxPdf writes text and skips fonts of any other kind.
    /// </summary>
    private static string TextOf(PdfPage page)
    {
        // For each font of the page: its character map, or null for a font written one byte to a character.
        var fonts = new Dictionary<string, Dictionary<int, string>?>(StringComparer.Ordinal);
        if (page.Dictionary.GetDict("Resources")?.GetDict("Font") is { } resources)
            foreach (var (name, entry) in resources.Entries)
            {
                if (entry.Resolve() is not PdfDictionary font) continue;
                if (font.Get("ToUnicode") is PdfStream toUnicode)
                {
                    var map = new Dictionary<int, string>();
                    foreach (Match block in Regex.Matches(Encoding.ASCII.GetString(toUnicode.Decode()), "beginbfchar(.*?)endbfchar", RegexOptions.Singleline))
                        foreach (Match pair in Regex.Matches(block.Groups[1].Value, "<([0-9A-F]{4})> <((?:[0-9A-F]{4})+)>"))
                            map[Convert.ToInt32(pair.Groups[1].Value, 16)] = Encoding.BigEndianUnicode.GetString(Convert.FromHexString(pair.Groups[2].Value));
                    fonts[name] = map;
                }
                else if (font.GetName("Encoding") == "WinAnsiEncoding") fonts[name] = null;
            }

        var text = new StringBuilder();
        bool known = false;
        Dictionary<int, string>? glyphs = null;
        foreach (Match token in TextTokens.Matches(ContentOf(page)))
        {
            if (token.Groups["font"].Success) known = fonts.TryGetValue(token.Groups["font"].Value, out glyphs);
            else if (token.Groups["glyphs"].Success)
            {
                if (!known || glyphs is null) continue;
                string hex = token.Groups["glyphs"].Value;
                for (int i = 0; i + 4 <= hex.Length; i += 4)
                    text.Append(glyphs.TryGetValue(Convert.ToInt32(hex.Substring(i, 4), 16), out var characters) ? characters : "\uFFFD");
            }
            else if (token.Groups["bytes"].Success)
            {
                if (!known || glyphs is not null) continue;
                string bytes = token.Groups["bytes"].Value;
                for (int i = 0; i < bytes.Length; i++)
                {
                    if (bytes[i] != '\\') { text.Append(bytes[i]); continue; }
                    i++;
                    if (bytes[i] is >= '0' and <= '7') { text.Append((char)Convert.ToInt32(bytes.Substring(i, 3), 8)); i += 2; }
                    else text.Append(bytes[i]);
                }
            }
            else text.Append(' ');   // the end of a piece of text
        }
        return Regex.Replace(text.ToString(), @"\s+", " ").Trim();
    }

    /// <summary>Fails, naming the first part that differs, unless the two files hold the same.</summary>
    private static void Same(Snapshot alone, Snapshot together, string what)
    {
        Assert.True(alone.Pages.Length == together.Pages.Length, $"{what} has {together.Pages.Length} pages; made alone it has {alone.Pages.Length}.");
        for (int i = 0; i < alone.Pages.Length; i++) SameText(alone.Pages[i], together.Pages[i], $"the content of page {i + 1} of {what}");
        for (int i = 0; i < alone.Pages.Length; i++) SameText(alone.PageTexts[i], together.PageTexts[i], $"the text read back from page {i + 1} of {what}");
        Assert.True(alone.Fonts.Length == together.Fonts.Length, $"{what} has {together.Fonts.Length} fonts; made alone it has {alone.Fonts.Length}.");
        for (int i = 0; i < alone.Fonts.Length; i++) SameText(alone.Fonts[i], together.Fonts[i], $"font {i + 1} of {what}");
        SameText(alone.Everything, together.Everything, $"what the file holds, for {what}");
    }

    private static void SameText(string alone, string together, string what)
    {
        if (alone == together) return;
        int at = 0;
        while (at < alone.Length && at < together.Length && alone[at] == together[at]) at++;
        static string Around(string text, int at) => text.Substring(Math.Max(0, at - 80), Math.Min(text.Length, at + 120) - Math.Max(0, at - 80)).Replace('\n', ' ');
        Assert.Fail($"Made at the same time as others, {what} is not what it is when made alone. They part at character {at}.\n  alone:    ...{Around(alone, at)}...\n  together: ...{Around(together, at)}...");
    }

    /// <summary>
    /// Checks a statement against what was put into it, not against another file: this person's words are
    /// there, nobody else's are, and every page says which page it is and how many there are.
    /// </summary>
    private static void HoldsOnlyItsOwn(Snapshot statement, int person, string what)
    {
        string text = statement.Text;
        // The heading is in the document's font. A standard font has no Cyrillic or Greek letters, so only the start is looked for.
        Assert.True(text.Contains("Statement for " + Mark(person), StringComparison.Ordinal), $"{what} does not hold its own heading. Its text: {text[..Math.Min(300, text.Length)]}");
        Assert.True(text.Contains("Arimo: " + Word(person), StringComparison.Ordinal), $"{what} does not hold its own word in an embedded font. Its text: {text[..Math.Min(300, text.Length)]}");
        Assert.True(text.Contains(Mark(person) + "std", StringComparison.Ordinal), $"{what} does not hold its own footer.");
        for (int other = 0; other < Persons; other++)
            if (other != person) Assert.False(text.Contains(Mark(other), StringComparison.Ordinal), $"{what} holds text of person {other}.");
        for (int page = 0; page < statement.PageTexts.Length; page++)
            Assert.True(statement.PageTexts[page].Contains($"Page {page + 1} of {statement.PageTexts.Length}", StringComparison.Ordinal),
                $"Page {page + 1} of {what} does not say 'Page {page + 1} of {statement.PageTexts.Length}': {statement.PageTexts[page][..Math.Min(200, statement.PageTexts[page].Length)]}");
    }

    // A document made alone is the same every time, so each is made once for all the tests of a run.
    private static readonly ConcurrentDictionary<string, Lazy<Snapshot>> MadeAlone = new();

    /// <summary>The same document made alone: on the calling thread, from fonts and images loaded for it and used by nothing else.</summary>
    private static Snapshot Alone(string what, Func<Kit, byte[]> make) =>
        MadeAlone.GetOrAdd(what, _ => new Lazy<Snapshot>(() => Snapshot.Of(make(Kit.OfItsOwn())))).Value;

    private static Snapshot StatementAlone(int person) => Alone("statement " + person, kit => Saved(Statement(kit, person).Render(), person));

    // ---- the tests --------------------------------------------------------------------------

    [Fact]
    public static void StatementsMadeAtTheSameTimeAreTheStatementsMadeAlone()
    {
        for (int round = 0; round < 2; round++)
        {
            var shared = Kit.Shared();
            // Every thread makes three statements, and every person's statement is made by two threads. So
            // different documents and identical ones are in the making at the same time.
            var made = Together(Threads, thread => Enumerable.Range(0, 3).Select(turn =>
            {
                int person = (thread + turn * 8) % Persons;
                return (Person: person, File: Saved(Statement(shared, person).Render(), person));
            }).ToArray());

            var timesMade = new int[Persons];
            for (int thread = 0; thread < Threads; thread++)
                foreach (var (person, file) in made[thread])
                {
                    string what = $"the statement of person {person} from thread {thread}, round {round}";
                    var snapshot = Snapshot.Of(file);
                    Same(StatementAlone(person), snapshot, what);
                    HoldsOnlyItsOwn(snapshot, person, what);
                    timesMade[person]++;
                }
            Assert.All(timesMade, times => Assert.Equal(2, times));
        }
        // The persons really are different documents: otherwise the comparison above would prove little.
        Equal(Persons, Enumerable.Range(0, Persons).Select(person => StatementAlone(person).Everything).Distinct().Count(), "different statements");
        True(Enumerable.Range(0, Persons).Select(person => StatementAlone(person).Pages.Length).Distinct().Count() >= 3, "the statements differ in their number of pages");
        True(StatementAlone(4).Everything.StartsWith("protected, permits Print\n") && StatementAlone(0).Everything.StartsWith("not protected\n"), "some statements are protected and some are not");
    }

    [Fact]
    public static void TheSameStatementMadeByManyThreadsIsTheSameEveryTime()
    {
        var shared = Kit.Shared();
        // Four statements, each made eight times over: with the default font and protected, in a built-in font
        // without compressed objects, in a font from a file, and in a standard font.
        int[] persons = { 4, 5, 6, 7 };
        var made = Together(Threads, thread => Enumerable.Range(0, 2).Select(_ => Saved(Statement(shared, persons[thread % 4]).Render(), persons[thread % 4])).ToArray());
        for (int thread = 0; thread < Threads; thread++)
            foreach (byte[] file in made[thread])
            {
                int person = persons[thread % 4];
                var snapshot = Snapshot.Of(file);
                Same(StatementAlone(person), snapshot, $"the statement of person {person} from thread {thread}");
                HoldsOnlyItsOwn(snapshot, person, $"the statement of person {person} from thread {thread}");
            }
    }

    [Fact]
    public static void DrawingsMadeAtTheSameTimeAreTheDrawingsMadeAlone()
    {
        var shared = Kit.Shared();
        var made = Together(Threads, thread =>
        {
            // One thread in four loads the fonts and images itself, while the others are drawing with theirs.
            var kit = thread % 4 == 3 ? Kit.Shared() : shared;
            return Enumerable.Range(0, 3).Select(turn =>
            {
                int person = (thread + turn * 8) % Persons;
                return (Person: person, File: Saved(Badge(kit, person), person));
            }).ToArray();
        });
        for (int thread = 0; thread < Threads; thread++)
            foreach (var (person, file) in made[thread])
            {
                var snapshot = Snapshot.Of(file);
                Same(Alone("badge " + person, kit => Saved(Badge(kit, person), person)), snapshot, $"the badge of person {person} from thread {thread}");
                Assert.Contains("Badge " + Word(person), snapshot.Text);
                Assert.Contains("Without kerning: AVATAR " + Word(person), snapshot.Text);
                Assert.Contains("With kerning: AVATAR " + Word(person), snapshot.Text);
                // Counted in the file itself: the comparison above would not notice a font that both files embed once too often.
                Equal(BadgeFontPrograms, FontPrograms(file).Count, $"font programs in the badge of person {person} from thread {thread}");
                for (int other = 0; other < Persons; other++)
                    if (other != person) Assert.False(snapshot.Text.Contains(Mark(other), StringComparison.Ordinal), $"The badge of person {person} holds text of person {other}.");
            }
    }

    [Fact]
    public static void ThreadsThatAskForAFaceWithoutKerningAtTheSameTimeGetOneFace()
    {
        // Faces that nothing has asked yet, so the threads race to make the face without kerning of each. They
        // take the faces in the same order and wait for one another before each, so that they ask together.
        byte[] collection = File.ReadAllBytes(Asset("DejaVuSubset.ttc"));
        var loaded = Enumerable.Range(0, 400).Select(i => PdfFontFace.FromBytes(collection, i % 2)).ToArray();
        var waiting = new int[loaded.Length];
        var got = Together(Threads, thread =>
        {
            var mine = new PdfFontFace[loaded.Length];
            int wrongWayBack = -1;
            for (int i = 0; i < loaded.Length; i++)
            {
                Interlocked.Increment(ref waiting[i]);
                var spin = new SpinWait();
                while (Volatile.Read(ref waiting[i]) < Threads) spin.SpinOnce(sleep1Threshold: -1);
                mine[i] = loaded[i].WithKerning(false);
                // Half of the threads go straight back, while the others may still be asking. A thread that
                // finds a fault goes on to the end, because the others wait for it before every face.
                if (thread % 2 == 1 && wrongWayBack < 0 && !ReferenceEquals(mine[i].WithKerning(true), loaded[i])) wrongWayBack = i;
            }
            if (wrongWayBack >= 0) throw new Exception($"Face {wrongWayBack}: switching kerning on again did not give the face that was loaded.");
            return mine;
        });
        for (int i = 0; i < loaded.Length; i++)
        {
            var without = got[0][i];
            True(!without.Kerning && loaded[i].Kerning && !ReferenceEquals(without, loaded[i]), $"face {i}: the face without kerning is another object and the loaded one is unchanged");
            for (int thread = 1; thread < Threads; thread++)
                True(ReferenceEquals(without, got[thread][i]), $"Face {i}: thread {thread} got another face without kerning than thread 0.");
            True(ReferenceEquals(without, loaded[i].WithKerning(false)), $"face {i}: asking later gives the face the threads got");
            True(ReferenceEquals(loaded[i], without.WithKerning(true)), $"face {i}: the face without kerning gives the loaded face back");
        }

        // The fonts of the whole process: whoever asks, and whenever, gets the one face without kerning.
        var shared = Together(Threads, _ => (Arimo: PdfFontFamily.Arimo.Regular.WithKerning(false), Helvetica: PdfFontFace.Helvetica.WithKerning(false)));
        for (int thread = 0; thread < Threads; thread++)
            True(ReferenceEquals(shared[0].Arimo, shared[thread].Arimo) && ReferenceEquals(shared[0].Helvetica, shared[thread].Helvetica), $"thread {thread} got the built-in and standard faces without kerning that thread 0 got");
        True(ReferenceEquals(PdfFontFamily.Arimo.Regular, shared[0].Arimo.WithKerning(true)) && ReferenceEquals(PdfFontFace.Helvetica, shared[0].Helvetica.WithKerning(true)), "and they give the built-in and standard faces back");
    }

    [Fact]
    public static void MergingAtTheSameTimeGivesWhatMergingAloneGives()
    {
        var shared = Kit.Shared();
        // Each thread opens the shared template, makes two documents with the shared fonts and merges all three.
        var made = Together(Threads, thread => Enumerable.Range(0, 2).Select(turn =>
        {
            int person = (thread + turn * 8) % Persons;
            return (Person: person, File: Saved(Pack(shared, person), person));
        }).ToArray());
        for (int thread = 0; thread < Threads; thread++)
            foreach (var (person, file) in made[thread])
            {
                var snapshot = Snapshot.Of(file);
                Same(Alone("pack " + person, kit => Saved(Pack(kit, person), person)), snapshot, $"the merged file of person {person} from thread {thread}");
                Assert.Contains("PERSON " + person.ToString(Plain) + " ", snapshot.Text + " ");
                Assert.Contains("Copy " + Word(person), snapshot.Text);
            }
        True(shared.Template.AsSpan().SequenceEqual(File.ReadAllBytes(Asset("form.pdf"))), "the bytes every thread opened the template from are untouched");
    }

    /// <summary>Merges the documents into one file, on the calling thread.</summary>
    private static byte[] Merged(IEnumerable<PdfDocument> documents)
    {
        var merged = PdfDocument.Merge(documents.ToArray());
        merged.Info.Title = "All persons";
        return merged.ToArray();
    }

    [Fact]
    public static void DocumentsMadeAtTheSameTimeAndMergedAfterwardsAreWhatOneThreadMakes()
    {
        // The use this library was first asked for: one document for each person, made in parallel, then merged.
        // A document is handed from the thread that made it to the thread that merges. Half of them were never
        // saved, so merging is what finishes their fonts; the other half were saved and opened again.
        static PdfDocument OneFor(Kit kit, int person)
        {
            var statement = Statement(kit, person).Render();
            return person % 2 == 0 ? statement : PdfDocument.Open(statement.ToArray());
        }

        var shared = Kit.Shared();
        var documents = Together(Threads, person => OneFor(shared, person));
        var together = Snapshot.Of(Merged(documents));

        var alone = Alone("all statements merged", kit => Merged(Enumerable.Range(0, Threads).Select(person => OneFor(kit, person))));
        Same(alone, together, "the file merged from every person's statement");
        Equal(Enumerable.Range(0, Threads).Sum(person => StatementAlone(person).Pages.Length), together.Pages.Length, "pages of the merged file");
        // Each page still holds the text of the person it was made for, and of nobody else.
        int page = 0;
        for (int person = 0; person < Threads; person++)
            for (int n = 0; n < StatementAlone(person).Pages.Length; n++, page++)
            {
                Assert.Contains("Statement " + Mark(person), together.PageTexts[page]);
                for (int other = 0; other < Persons; other++)
                    if (other != person) Assert.False(together.PageTexts[page].Contains(Mark(other), StringComparison.Ordinal), $"Page {page + 1} of the merged file, made for person {person}, holds text of person {other}.");
            }
    }

    /// <summary>Every dictionary, array, stream, reference and string that can be reached from the document's trailer.</summary>
    private static HashSet<PdfObject> ObjectsOf(PdfDocument document)
    {
        var found = new HashSet<PdfObject>(ReferenceEqualityComparer.Instance);
        var waiting = new Stack<PdfObject>();
        waiting.Push(document.Trailer);
        while (waiting.TryPop(out var next))
        {
            // Names, numbers, true, false and null are left out: they have nothing that can be written. A string
            // has its bytes.
            if (next is not (PdfDictionary or PdfArray or PdfStream or PdfRef or PdfString) || !found.Add(next)) continue;
            switch (next)
            {
                case PdfRef reference: waiting.Push(reference.Value); break;
                case PdfStream stream: waiting.Push(stream.Dictionary); break;
                case PdfDictionary dictionary: foreach (var value in dictionary.Entries.Values) waiting.Push(value); break;
                case PdfArray array: foreach (var item in array.Items) waiting.Push(item); break;
            }
        }
        return found;
    }

    [Fact]
    public static void DocumentsMadeFromTheSameFontsAndImagesHaveNoObjectInCommon()
    {
        // Whoever holds a document can change its low-level objects, and saving writes to them: the length of a
        // stream, for one, which is another number in a protected file. So no two documents may hold the same
        // dictionary, array, stream, reference or string, whatever they were made from, and a merged file none
        // of the files it was merged from. This does not depend on timing: it fails every time for an object
        // that two documents share.
        var shared = Kit.Shared();
        var made = Together(Threads, thread =>
        {
            int person = thread % 4;   // each person's documents are made by four threads, so identical ones are among them
            var statement = Statement(shared, person).Render();
            var badge = Badge(shared, person);
            var form = Form(shared, person);
            var merged = PdfDocument.Merge(statement, badge, form);
            var all = new (string Name, PdfDocument Document)[] { ("statement", statement), ("badge", badge), ("form", form), ("merged file", merged) };
            // Saving finishes the fonts. Some threads protect what they save, some do not.
            foreach (var (_, document) in all) Saved(document, thread);
            return all;
        });

        var holder = new Dictionary<PdfObject, string>(ReferenceEqualityComparer.Instance);
        for (int thread = 0; thread < Threads; thread++)
            foreach (var (name, document) in made[thread])
            {
                string what = $"the {name} of thread {thread}";
                var objects = ObjectsOf(document);
                True(objects.Count > 20, what + " has objects to look at");
                foreach (var one in objects)
                    if (!holder.TryAdd(one, what))
                    {
                        string written = Written(one is PdfRef reference ? reference.Value : one, null);
                        Assert.Fail($"{what} and {holder[one]} hold the same {one.GetType().Name}: {written[..Math.Min(300, written.Length)]}");
                    }
            }
    }

    [Fact]
    public static void RenderingIsSafeAcrossThreads()
    {
        var shared = Kit.Shared();

        // One Document that is finished and no longer changed may be rendered and exported by many threads at once.
        const int person = 8;
        var statement = Statement(shared, person);
        var made = Together(Threads, _ => (Pdf: Saved(statement.Render(), person), Rtf: statement.ToRtf()));
        string rtfAlone = statement.ToRtf();
        for (int thread = 0; thread < Threads; thread++)
        {
            Same(StatementAlone(person), Snapshot.Of(made[thread].Pdf), $"the one statement rendered by thread {thread}");
            SameText(rtfAlone, made[thread].Rtf, $"the RTF export by thread {thread}");
        }
        Assert.Contains(RtfWriter.Escape(Word(person)), rtfAlone);

        // Existing PDFs: share the bytes, open a document for each request.
        var filled = Together(Threads, thread => Saved(Form(shared, thread), thread));
        for (int thread = 0; thread < Threads; thread++)
        {
            int who = thread;
            Same(Alone("form " + who, kit => Saved(Form(kit, who), who)), Snapshot.Of(filled[thread]), $"the form filled in by thread {thread}");
            if (who % 2 == 1) Equal("Person " + who, PdfDocument.Open(filled[thread], OwnerPassword).Form["name"].Value);   // the others were flattened
        }
        True(shared.Template.AsSpan().SequenceEqual(File.ReadAllBytes(Asset("form.pdf"))), "the bytes every thread opened the template from are untouched");
    }

    [Fact]
    public static void ThreadsWithDifferentCulturesMakeTheSameFile()
    {
        // A web application often gives each request the culture of its visitor. Among these are cultures with
        // a decimal comma, with a minus sign that is not the ASCII hyphen, with digits of their own, and Turkish
        // with its two letters i.
        string[] cultures = { "", "en-US", "de-DE", "fr-FR", "sv-SE", "nb-NO", "tr-TR", "ar-SA", "fa-IR", "hi-IN", "th-TH", "ja-JP", "ru-RU", "pl-PL", "he-IL", "fi-FI" };
        var shared = Kit.Shared();
        var made = Together(cultures.Length, thread =>
        {
            CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(cultures[thread]);
            int person = 9 + thread % 4;
            var statement = Statement(shared, person);
            return (Person: person, Statement: Saved(statement.Render(), person), Badge: Saved(Badge(shared, person), person), Rtf: statement.ToRtf());
        });
        for (int thread = 0; thread < cultures.Length; thread++)
        {
            var (person, statement, badge, rtf) = made[thread];
            string culture = cultures[thread].Length == 0 ? "the invariant culture" : cultures[thread];
            Same(StatementAlone(person), Snapshot.Of(statement), $"the statement of person {person} made under {culture}");
            Same(Alone("badge " + person, kit => Saved(Badge(kit, person), person)), Snapshot.Of(badge), $"the badge of person {person} made under {culture}");
            SameText(Statement(shared, person).ToRtf(), rtf, $"the RTF export of person {person} made under {culture}");
        }
    }

    [Fact]
    public static void AnIndependentReaderFindsEachPersonsOwnTextInFilesMadeAtTheSameTime()
    {
        var shared = Kit.Shared();
        var made = Together(8, person => Saved(Statement(shared, person).Render(), person));
        // One statement in a built-in font and one in a font from a file. Neither is protected.
        foreach (int person in new[] { 1, 2 })
        {
            string text = IndependentReader.TextOf(made[person]);
            Assert.Contains("Statement for " + Word(person), text);
            Assert.Contains("DejaVu: " + Word(person), text);
            Assert.Contains(Mark(person) + "std", text);
            for (int other = 0; other < 8; other++)
                if (other != person) Assert.DoesNotContain(Mark(other), text);
            Assert.Equal(IndependentReader.TextOf(Saved(Statement(Kit.OfItsOwn(), person).Render(), person)), text);
        }
    }

    [Fact]
    public static void WhatThreadsMayShareHasNothingACallerCanSet()
    {
        // The guide (how-nuxpdf-works.md, Threads) names these as safe to share between threads because they do not change once they are made.
        Type[] shared =
        {
            typeof(PdfFontFace), typeof(StandardFontFace), typeof(TrueTypeFontFace), typeof(PdfFontFamily), typeof(PdfFont), typeof(PdfImage),
            typeof(PdfColor), typeof(PdfPen), typeof(PdfRect), typeof(PageSize), typeof(Margins), typeof(TabStop),
        };
        foreach (var type in shared)
            Assert.True(WritableMembers(type).Count == 0, $"{type.Name} can be changed after it is made, through {string.Join(", ", WritableMembers(type))}.");
        // And these are for one thread at a time; the check above is not empty.
        Assert.NotEmpty(WritableMembers(typeof(Document)));
        Assert.NotEmpty(WritableMembers(typeof(TextStyle)));
    }
}
