using System.Text;
using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// Characters that show nothing are not drawn, though the font has a sign for them (NUXPDF-145). They come with copied
/// text: phone numbers have U+202A to U+202C around them, dates from Windows U+200E, names from chats U+2068 and U+2069.
/// Each test compares a text that has them with the same text without: what is drawn is the same to the byte.
/// </summary>
public static class InvisibleCharacterTests
{
    // One or more of each kind: joiners, marks of direction, invisible operators, selectors, tags, the byte order mark.
    private static readonly string[] Hidden = new[]
    {
        0x34F, 0x61C, 0x17B4, 0x180B, 0x180E, 0x200C, 0x200D, 0x200E, 0x200F, 0x202A, 0x202B, 0x202C, 0x202D, 0x202E, 0x2061, 0x2063, 0x2066, 0x2067,
        0x2068, 0x2069, 0x206F, 0xFE00, 0xFE0F, 0xFEFF, 0x1D173, 0xE0041, 0xE01EF,
    }.Select(char.ConvertFromUtf32).ToArray();

    private static readonly PdfFontFace DejaVu = PdfFontFace.FromFile(Asset("DejaVuSans.ttf"));

    public static TheoryData<string> Fonts() => new("Arimo", "Tinos", "Cousine", "DejaVu", "Helvetica");

    private static PdfFontFamily FamilyOf(string name) => name switch
    {
        "Arimo" => PdfFontFamily.Arimo, "Tinos" => PdfFontFamily.Tinos, "Cousine" => PdfFontFamily.Cousine, "DejaVu" => new PdfFontFamily(DejaVu), _ => PdfFontFamily.Helvetica,
    };

    /// <summary>The text with a hidden character before and after every one of it, another each time.</summary>
    private static string Filled(string text)
    {
        var sb = new StringBuilder(Hidden[0]);
        int next = 1;
        foreach (var rune in text.EnumerateRunes()) sb.Append(rune).Append(Hidden[next++ % Hidden.Length]);
        return sb.ToString();
    }

    private static byte[] Saved(PdfDocument doc)
    {
        doc.Reproducible = true;
        return doc.ToArray();
    }

    [Theory]
    [MemberData(nameof(Fonts))]
    public static void TextOnAPageIsDrawnAsWithoutThem(string font)
    {
        const string text = "AVATAR To. phone +49 711/123-456, 23/12/2026";
        var family = FamilyOf(font);
        foreach (var face in new[] { family.Regular, family.Get(true, false), family.Get(false, true), family.Get(true, true) }.Distinct())
        {
            var f = new PdfFont(face, 11);
            foreach (string one in Hidden)
            {
                Equal(-1, face.Printable(char.ConvertToUtf32(one, 0)), $"{face.Name} U+{char.ConvertToUtf32(one, 0):X4}:");
                Equal(f.MeasureWidth("AV"), f.MeasureWidth("A" + one + "V"), "the width, with the kerning of the two:");
            }
            Equal(f.MeasureWidth(text), f.MeasureWidth(Filled(text)), "the width:");
            True(face.CanDisplay(Filled(text)), "the font can display it");
            byte[] Make(string shown)
            {
                var doc = new PdfDocument();
                using (var g = doc.AddPage(PageSize.Letter).CreateGraphics())
                {
                    g.DrawString(shown, f, PdfColor.Black, 72, 72);
                    g.DrawText(shown, f, PdfColor.Black, new PdfRect(72, 100, 90, 300));
                }
                Equal(0, doc.Warnings.Count, "warnings:");
                return Saved(doc);
            }
            byte[] with = TestOutput.Record(Make(Filled(text)));
            True(Make(text).AsSpan().SequenceEqual(with), $"{face.Name}: the file, with the glyphs it holds");
        }
    }

    /// <summary>Alone they are as an empty string of the font is: no width, and no sign.</summary>
    [Fact]
    public static void ATextOfNothingElseIsDrawnAsAZeroWidthSpaceIs()
    {
        string Content(string text)
        {
            var doc = new PdfDocument();
            var page = doc.AddPage(PageSize.Letter);
            using (var g = page.CreateGraphics()) g.DrawString(text, new PdfFont(PdfFontFamily.Arimo.Regular, 12), PdfColor.Black, 72, 72);
            return ContentOf(page);
        }
        Equal(Content("\u200B"), Content(string.Concat(Hidden)));
        // A paragraph of them is as high as an empty one.
        byte[] Make(string text)
        {
            var doc = new Document();
            var s = doc.AddSection();
            s.AddParagraph(text);
            s.AddParagraph("after");
            return Saved(doc.Render());
        }
        True(Make("").AsSpan().SequenceEqual(Make(string.Concat(Hidden))), "the file");
    }

