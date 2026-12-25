using System.Text;
using NuxPdf;
using NuxPdf.Objects;
using Xunit;
using static FlattenForms;
using static TestSupport;

/// <summary>
/// NUXPDF-69, part two of four: Flatten draws a text field, a drop-down or a list in a built-in font where the
/// field's own font cannot draw its value for certain. It draws it inside the field, placed and coloured as the field
/// says, in the built-in face most like the field's font, embedded once. What a built-in font cannot draw one
/// character after the other is still refused, and a refused Flatten leaves the document as it was.
/// </summary>
public static class FontTakeOverTests
{
    public static TheoryData<string> LiftedNames() => new(Refused.Where(form => form.Lifted == LiftedBy.FontTakeOver && form.Reason is null).Select(form => form.Name));

    private static PdfString Text(string text) => PdfString.FromText(text);

    private static Area AreaOf(string field) => field switch { "country" => Country, "size" => Size, _ => Name };

    /// <summary>The fonts the fields of the first page are drawn in by a built-in face: the BaseFont of each, once for each font object.</summary>
    private static List<string> BuiltInFonts(byte[] pdf) =>
        PdfDocument.Open(pdf).Pages[0].Dictionary.GetDict("Resources")!.GetDict("XObject")!.Entries.Values
            .Select(drawn => ((PdfStream)drawn.Resolve()).Dictionary.GetDict("Resources")?.GetDict("Font")?.GetDict("NuxF")).OfType<PdfDictionary>()
            .Distinct(ReferenceEqualityComparer.Instance).Cast<PdfDictionary>().Select(font => font.GetName("BaseFont")!).ToList();

    private static PdfDocument Set(PdfDocument doc, params (string Field, string Value)[] values)
    {
        foreach (var (field, value) in values) doc.Form![field].SetValue(value);
        return doc;
    }

    /// <summary>Each form whose font stood in the way is drawn in Arimo, inside its field and nowhere else.</summary>
    [Theory]
    [MemberData(nameof(LiftedNames))]
    public static void EachFormWhoseFontStoodInTheWayIsDrawnInTheBuiltInFontInsideItsField(string name)
    {
        var form = Refused.Single(refused => refused.Name == name);
        byte[] pdf = Flattened(form.Make());
        Assert.Equal(["+" + Arimo.Regular.Name], BuiltInFonts(pdf).Select(font => font[6..]));
        InkOnlyIn(pdf, AreaOf(form.Field));
    }

    /// <summary>Placed to the left, in the middle or to the right, made as small as it takes to fit, and in the colour of the field.</summary>
    [Fact]
    public static void TheBuiltInFontIsPlacedSizedAndColouredAsTheFieldSays()
    {
        Area Drawn(params (string, string, PdfObject)[] changes) => InkOnlyIn(Flattened(Set(Form(changes), ("name", "Ωmega"))), Name)[0].Bounds!.Value;
        Area left = Drawn(), centred = Drawn(("name", "Q", new PdfNumber(1))), right = Drawn(("name", "Q", new PdfNumber(2)));
        True(left.X0 < Name.X0 + 4 && right.X1 > Name.X1 - 4, $"left begins at the left edge, {left}, and right ends at the right edge, {right}");
        Near((Name.X0 + Name.X1) / 2, Math.Round((centred.X0 + centred.X1) / 2), "the middle of the centred text, to a point:");
        True(Math.Abs(left.Width - right.Width) < 1 && left.Height < 12, $"the same text, of the same size: {left}, {right}");

        // Without a size of its own, a long value is made as small as it takes to fit, and fills the width.
        var small = InkOnlyIn(Flattened(Set(Form(("name", "DA", PdfNull.Instance)), ("name", string.Join(" ", Enumerable.Repeat("Ωmega", 12))))), Name)[0].Bounds!.Value;
        True(small.Width > Name.Width - 10 && small.Height < 8, $"the long value fills the width and is small: {small}");

        var red = InkOnlyIn(Flattened(Set(Form(("name", "DA", Operators("/Helv 14 Tf 0 1 1 0 k"))), ("name", "Ωmega"))), Name)[0].Mean;
        True(red.R > 200 && red.R - red.G > 80 && red.R - red.B > 80, $"0 1 1 0 k is red: {red}");
        var blue = InkOnlyIn(Flattened(Set(Form(("name", "DA", Operators("/Helv 14 Tf 0 0 1 rg"))), ("name", "Ωmega"))), Name)[0].Mean;
        True(blue.B > 200 && blue.B - blue.R > 80 && blue.B - blue.G > 80, $"0 0 1 rg is blue: {blue}");
        // The colour is kept wherever the default appearance gives it, also before the font.
        foreach (string da in new[] { "/Helv 14 Tf 0 0 1 rg", "0 0 1 rg /Helv 14 Tf", "0 1 1 0 k /Helv 14 Tf" })
        {
            string content = Content(Flattened(Set(Form(("name", "DA", Operators(da))), ("name", "Ωmega"))));
            string colour = da.Contains(" k", StringComparison.Ordinal) ? "0 1 1 0 k " : "0 0 1 rg ";
            True(content.Contains("BT " + colour + "/NuxF 14 Tf", StringComparison.Ordinal), $"{da}: {content}");
        }
    }

    /// <summary>The content of the one drawing on the first page of a flattened file.</summary>
    private static string Content(byte[] pdf) =>
        Encoding.Latin1.GetString(((PdfStream)PdfDocument.Open(pdf).Pages[0].Dictionary.GetDict("Resources")!.GetDict("XObject")!.Entries.Values.Single().Resolve()).Decode());

