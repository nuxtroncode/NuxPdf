using System.Text;
using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// NUXPDF-176. A merged file has one font for all its documents. Once it is opened again and split, or loses pages, each part has
/// only the letters that its own pages show.
/// </summary>
public static class LettersInUseTests
{
    private static PdfFont Font(double size = 12) => new(PdfFontFamily.Arimo.Regular, size);

    private static PdfDocument Letter(string text)
    {
        var doc = new PdfDocument();
        doc.AddPage().Graphics.DrawString(text, Font(), PdfColor.Black, 40, 200);
        return doc;
    }

    private static PdfDocument Reopened(params string[] letters) => RoundTrip(PdfDocument.Merge(letters.Select(Letter).ToArray()));

    // The files that the tests below make have content or fonts that are faulty on purpose: they are not kept for qpdf (see TestOutput).
    private static PdfDocument SavedFaulty(PdfDocument doc) => PdfDocument.Open(doc.ToArray());

    private static PdfDictionary Fonts(PdfPage page) => page.Dictionary.GetDict("Resources")!.GetDict("Font")!;
    private static PdfDictionary FontOf(PdfPage page) => (PdfDictionary)Fonts(page).Entries.Values.Single().Resolve();

    private static List<(string Code, char Letter)> Map(PdfDictionary font) =>
        Regex.Matches(Encoding.ASCII.GetString(((PdfStream)font.Get("ToUnicode")!).Decode()), "(?m)^<([0-9A-F]{4})> <([0-9A-F]{4})>$")
            .Where(match => match.Groups[1].Value != "0000").Select(match => (match.Groups[1].Value, (char)Convert.ToInt32(match.Groups[2].Value, 16))).ToList();

    /// <summary>The letters that the font of a page says it has, in the order of the alphabet.</summary>
    private static string Letters(PdfPage page) => Letters(FontOf(page));
    private static string Letters(PdfDictionary font) => string.Concat(Map(font).Select(one => one.Letter).Order());

    private static void HasOnly(string letters, PdfPage page)
    {
        var font = FontOf(page);
        Equal(letters, Letters(font), "letters in the font:");
        var cid = (PdfDictionary)font.GetArray("DescendantFonts")!.Items[0].Resolve();
        Equal(letters.Length, cid.GetArray("W")!.Count / 2, "widths:");
        Equal(font.GetName("BaseFont"), cid.GetName("BaseFont"), "name");
        Equal(font.GetName("BaseFont"), cid.GetDict("FontDescriptor")!.GetName("FontName"), "name");
    }

    /// <summary>The font is to the byte the one that a letter by itself has: outlines, widths, names and map.</summary>
    [Fact]
    public static void APartHasTheFontOfALetterByItself()
    {
        string[] texts = ["abc é", "xyz Ź", "Żabka"];
        var merged = Reopened(texts);
        for (int i = 0; i < texts.Length; i++)
        {
            var part = new PdfDocument();
            part.ImportPages(merged, i, 1);
            var (one, alone) = (FontOf(RoundTrip(part).Pages[0]), FontOf(RoundTrip(Letter(texts[i])).Pages[0]));
            Equal(alone.GetName("BaseFont"), one.GetName("BaseFont"), "name");
            Equal(Letters(alone), Letters(one), "letters");
            static (PdfDictionary Cid, byte[] File) Inner(PdfDictionary font)
            {
                var cid = (PdfDictionary)font.GetArray("DescendantFonts")!.Items[0].Resolve();
                return (cid, ((PdfStream)cid.GetDict("FontDescriptor")!.Get("FontFile2")!).Decode());
            }
            Assert.Equal(Inner(alone).File, Inner(one).File);
            Equal(Inner(alone).Cid.GetArray("W")!.ToString(), Inner(one).Cid.GetArray("W")!.ToString(), "widths");
            if (IndependentReader.Name is not null) Assert.Contains(texts[i], IndependentReader.TextOf(part.ToArray()));
        }
    }

    [Fact]
    public static void ARemovedPageTakesItsLettersAlong()
    {
        var merged = Reopened("abc", "cde", "xyz");
        merged.RemovePage(2);
        var saved = RoundTrip(merged);
        foreach (var page in saved.Pages) HasOnly("abcde", page);
        // The document itself is as it was: what is drawn from it later finds everything.
        Equal("abcdexyz", Letters(merged.Pages[0]), "letters in memory:");
        merged.RemovePage(1);
        HasOnly("abc", RoundTrip(merged).Pages[0]);
        // And once more, from a file that lost pages before.
        saved.RemovePage(0);
        HasOnly("cde", RoundTrip(saved).Pages[0]);
    }