    /// <summary>
    /// Paragraphs, cells, lists, headers and page numbers: the same lines and the same pages. The words break at hyphens,
    /// dashes, slashes, soft hyphens and zero-width spaces, or are cut, whatever stands beside those.
    /// </summary>
    [Theory]
    [MemberData(nameof(Fonts))]
    public static void ADocumentHasTheSameLinesAndPages(string font)
    {
        string[] texts =
        [
            "The state-of-the-art phone +49 711 123456, written and/or copied, dated 23/12/2026 \u2013 or not\u2014never.",
            "co\u00ADoper\u00ADation of un\u200Bbreak\u200Bable a\u2060-\u2060b words  with  two  spaces, and well\u2011known ones\u00A0too",
            "https://example.org/a//long/address/that/has/no.place?to=break&in=a#line WWWWWWWWWWWWWWWWWWWWWWWWW 1234567890123456789012345678901234567890",
            "Łukasz Ωmega Юлия, é with a mark: q\u0308 x\u0301y",
        ];
        byte[] Make(Func<string, string> with, out int pages)
        {
            var doc = new Document { Font = FamilyOf(font), FontSize = 11 };
            var s = doc.AddSection();
            s.Header.AddParagraph(with("Header AV-text")).AddPageNumber();
            foreach (var align in new[] { TextAlignment.Left, TextAlignment.Justify, TextAlignment.Right })
                foreach (string text in texts)
                    for (int indent = 0; indent <= 440; indent += 44)
                    {
                        var p = s.AddParagraph(with(text));
                        p.Alignment = align;
                        p.RightIndent = indent;
                        p.AddText(with("bold run"), new TextStyle { Bold = true });
                        p.AddText(with(" and on"));
                    }
            var table = s.AddTable();
            table.AddColumn(40);
            table.AddColumn(120);
            foreach (string text in texts)
                table.AddRow(with(text), with(text));
            var made = doc.Render();
            pages = made.Pages.Count;
            return Saved(made);
        }
        // A character before a mark keeps it from its letter, so nothing is put there.
        static string Beside(string text) => Filled(text).EnumerateRunes().Aggregate((Text: new StringBuilder(), Held: ""), (so, rune) =>
        {
            string one = rune.ToString();
            if (Hidden.Contains(one)) return (so.Text, so.Held + one);
            if (rune.Value is not (0x301 or 0x308)) so.Text.Append(so.Held);
            return (so.Text.Append(one), "");
        }, so => so.Text.Append(so.Held).ToString());
        byte[] plain = Make(text => text, out int without);
        byte[] filled = TestOutput.Record(Make(Beside, out int pages));
        True(pages > 3, $"{pages} pages");
        Equal(without, pages, "pages:");
        True(plain.AsSpan().SequenceEqual(filled), "the file");
    }

    /// <summary>What a word becomes for the layout: without them, but for one that keeps a mark apart from the letter before.</summary>
    [Theory]
    [InlineData("abc", "abc")]
    [InlineData("\u202A+49\u202C", "+49")]
    [InlineData("a\u200B\u2060\u00ADb\u200E", "a\u200B\u2060\u00ADb")]
    [InlineData("e\u034F\u0301x\u034F", "e\u034F\u0301x")]
    [InlineData("e\uFE0F\u200D\u0301", "e\uFE0F\u200D\u0301")]
    [InlineData("\u200E\uFEFF", "")]
    public static void AWordIsLaidOutWithoutThem(string word, string left) => Assert.Equal(left, LineBreaks.WithoutHidden(word));

    /// <summary>Beyond the first plane too, and half of a surrogate pair stays. (An attribute cannot hold one.)</summary>
    [Fact]
    public static void AWordWithSurrogatesIsLaidOutWithoutThem() =>
        Assert.Equal("\U0001F600\uD834z\uD83D", LineBreaks.WithoutHidden("\U0001F600\U000E0041\U0001D173\uD834z\uD83D\u200E"));

    /// <summary>A face with a glyph of half the size for every character, or only for those of ASCII.</summary>
    private sealed class Stub(bool all) : PdfFontFace
    {
        public override string Name => "Stub";
        public override double Ascent => 0.8;
        public override double Descent => 0.2;
        public override double LineHeightFactor => 1.2;
        public override double GetAdvance(int codePoint) => 0.5;
        internal override bool Has(int codePoint) => all || codePoint < 0x80;
        internal override FontBinding Bind(PdfDocument doc) => throw new NotSupportedException();
    }