    /// <summary>
    /// A built-in font stands in only for a font of a family of text it knows, and only where the font's descriptor,
    /// if it has one, says it is nonsymbolic and not symbolic. A font of symbols, pictures or bars, or of a family it
    /// does not know, is refused whatever its descriptor says, in every spelling of its name: as a subset, and with
    /// the name of a family of text after another name and a plus, which is no subset's tag. Nor does it stand in for
    /// a value of which it would draw nothing. Each is refused as before, for what the field's own font gave. A value
    /// with a control character, which neither font draws, is refused for that character.
    /// </summary>
    [Fact]
    public static void ABuiltInFontStandsInOnlyForAFontOfTextAndAValueItDrawsWhole()
    {
        var nonsymbolic = new PdfDictionary { ["Flags"] = new PdfNumber(32) };
        string[] pictures = ["Symbol", "SymbolMT", "Symbol,Bold", "MT-Extra", "MT Extra", "MT_Extra", "Marlett", "Monotype-Sorts", "ZapfDingbats", "ZapfDingbatsITC", "Wingdings", "Wing-Dings", "Wingdings-Regular", "Wingdings2",
            "Webdings", "Web-Dings", "BookshelfSymbolSeven", "Code39", "Code128", "Barcode3of9", "IDAutomationHC39M", "MICR", "MICRE13B", "FontAwesome", "MaterialIcons", "SegoeMDL2Assets", "SegoeUIEmoji",
            "Wingdings+Arial", "Code39+Helvetica", "abcdef+Arial", "EuroSign", "Plain", "Monotype Corsiva", "Romantic", "ArialAlternative", "Code39Std", "WingdingsPro-Bold"];
        foreach (string font in pictures.Concat(pictures.Take(27).Select(font => "ABCDEF+" + font)))
            foreach (string kind in new[] { "TrueType", "Type0" })
                foreach (PdfObject descriptor in new PdfObject[] { PdfNull.Instance, nonsymbolic, new PdfDictionary { ["Flags"] = new PdfNumber(32 | 2) }, new PdfDictionary { ["Flags"] = new PdfNumber(36) } })
                {
                    string reason = Refuses(Form(("/font", "BaseFont", new PdfName(font)), ("/font", "Subtype", new PdfName(kind)), ("/font", "FontDescriptor", descriptor), ("name", "V", Text("abc 123"))),
                        "name", kind == "Type0" ? "its font /Helv is not a simple font (Type 1 or TrueType)" : "", "abc 123");
                    True(reason.Contains("font /Helv", StringComparison.Ordinal) && !reason.Contains("built-in", StringComparison.Ordinal), $"{font}, {kind}, {descriptor}: {reason}");
                }
        // A font of a family of text is refused where its descriptor says it is symbolic, or not that it is nonsymbolic.
        foreach (PdfObject descriptor in new PdfObject[] { new PdfDictionary { ["Flags"] = new PdfNumber(36) }, new PdfDictionary { ["Flags"] = new PdfNumber(4) }, new PdfDictionary() })
        {
            string reason = Refuses(Form(("/font", "BaseFont", new PdfName("Arial")), ("/font", "Subtype", new PdfName("TrueType")), ("/font", "FontDescriptor", descriptor), ("name", "V", Text("Ωmega"))), "name", "", "Ωmega");
            True(reason.Contains("font /Helv", StringComparison.Ordinal) && !reason.Contains("built-in", StringComparison.Ordinal), $"Arial, {descriptor}: {reason}");
        }
        Assert.Equal(["+" + Arimo.Regular.Name], BuiltInFonts(Flattened(Form(("/font", "BaseFont", new PdfName("Verdana")), ("/font", "Subtype", new PdfName("Type0")), ("/font", "FontDescriptor", nonsymbolic), ("name", "V", Text("abc 123")))))
            .Select(font => font[6..]));

        // A fault of a font says what Flatten does with a field in it: draw it in the built-in font of its family, or refuse it.
        foreach (var (font, does) in new[] { ("Verdana", "SetValue draws a field that has it in the built-in font Arimo, and so does Flatten where such a field has a value and no drawing."), ("Code39", "SetValue leaves a field that has it to the viewer, and Flatten refuses a form in which such a field has a value and no drawing.") })
        {
            var encoding = new PdfDictionary { ["BaseEncoding"] = new PdfName("WinAnsiEncoding"), ["Differences"] = new PdfArray(new PdfObject[] { new PdfNumber(1.5), new PdfName("A") }) };
            var doc = Form(("/font", "BaseFont", new PdfName(font)), ("/font", "Encoding", encoding),
                ("/font", "FirstChar", new PdfNumber(32)), ("/font", "Widths", new PdfArray(Enumerable.Repeat(500.0, 224).ToArray())), ("name", "V", Text("Ada")));
            try { doc.Form!.Flatten(); } catch (PdfNotSupportedException) { }
            True(doc.Warnings.Any(warning => warning.Message.EndsWith(": " + does, StringComparison.Ordinal)), $"{font}: {string.Join(" | ", doc.Warnings.Select(w => w.Message))}");
        }

        (string, string, PdfObject)[] lines = [("name", "Ff", new PdfNumber(Multiline)), ("name", "Rect", new PdfArray(20, 200, 220, 270))];
        foreach (var (value, control) in new[] { ("left\tright", "0009"), ("Qty\tPrice\n2\t10.00", "0009"), ("Ω\tmega", "0009"), ("Ωmega\f", "000C"), ("Ωmega\u0085", "0085"), ("Ω\u0002", "0002"), ("漢\u007F\t", "6F22"), ("\u007F漢", "007F") })
        {
            string reason = control == "6F22" ? "the built-in font Arimo has no character U+6F22" : $"its text has the control character U+{control}, which NuxPdf does not draw";
            Refuses(Form(("name", "V", Text(value))), "name", reason, value);
            Refuses(Form([.. lines, ("name", "V", Text(value))]), "name", reason, value);
            Refuses(Form(("size", "Opt", Options("Small", value)), ("size", "V", Text("Small"))), "size", reason, value);
        }
        Refuses(Form(("/font", "Subtype", new PdfName("Type0")), ("name", "V", Text("a\u0001b"))), "name", "its text has the control character U+0001, which NuxPdf does not draw", "a\u0001b");
        // A composite font draws nothing; neither is a built-in font embedded for a value it would draw nothing of.
        const string Composite = "its font /Helv is not a simple font (Type 1 or TrueType)";
        foreach (string value in new[] { "\u200B", "\u200B\u2060" })
            Refuses(Form(("/font", "Subtype", new PdfName("Type0")), ("name", "V", Text(value))), "name", Composite, value);
        Refuses(Form([("/font", "Subtype", new PdfName("Type0")), .. lines, ("name", "V", Text("\n\n"))]), "name", Composite, "");
    }