    /// <summary>Pages that come one by one bring their letters, and all of them bring all.</summary>
    [Fact]
    public static void PagesThatComeOneByOne()
    {
        var merged = Reopened("ab", "cd", "ef");
        var target = new PdfDocument();
        string[] after = ["ab", "abcd", "abcdef"];
        for (int i = 0; i < 3; i++)
        {
            target.ImportPages(merged, i, 1);
            foreach (var page in RoundTrip(target).Pages) HasOnly(after[i], page);
        }
        target.RemovePage(0);
        HasOnly("cdef", RoundTrip(target).Pages[0]);
        // Taken on into another document, without a save between.
        var next = new PdfDocument();
        next.ImportPages(target);
        HasOnly("cdef", RoundTrip(next).Pages[1]);
    }

    [Fact]
    public static void APageDrawnOnAnotherBringsItsOwn()
    {
        var merged = Reopened("abc", "xyz");
        var target = new PdfDocument();
        target.AddPage().Graphics.DrawPage(merged.Pages[0], 0, 0, 200);
        var form = RoundTrip(target).Pages[0].Dictionary.GetDict("Resources")!.GetDict("XObject")!.Entries.Values.Select(value => (PdfStream)value.Resolve()).Single();
        Equal("abc", Letters((PdfDictionary)form.Dictionary.GetDict("Resources")!.GetDict("Font")!.Entries.Values.Single().Resolve()), "letters in the font:");
    }

    [Fact]
    public static void ProtectedAndReproducibleFiles()
    {
        var merged = PdfDocument.Merge(Letter("abc"), Letter("xyz"));
        merged.Security.Encrypt("user", "owner");
        var opened = PdfDocument.Open(merged.ToArray(), new PdfOpenOptions { Password = "owner" });
        opened.RemovePage(1);
        HasOnly("abc", PdfDocument.Open(opened.ToArray(), new PdfOpenOptions { Password = "owner" }).Pages[0]);
        opened.Security.RemoveEncryption();
        opened.Reproducible = true;
        byte[] first = opened.ToArray();
        Assert.Equal(first, opened.ToArray());
        HasOnly("abc", PdfDocument.Open(first).Pages[0]);
    }