    /// <summary>The Hangul fillers are blanks with a width in a font that has them, and no signs: they are kept there, and dropped elsewhere.</summary>
    [Fact]
    public static void AHangulFillerIsABlankWhereTheFontHasIt()
    {
        PdfFontFace with = new Stub(true), without = new Stub(false);
        foreach (int filler in new[] { 0x115F, 0x1160, 0x3164, 0xFFA0 })
        {
            string text = "a" + (char)filler + "b";
            Equal((filler, -1), (with.Printable(filler), without.Printable(filler)), $"U+{filler:X4}:");
            Equal((15.0, 10.0), (new PdfFont(with, 10).MeasureWidth(text), new PdfFont(without, 10).MeasureWidth(text)), "the width:");
            Assert.Same(text, LineBreaks.WithoutHidden(text));
            var line = LayoutEngine.LayoutParagraph(new Paragraph(text), 200, new LayoutContext(), new ResolvedStyle(new PdfFontFamily(with), 10, PdfColor.Black, false, false, false)).OfType<LineFragment>().Single();
            Equal(15.0, line.Pieces.Sum(piece => piece.Width), "the width in a paragraph:");
        }
        Equal(-1, with.Printable(0x200D), "a joiner is dropped by both:");
    }

    /// <summary>
    /// A bullet whose text starts with one of them stands where the text without it does, whether that starts with a word,
    /// with a space or with an emoji.
    /// </summary>
    [Fact]
    public static void ABulletStandsWhereItDoesWithoutThem()
    {
        byte[] Make(string text, string before, TextAlignment align, double indent)
        {
            var doc = new Document { Font = new PdfFontFamily(DejaVu) };
            var p = doc.AddSection().AddBullet(before + text);
            p.Alignment = align;
            p.LeftIndent = indent;
            return Saved(doc.Render());
        }
        foreach (string text in new[] { " x", "x", "   wide", "\U0001F600 x", "" })
            foreach (var align in new[] { TextAlignment.Left, TextAlignment.Justify, TextAlignment.Center, TextAlignment.Right })
                foreach (double indent in new double[] { 0, 4, 8, 12, 18, 36 })
                    foreach (string one in new[] { "\u200E", "\uFEFF\u202A", "\U000E0041" })
                        True(Make(text, "", align, indent).AsSpan().SequenceEqual(Make(text, one, align, indent)), $"'{text}', {align}, indent {indent}");
    }

    /// <summary>RTF is text to go on with: the characters stay in it.</summary>
    [Fact]
    public static void RtfKeepsThem()
    {
        var doc = new Document();
        doc.AddSection().AddParagraph("chat \u2068Ada\u2069 \u200Ex");
        string rtf = doc.ToRtf();
        foreach (int c in new[] { 0x2068, 0x2069, 0x200E }) True(rtf.Contains("\\u" + c, StringComparison.Ordinal) || c == 0x200E && rtf.Contains("\\ltrmark", StringComparison.Ordinal), $"U+{c:X4} is in it");
    }

    /// <summary>
    /// A value of a form field with marks that keep the direction or end it is drawn and flattened as without them, in the
    /// built-in font. Those that turn it to the left are refused as before.
    /// </summary>
    [Fact]
    public static void AFormFieldTakesTheMarksThatDoNotTurnTheText()
    {
        string Content(string value, int flags, bool set)
        {
            var doc = FlattenForms.Form(("name", "V", PdfString.FromText(value)), ("name", "Ff", new PdfNumber(flags)));
            if (set) doc.Form!["name"].SetValue(value);
            Equal(0, doc.Warnings.Count, "warnings:");
            doc.Form!.Flatten();
            return string.Concat(doc.Pages[0].Dictionary.GetDict("Resources")!.GetDict("XObject")!.Entries.Values.Select(drawn => Encoding.Latin1.GetString(((PdfStream)drawn.Resolve()).Decode())));
        }
        foreach (bool set in new[] { true, false })
            foreach (int flags in new[] { 0, FlattenForms.Multiline })
            {
                Equal(Content("Ωmega +49 711", flags, set), Content("\u200EΩmega\u200E \u202A+49 711\u202C\u202D\u2066\u2068\u2069", flags, set), $"flags {flags}, set {set}:");
                foreach (char turns in "\u202B\u202E\u2067")
                {
                    var doc = FlattenForms.Form(("name", "V", PdfString.FromText("Ωmega" + turns)), ("name", "Ff", new PdfNumber(flags)));
                    Assert.Contains($"its text has a character that turns what follows it from right to left (U+{(int)turns:X4})", Assert.Throws<PdfNotSupportedException>(doc.Form!.Flatten).Message);
                }
            }
    }