    private static readonly PdfFontFamily Arimo = PdfFontFamily.Arimo, Tinos = PdfFontFamily.Tinos, Cousine = PdfFontFamily.Cousine;

    /// <summary>The field's font by another name, with a descriptor that says it is a font of text.</summary>
    private static (string, string, PdfObject)[] Named(string name) =>
        [("/font", "BaseFont", new PdfName(name)), ("/font", "FontDescriptor", new PdfDictionary { ["Flags"] = new PdfNumber(32) })];

    /// <summary>
    /// The built-in face is the one most like the field's font: by the name of the font in the form, or the name in
    /// the default appearance where the form has no font of that name, and by the descriptor of the font.
    /// </summary>
    [Fact]
    public static void TheBuiltInFaceIsTheOneMostLikeTheFieldsFont()
    {
        var cases = new (string What, PdfFontFace Face, (string, string, PdfObject)[] Changes)[]
        {
            ("Helvetica", Arimo.Regular, []),
            ("Courier-Bold", Cousine.Bold, [("/font", "BaseFont", new PdfName("Courier-Bold"))]),
            ("Times-Italic", Tinos.Italic, [("/font", "BaseFont", new PdfName("Times-Italic"))]),
            ("Helvetica-BoldOblique", Arimo.BoldItalic, [("/font", "BaseFont", new PdfName("Helvetica-BoldOblique"))]),
            ("a subset of Times New Roman", Tinos.Regular, [("/font", "BaseFont", new PdfName("ABCDEF+TimesNewRomanPSMT"))]),
            ("/TiBI, which the form does not have", Tinos.BoldItalic, [("name", "DA", Operators("/TiBI 10 Tf 0 g"))]),
            ("/HeBo, which the form does not have", Arimo.Bold, [("name", "DA", Operators("/HeBo 10 Tf 0 g"))]),
            ("/Cour, which the form does not have", Cousine.Regular, [("name", "DA", Operators("/Cour 10 Tf 0 g"))]),
            ("bold and italic by its descriptor", Arimo.BoldItalic, [("/font", "BaseFont", new PdfName("Verdana")),
                ("/font", "FontDescriptor", new PdfDictionary { ["Flags"] = new PdfNumber(32 | 64), ["FontWeight"] = new PdfNumber(700) })]),
            ("a family of the table", Cousine.Bold, Named("DejaVuSansMono-Bold")),
        };
        foreach (var (what, face, changes) in cases)
        {
            // Placed to the right, so that where the text starts says by which widths it was measured: those of the
            // face, without kerning, as the text is drawn in one piece.
            const string Value = "Ωmega AVATAR";
            byte[] pdf = Flattened(Set(Form([.. changes, ("name", "Q", new PdfNumber(2))]), ("name", Value)));
            Assert.Equal(["+" + face.Name], BuiltInFonts(pdf).Select(font => font[6..]));
            var drawn = PdfDocument.Open(pdf).Pages[0].Dictionary.GetDict("Resources")!.GetDict("XObject")!.Entries.Values.Single().Resolve();
            string content = Encoding.Latin1.GetString(((PdfStream)drawn).Decode());
            string starts = PdfNumber.Format(Name.Width - 2 - new PdfFont(face.WithKerning(false), 10).MeasureWidth(Value));
            True(content.Contains($"/NuxF 10 Tf 1 0 0 1 {starts} ", StringComparison.Ordinal) && content.Contains("> Tj", StringComparison.Ordinal), $"{what}: the text starts at {starts}, in one piece: {content}");
        }
    }