    /// <summary>What is on the page that stays, and whether the font can lose the letters of the page that went. F is the name of its font, A and X are codes of a and x.</summary>
    [Theory]
    [InlineData("BT /F 12 Tf <A> Tj ET", "a")]
    [InlineData("BT /F 12 Tf [<A> -20 <X>] TJ ET", "ax")]
    [InlineData("q BT /F 12 Tf ET Q BT /F 9 Tf (LITERAL) Tj ET % (x) <\n1 0 0 rg", "a")]
    [InlineData("/Span <</ActualText (x) /MCID 0>> BDC BT /F 12 Tf <A> Tj ET EMC", "a")]
    [InlineData("BT /F 12 Tf 9 TL <A> ' 1 2 <X> \" (LITERAL) Tj ET 0 0 1 rg /P gs", "ax")]
    [InlineData("BT /F 12 Tf <A> Tj ET||\nBT /F 12 Tf [<A>||<X>] TJ ET", "ax")]
    [InlineData("BT /F 12 Tf <A> Tj ET||BT /F 12 Tf <X> Tj ET", null)]
    [InlineData("0 0 m 5 5 l S", "")]
    // Nothing is certain here, and the font stays whole.
    [InlineData("BT <A> Tj ET", null)]
    [InlineData("q BT /F 12 Tf ET Q BT <A> Tj ET", null)]
    [InlineData("Q BT /F 12 Tf <A> Tj ET", null)]
    [InlineData("BT /F 12Tf <A> Tj ET", null)]
    [InlineData("BT /Other 12 Tf <A> Tj ET", null)]
    [InlineData("BT /Other /F 12 Tf <A> Tj ET", null)]
    [InlineData("BT /F 12 Tf <A> Tj ET unknown", null)]
    [InlineData("BT /F 12 Tf <A", null)]
    [InlineData("BT /F 12 Tf (abc) Tj ET", null)]
    [InlineData("BT /F 12 Tf [<A> Tj ET", null)]
    // An operator without its operands: some viewers pass it over, others do not.
    [InlineData("BT /F 12 Tf <A> Tj /F Tf <X> Tj ET", null)]
    [InlineData("BT /F 12 Tf <A> Tj 30 /F Tf <X> Tj ET", null)]
    [InlineData("BT /F 12 Tf <A> Tj /F <A> Tf <X> Tj ET", null)]
    [InlineData("BT /F 12 Tf <A> Tj 1 /F 30 Tf <X> Tj ET", null)]
    [InlineData("BT /F - Tf <A> Tj ET", null)]
    [InlineData("BT /F 1.2.3 Tf <A> Tj ET", null)]
    [InlineData("BT /F 1-2 Tf <A> Tj ET", null)]
    // Numbers that a viewer may not hold: some pass over the operator. The largest that NuxPdf writes is read.
    [InlineData("BT /F 12 Tf <A> Tj /F 2147483648 Tf <X> Tj ET", null)]
    [InlineData("BT /F 12 Tf <A> Tj /F -2147483649 Tf <X> Tj ET", null)]
    [InlineData("BT /F 12 Tf <A> Tj /F 4294967296 Tf <X> Tj ET", null)]
    [InlineData("BT /F 12 Tf <A> Tj /F 99999999999999999999999 Tf <X> Tj ET", null)]
    [InlineData("BT /F 12 Tf <A> Tj /F 1.234567890123456789 Tf <X> Tj ET", null)]
    [InlineData("4294967296 0 m BT /F 12 Tf <A> Tj ET", null)]
    [InlineData("BT /F 12 Tf [<A> 4294967296 <A>] TJ ET", null)]
    [InlineData("2147483647 -2147483647 m 0.123456789012 -2147483646.9999 l BT /F 0.30000000000000004 Tf <A> Tj ET", "a")]
    // A stream with nothing in it is between the two halves of a word.
    [InlineData("BT /F 12 Tf <A> Tj /F 30 Tf||||0 Tr <X> Tj ET", null)]
    [InlineData("BT /F 12 Tf <A> Tj /F 30 T||||||f <X> Tj ET", null)]
    [InlineData("BT /F 12 Tf <A> Tj||||\n<X> Tj ET||", "ax")]
    [InlineData("BT /F 12 Tf <A> <A> Tj ET", null)]
    [InlineData("BT /F 12 Tf <A> TJ ET", null)]
    [InlineData("BT /F 12 Tf [<A> /N] TJ ET", null)]
    [InlineData("BT /F 12 Tf 1 <A> \" ET", null)]
    [InlineData("BT /F 12 Tf [<A>] Tj ET", null)]
    [InlineData("1 q BT /F 12 Tf <A> Tj ET Q", null)]
    [InlineData("gs BT /F 12 Tf <A> Tj ET", null)]
    [InlineData("Do BT /F 12 Tf <A> Tj ET", null)]
    [InlineData("0 0 rg BT /F 12 Tf <A> Tj ET", null)]
    [InlineData("BT /F 12 Tf q <A> Tj Q ET", null)]
    [InlineData("BT /F 12 Tf ET <A> Tj", null)]
    [InlineData("BT /F 12 Tf <A> Tj", null)]
    // Bytes that viewers read in different ways.
    [InlineData("BT /F 12 Tf (LITERAL\\000\r) Tj ET", null)]
    [InlineData("BT /F 12 Tf (LITERAL\\000\r\n) Tj ET", null)]
    [InlineData("BT /F 12 Tf (LITERAL\\000\\x) Tj ET", null)]
    [InlineData("BT /F 12 Tf (LITERAL\\400\\001) Tj ET", null)]
    // Something goes on from one stream to the next.
    [InlineData("BT /F 12 Tf <A> Tj (LIT||ERAL) Tj ET", null)]
    [InlineData("BT /F 12 Tf <A> Tj (\\00||0\\004) Tj ET", null)]
    [InlineData("BT /F 12 Tf <A> Tj <00||04> Tj ET", null)]
    [InlineData("BT /F 12 T||f <A> Tj ET", null)]
    [InlineData("BT /F 1||2 Tf <A> Tj ET", null)]
    [InlineData("BT /F 12 Tf <A> Tj ET % a||BT /F 12 Tf <X> Tj ET", null)]
    // Where an inline image ends is a guess.
    [InlineData("BT /F 12 Tf <A> Tj ET BI /W 1 /H 1 /BPC 8 /CS /G ID x EI", null)]
    [InlineData("BI /W 1 /H 1 /BPC 8 /CS /G ID x EIBT /F 12 Tf <X> Tj ET BI /W 1 /H 1 /BPC 8 /CS /G ID x EI BT /F 12 Tf <A> Tj ET", null)]
    public static void WhatContentShows(string content, string? letters)
    {
        var merged = Reopened("abc", "xyz");
        var page = merged.Pages[0];
        string CodeOf(char letter) => Map(FontOf(page)).Single(one => one.Letter == letter).Code;
        string literal = string.Concat(Convert.FromHexString(CodeOf('a')).Select(b => "\\" + Convert.ToString(b, 8).PadLeft(3, '0')));
        content = content.Replace("LITERAL", literal).Replace("LIT||ERAL", literal[..4] + "||" + literal[4..]).Replace("<A", "<" + CodeOf('a')).Replace("<X", "<" + CodeOf('x')).Replace("/F ", "/" + Fonts(page).Entries.Keys.Single() + " ");
        var parts = content.Split("||").Select(part => (PdfObject)new PdfRef(PdfStream.Create(Encoding.ASCII.GetBytes(part)))).ToArray();
        page.Dictionary["Contents"] = parts.Length == 1 ? parts[0] : new PdfArray(parts);
        merged.RemovePage(1);
        Equal(letters ?? "abcxyz", Letters(SavedFaulty(merged).Pages[0]), content);
    }

