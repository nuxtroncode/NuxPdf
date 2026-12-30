using System.Buffers.Binary;
using System.Text;
using NuxPdf;
using NuxPdf.Fonts;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>
/// Accents and tone marks stand where the font wants them, or over and under their letter where it says nothing (NUXPDF-279): in Latin, Greek and Cyrillic letters that Unicode has no one
/// character for, in Thai and in Lao. The tests have no Thai font: <see cref="Thai"/> is a font with Lao whose letters are given the numbers of the Thai ones, which lie in the same order, with a table GPOS made for the tests.
/// </summary>
public static class LettersWithMarksTests
{
    private static readonly PdfFontFace DejaVu = PdfFontFace.FromFile(Asset("DejaVuSans.ttf"));
    internal static readonly PdfFontFace Thai = PdfFontFace.FromBytes(ThaiFromLao());

    private static PdfFontFace Face(string name) => name switch
    {
        "Arimo" => PdfFontFamily.Arimo.Regular, "Tinos" => PdfFontFamily.Tinos.Regular, "Cousine" => PdfFontFamily.Cousine.Regular, "Thai" => Thai, _ => DejaVu,
    };

    private static byte[] ThaiFromLao()
    {
        byte[] font = File.ReadAllBytes(Asset("DejaVuSans.ttf"));
        Span<byte> d = font;
        int cmap = Table(font, "cmap").Offset;
        for (int i = 0; i < Read(font, cmap + 2); i++)
        {
            int map = cmap + (int)BinaryPrimitives.ReadUInt32BigEndian(d[(cmap + 8 + 8 * i)..]);
            if (font[map + 1] == 12)
                for (int k = 0, at = map + 16; k < BinaryPrimitives.ReadInt32BigEndian(d[(map + 12)..]); k++, at += 12)
                    for (int part = 0; part < 8; part += 4)
                        if (BinaryPrimitives.ReadUInt32BigEndian(d[(at + part)..]) is >= 0xE80 and <= 0xEFF and var code) BinaryPrimitives.WriteUInt32BigEndian(d[(at + part)..], code - 0x80);
            if (font[map + 1] != 4 || font[map] != 0) continue;
            int twice = Read(font, map + 6);
            for (int k = 0; k < twice; k += 2)
            {
                int end = map + 14 + k, start = end + twice + 2, delta = start + twice;
                if (Read(font, start) is not (>= 0xE80 and <= 0xEFF)) continue;
                Write(font, end, Read(font, end) - 0x80);
                Write(font, start, Read(font, start) - 0x80);
                if (Read(font, delta + twice) == 0) Write(font, delta, Read(font, delta) + 0x80 & 0xFFFF);
            }
        }
        // The font's own table has no place for a tone mark over a vowel. This one has: "mark" with lookup 0, by which every mark stands with its (0, 1200) at (1000, 1200) of the letter, or
        // with (0, 0) at (1000, -100) beneath it, and "mkmk" with lookup 1, by which a tone mark stands with its (0, 1200) at (0, 2000) of what is above the letter already.
        var its = (TrueTypeFontFace)PdfFontFace.FromBytes(font);
        int[] Glyphs(params int[] characters) => [.. characters.Select(its.GlyphFor).Order()];
        int[] low = Glyphs(0xE38, 0xE39), over = Glyphs(0xE31, 0xE34, 0xE35, 0xE36, 0xE37, 0xE4D), tones = Glyphs(0xE48, 0xE49), letters = Glyphs(0xE01, 0xE02, 0xE17, 0xE19, 0xE1B);
        int[] marks = [.. low.Concat(over).Concat(tones).Order()];
        var d2 = new List<byte>();
        void Add(params ReadOnlySpan<int> values) { foreach (int value in values) { d2.Add((byte)(value >> 8)); d2.Add((byte)value); } }
        void List(int[] glyphs) { Add(1, glyphs.Length); Add(glyphs); }
        Add(1, 0, 10, 32, 58);                                  // where the scripts, the features and the lookups are
        Add(1, 0x7468, 0x6169, 8, 4, 0, 0, 0xFFFF, 2, 0, 1);    // "thai" with both features
        Add(2, 0x6D61, 0x726B, 14, 0x6D6B, 0x6D6B, 20, 0, 1, 0, 0, 1, 1);
        Lookups();
        return With(font, "GPOS", [.. d2]);

        void Lookups()
        {
            int first = 2 + 4, size = 8 + 12 + (4 + 2 * marks.Length) + (4 + 2 * letters.Length) + (2 + 4 * marks.Length) + 12 + (2 + 4 * letters.Length) + 12;
            Add(2, first, first + size);
            Attach(4, marks, letters, 2, glyph => low.Contains(glyph) ? 1 : 0, [(0, 1200), (0, 0)], [(1000, 1200), (1000, -100)]);
            Attach(6, tones, over, 1, _ => 0, [(0, 1200)], [(0, 2000)]);
        }
        void Attach(int type, int[] own, int[] others, int classes, Func<int, int> classOf, (int X, int Y)[] mine, (int X, int Y)[] theirs)
        {
            int cover = 12 + 4 + 2 * own.Length, table = cover + 4 + 2 * others.Length, anchors = 2 + 4 * own.Length, at = table + anchors + 6 * classes;
            Add(type, 0, 1, 8, 1, 12, cover, classes, table, at);
            List(own);
            List(others);
            Add(own.Length);
            foreach (int glyph in own) Add(classOf(glyph), anchors + 6 * classOf(glyph));
            foreach (var (x, y) in mine) Add(1, x, y);
            Add(others.Length);
            foreach (int _ in others) for (int i = 0; i < classes; i++) Add(2 + 2 * classes * others.Length + 6 * i);
            foreach (var (x, y) in theirs) Add(1, x, y);
        }
    }