    /// <summary>
    /// Each family of text is taken over in each of its styles as its fonts are named, with a descriptor that says it
    /// is of text and without one; the four letters Acrobat gives the standard fonts also where the form does not have
    /// them. A word of a style is cut and never says the family: a sans-serif Roman is no Times.
    /// </summary>
    [Fact]
    public static void EachFamilyOfTextIsTakenOverInEachOfItsStyles()
    {
        var families = new (PdfFontFamily Family, string[] Names)[]
        {
            (Arimo, ["Helvetica", "Helvetica-Bold", "Helvetica-Oblique", "Helvetica-BoldOblique"]), (Arimo, ["ArialMT", "Arial-BoldMT", "Arial-ItalicMT", "Arial-BoldItalicMT"]),
            (Arimo, ["Arial", "Arial,Bold", "Arial,Italic", "Arial,BoldItalic"]), (Arimo, ["Verdana", "Verdana-Bold", "Verdana-Italic", "Verdana-BoldItalic"]),
            (Arimo, ["MicrosoftSansSerif", "MicrosoftSansSerif,Bold", "Microsoft Sans Serif Italic", "Microsoft_Sans_Serif-BoldItalic"]),
            (Tinos, ["Times-Roman", "Times-Bold", "Times-Italic", "Times-BoldItalic"]), (Tinos, ["TimesNewRomanPSMT", "TimesNewRomanPS-BoldMT", "TimesNewRomanPS-ItalicMT", "TimesNewRomanPS-BoldItalicMT"]),
            (Tinos, ["Times New Roman", "TIMES NEW ROMAN BOLD", "timesnewroman,italic", "TimesNewRoman,BoldItalic"]), (Tinos, ["Georgia", "Georgia-Bold", "Georgia-Italic", "Georgia-BoldItalic"]),
            (Tinos, ["NotoSerif-Regular", "NotoSerif-Bold", "NotoSerif-Italic", "NotoSerif-BoldItalic"]),
            (Cousine, ["Courier", "Courier-Bold", "Courier-Oblique", "Courier-BoldOblique"]), (Cousine, ["CourierNewPSMT", "CourierNewPS-BoldMT", "CourierNewPS-ItalicMT", "CourierNewPS-BoldItalicMT"]),
            (Cousine, ["Courier New", "CourierNew,Bold", "Courier New Italic", "CourierNew-BoldItalic"]), (Cousine, ["LucidaConsole", "Lucida Console Bold", "LucidaConsole,Italic", "LucidaConsole-BoldItalic"]),
            (Cousine, ["DejaVuSansMono", "DejaVuSansMono-Bold", "DejaVuSansMono-Oblique", "DejaVuSansMono-BoldOblique"]),
        };
        const string Value = "Ωmega";
        foreach (var (family, names) in families)
            for (int style = 0; style < 4; style++)
            {
                var face = family.Get(style is 1 or 3, style >= 2);
                foreach (bool described in new[] { false, true })
                {
                    string name = (style == 0 ? "ABCDEF+" : "") + names[style];
                    (string, string, PdfObject)[] changes = described ? Named(name) : [("/font", "BaseFont", new PdfName(name))];
                    Assert.Equal(["+" + face.Name], BuiltInFonts(Flattened(Form([.. changes, ("name", "V", Text(Value))]))).Select(font => font[6..]));
                }
            }
        foreach (var (key, face) in new[] { ("Helv", Arimo.Regular), ("HeBo", Arimo.Bold), ("HeOb", Arimo.Italic), ("HeBO", Arimo.BoldItalic), ("TiRo", Tinos.Regular), ("TiBo", Tinos.Bold),
            ("TiIt", Tinos.Italic), ("TiBI", Tinos.BoldItalic), ("Cour", Cousine.Regular), ("CoBo", Cousine.Bold), ("CoOb", Cousine.Italic), ("CoBO", Cousine.BoldItalic), ("Arial", Arimo.Regular), ("Times-Bold", Tinos.Bold) })
            Assert.Equal(["+" + face.Name], BuiltInFonts(Flattened(Form(("name", "DA", Operators($"/{key} 10 Tf 0 g")), ("name", "V", Text(Value))))).Select(font => font[6..]));
        foreach (string name in new[] { "HelveticaNeue-Roman", "Frutiger-Roman", "Univers-Roman", "Optima-Roman", "CenturyGothic", "Century Gothic" })
            Assert.Equal(["+" + Arimo.Regular.Name], BuiltInFonts(Flattened(Form([.. Named(name), ("name", "V", Text(Value))]))).Select(font => font[6..]));
    }

    /// <summary>
    /// A built-in face draws one character after the other from the left, and has glyphs for Hebrew. So a value that is
    /// written from right to left, or has a mark placed on the character before it, is refused for that, before a
    /// glyph is looked for: a value that also has a character the face lacks is refused for its direction, not for
    /// that character.
    /// </summary>
    [Fact]
    public static void ARightToLeftValueIsRefusedForItsDirectionBeforeAnyGlyphIsLookedFor()
    {
        True(Arimo.Regular.CanDisplay("שלום"), "the built-in font has glyphs for Hebrew: only its direction keeps it from being drawn");
        const string Rtl = "its text is written from right to left (U+{0}), which NuxPdf does not draw";
        const string Mark = "its text has a mark that is placed on the character before it (U+{0}), which NuxPdf does not draw";
        foreach (var (value, reason) in new[]
        {
            ("שלום", string.Format(Rtl, "05E9")), ("Ωmega שלום", string.Format(Rtl, "05E9")), ("漢字 שלום", string.Format(Rtl, "05E9")),
            ("漢字 سلام", string.Format(Rtl, "0633")), ("Ωmega‏", string.Format(Rtl, "200F")), ("abc‮def", string.Format(Rtl, "202E")),
            ("漢字 x\u0301", string.Format(Mark, "0301")), ("Ωmega 漢字", "the built-in font Arimo has no character U+6F22"),
            // Presentation forms, scripts beyond the first plane, and marks that take space or enclose.
            ("Ωmega שׁ", string.Format(Rtl, "FB2A")), ("Ωmega ﺳ", string.Format(Rtl, "FEB3")), ("Ωmega \U00010900", string.Format(Rtl, "10900")),
            ("Ωmega \U0001E900", string.Format(Rtl, "1E900")),
            // The first and the last of each range, and what comes after the first: a mark, but of a script from the left.
            ("Ωmega \u0590", string.Format(Rtl, "0590")), ("Ωmega \u08FF", string.Format(Rtl, "08FF")), ("Ωmega \u0900", string.Format(Mark, "0900")),
            ("Ωmega \uFB1D", string.Format(Rtl, "FB1D")), ("Ωmega \uFDFF", string.Format(Rtl, "FDFF")), ("Ωmega \uFE70", string.Format(Rtl, "FE70")), ("Ωmega \uFEFC", string.Format(Rtl, "FEFC")),
            ("Ωmega \U00010800", string.Format(Rtl, "10800")), ("Ωmega \U00010FFF", string.Format(Rtl, "10FFF")), ("Ωmega \U0001E800", string.Format(Rtl, "1E800")), ("Ωmega \U0001EFFF", string.Format(Rtl, "1EFFF")),
            // The controls that turn the direction to the left. InvisibleCharacterTests has those that do not.
            ("Ωmega\u202B", string.Format(Rtl, "202B")), ("abc\u2067def", string.Format(Rtl, "2067")),
            ("Ωmega kः", string.Format(Mark, "0903")), ("Ωmega e⃝", string.Format(Mark, "20DD")),
        })
        {
            Refuses(Form(("name", "V", Text(value))), "name", reason, value);
            // The same among the options of a list, chosen or not, and in a field of several lines. There a control of
            // direction alone is dropped, as a paragraph drops it, and the field's own font draws the rest, as before.
            Refuses(Form(("size", "Opt", Options("Small", value)), ("size", "V", Text("Small"))), "size", reason, value);
            if (!value.Any(c => c is '\u200F' or '\u202B' or '\u202E' or '\u2067'))
                Refuses(Form(("name", "V", Text(value)), ("name", "Ff", new PdfNumber(Multiline))), "name", reason, value);
        }
    }