    /// <summary>What else can use a font: the page that stays shows "a", and the rest is found in what it holds.</summary>
    [Theory]
    [InlineData("form", "abcx")]
    [InlineData("form without resources", "abcxyz")]
    [InlineData("annotation", "abcx")]
    [InlineData("state", "abcxyz")]
    [InlineData("form fields", "abcxyz")]
    [InlineData("list of a form", "abcxyz")]
    [InlineData("unknown", "abcxyz")]
    [InlineData("another file", "abcxyz")]
    [InlineData("pattern", "abcx")]
    [InlineData("pattern that says it is a picture", "abcxyz")]
    [InlineData("pattern that says nothing", "abcxyz")]
    [InlineData("name of nothing", "abcxyz")]
    [InlineData("name of no font", "abcxyz")]
    [InlineData("type 3", "abcx")]
    [InlineData("type 3 with two lists", "abcxyz")]
    [InlineData("note that is typed in", "abcxyz")]
    public static void WhatElseUsesAFont(string what, string letters)
    {
        var merged = Reopened("abc", "xyz");
        var page = merged.Pages[0];
        var resources = page.Dictionary.GetDict("Resources")!;
        var (name, font) = Fonts(page).Entries.Single();
        string x = Map(FontOf(page)).Single(one => one.Letter == 'x').Code;
        PdfDictionary Listed() => new() { ["Font"] = new PdfDictionary { [name] = font } };
        PdfRef Form(bool own)
        {
            var form = PdfStream.Create(Encoding.ASCII.GetBytes($"BT /{name} 12 Tf <{x}> Tj ET"));
            form.Dictionary.Set("Type", "XObject");
            form.Dictionary.Set("Subtype", "Form");
            form.Dictionary["BBox"] = new PdfArray(0, 0, 100, 100);
            if (own) form.Dictionary["Resources"] = Listed();
            return new PdfRef(form);
        }
        switch (what)
        {
            case "form": resources["XObject"] = new PdfDictionary { ["Fm"] = Form(true) }; break;
            case "form without resources": resources["XObject"] = new PdfDictionary { ["Fm"] = Form(false) }; break;
            case "pattern" or "pattern that says it is a picture" or "pattern that says nothing":
                var pattern = PdfStream.Create(Encoding.ASCII.GetBytes($"BT /{name} 12 Tf <{x}> Tj ET"));
                if (what != "pattern that says nothing")
                {
                    // The list of the page itself, which its own content goes through.
                    pattern.Dictionary["Resources"] = new PdfDictionary { ["Font"] = Fonts(page) };
                    pattern.Dictionary["PatternType"] = new PdfNumber(1L);
                }
                if (what == "pattern that says it is a picture") pattern.Dictionary.Set("Subtype", "Image");
                resources["Pattern"] = new PdfDictionary { ["P"] = new PdfRef(pattern) };
                break;
            case "name of nothing" or "name of no font":
                Fonts(page)["Gone"] = new PdfRef(what == "name of nothing" ? PdfNull.Instance : new PdfDictionary());
                page.Dictionary["Contents"] = new PdfRef(PdfStream.Create(Encoding.ASCII.GetBytes($"BT /{name} 12 Tf /Gone 12 Tf <{x}> Tj ET")));
                break;
            case "type 3" or "type 3 with two lists":
                var glyph = PdfStream.Create(Encoding.ASCII.GetBytes($"9 0 d0 BT /{name} 12 Tf <{x}> Tj ET"));
                // Some viewers look for a name in the list of the font, where this one is another font.
                var ofFont = Listed();
                if (what != "type 3")
                {
                    glyph.Dictionary["Resources"] = ofFont;
                    ofFont = new PdfDictionary { ["Font"] = new PdfDictionary() };
                }
                var type3 = new PdfDictionary { ["CharProcs"] = new PdfDictionary { ["g"] = new PdfRef(glyph) }, ["Resources"] = ofFont };
                type3.Set("Type", "Font");
                type3.Set("Subtype", "Type3");
                resources["Font"] = new PdfDictionary { [name] = font, ["T3"] = new PdfRef(type3) };
                break;
            case "note that is typed in":
                var text = new PdfDictionary { ["Rect"] = new PdfArray(0, 0, 9, 9), ["DA"] = new PdfString(Encoding.ASCII.GetBytes($"/{name} 9 Tf")) };
                text.Set("Subtype", "FreeText");
                page.Dictionary["Annots"] = new PdfArray(new PdfObject[] { new PdfRef(text) });
                break;
            case "annotation":
                var note = new PdfDictionary { ["Rect"] = new PdfArray(0, 0, 9, 9), ["AP"] = new PdfDictionary { ["N"] = Form(true) } };
                note.Set("Type", "Annot");
                note.Set("Subtype", "Stamp");
                page.Dictionary["Annots"] = new PdfArray(new PdfObject[] { new PdfRef(note) });
                break;
            case "state": resources["ExtGState"] = new PdfDictionary { ["G"] = new PdfDictionary { ["Font"] = new PdfArray(new[] { font, new PdfNumber(12L) }) } }; break;
            case "form fields": merged.Catalog["AcroForm"] = new PdfDictionary { ["Fields"] = new PdfArray(), ["DR"] = Listed() }; break;
            // The same list as that of the page.
            case "list of a form": merged.Catalog["AcroForm"] = new PdfDictionary { ["Fields"] = new PdfArray(), ["DR"] = resources }; break;
            case "unknown": merged.Catalog["Other"] = new PdfDictionary { ["Resources"] = resources }; break;
            case "another file":
                var outside = PdfStream.Create([]);
                outside.Dictionary["F"] = new PdfString(Encoding.ASCII.GetBytes("content.bin"));
                page.Dictionary["Contents"] = new PdfRef(outside);
                break;
        }
        merged.RemovePage(1);
        Equal(letters, string.Concat(Letters((PdfDictionary)Fonts(SavedFaulty(merged).Pages[0])[name]!.Resolve()).Order()), what);
    }