    /// <summary>The font with another table of that name.</summary>
    private static byte[] With(byte[] font, string tag, byte[] table)
    {
        byte[] with = [.. font, .. table];
        int entry = Table(with, tag).Entry;
        BinaryPrimitives.WriteInt32BigEndian(with.AsSpan(entry + 8), font.Length);
        BinaryPrimitives.WriteInt32BigEndian(with.AsSpan(entry + 12), table.Length);
        return with;
    }

    private static int Read(byte[] d, int at) => BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(at));
    private static void Write(byte[] d, int at, int value) => BinaryPrimitives.WriteUInt16BigEndian(d.AsSpan(at), (ushort)value);

    private static (int Entry, int Offset, int Length) Table(byte[] font, string tag)
    {
        int entry = 12;
        while (Encoding.ASCII.GetString(font, entry, 4) != tag) entry += 16;
        return (entry, BinaryPrimitives.ReadInt32BigEndian(font.AsSpan(entry + 8)), BinaryPrimitives.ReadInt32BigEndian(font.AsSpan(entry + 12)));
    }

    /// <summary>What each glyph of a letter with marks covers, in thousandths of the font size.</summary>
    private static List<(string Text, double Left, double Bottom, double Right, double Top)> Boxes(PdfFontFace face, string text)
    {
        var made = face.WithMarks(text) ?? throw new InvalidDataException($"{face.Name}: nothing is said of the letter.");
        True(made.AllPlaced, "every mark has its place");
        var its = (TrueTypeFontFace)face;
        return [.. made.Glyphs.Select(glyph =>
        {
            var (left, bottom, right, top) = its.BoxOf(glyph.Number)!.Value;
            const double unit = 1000.0 / 2048;     // all of these fonts have so many units
            return (glyph.Text, glyph.X * 1000 + left * unit, glyph.Y * 1000 + bottom * unit, glyph.X * 1000 + right * unit, glyph.Y * 1000 + top * unit);
        })];
    }

    private static (PdfDocument Doc, PageContent Page) Drawn(PdfFontFace face, string text, double size = 100)
    {
        var doc = new PdfDocument();
        doc.AddPage(PageSize.A4).Graphics.DrawString(text, new PdfFont(face, size), PdfColor.Black, 20, 300);
        return (doc, PageContent.OfAll(TestOutput.Record(doc.ToArray()))[0]);
    }

    // ---- where they stand -------------------------------------------------------------------------

    /// <summary>Two marks above one letter stand over one another, and none lies on the letter or beside it.</summary>
    [Theory]
    [InlineData("Thai", "\u0E01\u0E34\u0E48")]      // a vowel and a tone mark
    [InlineData("Thai", "\u0E01\u0E35\u0E49")]
    [InlineData("Thai", "\u0E17\u0E37\u0E48")]
    [InlineData("DejaVu", "x\u0302\u0301")]       // a font with places on the letter alone, where both would lie on one spot
    [InlineData("Lao", "\u0E81\u0EB4\u0EC8")]
    [InlineData("Lao", "\u0E99\u0EB1\u0EC9")]
    [InlineData("Arimo", "\u025B\u0302\u0301")]
    [InlineData("Tinos", "m\u0302\u0301")]
    [InlineData("Cousine", "x\u0302\u0301")]
    [InlineData("Arimo", "\u03C9\u0304\u0301")]     // Greek
    [InlineData("Arimo", "\u0443\u0304\u0301")]     // Cyrillic
    public static void TwoMarksStandOverOneAnother(string name, string text)
    {
        var boxes = Boxes(Face(name), text);
        Equal(3, boxes.Count, "glyphs:");
        for (int i = 1; i < 3; i++)
        {
            True(boxes[i].Bottom >= boxes[i - 1].Top - 12, $"mark {i} is above what is before it: {boxes[i]} and {boxes[i - 1]}");
            double middle = (boxes[i].Left + boxes[i].Right) / 2;
            True(middle > boxes[0].Left - 20 && middle < boxes[0].Right + 60, $"mark {i} is over the letter: {boxes[i]} and {boxes[0]}");
        }
    }

    /// <summary>The places are the ones the table gives, to the unit.</summary>
    [Fact]
    public static void AMarkStandsWhereTheTableSays()
    {
        (int X, int Y)[] At(string text) => [.. Thai.WithMarks(text)!.Glyphs.Select(glyph => ((int)Math.Round(glyph.X * 2048), (int)Math.Round(glyph.Y * 2048)))];
        Assert.Equal([(0, 0), (1000, 0)], At("\u0E01\u0E34"));
        Assert.Equal([(0, 0), (1000, 0), (1000, 800)], At("\u0E01\u0E34\u0E48"));
        Assert.Equal([(0, 0), (1000, -100), (1000, 0)], At("\u0E01\u0E38\u0E48"));
        int wide = (int)Math.Round(Thai.GetAdvance('\u0E19') * 2048);
        Assert.Equal([(0, 0), (1000, 0), (1000, 800), (wide, 0)], At("\u0E19\u0E49\u0E33"));
    }

    /// <summary>One above and one below: each goes to its side, in whatever order the text has them.</summary>
    [Theory]
    [InlineData("Arimo", "m\u0323\u0301", 1)]
    [InlineData("Arimo", "m\u0301\u0323", 2)]
    [InlineData("Tinos", "j\u0323\u0301", 1)]
    [InlineData("Cousine", "n\u0329\u0301", 1)]
    [InlineData("DejaVu", "\u0254\u0323\u0301", 1)]
    [InlineData("Thai", "\u0E01\u0E38\u0E49", 1)]
    public static void AMarkBelowIsBelow(string name, string text, int below)
    {
        var boxes = Boxes(Face(name), text);
        True(boxes[below].Top <= boxes[0].Bottom + 12, $"{boxes[below]} is under {boxes[0]}");
        True(boxes[3 - below].Bottom >= boxes[0].Top - 12, $"{boxes[3 - below]} is over {boxes[0]}");
    }

    /// <summary>The dot of an i goes where an accent stands: in Latin letters and in the Cyrillic ones that look the same.</summary>
    [Theory]
    [InlineData("Arimo", "i\u0304\u0301")]
    [InlineData("Tinos", "j\u0301")]
    [InlineData("Arimo", "\u0456\u0301")]
    [InlineData("DejaVu", "j\u0303")]
    public static void ADotGoesWhereAnAccentStands(string name, string text)
    {
        var made = Face(name).WithMarks(text)!;
        True(made.Glyphs[0].Number == ((TrueTypeFontFace)Face(name)).GlyphFor(text[0] == 'j' ? 0x237 : 0x131), "the letter without its dot");
        // Under the letter an accent leaves the dot.
        Assert.Equal(((TrueTypeFontFace)Face(name)).GlyphFor('j'), Face(name).WithMarks("j\u0323")!.Glyphs[0].Number);
    }

    /// <summary>U+0E33 is a ring above the letter and a vowel after it. The ring goes between the letter and a tone mark, which the text has before it.</summary>
    [Theory]
    [InlineData("Thai", "\u0E19\u0E49\u0E33", "\u0E4D")]
    [InlineData("Lao", "\u0E99\u0EC9\u0EB3", "\u0ECD")]
    public static void TheRingOfAVowelGoesUnderTheToneMark(string name, string text, string ring)
    {
        var boxes = Boxes(Face(name), text);
        int at = boxes.FindIndex(box => box.Text == ring), tone = boxes.FindIndex(box => box.Text == text[1..2]);
        True(at > 0 && tone > 0, "both are there");
        True(boxes[tone].Bottom >= boxes[at].Top - 12, $"the tone mark {boxes[tone]} is over the ring {boxes[at]}");
        True(boxes[^1].Left > boxes[0].Left + 300, "the vowel stands after the letter");
        // Without a tone mark the font's one glyph is right, and the text is drawn as ever.
        Assert.Null(Face(name).WithMarks(text[..1] + text[2..]));
    }

    /// <summary>U+0E33 keeps its one glyph on most letters, and is taken apart on a tall one, so that its ring goes where the font wants it.</summary>
    [Fact]
    public static void OnATallLetterTheRingHasItsOwnPlace()
    {
        Assert.Null(Thai.WithMarks("\u0E19\u0E33"));
        Equal(3, Thai.WithMarks("\u0E1B\u0E33")!.Glyphs.Count, "glyphs:");
    }

    /// <summary>The vowel typed several times, as people do to stress a word: each has its ring, which goes under the tone marks right before it and not under those of the vowel before.</summary>
    [Theory]
    [InlineData("Thai", "\u0E19\u0E49\u0E33\u0E33\u0E33", "\u0E19\u0E4D\u0E49\u0E32\u0E4D\u0E32\u0E4D\u0E32")]
    [InlineData("Thai", "\u0E17\u0E33\u0E33\u0E33\u0E33", null)]
    [InlineData("Thai", "\u0E1B\u0E33\u0E33\u0E33", "\u0E1B\u0E4D\u0E32\u0E4D\u0E32\u0E4D\u0E32")]
    [InlineData("Thai", "\u0E19\u0E49\u0E33\u0E49\u0E33\u0E48\u0E33", "\u0E19\u0E4D\u0E49\u0E32\u0E4D\u0E49\u0E32\u0E4D\u0E48\u0E32")]
    [InlineData("Lao", "\u0E99\u0EC9\u0EB3\u0EB3\u0EB3", "\u0E99\u0ECD\u0EC9\u0EB2\u0ECD\u0EB2\u0ECD\u0EB2")]
    [InlineData("Lao", "\u0E9B\u0EB3\u0EB3\u0EB3\u0EB3", null)]
    public static void AVowelWithARingCanFollowItself(string name, string text, string? drawn)
    {
        var face = Face(name);
        face.CanDisplay(text);
        if (drawn is not null) Equal(drawn, string.Concat(face.WithMarks(text)!.Glyphs.Select(glyph => glyph.Text)), "the glyphs:");
        Drawn(face, text);
        var doc = new Document { Font = new PdfFontFamily(face) };
        doc.AddSection().AddParagraph(text);
        TestOutput.Record(doc.ToArray());
        // The font says where the marks stand.
        Assert.DoesNotContain(doc.Warnings, one => one.Kind == LayoutWarningKind.ScriptNotSupported);
    }

    /// <summary>Programs that take out the text go by where a glyph ends: the last one of a letter with marks ends where the letter does.</summary>
    [Fact]
    public static void ALetterWithMarksEndsWhereTheLetterDoes()
    {
        var page = Drawn(PdfFontFamily.Arimo.Regular, "x\u0302\u0301y").Page;
        double end = page.Texts.Last(run => run.ActualText is not null).Right;
        True(Math.Abs(20 + 100 * PdfFontFamily.Arimo.Regular.GetAdvance('x') - end) < 0.1, $"it ends at {end}");
    }

    [Fact]
    public static void InYiddishThePointOfTwoYodsStandsBeneathThem()
    {
        var (doc, page) = Drawn(PdfFontFamily.Arimo.Regular, "\u05F2\u05B7 \u05D0\u05B8 \u05D5\u05BC \u05E4\u05BF");
        Assert.Empty(doc.Warnings);
        Assert.Contains("\uFB1F", string.Concat(page.Texts.Select(text => text.Value)));
    }

    // ---- what is said and copied ------------------------------------------------------------------

    [Theory]
    [InlineData("Thai", "\u0E17\u0E35\u0E48\u0E19\u0E35\u0E48 \u0E19\u0E49\u0E33 \u0E1B\u0E39\u0E48")]
    [InlineData("Arimo", "\u1ECD\u0300 \u025B\u0301 \u0105\u0301 m\u0300 x\u0302 \u0430\u0301 \u03B5\u0304")]
    [InlineData("Cousine", "\u1ECD\u0300 \u025B\u0301 \u0105\u0301 m\u0300 x\u0302 \u0430\u0301 \u03B5\u0304")]
    public static void SuchATextHasNoWarningAndIsTakenOutAsItWasWritten(string name, string text)
    {
        var face = Face(name);
        True(face.CanDisplay(text), "CanDisplay");
        var (doc, page) = Drawn(face, text);
        Assert.Empty(doc.Warnings);
        // What stands for the whole of a letter is said once, at the first of its glyphs.
        string? said = null;
        var read = new StringBuilder();
        foreach (var run in page.Texts)
        {
            if (run.ActualText is null) read.Append(run.Value);
            else if (run.ActualText != said) read.Append(run.ActualText);
            said = run.ActualText;
        }
        Equal(face.Joined(text), read.ToString(), "the text:");
        // A letter is as wide as it is without its marks.
        Near(new PdfFont(face, 100).MeasureWidth(string.Concat(face.Joined(text).Where(c => !LetterWithMarks.Takes(c) || c == '\u0E33'))), new PdfFont(face, 100).MeasureWidth(text), "the width:");

        var layout = new Document { Font = new PdfFontFamily(face), FontSize = 14 };
        layout.AddSection().AddParagraph(text);
        layout.Render();
        Assert.Empty(layout.Warnings);
    }

    private const string Latin = "x\u0301y \u0254\u0303 \u0119\u0301 i\u0307\u0300 M\u0304 q\u0303 \u1EB9\u0300 j\u0301 Avx\u0301A m\u0303, \u0430\u0301 \u03B5\u0304";
    private const string OfThai = "\u0E1B\u0E49\u0E33 \u0E19\u0E49\u0E33 \u0E1B\u0E33 \u0E17\u0E35\u0E48 \u0E1B\u0E39\u0E48\u0E19 \u0E19\u0E33 \u0E1B\u0E48\u0E33";

    /// <summary>NuxPdf reads such a text from its own pages as it was written, and finds each word of it where it stands: also slanted, turned, with letters set apart, in Hebrew text and in a paragraph.</summary>
    [Theory]
    [InlineData("DejaVu", Latin)]
    [InlineData("Arimo", Latin)]
    [InlineData("Tinos", Latin)]
    [InlineData("Cousine", Latin)]
    [InlineData("Thai", OfThai)]
    public static void SuchATextIsReadBackAsItWasWritten(string name, string text)
    {
        var face = Face(name);
        PdfFont font = new(face, 12), slanted = name is "Arimo" or "Tinos" ? new((name == "Arimo" ? PdfFontFamily.Arimo : PdfFontFamily.Tinos).BoldItalic!, 12) : font;
        void Is(string how, PdfPage page, string expected)
        {
            var read = page.ReadText();
            Equal(expected.Normalize(), read.Text, $"{name}, {how}:");
            foreach (string word in expected.Split(' '))
            {
                var found = read.Find(word);
                True(found.Count > 0, $"{name}, {how}: {word} is found");
                True(found.All(one => one.Areas.Count == 1), $"{name}, {how}: {word} is in one place");
            }
        }
        void Draws(string how, string expected, Action<PdfGraphics> draw)
        {
            var pdf = new PdfDocument();
            draw(pdf.AddPage(PageSize.A4).Graphics);
            Is(how, PdfDocument.Open(TestOutput.Record(pdf.ToArray())).Pages[0], expected);
        }
        Draws("drawn", text, g => g.DrawString(text, font, PdfColor.Black, 50, 100));
        Draws("slanted", text, g => g.DrawString(text, slanted, PdfColor.Black, 50, 100));
        Draws("large", text, g => g.DrawString(text, new PdfFont(face, 30), PdfColor.Black, 20, 100));
        Draws("apart", text, g => g.DrawString(text, new PdfFont(face, 12) { LetterSpacing = 3 }, PdfColor.Black, 50, 100));
        Draws("a little apart", text, g => g.DrawString(text, new PdfFont(face, 12) { LetterSpacing = 0.4 }, PdfColor.Black, 50, 100));
        foreach (int degrees in new[] { 90, 180, 270, 30 })
            Draws($"turned by {degrees}", text, g => { g.Rotate(degrees, 300, 400); g.DrawString(text, font, PdfColor.Black, 200, 400); });
        if (name == "DejaVu") Draws("beside Hebrew", "\u05E9\u05DC\u05D5\u05DD x\u0301y q\u0303 \u05E2\u05D5\u05DC\u05DD", g => g.DrawString("\u05E9\u05DC\u05D5\u05DD x\u0301y q\u0303 \u05E2\u05D5\u05DC\u05DD", font, PdfColor.Black, 50, 100));
        foreach (bool tagged in new[] { true, false })
        {
            var doc = new Document { Font = new PdfFontFamily(face), Tagged = tagged };
            doc.AddSection().AddParagraph(text);
            Is($"a paragraph, tags {tagged}", PdfDocument.Open(TestOutput.Record(doc.ToArray())).Pages[0], text);
        }
    }

    /// <summary>What is drawn after letters that are set far apart and have marks comes after them, not among them.</summary>
    [Theory]
    [InlineData("Arimo", 12)]
    [InlineData("Arimo", 30)]
    [InlineData("DejaVu", 12)]
    [InlineData("DejaVu", 30)]
    public static void WhatFollowsLettersSetFarApartIsReadAfterThem(string name, double spacing)
    {
        const string apart = "\u1ECC\u0300r\u1ECD\u0300 \u1EB9\u0300k\u1ECD\u0301 ni e\u0328\u0301\u0323 \u1ECDm\u1ECD", then = " then more words follow here";
        foreach (string text in new[] { apart, "i\u0323\u0301xyz" })
        {
            var doc = new Document { Font = new PdfFontFamily(Face(name)) };
            var section = doc.AddSection();
            var paragraph = section.AddParagraph();
            paragraph.AddText(text).TextStyle = new TextStyle { LetterSpacing = spacing };
            paragraph.AddText(then);
            section.AddParagraph("Second paragraph.");
            string read = PdfDocument.Open(TestOutput.Record(doc.ToArray())).Pages[0].ReadText().Text;
            // Letters more than their height apart are words of their own, with marks or without.
            Equal((text + then + "Second paragraph.").Normalize().Replace(" ", ""), string.Concat(read.Where(c => !char.IsWhiteSpace(c))), $"{name}, {spacing}, {text}:");
        }
    }

    /// <summary>What follows a letter with marks stands where it would without them, also where the line is stretched or its letters are moved apart.</summary>
    [Fact]
    public static void WhatFollowsStaysWhereItIs()
    {
        foreach (string name in new[] { "Arimo", "Tinos", "Thai" })
        {
            string with = name == "Thai" ? "\u0E01\u0E34\u0E48\u0E02" : "x\u0302\u0301y", without = name == "Thai" ? "\u0E01\u0E02" : "xy";
            foreach (double spacing in new[] { 0.0, 3 })
            {
                double At(string text)
                {
                    var doc = new PdfDocument();
                    doc.AddPage(PageSize.A4).Graphics.DrawString(text, new PdfFont(Face(name), 100) { LetterSpacing = spacing }, PdfColor.Black, 20, 300);
                    return PageContent.OfAll(doc.ToArray())[0].Texts.Last(run => run.Value.Contains(text[^1])).Starts[^1];
                }
                if (spacing == 0) True(Math.Abs(At(without) - At(with)) < 0.2, $"{name}: {At(with)} and {At(without)}");
                else True(At(with) >= At(without) - 0.2, $"{name}, apart: {At(with)} and {At(without)}");
            }
        }
        var layout = new Document { Font = PdfFontFamily.Arimo, FontSize = 12 };
        var section = layout.AddSection();
        section.AddParagraph(string.Join(' ', Enumerable.Repeat("\u1ECD\u0300n\u00E0 k\u1ECD\u0301", 60))).Alignment = TextAlignment.Justify;
        var page = PageContent.OfAll(layout.ToArray())[0];
        foreach (var line in page.Texts.GroupBy(run => run.Y).SkipLast(1))
            Near(page.Width - section.PageSetup.Margins.Right, line.Where(run => run.Value.Trim().Length > 0).Max(run => run.ShownRight), "the right end:");
    }

    [Fact]
    public static void ATextWithoutSuchMarksIsWrittenAsEver()
    {
        foreach (string name in new[] { "Arimo", "Cousine", "DejaVu", "Thai" })
        {
            string content = ContentOf(new PdfDocument { }.AddPage(PageSize.A4) is var page && Draw(page, Face(name), name == "Thai" ? "\u0E01\u0E32\u0E23" : "R\u00E9sum\u00E9 AVe\u0301") ? page : throw new InvalidOperationException());
            Assert.DoesNotContain("Ts", content);
            Assert.DoesNotContain("ActualText", content);
        }
        static bool Draw(PdfPage page, PdfFontFace face, string text) { page.Graphics.DrawString(text, new PdfFont(face, 12), PdfColor.Black, 20, 50); return true; }
    }

    /// <summary>What the marks of a script that is not put together would need more than a place still has its warning, and so has a mark that the font lacks.</summary>
    [Fact]
    public static void WhatIsNotRightIsStillSaid()
    {
        Assert.NotEmpty(Drawn(PdfFontFamily.Arimo.Regular, "\u0E01\u0E34\u0E48").Doc.Warnings);
        Assert.Null(DejaVu.WithMarks("\u0628\u0651"));      // Arabic
        True(!PdfFontFace.Helvetica.CanDisplay("x\u0302"), "a font without the mark");
    }

    /// <summary>A line of Thai can end between any two letters, but not between a letter and what stands on it: U+0E33 has a ring that does.</summary>
    [Fact]
    public static void NoLineBeginsWithAMark()
    {
        const string Text = "\u0E19\u0E49\u0E33\u0E17\u0E35\u0E48\u0E1B\u0E49\u0E33\u0E01\u0E33\u0E02\u0E38\u0E49\u0E19\u0E33\u0E17\u0E37\u0E49";
        for (double width = 10; width < 80; width += 2.5)
        {
            var doc = new Document { Font = new PdfFontFamily(Thai), FontSize = 12 };
            var section = doc.AddSection();
            section.PageSetup = new PageSetup { Size = new PageSize(width + 10, 1000), Margins = new Margins(5) };
            section.AddParagraph(Text);
            foreach (var line in PageContent.OfAll(doc.ToArray())[0].Texts.GroupBy(run => run.Y))
                True(!LetterWithMarks.Takes((line.First().ActualText ?? line.First().Value)[0]), $"{width}: a line begins with U+{(int)line.First().Value[0]:X4}");
        }
    }

    // ---- damaged fonts ----------------------------------------------------------------------------

    [Fact]
    public static void ADamagedFontDrawsItsText()
    {
        byte[] font = File.ReadAllBytes(Asset("DejaVuSans.ttf"));
        var random = new Random(279);
        string[] texts = ["\u0E81\u0EB4\u0EC8", "\u0E99\u0EC9\u0EB3", "e\u0302\u0301", "i\u0323\u0301", "\u0430\u0301"];
        foreach (string tag in new[] { "GPOS", "GSUB", "GDEF" })
        {
            var (_, at, length) = Table(font, tag);
            for (int i = 0; i < 150; i++)
            {
                var damaged = (byte[])font.Clone();
                for (int k = 0; k < 60; k++) damaged[at + (i % 2 == 0 ? random.Next(Math.Min(600, length)) : random.Next(length))] = (byte)random.Next(256);
                PdfFontFace face;
                try { face = PdfFontFace.FromBytes(damaged); } catch (Exception e) when (e is InvalidDataException or NotSupportedException or PdfNotSupportedException) { continue; }
                foreach (string text in texts)
                    if (face.WithMarks(text) is { } made) Assert.All(made.Glyphs, glyph => True(double.IsFinite(glyph.X) && double.IsFinite(glyph.Y) && glyph.Number > 0 && glyph.Text.Length > 0, "a glyph"));
                Drawn(face, string.Join(' ', texts));
            }
        }
    }

    /// <summary>A table that points at one part of itself many thousand times over does not keep the program busy.</summary>
    [Fact]
    public static void AFontThatRepeatsItselfIsBounded()
    {
        byte[] font = File.ReadAllBytes(Asset("DejaVuSans.ttf"));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        foreach (string tag in new[] { "GPOS", "GSUB" })
            foreach (var (outside, named) in new[] { (false, 1), (true, 1), (false, 10_000) })
            {
                byte[] table = Repeating(tag == "GPOS" ? "mark" : "ccmp", tag == "GPOS" ? 8 : 6, outside, named);
                var face = PdfFontFace.FromBytes(With(font, tag, table));
                for (char letter = 'a'; letter <= 'z'; letter++) for (int mark = 0x300; mark < 0x314; mark++) face.WithMarks($"{letter}{(char)mark}\u0323");
                Drawn(face, "x" + new string('\u0301', 100_000));
            }
        InTime(watch.Elapsed.TotalSeconds < 20, $"six such fonts took {watch.Elapsed.TotalSeconds:0.0} s");
    }

    // One script that names one feature, or names it many times, which has 10,000 lookups: each is the same one, with 16,000 parts that ask for it again; or each lies outside the table.
    private static byte[] Repeating(string feature, int type, bool outside, int named)
    {
        const int Many = 10_000;
        var d = new List<byte>();
        void Add(params ReadOnlySpan<int> values) { foreach (int value in values) { d.Add((byte)(value >> 8)); d.Add((byte)value); } }
        // At 10 the scripts, at 18 the one, at 22 its language; behind that the features, the one at 8 from there, and the lookups.
        int features = 28 + 2 * named, lookups = features + 12 + 2 * Many;
        Add(1, 0, 10, features, lookups);
        Add(1, 0x4446, 0x4C54, 8);
        Add(4, 0);
        Add(0, 0xFFFF, named);
        for (int i = 0; i < named; i++) Add(0);
        Add(1, feature[0] << 8 | feature[1], feature[2] << 8 | feature[3], 8);
        Add(0, Many);
        for (int i = 0; i < Many; i++) Add(i);
        Add(Many);
        for (int i = 0; i < Many; i++) Add(outside ? 0xFFFF : 2 + 2 * Many);
        Add(type, 0, 10);
        for (int i = 0; i < 10; i++) Add(26);
        Add(3, 0, 1, 12 + 4 * 16_000, 0, 16_000);
        for (int i = 0; i < 16_000; i++) Add(0, 0);
        Add(2, 1, 0, 0xFFFF, 0);
        return [.. d];
    }

    [Fact]
    public static void ManyThreadsGetTheSame()
    {
        var face = PdfFontFace.FromBytes(File.ReadAllBytes(Asset("DejaVuSans.ttf")));
        var texts = (from letter in "abcxyz\u0430\u03B5" from first in "\u0300\u0301\u0323" from second in "\u0302\u0304\u0328" select $"{letter}{first}{second}").ToList();
        var all = new string[8];
        Parallel.For(0, all.Length, i => all[i] = string.Concat(texts.Select(text => string.Join(';', face.WithMarks(text)?.Glyphs.Select(glyph => glyph.ToString()) ?? []))));
        Assert.Single(all.Distinct());
    }

    /// <summary>However many different letters with marks a program has drawn, those it draws again are not made again, and what is kept has an end.</summary>
    [Fact]
    public static void WhatIsUsedAgainIsKeptAfterManyOthers()
    {
        const int Most = TrueTypeFontFace.MostKept;
        var face = (TrueTypeFontFace)PdfFontFace.FromBytes(File.ReadAllBytes(Asset("DejaVuSans.ttf")));
        const string Marks = "\u0300\u0301\u0302\u0303\u0304\u0308\u0323\u0328";
        string Text(int i) => $"{(char)('a' + i % 26)}{Marks[i / 26 % 8]}{Marks[i / 208 % 8]}{Marks[i / 1664 % 8]}";
        string Drawn(string text) => string.Join(';', face.WithMarks(text)?.Glyphs.Select(glyph => glyph.ToString()) ?? []);
        string[] often = ["x\u0301", "q\u0303", "\u1ECD\u0300"];
        string[] first = [.. often.Select(Drawn)];
        for (int i = 0; i < 3 * Most; i++)
        {
            face.WithMarks(Text(i));
            if (i % 1000 != 0) continue;
            foreach (string text in often) Assert.Same(face.WithMarks(text), face.WithMarks(text));
        }
        // The last ones are kept as the first ones were, and one that nobody asked for in all the time is made again, the same, and kept.
        Assert.Same(face.WithMarks(Text(3 * Most - 1))!, face.WithMarks(Text(3 * Most - 1)));
        string old = Drawn(Text(0));
        Assert.Same(face.WithMarks(Text(0))!, face.WithMarks(Text(0)));
        Equal(string.Join(';', PdfFontFace.FromBytes(File.ReadAllBytes(Asset("DejaVuSans.ttf"))).WithMarks(Text(0))!.Glyphs), old, "made again:");
        Assert.Equal(first, often.Select(Drawn));
        True(face.LettersKept <= 2 * Most, $"{face.LettersKept} are kept");
        // Several threads, over the change of the lists.
        var all = new string[6];
        Parallel.For(0, all.Length, new ParallelOptions { MaxDegreeOfParallelism = 4 }, k => all[k] = string.Concat(Enumerable.Range(0, Most + 500).Select(i => Drawn(Text(i)))));
        Assert.Single(all.Distinct());
        True(face.LettersKept <= 2 * Most + all.Length, $"{face.LettersKept} are kept after several threads");
    }
}