    /// <summary>
    /// A Flatten that is refused because a value cannot be drawn, where another field is to be drawn in a built-in font,
    /// changes nothing: the document saves to the bytes of one that was never flattened, also where its pages draw
    /// text in the same face. Once that value is changed, it flattens as one that was never refused. No field is
    /// drawn before this refusal: <see cref="ARefusalWhileDrawingTakesBackTheGlyphsOfTheBuiltInFont"/> has one after.
    /// </summary>
    [Fact]
    public static void ARefusedFlattenLeavesTheBuiltInFontAsItWas()
    {
        foreach (bool pageText in new[] { true, false })
        {
            // The text field is found to be drawn in Arimo, and then the drop-down, which shows Hebrew, is refused, before
            // either is drawn.
            PdfDocument Make(string country)
            {
                var doc = Form(("name", "V", Text("Ωmega xyz")), ("country", "V", Text(country)));
                if (pageText) doc.Pages[0].Graphics.DrawString("Page", new PdfFont(Arimo.Regular, 12), PdfColor.Black, 20, 20);
                doc.Reproducible = true;
                return doc;
            }
            byte[] never = Make("שלום").ToArray();
            var refused = Make("שלום");
            for (int time = 0; time < 2; time++)
            {
                Assert.Contains("'country': its text is written from right to left", Assert.Throws<PdfNotSupportedException>(refused.Form!.Flatten).Message);
                Equal(Hash(never), Hash(refused.ToArray()), $"page text {pageText}, refusal {time + 1}: the saved bytes;");
            }
            // The same document, saved and set as the refused one was, and never flattened before.
            var straight = Make("שלום");
            straight.ToArray();
            foreach (var doc in new[] { straight, refused }) doc.Form!["country"].SetValue("XGR");
            byte[] flattened = Flattened(refused);
            Equal(Hash(Flattened(straight)), Hash(flattened), $"page text {pageText}: flattened after the refusal;");
            Assert.Contains("ΩmegaxyzΕλλάδα", Unspaced(flattened));
        }
    }

    /// <summary>
    /// What stands in the way only once a field is drawn in a built-in font, a row of a list that ends beyond the limit of a number,
    /// refuses the form as a refusal found before does: no field is left out of the drawing, and nothing is changed.
    /// </summary>
    [Fact]
    public static void ARefusalFoundWhileDrawingInABuiltInFontRefusesTheForm()
    {
        var doc = Form(("name", "V", Text("Ω")), ("country", "V", Text("XRU")),
            ("size", "Opt", Options("Small", "Ωmega")), ("size", "V", Text("Ωmega")), ("size", "DA", Operators("/Helv 2000000000 Tf 0 g")));
        Refuses(doc, "size", "its appearance would hold a number beyond 2147483647 either way, or one that is not a number", "Ω");
        Assert.NotNull(doc.Form);
    }

    /// <summary>
    /// A Flatten that is refused while it draws, when fields have given a built-in font glyphs, takes those back: the
    /// document saves to the bytes of one that was never flattened, though its page draws text in the same font. So
    /// does a second refusal, with more page text drawn between the two, whose glyphs stay. Once what stood in the way
    /// is changed, the document flattens to the bytes of one that was never refused.
    /// </summary>
    [Fact]
    public static void ARefusalWhileDrawingTakesBackTheGlyphsOfTheBuiltInFont()
    {
        PdfDocument Make()
        {
            // The row of the list ends beyond the limit of a number, which is found when the two others are drawn.
            var doc = Form(("name", "Ff", new PdfNumber(Multiline)), ("name", "V", Text("Ω\nΨ\nΩ")), ("country", "V", Text("XRU")),
                ("size", "Opt", Options("Small", "Ωmega")), ("size", "V", Text("Ωmega")), ("size", "DA", Operators("/Helv 2000000000 Tf 0 g")));
            Write(doc, "Page");
            doc.Reproducible = true;
            return doc;
        }
        void Write(PdfDocument doc, string text) => doc.Pages[0].Graphics.DrawString(text, new PdfFont(Arimo.Regular, 12), PdfColor.Black, 20, 20);
        // The one is refused twice, the other is saved and changed as it is and never flattened before the end.
        var refused = Make();
        var never = Make();
        foreach (string text in new[] { "", "Квартал" })
        {
            foreach (var doc in new[] { never, refused }) if (text.Length > 0) Write(doc, text);
            Assert.Contains("'size': its appearance would hold a number beyond", Assert.Throws<PdfNotSupportedException>(refused.Form!.Flatten).Message);
            Equal(Hash(never.ToArray()), Hash(refused.ToArray()), $"the saved bytes after a refusal, with '{text}' written before it;");
        }
        foreach (var doc in new[] { never, refused }) doc.Form!["size"].Dictionary["DA"] = Operators("/Helv 10 Tf 0 g");
        byte[] flattened = Flattened(refused);
        Equal(Hash(Flattened(never)), Hash(flattened), "flattened after the refusals;");
        foreach (string text in new[] { "ΩΨΩ", "Россия", "SmallΩmega", "Page", "Квартал" }) Assert.Contains(text, Unspaced(flattened));
    }