    /// <summary>A font that anything was changed in is not one of NuxPdf any more, or not one that is known.</summary>
    [Theory]
    [InlineData("name")]
    [InlineData("map")]
    [InlineData("widths")]
    [InlineData("glyphs")]
    [InlineData("file")]
    public static void AFontThatIsNotAsNuxPdfWroteItStays(string what)
    {
        var merged = Reopened("abc", "xyz");
        var font = FontOf(merged.Pages[0]);
        var cid = (PdfDictionary)font.GetArray("DescendantFonts")!.Items[0].Resolve();
        var descriptor = cid.GetDict("FontDescriptor")!;
        switch (what)
        {
            case "name": font.Set("BaseFont", "Arimo"); cid.Set("BaseFont", "Arimo"); break;
            case "map": font["ToUnicode"] = new PdfRef(PdfStream.Create([.. ((PdfStream)font.Get("ToUnicode")!).Decode(), (byte)'\n'])); break;
            case "widths": cid["W"] = new PdfArray(new PdfObject[] { new PdfNumber(3L), new PdfNumber(900L), new PdfNumber(500L) }); break;
            case "glyphs": cid["CIDToGIDMap"] = new PdfRef(PdfStream.Create(new byte[2000])); break;
            case "file": descriptor["FontFile2"] = new PdfRef(PdfStream.Create(((PdfStream)descriptor.Get("FontFile2")!).Decode()[..^4000])); break;
        }
        merged.RemovePage(1);
        True(Letters(SavedFaulty(merged).Pages[0]).Length == 6, "the font stays whole");
    }

    /// <summary>Damaged font programs: whatever the bytes say, a font is made or none, and nothing else happens.</summary>
    [Fact]
    public static void DamagedFontProgramsAreNoTrouble()
    {
        var font = FontOf(Reopened("abcé", "xyz").Pages[0]);
        byte[] whole = ((PdfStream)((PdfDictionary)font.GetArray("DescendantFonts")!.Items[0].Resolve()).GetDict("FontDescriptor")!.Get("FontFile2")!).Decode();
        var random = new Random(176);
        for (int round = 0; round < 3000; round++)
        {
            byte[] data = round % 3 == 0 ? whole[..random.Next(whole.Length)] : (byte[])whole.Clone();
            for (int k = random.Next(1, 6); k > 0 && data.Length > 0; k--) data[random.Next(round % 2 == 0 ? Math.Min(300, data.Length) : data.Length)] = (byte)random.Next(256);
            NuxPdf.Fonts.FontProgram.Embedded(data)?.Subset([3, 68, 69, 70, 171, 60000]);
        }
    }

    /// <summary>Many pages with one content, however much it unpacks to: the content is read once, or not at all.</summary>
    [Theory]
    [InlineData(3, "ax")]
    [InlineData(60, "abcxyz")]
    public static void ContentThatManyPagesShareIsReadOnce(int megabytes, string letters)
    {
        var merged = Reopened("abc", "xyz");
        var (name, font) = Fonts(merged.Pages[0]).Entries.Single();
        string Code(char letter) => Map(FontOf(merged.Pages[0])).Single(one => one.Letter == letter).Code;
        string text = $"BT /{name} 9 Tf <{Code('a')}> Tj ET BT /{name} 9 Tf <{Code('x')}> Tj ET\n";
        var content = new PdfRef(PdfStream.Create(Encoding.ASCII.GetBytes(text + new string(' ', megabytes << 20))));
        merged.Pages[0].Dictionary["Contents"] = content;
        for (int i = 0; i < 400; i++)
        {
            var page = merged.AddPage();
            page.Dictionary["Contents"] = content;
            page.Dictionary["Resources"] = new PdfDictionary { ["Font"] = new PdfDictionary { [name] = font } };
        }
        merged.RemovePage(1);
        long before = GC.GetAllocatedBytesForCurrentThread();
        byte[] saved = merged.ToArray();
        long took = GC.GetAllocatedBytesForCurrentThread() - before;
        Equal(letters, Letters(PdfDocument.Open(saved).Pages[0]), "letters in the font:");
        True(took < 400L << 20, $"the save took {took:N0} bytes");
    }