    /// <summary>
    /// A phone number with the marks it is copied with stays in the font of its field, on one line as on several: drawn as
    /// without them to the byte, wherever the text is placed, and with nothing added to the form.
    /// </summary>
    [Fact]
    public static void AFormFieldWithSuchMarksStaysInItsOwnFont()
    {
        PdfDocument Make(string value, bool set, params (string, string, PdfObject)[] changes)
        {
            var doc = FlattenForms.Form([.. changes, ("name", "V", PdfString.FromText(value))]);
            if (set) doc.Form!["name"].SetValue(value);
            Equal(0, doc.Warnings.Count, "warnings:");
            True(doc.Catalog.GetDict("AcroForm")!.Get("NeedAppearances") is not PdfBool { Value: true }, "no viewer is asked to draw the fields");
            return doc;
        }
        static string Flat(PdfDocument doc)
        {
            doc.Form!.Flatten();
            return string.Concat(doc.Pages[0].Dictionary.GetDict("Resources")!.GetDict("XObject")!.Entries.Values.Select(drawn => Encoding.Latin1.GetString(((PdfStream)drawn.Resolve()).Decode())));
        }
        foreach (bool set in new[] { true, false })
            foreach (int flags in new[] { 0, FlattenForms.Multiline })
                foreach (int quadding in new[] { 0, 1, 2 })
                {
                    (string, string, PdfObject)[] changes = [("name", "Ff", new PdfNumber(flags)), ("name", "Q", new PdfNumber(quadding))];
                    string plain = Flat(Make("+49 711", set, changes)), marked = Flat(Make("\u202A+49 711\u202C\u200D", set, changes));
                    Equal(plain, marked, $"set {set}, flags {flags}, quadding {quadding}:");
                    Assert.Contains("/Helv ", marked);
                }
        // Only such marks: nothing is seen, and the field is as one that was drawn.
        string none = Flat(Make("\u200E\u202A\u202C", set: true));
        Assert.Contains("Tj", none);
        Assert.DoesNotMatch(@"<[0-9A-F]+> Tj|\([^)]+\) Tj", none);
        // What was refused in one line still is.
        foreach (var (value, reason) in new[] { ("12\uFEFF", "U+FEFF"), ("12\uFE0F", "U+FE0F"), ("12\u202E", "U+202E") })
        {
            var doc = FlattenForms.Form(("name", "V", PdfString.FromText(value)));
            Assert.Contains(reason, Assert.Throws<PdfNotSupportedException>(doc.Form!.Flatten).Message);
            doc.Form["name"].SetValue(value);
            Equal(PdfWarningKind.FieldNotDrawn, Assert.Single(doc.Warnings).Kind, reason);
        }
    }

    /// <summary>
    /// A letter and its accent (NUXPDF-130) are one character with a hidden one before or after the two, and stay apart
    /// with one between them, as with a zero-width space: on a page and in a paragraph, in one run or in two.
    /// </summary>
    [Fact]
    public static void TheyDoNotChangeWhichAccentsAreJoined()
    {
        var f = new PdfFont(PdfFontFamily.Arimo.Regular, 12);
        static string Shown(PdfPage page) => Assert.Single(System.Text.RegularExpressions.Regex.Matches(ContentOf(page), @"<[^\n]*> Tj|\[[^\n]*TJ")).Value;
        string Text(string text)
        {
            var page = new PdfDocument().AddPage(PageSize.Letter);
            using (var g = page.CreateGraphics()) g.DrawString(text, f, PdfColor.Black, 72, 72);
            return Shown(page);
        }
        string Runs(params string[] texts)
        {
            var doc = new Document { Font = PdfFontFamily.Arimo, FontSize = 12 };
            var p = doc.AddSection().AddParagraph();
            foreach (string text in texts) p.AddText(text);
            return Shown(doc.Render().Pages[0]);
        }
        string joined = Text("a\u00E9b"), apart = Text("ae\u200B\u0301b");
        True(joined != apart, "the two differ");
        foreach (string one in Hidden)
        {
            foreach (string shown in new[] { Text("ae" + one + "\u0301b"), Runs("ae" + one + "\u0301b"), Runs("ae" + one, "\u0301b") })
                // U+034F is a mark itself, so that the accent behind it is of the same letter, and stands on it.
                if (one == "\u034F") Assert.DoesNotContain(joined, shown); else Equal(apart, shown, $"U+{char.ConvertToUtf32(one, 0):X4} between them:");
            foreach (string shown in new[] { Text("a" + one + "e\u0301" + one + "b"), Runs("a" + one + "e\u0301" + one + "b"), Runs("a" + one + "e", "\u0301" + one + "b"), Runs("a" + one + "e\u0301", one + "b") })
                Equal(joined, shown, $"U+{char.ConvertToUtf32(one, 0):X4} beside them:");
        }
    }
}