    /// <summary>Several choice fields drawn in a built-in font show each its own value and options, not those of the field before.</summary>
    [Fact]
    public static void EachOfSeveralChoiceFieldsDrawnInABuiltInFontShowsItsOwnText()
    {
        PdfObject choice = new PdfName("Ch");
        // Two drop-downs and a list, and three lists, each with other options and another of them chosen. The second list
        // has room for two of its three options, and is scrolled to the chosen one, the last.
        foreach (int flags in new[] { Combo, 0 })
        {
            byte[] pdf = Flattened(Form(("name", "FT", choice), ("name", "Ff", new PdfNumber(flags)), ("name", "Opt", Options("Άλφα", "Βήτα")), ("name", "V", Text("Βήτα")), ("name", "Rect", new PdfArray(20, 235, 220, 270)),
                ("country", "Ff", new PdfNumber(flags)), ("country", "Rect", new PdfArray(20, 195, 220, 232)), ("country", "V", Text("XRU")), ("size", "Opt", Options("Малый", "Большой")), ("size", "V", Text("Малый"))));
            Assert.Equal(3, PdfDocument.Open(pdf).Pages[0].Dictionary.GetDict("Resources")!.GetDict("XObject")!.Entries.Count);
            Equal((flags == Combo ? "ΒήταРоссия" : "ΆλφαΒήταΕλλάδαРоссия") + "МалыйБольшой", Unspaced(pdf), "the text of the three fields, from the top:");
        }
    }

    /// <summary>
    /// A font that the form has and that gives no name (/BaseFont) is not known to be of text: the name the form has for
    /// it, /Helv or /Arial, says nothing of it. Nor is a Type 3 font, whose characters are drawings of its own, whatever
    /// name it gives. The field is refused for what its own font gave. Only a font the form does not have is told by
    /// the form's name for it.
    /// </summary>
    [Fact]
    public static void AFontWithoutANameIsNotTakenForTheNameTheFormHasForIt()
    {
        foreach (string key in new[] { "Helv", "Arial" })
            foreach (var (kind, reason) in new[] { ("Type3", "is not a simple font (Type 1 or TrueType)"), ("Type0", "is not a simple font (Type 1 or TrueType)"), ("TrueType", "are not known") })
                foreach (PdfObject name in new PdfObject[] { PdfNull.Instance, Text("Helvetica"), new PdfName("Helvetica") }[..(kind == "Type3" ? 3 : 2)])
                {
                    var font = new PdfDictionary { ["Type"] = new PdfName("Font"), ["Subtype"] = new PdfName(kind), ["Encoding"] = new PdfName("WinAnsiEncoding"), ["BaseFont"] = name };
                    var form = Form(("/form", "DR", One("Font", One(key, new PdfRef(font)))), ("name", "DA", Operators($"/{key} 10 Tf 0 g")), ("name", "V", Text("abc")));
                    Refuses(form, "name", kind == "TrueType" ? $"the widths of its font /{key} {reason}" : $"its font /{key} {reason}", "abc");
                }
        Assert.Equal(["+" + Arimo.Regular.Name], BuiltInFonts(Flattened(Form(("/form", "DR", One("Font", new PdfDictionary())), ("name", "V", Text("abc"))))).Select(font => font[6..]));
    }

    /// <summary>
    /// The name of a font costs what it weighs at most, whatever words of a style it ends in: one longer than 127
    /// characters is of no family, and one a field does not need a built-in font for is not looked at.
    /// </summary>
    [Fact]
    public static void ALongNameOfAFontCostsNoMoreThanItWeighs()
    {
        static string? Family(string name) => PdfFormField.TextFontOf(null, name)?.Family;
        string words = string.Concat(Enumerable.Repeat("PS", 60));
        Assert.Equal("Arimo", Family("Arial" + words + "MT")); // 127 characters
        Assert.Null(Family("Arial" + words + " MT"));

        // Cut word by word with a copy for each, this name was 20 GB. In the first form the field's own font draws the
        // value, in the second it cannot, and in the third the font has a fault, which is told with its name.
        string name = "x" + string.Concat(Enumerable.Repeat("ps", 100_000));
        var fault = One("Differences", new PdfArray(new PdfObject[] { new PdfNumber(1.5), new PdfName("A") }));
        fault["BaseEncoding"] = new PdfName("WinAnsiEncoding");
        foreach (var (what, value, encoding) in new[] { ("own font", "Ada", new PdfName("WinAnsiEncoding")), ("another font", "Ωmega", new PdfName("WinAnsiEncoding")), ("a fault", "Ada", (PdfObject)fault) })
        {
            var doc = Form(("/font", "BaseFont", new PdfName(name)), ("/font", "Encoding", encoding), ("/font", "FirstChar", new PdfNumber(32)), ("/font", "Widths", new PdfArray(Enumerable.Repeat(500.0, 224).ToArray())), ("name", "V", Text(value)));
            var cost = ThreadCpu.Cost(() => { try { doc.Form!.Flatten(); } catch (PdfNotSupportedException) { } });
            Equal(what == "own font", doc.Form is null, what + ": flattened;");
            True(cost.Bytes < 40 * name.Length, $"{what}: a name of {name.Length} characters took {cost.Seconds:0.00} s and {cost.Bytes >> 10} KB");
        }
    }

    /// <summary>
    /// Half of a surrogate pair, which is read as U+FFFD, is no character of the value: what it was is not known, so
    /// no font draws it, in any kind of field, though the built-in fonts have a glyph for U+FFFD.
    /// </summary>
    [Fact]
    public static void AValueWithHalfOfASurrogatePairIsRefused()
    {
        True(Arimo.Regular.CanDisplay("\uFFFD"), "the built-in font has a glyph for U+FFFD: only the check keeps it from being drawn");
        const string Reason = "its text has a character that cannot be read (U+FFFD), such as half of a surrogate pair";
        // As bytes, as a file has them: a text made here from half of a pair would have U+FFFD written in its place.
        foreach (string hex in new[] { "D83D", "DE00", "FFFD", "0041D83D0042", "0041DE000042", "03A9D83D", "DE00D83D" })
        {
            var value = new PdfString([0xFE, 0xFF, .. Convert.FromHexString(hex)]);
            Refuses(Form(("name", "V", value)), "name", Reason, "\uFFFD\uFFFD");
            Refuses(Form(("name", "V", value), ("name", "Ff", new PdfNumber(Multiline))), "name", Reason, "\uFFFD\uFFFD");
            Refuses(Form(("country", "V", value)), "country", Reason, "\uFFFD\uFFFD");
            Refuses(Form(("country", "Opt", new PdfArray(new PdfObject[] { new PdfArray(new PdfObject[] { Text("X"), value }) })), ("country", "V", Text("X"))), "country", Reason, "\uFFFD\uFFFD");
            Refuses(Form(("size", "Opt", new PdfArray(new PdfObject[] { Text("Small"), value })), ("size", "V", Text("Small"))), "size", Reason, "\uFFFD\uFFFD");
        }
        Refuses(Form(("name", "V", Text("漢\uFFFD"))), "name", "the built-in font Arimo has no character U+6F22", "漢");
        Refuses(Form(("name", "V", Text("\uFFFDש"))), "name", "its text is written from right to left (U+05E9)", "ש");
    }