    /// <summary>Fonts that share a map to Unicode or a font file: neither is read for each, and the file does not get one for each.</summary>
    [Theory]
    [InlineData("map")]
    [InlineData("file")]
    public static void WhatFontsShareStays(string what)
    {
        var merged = Reopened("abc", "xyz");
        var list = Fonts(merged.Pages[0]);
        var font = FontOf(merged.Pages[0]);
        if (what == "map") font["ToUnicode"] = new PdfRef(PdfStream.Create(Encoding.ASCII.GetBytes(new string(' ', 15 << 20))));
        for (int i = 0; i < 3000; i++) list["G" + i] = Fonts(merged.Pages[1])["G" + i] = new PdfRef(new PdfDictionary(font));
        Equal(1, FontPrograms(merged.ToArray()).Count, "font files before:");
        merged.RemovePage(1);
        long before = GC.GetAllocatedBytesForCurrentThread();
        byte[] saved = merged.ToArray();
        long took = GC.GetAllocatedBytesForCurrentThread() - before;
        Equal(1, FontPrograms(saved).Count, "font files:");
        True(took < 400L << 20, $"the save took {took:N0} bytes");
    }

    /// <summary>Thousands of objects that name one list with thousands of entries: the list is gone through once, and not once for each.</summary>
    [Theory]
    [InlineData("patterns", "abc")]
    [InlineData("states of an annotation", "abc")]
    [InlineData("fonts of a form", "abc")]
    [InlineData("names to type with", "abc")]
    [InlineData("fonts to type with", "abcxyz")]
    [InlineData("fonts of the pages", "abc")]
    [InlineData("content of the pages", "abc")]
    [InlineData("glyphs", "abcxyz")]
    public static void AListThatManyShareIsGoneThroughOnce(string what, string letters)
    {
        const int many = 20_000;
        var merged = Reopened("abc", "xyz");
        var first = merged.Pages[0].Dictionary;
        PdfRef Many(Func<int, PdfObject> value)
        {
            var list = new PdfDictionary();
            for (int i = 0; i < many; i++) list["N" + i] = value(i);
            return new PdfRef(list);
        }
        PdfArray Named(Func<int, PdfObject> value) => new(Enumerable.Range(0, many).Select(value).ToArray());
        PdfRef Drawing()
        {
            var form = PdfStream.Create("q Q"u8.ToArray());
            form.Dictionary["BBox"] = new PdfArray(0, 0, 9, 9);
            return new PdfRef(form);
        }
        PdfDictionary Simple()
        {
            var font = new PdfDictionary();
            font.Set("Type", "Font");
            font.Set("Subtype", "Type1");
            font.Set("BaseFont", "Helvetica");
            return font;
        }
        PdfRef shared;
        switch (what)
        {
            case "patterns":
                var pattern = Drawing();
                shared = Many(_ => pattern);
                first["Extra"] = Named(_ => new PdfDictionary { ["Pattern"] = shared });
                break;
            case "states of an annotation":
                var state = Drawing();
                shared = Many(_ => state);
                first["Annots"] = Named(_ => new PdfDictionary { ["AP"] = new PdfDictionary { ["N"] = shared } });
                break;
            case "fonts of a form":
                var simple = new PdfRef(Simple());
                shared = Many(_ => simple);
                first["Extra"] = Named(_ => new PdfDictionary { ["DR"] = new PdfDictionary { ["Font"] = shared } });
                break;
            case "names to type with":
                // Each a font in one list, and one that a note is typed in with.
                shared = Many(_ => new PdfRef(Simple()));
                var typed = new PdfRef(new PdfString(Encoding.ASCII.GetBytes(string.Concat(Enumerable.Range(0, many).Select(i => "/M" + i)))));
                first["Extra"] = Named(_ => new PdfDictionary { ["DA"] = typed, ["Font"] = shared });
                break;
            case "fonts to type with":
                // Copies of the font, all in the list of both pages. They share its file, and so none is cut.
                var copied = FontOf(merged.Pages[0]);
                for (int i = 0; i < many; i++) Fonts(merged.Pages[0])["G" + i] = Fonts(merged.Pages[1])["G" + i] = new PdfRef(new PdfDictionary(copied));
                first["DA"] = new PdfString("/M 9 Tf"u8.ToArray());
                break;
            case "fonts of the pages":
                var other = new PdfRef(Simple());
                shared = Many(_ => other);
                for (int i = 0; i < 12_000; i++) merged.AddPage().Dictionary["Resources"] = new PdfDictionary { ["Font"] = shared };
                break;
            case "content of the pages":
                var fonts = (PdfDictionary)Many(_ => new PdfRef(Simple())).Resolve();
                var (name, ours) = Fonts(merged.Pages[0]).Entries.Single();
                fonts[name] = ours;
                var content = new PdfRef(PdfStream.Create(Encoding.ASCII.GetBytes(string.Concat(Enumerable.Range(0, many).Select(i => $"BT /N{i} 9 Tf ET\n")))));
                shared = new PdfRef(fonts);
                for (int i = 0; i < 3000; i++)
                {
                    var page = merged.AddPage().Dictionary;
                    page["Resources"] = new PdfDictionary { ["Font"] = shared };
                    page["Contents"] = content;
                }
                break;
            default:
                // Each time with other resources, so that it cannot be known without looking: then it is not looked for.
                var glyph = new PdfRef(PdfStream.Create("9 0 d0"u8.ToArray()));
                shared = Many(_ => glyph);
                first["Extra"] = Named(_ =>
                {
                    var font = new PdfDictionary { ["CharProcs"] = shared, ["Resources"] = new PdfDictionary() };
                    font.Set("Subtype", "Type3");
                    return font;
                });
                break;
        }
        merged.RemovePage(1);
        // More than any of these takes, and far less than going through the list each time.
        double before = ThreadCpu.Seconds();
        byte[] saved = merged.ToArray();
        double took = ThreadCpu.Seconds() - before;
        Equal(letters, Letters((PdfDictionary)Fonts(PdfDocument.Open(saved).Pages[0]).Entries.First().Value.Resolve()), "letters in the font:");
        True(took < 2, $"the save took {took:N1} s");
    }

