using System.Buffers.Binary;
using NuxPdf;
using NuxPdf.Fonts;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>The six signs of money that Cousine has from Arimo (NUXPDF-298): ₸ ₹ ₺ ₼ ₽ ₾.</summary>
public static class CousineSignTests
{
    private const string Signs = "\u20B8\u20B9\u20BA\u20BC\u20BD\u20BE";
    private static readonly PdfFontFamily Cousine = PdfFontFamily.Cousine, Arimo = PdfFontFamily.Arimo;
    private static PdfFontFace[] Faces(PdfFontFamily family) => [family.Regular, family.Bold!, family.Italic!, family.BoldItalic!];

    /// <summary>The fonts in a file, by name without the tag of the subset.</summary>
    private static string FontsOf(byte[] file)
    {
        using var pdf = PdfDocument.Open(file);
        return string.Join(",", pdf.Pages.SelectMany(page => page.Dictionary.GetDict("Resources")?.GetDict("Font")?.Entries.Keys.Select(key => page.Dictionary.GetDict("Resources")!.GetDict("Font")!.GetDict(key)!.GetName("BaseFont")!.Split('+')[^1].Replace("-Regular", "")) ?? []).Distinct().Order());
    }

    private static Document With(PdfFontFamily font, string text)
    {
        var doc = new Document { Font = font };
        doc.AddSection().AddParagraph(text);
        return doc;
    }

    [Fact]
    public static void EachIsAsWideAsEveryOtherCharacter()
    {
        foreach (var face in Faces(Cousine))
            foreach (char sign in Signs)
            {
                True(face.CanDisplay(sign.ToString()) && !face.HasItself("1 " + sign) && face.HasItself("1 €"), $"{face.Name} {sign}");
                Equal(new PdfFont(face, 1000).MeasureWidth("0"), new PdfFont(face, 1000).MeasureWidth(sign.ToString()), $"{face.Name} {sign}, width:");
            }
        // The outline stays within it, and no higher than the sign of Arimo is beside its digits.
        foreach (string style in new[] { "Regular", "Bold", "Italic", "BoldItalic" })
        {
            var signs = CousineSigns.For("Cousine-" + style);
            Equal(Signs, string.Concat(signs.Select(sign => (char)sign.Character)));
            Assert.All(signs, sign => True(Box(sign.Glyph, 2) >= -75 && Box(sign.Glyph, 6) <= 1229 + 75 && Box(sign.Glyph, 8) is > 1000 and < 1600, $"{style} {(char)sign.Character}"));
        }
        Assert.Empty(CousineSigns.For("Arimo-Regular"));
        static short Box(byte[] glyph, int at) => BinaryPrimitives.ReadInt16BigEndian(glyph.AsSpan(at));
    }

    [Fact]
    public static void FlowingAndDrawnTextHaveThemInOneFont()
    {
        string text = string.Join(" ", Signs.Select(sign => "12 " + sign));
        var doc = With(Cousine, text);
        var section = doc.Sections[0];
        section.AddParagraph().AddText(text, new TextStyle { Bold = true });
        section.AddParagraph().AddText(text, new TextStyle { Italic = true });
        section.AddParagraph().AddText(text, new TextStyle { Bold = true, Italic = true });
        byte[] file = TestOutput.Record(doc.ToArray());
        Assert.Empty(doc.Warnings);
        Equal("Cousine,Cousine-Bold,Cousine-BoldItalic,Cousine-Italic", FontsOf(file));
        Equal(string.Join(' ', Enumerable.Repeat(text, 4)), IndependentReader.TextOf(file));

        var pdf = new PdfDocument();
        var page = pdf.AddPage();
        page.Graphics.DrawString(text, new PdfFont(Cousine.Regular, 12), PdfColor.Black, 50, 50);
        file = TestOutput.Record(pdf.ToArray());
        Assert.Empty(pdf.Warnings);
        Equal("Cousine", FontsOf(file));
        Equal(text, IndependentReader.TextOf(file));
    }