    /// <summary>
    /// The font a built-in font stands in for is the one the field's own resources or those of its parents give by
    /// the name in its default appearance, before the form's: there /F9 is Courier New, and the form has no /F9.
    /// </summary>
    [Fact]
    public static void TheFontIsLookedForInTheResourcesOfTheFieldAndItsParents()
    {
        var courierNew = new PdfDictionary { ["Type"] = new PdfName("Font"), ["Subtype"] = new PdfName("TrueType"), ["BaseFont"] = new PdfName("CourierNewPS-BoldMT") };
        var resources = One("Font", One("F9", courierNew));
        (string, string, PdfObject) da = ("name", "DA", Operators("/F9 10 Tf 0 g")), value = ("name", "V", Text("Ωmega"));
        Assert.Equal(["+" + Cousine.Bold.Name], BuiltInFonts(Flattened(Form(da, value, ("name", "DR", resources)))).Select(font => font[6..]));
        Assert.Equal(["+" + Cousine.Bold.Name], BuiltInFonts(Flattened(Form(da, value, ("name", "Parent", new PdfRef(One("Parent", One("DR", resources))))))).Select(font => font[6..]));
    }

    /// <summary>
    /// Where the assembly that holds the built-in fonts is missing, as a test makes it by loading the family another
    /// way, Flatten says what is missing and what to do, as the guide says it does, and changes nothing.
    /// </summary>
    [Fact]
    public static void AMissingFontsAssemblyIsSaidAndChangesNothing()
    {
        var doc = Form(("name", "V", Text("Ωmega")));
        doc.Reproducible = true;
        byte[] before = doc.ToArray();
        doc.Form!.LoadFamily = family => throw new InvalidOperationException("not loaded", new FileNotFoundException("NuxPdf.Fonts"));
        string message = Assert.Throws<InvalidOperationException>(doc.Form.Flatten).Message;
        Equal("The form cannot be flattened, because a field is to be drawn in the built-in font Arimo, and NuxPdf.Fonts.dll, which holds the built-in fonts, is missing or damaged. "
            + "Deploy NuxPdf.Fonts.dll with the program, next to NuxPdf.dll: it is installed with the NuxPdf package. Nothing has been changed.", message, "the message:");
        True(before.AsSpan().SequenceEqual(doc.ToArray()), "the file saves to the same bytes as before the call");
        Assert.Contains("says to deploy `NuxPdf.Fonts.dll` with the program, next to `NuxPdf.dll`", File.ReadAllText(Path.Combine(GuideSamples.PagesFolder, "forms.md")).ReplaceLineEndings(" "));
        doc.Form.LoadFamily = null;
        Assert.Contains("Ωmega", Unspaced(Flattened(doc)));
    }