    /// <summary>One content that shows every code there is, on many pages, each with a font of its own: the codes are not kept for each font.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public static void AllCodesForManyFontsTakeLittleMemory(bool shareParts)
    {
        var merged = Reopened("abc", "xyz");
        var list = Fonts(merged.Pages[0]);
        var (name, there) = list.Entries.Single();
        var font = FontOf(merged.Pages[0]);
        var content = new PdfRef(PdfStream.Create(Encoding.ASCII.GetBytes($"BT /{name} 9 Tf <{string.Concat(Enumerable.Range(0, 65536).Select(code => code.ToString("X4")))}> Tj ET")));
        for (int i = 0; i < 1000; i++)
        {
            var own = new PdfDictionary(font);
            if (!shareParts)
            {
                var cid = new PdfDictionary((PdfDictionary)font.GetArray("DescendantFonts")!.Items[0].Resolve());
                var descriptor = new PdfDictionary(cid.GetDict("FontDescriptor")!);
                descriptor["FontFile2"] = Copy(descriptor.Get("FontFile2")!);
                cid["FontDescriptor"] = new PdfRef(descriptor);
                own["DescendantFonts"] = new PdfArray(new PdfObject[] { new PdfRef(cid) });
                own["ToUnicode"] = Copy(font.Get("ToUnicode")!);
            }
            var place = Fonts(merged.Pages[1])["G" + i] = new PdfRef(own);
            var page = merged.AddPage().Dictionary;
            page["Resources"] = new PdfDictionary { ["Font"] = new PdfDictionary { [name] = place } };
            page["Contents"] = content;
        }
        static PdfRef Copy(PdfObject stream) => new(PdfStream.Create(((PdfStream)stream).Decode()));
        merged.RemovePage(1);
        double before = ThreadCpu.Seconds();
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        byte[] saved = merged.ToArray();
        bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
        double took = ThreadCpu.Seconds() - before;
        True(took < 10, $"the save took {took:N1} s");
        var opened = PdfDocument.Open(saved);
        Equal("abcxyz", Letters((PdfDictionary)Fonts(opened.Pages[1])[name]!.Resolve()), "letters in a font that shows all:");
        // A set of all the codes takes more than a megabyte. Where nothing is shared, some are made, one after the other.
        True(bytes < (shareParts ? 200L : 900L) << 20, $"the save took {bytes:N0} bytes");
    }