    /// <summary>What is drawn is the sign: a page of them has ink where one without the outline, or of the box for what is missing, has other.</summary>
    [Fact]
    public static void EachSignIsDrawn()
    {
        var seen = new HashSet<string>();
        foreach (char sign in Signs + "\u20AC")
        {
            var pdf = new PdfDocument();
            pdf.AddPage(new PageSize(100, 100)).Graphics.DrawString(sign.ToString(), new PdfFont(Cousine.Regular, 80), PdfColor.Black, 20, 80);
            var (_, _, rgb) = IndependentReader.RenderEveryPage(TestOutput.Record(pdf.ToArray())).Single();
            int dark = 0;
            for (int i = 0; i < rgb.Length; i += 3) if (rgb[i] < 128) dark++;
            True(dark > rgb.Length / 3 / 100, $"{sign}: {dark} dark points of {rgb.Length / 3}");
            True(seen.Add(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(rgb))), $"{sign} looks as another does");
        }
    }

    [Fact]
    public static void AFontThatTheProgramNamesComesFirst()
    {
        string sign = Signs[4..5];
        Equal("Arimo,Cousine", FontsOf(With(Cousine.WithFallback(Arimo), "12 " + sign).ToArray()));
        Equal("Cousine", FontsOf(With(Cousine.WithFallback(PdfFontFamily.Tinos.WithFallback()), "12").ToArray()));
        var parts = new PdfFont(Cousine.Regular, 10).WithFallback(Arimo.Regular).Parts("12 " + sign);
        Equal($"Cousine:12 |Arimo:{sign}", string.Join("|", parts.Select(part => $"{part.Font.Face.Name.Split('-')[0]}:{part.Text}")));

        var drawn = new PdfDocument();
        drawn.AddPage().Graphics.DrawString("12 " + sign, new PdfFont(Cousine.Regular, 10).WithFallback(Arimo.Regular), PdfColor.Black, 50, 50);
        Equal("Arimo,Cousine", FontsOf(drawn.ToArray()));

        // One that lacks it too: Cousine's own.
        var none = PdfFontFace.FromBytes(TestFonts.WithCharacters(File.ReadAllBytes(Asset("DejaVuSans.ttf")), "Only Star", "\u2605"));
        Equal($"Cousine:12 {sign}", string.Join("|", new PdfFont(Cousine.Regular, 10).WithFallback(none).Parts("12 " + sign).Select(part => $"{part.Font.Face.Name.Split('-')[0]}:{part.Text}")));
        // Behind another font, Cousine helps with them like any that has them.
        Equal("Cousine,OnlyStar", FontsOf(With(new PdfFontFamily(none).WithFallback(Cousine), "\u2605" + sign).ToArray()).Replace(" ", ""));
    }

    /// <summary>Cousine's own characters are embedded as before: the font grows only where one of the signs is used.</summary>
    [Fact]
    public static void AFileWithoutThemStaysAsItWas()
    {
        var plain = (TrueTypeFontFace)PdfFontFace.FromBytes(BundledFontFiles.Read("Cousine-Regular"));
        True(Program(plain, "12 €").AsSpan().SequenceEqual(Program((TrueTypeFontFace)Cousine.Regular, "12 €")), "without a sign, byte for byte");
        True(Program((TrueTypeFontFace)Cousine.Regular, "12 " + Signs[0]).Length > Program(plain, "12 ").Length, "with a sign");

        // In the font file too, all characters are equally wide, and the tables agree on the number of glyphs.
        byte[] font = Program((TrueTypeFontFace)Cousine.Regular, "12 " + Signs);
        int Table(string tag) { for (int at = 12; ; at += 16) if (System.Text.Encoding.ASCII.GetString(font, at, 4) == tag) return BinaryPrimitives.ReadInt32BigEndian(font.AsSpan(at + 8)); }
        int U16(int at) => BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan(at));
        int own = 2396, all = own + Signs.Length;
        Equal((all, all), (U16(Table("maxp") + 4), U16(Table("hhea") + 34)));
        for (int g = own; g < all; g++) Equal(1229, U16(Table("hmtx") + 4 * g), $"glyph {g}, width:");

        static byte[] Program(PdfFontFace face, string text)
        {
            var pdf = new PdfDocument();
            pdf.AddPage().Graphics.DrawString(text, new PdfFont(face, 12), PdfColor.Black, 50, 50);
            using var read = PdfDocument.Open(pdf.ToArray());
            var fonts = read.Pages[0].Dictionary.GetDict("Resources")!.GetDict("Font")!;
            var cid = (NuxPdf.Objects.PdfDictionary)fonts.GetDict(fonts.Entries.Keys.Single())!.GetArray("DescendantFonts")!.Items[0].Resolve();
            return ((NuxPdf.Objects.PdfStream)cid.GetDict("FontDescriptor")!.Get("FontFile2")!.Resolve()).Decode();
        }
    }

    [Fact]
    public static void AFieldInCourierShowsThem()
    {
        using var form = FlattenForms.Form(("/font", "BaseFont", new NuxPdf.Objects.PdfName("Courier")));
        form.Form!["name"].SetValue("1250 " + Signs[4]);
        Assert.Empty(form.Warnings);
        TestOutput.Record(form.ToArray());
        form.Form.Flatten();
        byte[] flat = TestOutput.Record(form.ToArray());
        Assert.Contains("1250 " + Signs[4], IndependentReader.TextOf(flat), StringComparison.Ordinal);
        using var read = PdfDocument.Open(flat);
        var drawings = read.Pages[0].Dictionary.GetDict("Resources")!.GetDict("XObject")!.Entries.Values.Select(drawing => ((NuxPdf.Objects.PdfStream)drawing.Resolve()).Dictionary);
        Assert.Contains(drawings.SelectMany(drawing => drawing.GetDict("Resources")?.GetDict("Font")?.Entries.Values.ToArray() ?? []), font => ((NuxPdf.Objects.PdfDictionary)font.Resolve()).GetName("BaseFont")!.EndsWith("+Cousine-Regular", StringComparison.Ordinal));
    }
}