    /// <summary>A form of many text fields with one value, a hundred to a page, each without a drawing.</summary>
    private static PdfDocument Many(int fields, string value, string? last = null)
    {
        const int onAPage = 100, firstPage = 5;
        int pages = (fields + onAPage - 1) / onAPage, firstField = firstPage + pages;
        string Hex(string text) => "<" + Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes("﻿" + text)) + ">";
        string shown = Hex(value);
        var objects = new List<string>
        {
            $"<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [{string.Join(' ', Enumerable.Range(firstField, fields).Select(n => n + " 0 R"))}] /DA (/Helv 10 Tf 0 g) /DR <</Font <</Helv 4 0 R>>>>>>>>",
            $"<</Type /Pages /Kids [{string.Join(' ', Enumerable.Range(firstPage, pages).Select(n => n + " 0 R"))}] /Count {pages}>>",
            "<<>>",
            "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding>>",
        };
        for (int p = 0; p < pages; p++)
            objects.Add($"<</Type /Page /Parent 2 0 R /MediaBox [0 0 600 800] /Resources 3 0 R /Annots [{string.Join(' ', Enumerable.Range(firstField + p * onAPage, Math.Min(onAPage, fields - p * onAPage)).Select(n => n + " 0 R"))}]>>");
        for (int i = 0; i < fields; i++)
            objects.Add($"<</Type /Annot /Subtype /Widget /F 4 /P {firstPage + i / onAPage} 0 R /Rect [{50 + i % 2 * 260} {760 - i % 100 / 2 * 15} {290 + i % 2 * 260} {772 - i % 100 / 2 * 15}] /FT /Tx /T (n{i}) /V {(i == fields - 1 && last is not null ? Hex(last) : shown)}>>");
        return PdfDocument.Open(RawPdf.Build("/Root 1 0 R", [.. objects]));
    }

    /// <summary>
    /// The built-in font is embedded once for the document, however many fields and pages it draws, and once with
    /// text the pages draw in the same face. Its fields cost what fields in their own font cost, within a half.
    /// </summary>
    [Fact]
    public static void TheBuiltInFontIsEmbeddedOnceAndCostsAsMuchAsTheFieldsOwnFont()
    {
        int fields = LongRun.Quick ? 4_000 : 20_000;
        Many(50, "Ωmega").Form!.Flatten(); // what is loaded once is not counted
        PdfDocument WithPageText(PdfDocument doc)
        {
            doc.Pages[^1].Graphics.DrawString("Page", new PdfFont(Arimo.Regular, 12), PdfColor.Black, 20, 20);
            return doc;
        }
        // The best of three, each of a fresh document: time on a busy machine varies, even the processor time of one thread.
        (double Seconds, long Bytes) Best(Func<PdfDocument> make, out PdfDocument last)
        {
            var costs = new List<(double Seconds, long Bytes)>();
            last = null!;
            for (int time = 0; time < 3; time++)
            {
                var doc = last = make();
                costs.Add(ThreadCpu.Cost(doc.Form!.Flatten));
            }
            return (costs.Min(cost => cost.Seconds), costs.Min(cost => cost.Bytes));
        }
        var ownCost = Best(() => Many(fields, "Ada"), out _);
        var cost = Best(() => WithPageText(Many(fields, "Ωmega")), out var builtIn);
        string took = $"{fields} fields took {cost.Seconds:0.00} s and {cost.Bytes >> 20} MB in Arimo, and {ownCost.Seconds:0.00} s and {ownCost.Bytes >> 20} MB in their own font";
        // What is allocated is the firm bound; the time only says that the built-in font is not several times dearer.
        True(cost.Bytes < 2 * ownCost.Bytes, took);

        var back = PdfDocument.Open(TestOutput.Record(builtIn.ToArray()));
        var fonts = back.Pages.SelectMany(page => page.Dictionary.GetDict("Resources")?.GetDict("XObject")?.Entries.Values.AsEnumerable() ?? [])
            .Select(drawn => ((PdfStream)drawn.Resolve()).Dictionary.GetDict("Resources")!.GetDict("Font")!.GetDict("NuxF")!)
            .Concat(back.Pages[^1].Dictionary.GetDict("Resources")!.GetDict("Font")!.Entries.Values.Select(font => (PdfDictionary)font.Resolve()))
            .Distinct(ReferenceEqualityComparer.Instance).ToList();
        Equal(1, fonts.Count, "font objects for the fields and the page text:");
        Equal(fields, back.Pages.SelectMany(page => page.Dictionary.GetDict("Resources")?.GetDict("XObject")?.Entries.Values.AsEnumerable() ?? [])
            .Select(drawn => drawn.Resolve()).Distinct(ReferenceEqualityComparer.Instance).Count(), "fields drawn:");
        InTime(cost.Seconds < 3 * Math.Max(ownCost.Seconds, 0.3), took);
    }

    /// <summary>
    /// A refused Flatten draws nothing in a built-in font: whether every field can be drawn is known before any is.
    /// So a form whose fields all take a built-in font and whose last one is refused costs what a form costs whose
    /// every field is refused, within a tenth in what is allocated.
    /// </summary>
    [Fact]
    public static void ARefusedFlattenDrawsNoFieldInABuiltInFont()
    {
        int fields = LongRun.Quick ? 4_000 : 20_000;
        (double Seconds, long Bytes) Best(Func<PdfDocument> make)
        {
            var costs = new List<(double Seconds, long Bytes)>();
            for (int time = 0; time < 3; time++)
            {
                var doc = make();
                costs.Add(ThreadCpu.Cost(() => Assert.Throws<PdfNotSupportedException>(doc.Form!.Flatten)));
            }
            return (costs.Min(cost => cost.Seconds), costs.Min(cost => cost.Bytes));
        }
        Best(() => Many(50, "Ωmega", "שלום")); // what is loaded once is not counted
        foreach (string value in new[] { "Ωmega", "Ωμέγα Lovelace 1815" })
        {
            // Every field refused for its last character, which is Hebrew: each is read and looked at to its end.
            string refused = value[..^1] + "ש";
            var everyOne = Best(() => Many(fields, refused));
            var lastOne = Best(() => Many(fields, value, refused));
            string took = $"{fields} fields of {value} and one refused took {lastOne.Seconds:0.00} s and {lastOne.Bytes >> 20} MB, and as many refused {everyOne.Seconds:0.00} s and {everyOne.Bytes >> 20} MB";
            True(lastOne.Bytes < 1.1 * everyOne.Bytes, took);
            InTime(lastOne.Seconds < 2 * Math.Max(everyOne.Seconds, 0.3), took);
        }
    }

    /// <summary>
    /// A byte order mark (U+FEFF) is no character of a text from right to left. A built-in font treats it as the field's
    /// own font does: on one line the field is refused, for the mark, and in a field of several lines the mark is dropped.
    /// </summary>
    [Fact]
    public static void AByteOrderMarkIsTreatedAsTheFieldsOwnFontTreatsIt()
    {
        const string Mark = "its text has a byte order mark (U+FEFF), which NuxPdf does not draw on one line";
        Refuses(Form(("name", "V", Text("Ωmega﻿"))), "name", Mark, "Ωmega");
        Refuses(Form(("name", "V", Text("﻿Ωmega"))), "name", Mark, "Ωmega");
        Refuses(Form(("size", "Opt", Options("Small", "Ωmega﻿")), ("size", "V", Text("Small"))), "size", Mark, "Ωmega");
        Refuses(Form(("name", "V", Text("Ada﻿"))), "name", Mark, "Ada");
        (string, string, PdfObject) lines = ("name", "Ff", new PdfNumber(Multiline));
        Equal(Content(Flattened(Form(lines, ("name", "V", Text("Ωmega"))))), Content(Flattened(Form(lines, ("name", "V", Text("Ω﻿mega﻿"))))), "with the marks and without:");
    }

    /// <summary>A page whose fields were drawn in a built-in font shows them when it is imported or merged into another file, saved or not.</summary>
    [Fact]
    public static void FieldsDrawnInABuiltInFontAreShownWhereverTheirPageGoes()
    {
        var flattened = Set(Form(), ("name", "Ωmega"));
        flattened.Form!.Flatten();
        var imported = new PdfDocument();
        imported.ImportPages(flattened);
        Assert.Contains("Ωmega", Unspaced(imported.ToArray()));
        Assert.Contains("Ωmega", Unspaced(PdfDocument.Merge(PdfDocument.Open(flattened.ToArray()), PdfDocument.Open(flattened.ToArray())).ToArray(), page: 2));
    }
}