    [Fact]
    public static void ContentThatSavesItsStateWithoutEndIsNotFollowed()
    {
        var merged = Reopened("abc", "xyz");
        merged.Pages[0].Dictionary["Contents"] = new PdfRef(PdfStream.Create(Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat("q ", 8 << 20)))));
        merged.RemovePage(1);
        long before = GC.GetAllocatedBytesForCurrentThread();
        byte[] saved = merged.ToArray();
        long took = GC.GetAllocatedBytesForCurrentThread() - before;
        Equal("abcxyz", Letters(PdfDocument.Open(saved).Pages[0]), "letters in the font:");
        True(took < 100L << 20, $"the save took {took:N0} bytes");
    }

    /// <summary>The page that went had the font only in something else that it drew with.</summary>
    [Theory]
    [InlineData("state")]
    [InlineData("mask")]
    [InlineData("form")]
    public static void ARemovedPageHadTheFontSomewhereElse(string where)
    {
        var merged = Reopened("abc", "xyz");
        var (name, font) = Fonts(merged.Pages[0]).Entries.Single();
        var form = PdfStream.Create("q Q"u8.ToArray());
        form.Dictionary.Set("Type", "XObject");
        form.Dictionary.Set("Subtype", "Form");
        form.Dictionary["BBox"] = new PdfArray(0, 0, 9, 9);
        form.Dictionary["Resources"] = new PdfDictionary { ["Font"] = new PdfDictionary { [name] = font } };
        // Held in the lists themselves, and beside others that are not.
        merged.Pages[1].Dictionary["Resources"] = where switch
        {
            "state" => new PdfDictionary { ["ExtGState"] = new PdfDictionary { ["Gs1"] = new PdfDictionary { ["Font"] = new PdfArray(new[] { font, new PdfNumber(9L) }) } } },
            "mask" => new PdfDictionary { ["ExtGState"] = new PdfDictionary { ["W"] = new PdfDictionary { ["LW"] = new PdfNumber(1L) }, ["Gs1"] = new PdfDictionary { ["SMask"] = new PdfDictionary { ["G"] = new PdfRef(form) } } } },
            _ => new PdfDictionary { ["XObject"] = new PdfDictionary { ["N"] = PdfNull.Instance, ["X"] = new PdfRef(form) } },
        };
        merged.RemovePage(1);
        Equal("abc", Letters(SavedFaulty(merged).Pages[0]), "letters in the font:");
    }

    /// <summary>A field is typed in with the font of its appearance, also where the form does not list it.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public static void AFieldKeepsTheLettersToTypeWith(bool listed)
    {
        var blank = new PdfDocument();
        var fields = new PdfArray();
        for (int i = 0; i < 2; i++)
        {
            var page = blank.AddPage();
            page.Graphics.DrawString("Page", Font(), PdfColor.Black, 40, 100);
            var widget = new PdfDictionary { ["Rect"] = new PdfArray(50, 500, 400, 540), ["T"] = new PdfString(Encoding.ASCII.GetBytes("name" + i)), ["DA"] = new PdfString("/Helv 20 Tf 0 g"u8.ToArray()), ["F"] = new PdfNumber(4L) };
            widget.Set("Type", "Annot");
            widget.Set("Subtype", "Widget");
            widget.Set("FT", "Tx");
            var place = new PdfRef(widget);
            page.Dictionary["Annots"] = new PdfArray(new PdfObject[] { place });
            fields.Add(place);
        }
        var helvetica = new PdfDictionary();
        helvetica.Set("Type", "Font");
        helvetica.Set("Subtype", "Type1");
        helvetica.Set("BaseFont", "Helvetica");
        helvetica.Set("Encoding", "WinAnsiEncoding");
        blank.Catalog["AcroForm"] = new PdfDictionary { ["Fields"] = fields, ["DR"] = new PdfDictionary { ["Font"] = new PdfDictionary { ["Helv"] = new PdfRef(helvetica) } } };
        var doc = PdfDocument.Open(blank.ToArray());
        for (int i = 0; i < 2; i++) doc.Form!["name" + i]!.SetValue("Łódź " + i);
        var opened = RoundTrip(doc);
        if (!listed) opened.Catalog.GetDict("AcroForm")!.Remove("DR");
        static int Most(PdfDocument of) => ((PdfStream)((PdfDictionary)of.Pages[0].Dictionary.GetArray("Annots")!.Items[0].Resolve()).GetDict("AP")!.Get("N")!)
            .Dictionary.GetDict("Resources")!.GetDict("Font")!.Entries.Values.Max(font => Map((PdfDictionary)font.Resolve()).Count);
        int before = Most(opened);
        True(before > 300, $"{before} letters to type with");
        opened.RemovePage(1);
        Equal(before, Most(SavedFaulty(opened)), "letters to type with:");
    }

    /// <summary>A document whose pages all stay, or all came, is not looked through, and the fonts that come from it are whole.</summary>
    [Fact]
    public static void AllPagesKeepAllLetters()
    {
        var merged = Reopened("abc", "xyz");
        var target = new PdfDocument();
        target.ImportPages(merged);
        foreach (var page in RoundTrip(target).Pages) HasOnly("abcxyz", page);
        foreach (var page in RoundTrip(merged).Pages) HasOnly("abcxyz", page);
    }
}
